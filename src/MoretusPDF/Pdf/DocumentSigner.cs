using System.Globalization;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Elements;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;
using MoretusPDF.Rendering;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;
using static MoretusPDF.Pdf.PdfFormat;

namespace MoretusPDF.Pdf;

/// <summary>
/// Writes one PAdES B-B signature as an incremental update: the signature dictionary (with fixed-width
/// <c>/ByteRange</c> and <c>/Contents</c> placeholders), the field it is the value of (an existing empty
/// signature field with a new visible appearance, or a new field with an invisible widget on page 1),
/// the page and form changes, then patches <c>/ByteRange</c> and <c>/Contents</c> in the finished bytes
/// without changing any length. The only input besides the bytes and options is the signing key.
/// </summary>
[UnsupportedOSPlatform("browser")]
internal sealed class DocumentSigner
{
    /// <summary>Room in <c>/Contents</c> beyond the certificates and the signature value, for the CMS structure itself.</summary>
    internal const int ExtraReserve = 4096;

    private const string ByteRangePlaceholder = "0 0000000000 0000000000 0000000000";
    private const int MaxDepth = 256;

    private readonly PdfUpdate update;
    private readonly AcroFormReader form;
    private readonly SignatureOptions options;
    private readonly SigningKey key;
    private readonly SortedDictionary<int, (IndirectReference Reference, DictionaryToken Dictionary, List<KeyValuePair<string, string?>> Changes)> changes = [];

    public DocumentSigner(PdfUpdate update, SignatureOptions options, SigningKey key)
    {
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(key);
        this.update = update;
        this.options = options;
        this.key = key;
        form = new AcroFormReader(update.Document);
    }

    /// <summary>Checks the document and the field, writes the update and returns the signed bytes.</summary>
    public byte[] Sign()
    {
        if (form.ForbidsChanges())
        {
            throw new NotSupportedException("The document is certified with no changes allowed (/DocMDP with /P 1), so it cannot be signed.");
        }

        AcroFormField? target = options.FieldName is null ? null : Field(form, options);
        DateTimeOffset now = options.TimeProvider.GetUtcNow();
        string commonName = CommonName(options.Certificate);
        int reserve = options.Certificate.RawData.Length + options.AdditionalCertificates.Sum(certificate => certificate.RawData.Length) + key.MaxSignatureSize + ExtraReserve;
        int signature = update.Reserve();
        update.Set(signature, SignatureDictionary(now, commonName, reserve));
        List<KeyValuePair<string, string?>> formEntries = form.AcroForm is null ? [] : FormEntries();
        if (target is null)
        {
            AddInvisibleField(signature, formEntries);
        }
        else
        {
            SignInto(target, signature, now, commonName);
        }

        if (form.AcroForm is not null)
        {
            formEntries.Add(new("SigFlags", "3"));
            ChangeForm(formEntries);
        }

        foreach ((IndirectReference reference, DictionaryToken dictionary, List<KeyValuePair<string, string?>> entries) in changes.Values)
        {
            update.Replace(reference, PdfTokens.WithChanges(dictionary, entries));
        }

        return Seal(update.Finish(), signature, reserve);
    }

    /// <summary>
    /// The <c>/AcroForm</c> entries a signature changes besides its own: <c>NeedAppearances</c> and <c>/XFA</c> removed,
    /// as a fill does, so a viewer neither regenerates the appearances nor shows the XFA form, either of which would
    /// report the signed document as modified. When <c>NeedAppearances</c> was true, the text and choice fields that
    /// relied on it are drawn first (<see cref="FormFiller.Redraw"/>), so their values still show.
    /// </summary>
    private List<KeyValuePair<string, string?>> FormEntries()
    {
        if (form.Resolve(form.AcroForm!.Data.GetValueOrDefault("NeedAppearances")) is not BooleanToken { Data: true })
        {
            return [new("NeedAppearances", null), new("XFA", null)];
        }

        (IReadOnlyCollection<(IndirectReference Reference, DictionaryToken Dictionary, List<KeyValuePair<string, string?>> Changes)> fields, List<KeyValuePair<string, string?>> formChanges) =
            new FormFiller(update, new FormFillOptions()).Redraw();
        foreach ((IndirectReference reference, DictionaryToken dictionary, List<KeyValuePair<string, string?>> entries) in fields)
        {
            foreach ((string name, string? value) in entries)
            {
                Change(reference, dictionary, name, value);
            }
        }

        return formChanges;
    }

    /// <summary>The certificate's common name, else its whole subject.</summary>
    private static string CommonName(X509Certificate2 certificate)
    {
        string name = certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
        return string.IsNullOrEmpty(name) ? certificate.Subject : name;
    }

    /// <summary>The terminal field named by <see cref="SignatureOptions.FieldName"/>, checked to be an unsigned signature field.</summary>
    private static AcroFormField Field(AcroFormReader form, SignatureOptions options)
    {
        string name = options.FieldName!;
        AcroFormField field = form.Fields.FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal))
            ?? throw new ArgumentException($"The document has no field named '{name}' (SignatureOptions.FieldName).", nameof(options));
        if (field.Type != FormFieldType.Signature)
        {
            string type = field.Type is FormFieldType known ? known.ToString() : "unknown";
            throw new ArgumentException($"Field '{name}' is not a signature field (its type is {type}), so it cannot be signed.", nameof(options));
        }

        if (form.Resolve(field.Inherited("V")) is not null)
        {
            throw new ArgumentException($"Field '{name}' is already signed (it has a /V). Sign another empty signature field, or leave FieldName null to add a new one.", nameof(options));
        }

        return field;
    }

    /// <summary>
    /// The signature dictionary, with <c>/ByteRange</c> and <c>/Contents</c> as placeholders of their final
    /// width, written before any text string so the placeholders are their first occurrences in the object.
    /// </summary>
    private string SignatureDictionary(DateTimeOffset now, string commonName, int reserve)
    {
        StringBuilder dictionary = new("<< /Type /Sig /Filter /Adobe.PPKLite /SubFilter /ETSI.CAdES.detached /ByteRange [");
        dictionary.Append(ByteRangePlaceholder).Append("] /Contents <").Append('0', 2 * reserve).Append("> /M ").Append(Date(now));
        Append(dictionary, "Name", commonName);
        Append(dictionary, "Reason", options.Reason);
        Append(dictionary, "Location", options.Location);
        Append(dictionary, "ContactInfo", options.ContactInfo);
        return dictionary.Append(" >>").ToString();

        static void Append(StringBuilder dictionary, string key, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                dictionary.Append(" /").Append(key).Append(' ').Append(TextString(value));
            }
        }
    }

    /// <summary>Makes <paramref name="signature"/> the value of an existing empty field and draws its widgets.</summary>
    private void SignInto(AcroFormField field, int signature, DateTimeOffset now, string commonName)
    {
        Change(field.Reference, field.Dictionary, "V", string.Create(CultureInfo.InvariantCulture, $"{signature} 0 R"));
        List<string> lines = [$"Digitally signed by {commonName}", string.Create(CultureInfo.InvariantCulture, $"Date: {now.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC")];
        if (!string.IsNullOrEmpty(options.Reason))
        {
            lines.Add($"Reason: {options.Reason}");
        }

        if (!string.IsNullOrEmpty(options.Location))
        {
            lines.Add($"Location: {options.Location}");
        }

        DocumentResources? resources = null;
        List<(AcroFormWidget Widget, FieldAppearance Appearance)> drawn = [];
        foreach (AcroFormWidget widget in field.Widgets)
        {
            (_, _, double width, double height) = widget.Box(form);
            if (width <= 0 || height <= 0)
            {
                continue;
            }

            // A widget turned by /MK /R is drawn upright in a box of the turned size; the form matrix turns it back.
            int rotation = FormFiller.Rotation(form, widget);
            if (rotation is 90 or 270)
            {
                (width, height) = (height, width);
            }

            resources ??= new DocumentResources();
            FieldAppearance appearance = FormAppearance.SignedSignature(resources, Style(), (float)width, (float)height, lines);
            drawn.Add((widget, appearance with { Rotation = rotation }));
        }

        if (resources is not null)
        {
            if (resources.UsesNotdef)
            {
                throw new DocumentDrawingException($"The appearance of signature field '{field.Name}' has a character that no registered font has: it would print as an empty box. Register a font that has it (FontManager.RegisterFont).");
            }

            string shared = string.Create(CultureInfo.InvariantCulture, $"{update.Add(resources.WriteStandalone(update))} 0 R");
            foreach ((AcroFormWidget widget, FieldAppearance appearance) in drawn)
            {
                int id = appearance.Write(update, shared);
                Change(widget.Reference, widget.Dictionary, "AP", string.Create(CultureInfo.InvariantCulture, $"<< /N {id} 0 R >>"));
            }
        }
    }

    /// <summary>The style of a visible signature: the default text style in <see cref="SignatureOptions.FontFamily"/>, if set.</summary>
    private ResolvedStyle Style()
    {
        TextStyle style = options.FontFamily is string family ? TextStyle.Default.FontFamily(family) : TextStyle.Default;
        try
        {
            return ResolvedStyle.From(style, url: null);
        }
        catch (InvalidOperationException exception)
        {
            throw new DocumentDrawingException("No font is registered, so the visible signature cannot be drawn. Register one with FontManager.RegisterFont, or leave FieldName null for an invisible signature.", exception);
        }
    }

    /// <summary>
    /// Adds a new signature field whose value is <paramref name="signature"/>, merged with an invisible widget
    /// (<c>/Rect [0 0 0 0]</c>, <c>/F 132</c>: print and locked) listed in page 1's <c>/Annots</c>; its entry in an
    /// existing form's <c>/Fields</c> goes to <paramref name="formEntries"/>.
    /// </summary>
    private void AddInvisibleField(int signature, List<KeyValuePair<string, string?>> formEntries)
    {
        (IndirectReference pageReference, DictionaryToken page) = FirstPage(form.Catalog.Data.GetValueOrDefault("Pages"), 0, [])
            ?? throw new InvalidDataException("The document has no page to hold the signature widget.");
        string pageEntry = string.Create(CultureInfo.InvariantCulture, $"{pageReference.ObjectNumber} {pageReference.Generation} R");
        int widget = update.Add(string.Create(CultureInfo.InvariantCulture, $"<< /Type /Annot /Subtype /Widget /FT /Sig /T {TextString(FreeName())} /V {signature} 0 R /F 132 /Rect [0 0 0 0] /P {pageEntry} >>"));
        string widgetEntry = string.Create(CultureInfo.InvariantCulture, $"{widget} 0 R");

        Change(pageReference, page, "Annots", Append(page.Data.GetValueOrDefault("Annots"), widgetEntry));
        if (form.AcroForm is DictionaryToken acroForm)
        {
            formEntries.Add(new("Fields", Append(acroForm.Data.GetValueOrDefault("Fields"), widgetEntry)));
        }
        else
        {
            int created = update.Add($"<< /Fields [{widgetEntry}] /SigFlags 3 >>");
            Change(update.Root, form.Catalog, "AcroForm", string.Create(CultureInfo.InvariantCulture, $"{created} 0 R"));
        }
    }

    /// <summary>An array (resolved when indirect, empty when absent) with <paramref name="entry"/> appended.</summary>
    private string Append(IToken? array, string entry)
    {
        IEnumerable<string> entries = form.Resolve(array) is ArrayToken existing ? existing.Data.Select(PdfTokens.Serialize) : [];
        return $"[{string.Join(' ', entries.Append(entry))}]";
    }

    /// <summary>Changes entries of <c>/AcroForm</c>, in its own object or inside the catalog.</summary>
    private void ChangeForm(List<KeyValuePair<string, string?>> entries)
    {
        DictionaryToken acroForm = form.AcroForm!;
        if (form.AcroFormReference is IndirectReference reference)
        {
            foreach ((string name, string? value) in entries)
            {
                Change(reference, acroForm, name, value);
            }
        }
        else
        {
            Change(update.Root, form.Catalog, "AcroForm", PdfTokens.WithChanges(acroForm, entries));
        }
    }

    /// <summary>The first unused name <c>Signature1</c>, <c>Signature2</c>, … among the fields and their parents.</summary>
    private string FreeName()
    {
        HashSet<string> used = new(StringComparer.Ordinal);
        foreach (AcroFormField field in form.Fields)
        {
            string name = field.Name;
            used.Add(name);
            string[] parts = name.Split('.');
            for (int i = 1; i < parts.Length; i++)
            {
                used.Add(string.Join('.', parts[..i]));
            }
        }

        int n = 1;
        while (used.Contains(string.Create(CultureInfo.InvariantCulture, $"Signature{n}")))
        {
            n++;
        }

        return string.Create(CultureInfo.InvariantCulture, $"Signature{n}");
    }

    /// <summary>The first page of the page tree under <paramref name="node"/>, depth first, or null.</summary>
    private (IndirectReference Reference, DictionaryToken Page)? FirstPage(IToken? node, int depth, HashSet<IndirectReference> visited)
    {
        if (depth > MaxDepth || node is not IndirectReferenceToken reference || !visited.Add(reference.Data) || form.Resolve(node) is not DictionaryToken dictionary)
        {
            return null;
        }

        if (form.Resolve(dictionary.Data.GetValueOrDefault("Kids")) is not ArrayToken kids)
        {
            return dictionary.Data.GetValueOrDefault("Type") is NameToken { Data: "Pages" } ? null : (reference.Data, dictionary);
        }

        foreach (IToken kid in kids.Data)
        {
            if (FirstPage(kid, depth + 1, visited) is { } page)
            {
                return page;
            }
        }

        return null;
    }

    /// <summary>Records a change of one entry of an existing dictionary (a null value removes the entry).</summary>
    private void Change(IndirectReference reference, DictionaryToken dictionary, string name, string? value)
    {
        int number = (int)reference.ObjectNumber;
        if (!changes.TryGetValue(number, out (IndirectReference Reference, DictionaryToken Dictionary, List<KeyValuePair<string, string?>> Changes) entry))
        {
            entry = (reference, dictionary, []);
            changes.Add(number, entry);
        }

        entry.Changes.Add(new KeyValuePair<string, string?>(name, value));
    }

    /// <summary>
    /// Patches <c>/ByteRange</c> to <c>[0 a b c]</c>, where <c>a</c> is the offset of the <c>/Contents</c> string's
    /// <c>&lt;</c> and <c>b</c> the offset after its <c>&gt;</c>, hashes both ranges, and writes the CMS signature
    /// into <c>/Contents</c> as uppercase hexadecimal padded with zeros. Every length stays the same.
    /// </summary>
    private byte[] Seal(PdfUpdateResult result, int signature, int reserve)
    {
        byte[] bytes = result.Bytes;
        int start = checked((int)result.Locate(signature, "/Contents <"u8)) + "/Contents ".Length;
        int end = start + (2 * reserve) + 2;
        if (bytes[start] != (byte)'<' || bytes[end - 1] != (byte)'>')
        {
            throw new InvalidOperationException("The /Contents placeholder is not where the signature dictionary put it.");
        }

        int byteRange = checked((int)result.Locate(signature, "/ByteRange ["u8)) + "/ByteRange [".Length;
        string range = string.Create(CultureInfo.InvariantCulture, $"0 {start:D10} {end:D10} {bytes.Length - end:D10}");
        if (range.Length != ByteRangePlaceholder.Length)
        {
            throw new InvalidOperationException("The /ByteRange does not fit its placeholder.");
        }

        Encoding.ASCII.GetBytes(range, bytes.AsSpan(byteRange, range.Length));

        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(bytes, 0, start);
        hash.AppendData(bytes, end, bytes.Length - end);
        byte[] cms = CmsSignedData.Build(hash.GetHashAndReset(), options.Certificate, options.AdditionalCertificates, key.Sign, key.Kind);
        if (cms.Length > reserve)
        {
            throw new InvalidOperationException($"The CMS signature ({cms.Length} bytes) is larger than the {reserve} bytes reserved for /Contents.");
        }

        Encoding.ASCII.GetBytes(Convert.ToHexString(cms), bytes.AsSpan(start + 1));
        return bytes;
    }
}
