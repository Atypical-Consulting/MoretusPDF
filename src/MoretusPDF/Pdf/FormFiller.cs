using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using MoretusPDF.Drawing;
using MoretusPDF.Elements;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;
using MoretusPDF.Rendering;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;
using static MoretusPDF.Pdf.PdfFormat;
using PdfPigXmp = UglyToad.PdfPig.Content.XmpMetadata;

namespace MoretusPDF.Pdf;

/// <summary>
/// Fills the fields of an existing form through an incremental update: it checks every value
/// first, then replaces each changed field and widget dictionary (<c>/V</c>, <c>/AS</c>,
/// <c>/I</c>, <c>/TI</c>, <c>/DA</c>, <c>/AP</c>), adds the new appearance streams and replaces
/// <c>/AcroForm</c> without <c>NeedAppearances</c> and <c>/XFA</c>. Unchanged objects are left
/// alone, and object numbers are allocated in field-tree order, so the output is deterministic.
/// </summary>
internal sealed class FormFiller
{
    private const double MaxAutoSize = 12;
    private const double MinAutoSize = 4;
    private const double AutoSizeStep = 0.5;
    private const float Padding = FormAppearance.Padding;
    private const string Off = "Off";

    // The highlight behind the selected option of a list box, as FormAppearance draws it.
    private const string HighlightColor = "0.6 0.7569 0.8549 rg";

    private static readonly XNamespace PdfAId = "http://www.aiim.org/pdfa/ns/id/";

    private readonly PdfUpdate update;
    private readonly AcroFormReader form;
    private readonly string? family;
    private readonly bool flatten;
    private readonly Dictionary<IndirectReference, string> states = [];
    private readonly SortedDictionary<int, (IndirectReference Reference, DictionaryToken Dictionary, List<KeyValuePair<string, string?>> Changes)> changes = [];
    private readonly List<(AcroFormWidget Widget, FieldAppearance Appearance, string? Resources)> appearances = [];
    private readonly Dictionary<string, SimpleFieldFont> simpleFonts = new(StringComparer.Ordinal);
    private DocumentResources? resources;
    private FontSet? fonts;
    private FormFont? formFont;
    private bool? isPdfA;

    /// <summary>Prepares a fill of the form of <paramref name="update"/>'s document.</summary>
    public FormFiller(PdfUpdate update, FormFillOptions options)
    {
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(options);
        this.update = update;
        form = new AcroFormReader(update.Document);
        family = options.FontFamily;
        flatten = options.Flatten;
    }

    /// <summary>
    /// Checks every value, then writes the update; returns null when there is nothing to write
    /// (no value given).
    /// </summary>
    public byte[]? Fill(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        CheckCertification();
        Dictionary<string, List<AcroFormField>> byName = new(StringComparer.Ordinal);
        foreach (AcroFormField field in form.Fields)
        {
            if (!byName.TryGetValue(field.Name, out List<AcroFormField>? same))
            {
                same = [];
                byName.Add(field.Name, same);
            }

            same.Add(field);
        }

        string[] unknown = [.. values.Keys.Where(name => !byName.ContainsKey(name)).Order(StringComparer.Ordinal)];
        if (unknown.Length > 0)
        {
            string names = string.Join(", ", unknown.Select(name => $"'{name}'"));
            throw new ArgumentException($"The form has no field named {names}.", nameof(values));
        }

        foreach (string name in values.Keys.Order(StringComparer.Ordinal))
        {
            foreach (AcroFormField field in byName[name])
            {
                Check(field, values[name]);
            }
        }

        if (values.Count == 0 && (!flatten || form.AcroForm is null))
        {
            return null;
        }

        if (flatten && form.Fields.FirstOrDefault(field => field.Type == FormFieldType.Signature && field.Inherited("V") is not null) is AcroFormField signed)
        {
            throw new NotSupportedException($"Field '{signed.Name}' is a signed signature field: flattening the form would remove it and break the signature. Fill without FormFillOptions.Flatten.");
        }

        foreach (AcroFormField field in form.Fields)
        {
            if (values.TryGetValue(field.Name, out string? value))
            {
                Apply(field, value);
            }
            else
            {
                Refresh(field);
            }
        }

        return Write();
    }

    /// <summary>Refuses a document certified with no changes allowed (<c>/Perms /DocMDP</c> with <c>/P 1</c>).</summary>
    private void CheckCertification()
    {
        if (form.ForbidsChanges())
        {
            throw new NotSupportedException("The document is certified with no changes allowed (/DocMDP with /P 1), so its form cannot be filled.");
        }
    }

    /// <summary>Checks one value against its field (type, flags, options and length).</summary>
    private static void Check(AcroFormField field, string? value)
    {
        string name = field.Name;
        if (value is null)
        {
            throw new ArgumentException($"The value of field '{name}' is null.");
        }

        if ((field.Flags & AcroFormReader.ReadOnlyFlag) != 0)
        {
            throw new ArgumentException($"The field '{name}' is read-only.");
        }

        switch (field.Type)
        {
            case FormFieldType.PushButton:
                throw new ArgumentException($"The field '{name}' is a push button, which has no value.");
            case FormFieldType.Signature:
                throw new ArgumentException($"The field '{name}' is a signature field, which is signed, not filled.");
            case FormFieldType.Text:
                if ((field.Flags & AcroFormReader.MultilineFlag) == 0 && value.AsSpan().IndexOfAny('\r', '\n') >= 0)
                {
                    throw new ArgumentException($"The field '{name}' is a single-line text field: its value cannot have a line break.");
                }

                if (field.Inherited("MaxLen") is NumericToken maxLength && value.Length > maxLength.Long)
                {
                    throw new ArgumentException($"The value of field '{name}' has {value.Length} characters; the field takes at most {maxLength.Long}.");
                }

                break;
            case FormFieldType.CheckBox or FormFieldType.RadioGroup:
                IReadOnlyList<string> states = field.OnStates();
                if (value != Off && !states.Contains(value, StringComparer.Ordinal))
                {
                    throw new ArgumentException($"The field '{name}' takes Off or {Join(states)}, not '{value}'.");
                }

                break;
            default:
                if (!field.IsEditable && !field.Choices.Any(choice => choice.Export == value))
                {
                    throw new ArgumentException($"The field '{name}' takes one of {Join(field.Choices.Select(choice => choice.Export))}, not '{value}'.");
                }

                break;
        }
    }

    private static string Join(IEnumerable<string> values)
    {
        string joined = string.Join(", ", values.Select(value => $"'{value}'"));
        return joined.Length == 0 ? "no other value" : joined;
    }

    /// <summary>Records the new value of a field, and draws the appearance of each of its widgets.</summary>
    private void Apply(AcroFormField field, string value)
    {
        switch (field.Type)
        {
            case FormFieldType.CheckBox or FormFieldType.RadioGroup:
                Change(field.Reference, field.Dictionary, "V", Name(value));
                foreach (AcroFormWidget widget in field.Widgets)
                {
                    string state = widget.States(form).Contains(value, StringComparer.Ordinal) ? value : Off;
                    Change(widget.Reference, widget.Dictionary, "AS", Name(state));
                    states[widget.Reference] = state;
                }

                break;
            case FormFieldType.Text:
                // A password field's value is never stored (ISO 32000-1 §12.7.4.3): it shows one asterisk per character.
                bool password = (field.Flags & AcroFormReader.PasswordFlag) != 0;
                Change(field.Reference, field.Dictionary, "V", password ? null : TextString(value));
                bool multiline = (field.Flags & AcroFormReader.MultilineFlag) != 0;
                foreach (AcroFormWidget widget in field.Widgets)
                {
                    Draw(field, widget, password ? new string('*', new StringInfo(value).LengthInTextElements) : value, multiline, list: null, selected: -1);
                }

                break;
            case FormFieldType.ComboBox:
                Change(field.Reference, field.Dictionary, "V", TextString(value));
                if (field.Dictionary.Data.ContainsKey("I"))
                {
                    Change(field.Reference, field.Dictionary, "I", null);
                }

                string shown = field.Choices.Where(choice => choice.Export == value).Select(choice => choice.Display).FirstOrDefault() ?? value;
                foreach (AcroFormWidget widget in field.Widgets)
                {
                    Draw(field, widget, shown, multiline: false, list: null, selected: -1);
                }

                break;
            default:
                int selected = field.Choices.ToList().FindIndex(choice => choice.Export == value);
                Change(field.Reference, field.Dictionary, "V", TextString(value));
                Change(field.Reference, field.Dictionary, "I", string.Create(CultureInfo.InvariantCulture, $"[{selected}]"));
                List<string> shownOptions = [.. field.Choices.Select(choice => choice.Display)];
                int? topIndex = null;
                foreach (AcroFormWidget widget in field.Widgets)
                {
                    int top = Draw(field, widget, value, multiline: false, shownOptions, selected);
                    topIndex ??= top;
                }

                Change(field.Reference, field.Dictionary, "TI", topIndex is > 0 ? topIndex.Value.ToString(CultureInfo.InvariantCulture) : null);
                break;
        }
    }

    /// <summary>
    /// Draws one widget's normal appearance: with the registered family when one is given,
    /// else with the field's own simple <c>/DA</c> font. Returns the first option shown (a list box's <c>/TI</c>).
    /// </summary>
    private int Draw(AcroFormField field, AcroFormWidget widget, string text, bool multiline, List<string>? list, int selected)
    {
        (_, _, double width, double height) = widget.Box(form);
        string? da = AcroFormReader.Text(form.Resolve(widget.Dictionary.Data.GetValueOrDefault("DA")))
            ?? AcroFormReader.Text(field.Inherited("DA"))
            ?? AcroFormReader.Text(form.Resolve(form.AcroForm?.Data.GetValueOrDefault("DA")));
        DefaultAppearance appearance = DefaultAppearance.Parse(da);
        FieldAlignment alignment = (field.Inherited("Q") ?? form.Resolve(form.AcroForm?.Data.GetValueOrDefault("Q"))) is NumericToken { Long: 1 or 2 } q
            ? (FieldAlignment)q.Long
            : FieldAlignment.Left;

        // A widget turned by /MK /R is drawn upright in a box of the turned size; the form matrix turns it back.
        int rotation = Rotation(form, widget);
        if (rotation is 90 or 270)
        {
            (width, height) = (height, width);
        }

        int top = family is null
            ? DrawSimple(field, widget, appearance, (float)width, (float)height, text, alignment, multiline, list, selected)
            : DrawWithFamily(field, widget, appearance, (float)width, (float)height, text, alignment, multiline, list, selected);
        if (family is not null && resources!.UsesNotdef)
        {
            throw new NotSupportedException($"The value of field '{field.Name}' has a character that no registered font of the family '{family}' (or its fallbacks) has: it would print as an empty box.");
        }

        if (rotation != 0)
        {
            appearances[^1] = appearances[^1] with { Appearance = appearances[^1].Appearance with { Rotation = rotation } };
        }

        return top;
    }

    private int DrawWithFamily(AcroFormField field, AcroFormWidget widget, DefaultAppearance da, float width, float height, string text, FieldAlignment alignment, bool multiline, List<string>? list, int selected)
    {
        if (resources is null)
        {
            resources = new DocumentResources();
            fonts = ResolvedStyle.From(TextStyle.Default.FontFamily(family!), url: null).Fonts;
            formFont = new FormFont(fonts.Primary.Font, FreeFontName());
        }

        ResolvedStyle unit = new(fonts!, 1, da.Color, LineHeightFactor: null);
        double lineAt1 = unit.Ascent + unit.Descent;
        float size = (float)(da.Size > 0 ? da.Size
            : list is not null ? MaxAutoSize
            : AutoSize(value => unit.Shape(value).Sum(piece => piece.Width), lineAt1, unit.LineHeight, width, height, text, multiline));
        ResolvedStyle style = new(fonts!, size, da.Color, LineHeightFactor: null);
        int topIndex = 0;
        FieldAppearance drawn;
        if (list is not null)
        {
            topIndex = selected < 0 ? 0 : FormAppearance.TopIndex(style, size, height, selected);
            drawn = FormAppearance.Options(resources, style, size, width, height, list, selected, topIndex);
        }
        else
        {
            drawn = FormAppearance.Text(resources, style, size, width, height, text, alignment, multiline);
        }

        appearances.Add((widget, drawn, null));

        // The /DA names the embedded form font from now on, so a viewer edits the field in the same face.
        string defaultAppearance = TextString(string.Create(CultureInfo.InvariantCulture, $"/{formFont!.Name} {Num(da.Size)} Tf {da.ColorOperator}"));
        Change(field.Reference, field.Dictionary, "DA", defaultAppearance);
        if (widget.Reference != field.Reference && widget.Dictionary.Data.ContainsKey("DA"))
        {
            Change(widget.Reference, widget.Dictionary, "DA", defaultAppearance);
        }

        return topIndex;
    }

    private int DrawSimple(AcroFormField field, AcroFormWidget widget, DefaultAppearance da, float width, float height, string text, FieldAlignment alignment, bool multiline, List<string>? list, int selected)
    {
        SimpleFieldFont font = SimpleFont(field, da);
        if (!font.IsEmbedded && IsPdfA())
        {
            throw new NotSupportedException(
                $"The document claims PDF/A conformance, and the font /{font.ResourceName} of field '{field.Name}' is not embedded. Set FormFillOptions.FontFamily to draw the field with an embedded font.");
        }

        Func<string, double> widthAt1 = value => font.Width(Encode(field, font, value));
        double lineAt1 = Math.Max(1, (font.Ascent - font.Descent) / 1000);
        double size = da.Size > 0 ? da.Size
            : list is not null ? MaxAutoSize
            : AutoSize(widthAt1, (font.Ascent - font.Descent) / 1000, lineAt1, width, height, text, multiline);
        double ascent = font.Ascent * size / 1000;
        double descent = -font.Descent * size / 1000;
        double lineHeight = size * lineAt1;
        StringBuilder content = new(string.Create(CultureInfo.InvariantCulture, $"/Tx BMC\nq\n1 1 {Num(Math.Max(0, width - 2))} {Num(Math.Max(0, height - 2))} re W n\n"));
        int topIndex = 0;
        if (list is not null)
        {
            int visible = Math.Max(1, (int)Math.Floor((height - (2 * Padding)) / lineHeight));
            topIndex = selected < visible ? 0 : selected - visible + 1;
            double top = height - Padding;
            for (int i = topIndex; i < Math.Min(list.Count, topIndex + visible); i++)
            {
                if (i == selected)
                {
                    content.Append(CultureInfo.InvariantCulture, $"{HighlightColor}\n1 {Num(top - lineHeight)} {Num(Math.Max(0, width - 2))} {Num(lineHeight)} re f\n");
                }

                Show(content, font, field, da, size, Padding, top - ascent, list[i].ReplaceLineEndings(" "));
                top -= lineHeight;
            }
        }
        else if (multiline)
        {
            double baseline = height - Padding - ascent;
            foreach (string line in Lines(text, widthAt1, (width - (2 * Padding)) / size))
            {
                Show(content, font, field, da, size, X(widthAt1(line) * size, width, alignment), baseline, line);
                baseline -= lineHeight;
            }
        }
        else
        {
            double baseline = ((height - (ascent + descent)) / 2) + descent;
            Show(content, font, field, da, size, X(widthAt1(text) * size, width, alignment), baseline, text);
        }

        content.Append("Q\nEMC\n");
        string fontResources = $"<< /Font << {Name(font.ResourceName)} {PdfTokens.Serialize(font.Entry)} >> >>";
        appearances.Add((widget, new FieldAppearance(width, height, Encoding.ASCII.GetBytes(content.ToString())), fontResources));
        return topIndex;
    }

    /// <summary>The x of a line of <paramref name="textWidth"/> in a box of <paramref name="width"/>, as <c>/Q</c> aligns it.</summary>
    private static double X(double textWidth, double width, FieldAlignment alignment) => alignment switch
    {
        FieldAlignment.Center => (width - textWidth) / 2,
        FieldAlignment.Right => width - Padding - textWidth,
        _ => Padding,
    };

    private static void Show(StringBuilder content, SimpleFieldFont font, AcroFormField field, DefaultAppearance da, double size, double x, double baseline, string text)
    {
        byte[] encoded = Encode(field, font, text);
        content.Append(CultureInfo.InvariantCulture, $"BT\n{Name(font.ResourceName)} {Num(size)} Tf\n{da.ColorOperator}\n{Num(x)} {Num(baseline)} Td\n<{Convert.ToHexString(encoded)}> Tj\nET\n");
    }

    private static byte[] Encode(AcroFormField field, SimpleFieldFont font, string text)
    {
        if (font.TryEncode(text, out byte[] encoded, out Rune missing))
        {
            return encoded;
        }

        throw new NotSupportedException(string.Create(
            CultureInfo.InvariantCulture,
            $"The value of field '{field.Name}' has the character '{missing}' (U+{missing.Value:X4}), which its font /{font.ResourceName} cannot encode. Set FormFillOptions.FontFamily to draw it with a registered font."));
    }

    /// <summary>The simple font a field's <c>/DA</c> names in <c>/AcroForm /DR</c>; refused when it is not usable.</summary>
    private SimpleFieldFont SimpleFont(AcroFormField field, DefaultAppearance da)
    {
        string? reason = null;
        if (da.Font is null)
        {
            reason = "its /DA names no font";
        }
        else if (simpleFonts.TryGetValue(da.Font, out SimpleFieldFont? cached))
        {
            return cached;
        }
        else if (form.Resolve(form.AcroForm?.Data.GetValueOrDefault("DR")) is not DictionaryToken dr
            || form.Resolve(dr.Data.GetValueOrDefault("Font")) is not DictionaryToken drFonts
            || !drFonts.Data.TryGetValue(da.Font, out IToken? entry))
        {
            reason = $"its font /{da.Font} is not in the form's /DR";
        }
        else if (SimpleFieldFont.TryLoad(da.Font, entry, form, out reason) is SimpleFieldFont font)
        {
            simpleFonts.Add(da.Font, font);
            return font;
        }

        throw new NotSupportedException($"The field '{field.Name}' cannot be drawn with its own font: {reason}. Set FormFillOptions.FontFamily to draw it with a registered font.");
    }

    /// <summary>
    /// The size of an auto-sized (<c>0 Tf</c>) field: the largest up to 12 pt at which the text fits
    /// the box inside the padding (on one line, or wrapped for a multi-line field), and never below 4 pt.
    /// </summary>
    private static double AutoSize(Func<string, double> widthAt1, double glyphHeightAt1, double lineHeightAt1, double width, double height, string text, bool multiline)
    {
        double available = width - (2 * Padding);
        double availableHeight = height - (2 * Padding);
        if (!multiline)
        {
            double size = MaxAutoSize;
            double textWidth = widthAt1(text);
            if (textWidth > 0)
            {
                size = Math.Min(size, available / textWidth);
            }

            if (glyphHeightAt1 > 0)
            {
                size = Math.Min(size, availableHeight / glyphHeightAt1);
            }

            return Math.Clamp(Math.Floor(size * 100) / 100, MinAutoSize, MaxAutoSize);
        }

        for (double size = MaxAutoSize; size > MinAutoSize; size -= AutoSizeStep)
        {
            if (Lines(text, widthAt1, available / size).Count * size * lineHeightAt1 <= availableHeight)
            {
                return size;
            }
        }

        return MinAutoSize;
    }

    /// <summary>Breaks text into lines at its line breaks and between words, so each line fits <paramref name="maxWidthAt1"/> when it can.</summary>
    private static List<string> Lines(string text, Func<string, double> widthAt1, double maxWidthAt1)
    {
        List<string> lines = [];
        foreach (string paragraph in text.ReplaceLineEndings("\n").Split('\n'))
        {
            string line = string.Empty;
            foreach (string word in paragraph.Split(' '))
            {
                string candidate = line.Length == 0 ? word : $"{line} {word}";
                if (line.Length > 0 && widthAt1(candidate) > maxWidthAt1)
                {
                    lines.Add(line);
                    line = word;
                }
                else
                {
                    line = candidate;
                }
            }

            lines.Add(line);
        }

        return lines;
    }

    /// <summary>The first <c>FormF</c>n name the form's <c>/DR /Font</c> does not use yet.</summary>
    private string FreeFontName()
    {
        HashSet<string> used = new(StringComparer.Ordinal);
        if (form.Resolve(form.AcroForm?.Data.GetValueOrDefault("DR")) is DictionaryToken dr && form.Resolve(dr.Data.GetValueOrDefault("Font")) is DictionaryToken drFonts)
        {
            used.UnionWith(drFonts.Data.Keys);
        }

        int n = 1;
        while (used.Contains(string.Create(CultureInfo.InvariantCulture, $"{AcroFormWriter.FontPrefix}{n}")))
        {
            n++;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{AcroFormWriter.FontPrefix}{n}");
    }

    /// <summary>True when the XMP metadata claims PDF/A (a <c>pdfaid:part</c> attribute or element).</summary>
    private bool IsPdfA()
    {
        if (isPdfA is bool known)
        {
            return known;
        }

        bool claimed = false;
        if (update.Document.TryGetXmpMetadata(out PdfPigXmp? xmp))
        {
            try
            {
                XDocument xml = xmp.GetXDocument();
                claimed = xml.Descendants().Any(element => element.Attribute(PdfAId + "part") is not null || element.Name == PdfAId + "part");
            }
            catch (XmlException)
            {
                claimed = false;
            }
        }

        isPdfA = claimed;
        return claimed;
    }

    /// <summary>Records a change of one entry of an existing dictionary (a null value removes the entry).</summary>
    private void Change(IndirectReference reference, DictionaryToken dictionary, string key, string? value)
    {
        int number = (int)reference.ObjectNumber;
        if (!changes.TryGetValue(number, out (IndirectReference Reference, DictionaryToken Dictionary, List<KeyValuePair<string, string?>> Changes) entry))
        {
            entry = (reference, dictionary, []);
            changes.Add(number, entry);
        }

        entry.Changes.Add(new KeyValuePair<string, string?>(key, value));
    }

    /// <summary>Writes the fonts, the appearance streams and every changed dictionary, then finishes the update.</summary>
    private byte[] Write()
    {
        Dictionary<IndirectReference, (int Id, FieldAppearance Appearance)> drawn = WriteAppearances(out int formFontId);
        if (flatten)
        {
            Flatten(drawn);
            return FinishUpdate();
        }

        DictionaryToken acroForm = form.AcroForm!;
        List<KeyValuePair<string, string?>> formChanges = FormChanges(formFontId);
        if (form.AcroFormReference is IndirectReference acroFormReference)
        {
            foreach ((string key, string? value) in formChanges)
            {
                Change(acroFormReference, acroForm, key, value);
            }
        }
        else
        {
            Change(update.Root, form.Catalog, "AcroForm", PdfTokens.WithChanges(acroForm, formChanges));
        }

        return FinishUpdate();
    }

    /// <summary>
    /// Writes the fonts and the appearance streams, and records each drawn widget's new <c>/AP</c>; returns the drawn
    /// widgets and, in <paramref name="formFontId"/>, the object number of the form font (0 when there is none).
    /// </summary>
    private Dictionary<IndirectReference, (int Id, FieldAppearance Appearance)> WriteAppearances(out int formFontId)
    {
        string? shared = null;
        formFontId = 0;
        if (resources is not null)
        {
            shared = string.Create(CultureInfo.InvariantCulture, $"{update.Add(resources.WriteStandalone(update))} 0 R");
            formFontId = formFont!.Write(update);
        }

        Dictionary<string, int> written = new(StringComparer.Ordinal);
        Dictionary<IndirectReference, (int Id, FieldAppearance Appearance)> drawn = [];
        foreach ((AcroFormWidget widget, FieldAppearance appearance, string? fontResources) in appearances)
        {
            string resourcesEntry = fontResources ?? shared!;
            string key = appearance.Key + " " + resourcesEntry;
            if (!written.TryGetValue(key, out int id))
            {
                id = appearance.Write(update, resourcesEntry);
                written.Add(key, id);
            }

            Change(widget.Reference, widget.Dictionary, "AP", string.Create(CultureInfo.InvariantCulture, $"<< /N {id} 0 R >>"));
            drawn[widget.Reference] = (id, appearance);
        }

        return drawn;
    }

    /// <summary>The <c>/AcroForm</c> entries to change: <c>NeedAppearances</c> and <c>/XFA</c> removed, the form font added to <c>/DR</c>.</summary>
    private List<KeyValuePair<string, string?>> FormChanges(int formFontId)
    {
        DictionaryToken acroForm = form.AcroForm!;
        List<KeyValuePair<string, string?>> formChanges = [new("NeedAppearances", null), new("XFA", null)];
        if (formFont is not null)
        {
            string entry = string.Create(CultureInfo.InvariantCulture, $"{formFontId} 0 R");
            DictionaryToken? dr = form.Resolve(acroForm.Data.GetValueOrDefault("DR")) as DictionaryToken;
            string fontsEntry = form.Resolve(dr?.Data.GetValueOrDefault("Font")) is DictionaryToken drFonts
                ? PdfTokens.WithChanges(drFonts, [new(formFont.Name, entry)])
                : $"<< {Name(formFont.Name)} {entry} >>";
            formChanges.Add(new("DR", dr is null ? $"<< /Font {fontsEntry} >>" : PdfTokens.WithChanges(dr, [new("Font", fontsEntry)])));
        }

        return formChanges;
    }

    /// <summary>
    /// For a signature, whose update removes <c>NeedAppearances</c> and <c>/XFA</c> as a fill does: draws every field that
    /// relied on <c>NeedAppearances</c> (as <see cref="Fill"/> does for the fields it is not given) and writes the
    /// appearances into the update without finishing it. Returns the changed field and widget dictionaries and the
    /// <c>/AcroForm</c> entries to change, for the signer to merge with its own changes.
    /// </summary>
    public (IReadOnlyCollection<(IndirectReference Reference, DictionaryToken Dictionary, List<KeyValuePair<string, string?>> Changes)> Fields, List<KeyValuePair<string, string?>> Form) Redraw()
    {
        foreach (AcroFormField field in form.Fields)
        {
            Refresh(field);
        }

        WriteAppearances(out int formFontId);
        return (changes.Values, FormChanges(formFontId));
    }

    /// <summary>
    /// Draws the value a field holds when a widget of it has no normal appearance: a form that relied on NeedAppearances,
    /// which the update removes, so the value still shows (and survives flattening). A value its own font cannot draw is
    /// left as it was.
    /// </summary>
    private void Refresh(AcroFormField field)
    {
        if (NeedsAppearance(field) is string current)
        {
            try
            {
                Apply(field, current);
            }
            catch (NotSupportedException)
            {
            }
        }
    }

    /// <summary>
    /// A widget's <c>/MK /R</c> rotation, normalized to 0, 90, 180 or 270 degrees counterclockwise. Its appearance is
    /// drawn upright in a box of the turned size (width and height swapped for 90 and 270), which the form matrix
    /// (<see cref="FieldAppearance.Matrix"/>) turns back.
    /// </summary>
    internal static int Rotation(AcroFormReader form, AcroFormWidget widget)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(widget);
        return form.Resolve(widget.Dictionary.Data.GetValueOrDefault("MK")) is DictionaryToken mk && form.Resolve(mk.Data.GetValueOrDefault("R")) is NumericToken r
            ? (int)((((r.Long % 360) + 360) % 360) / 90 * 90)
            : 0;
    }

    /// <summary>
    /// The value of a text or choice field that has a value but a widget without a normal appearance (<c>/AP /N</c>),
    /// which flattening must draw; null when every widget has one, or the field has nothing to draw.
    /// </summary>
    private string? NeedsAppearance(AcroFormField field)
    {
        if (field.Type is not (FormFieldType.Text or FormFieldType.ComboBox or FormFieldType.ListBox)
            || field.Describe().Value is not { Length: > 0 } value
            || (field.Type == FormFieldType.ListBox && !field.Choices.Any(choice => choice.Export == value)))
        {
            return null;
        }

        return field.Widgets.Any(widget => form.Resolve(widget.Dictionary.Data.GetValueOrDefault("AP")) is not DictionaryToken ap || ap.Data.GetValueOrDefault("N") is null)
            ? value
            : null;
    }

    /// <summary>Replaces every changed dictionary and finishes the update.</summary>
    private byte[] FinishUpdate()
    {
        foreach ((IndirectReference reference, DictionaryToken dictionary, List<KeyValuePair<string, string?>> entries) in changes.Values)
        {
            update.Replace(reference, PdfTokens.WithChanges(dictionary, entries));
        }

        return update.Finish().Bytes;
    }

    /// <summary>
    /// Flattens the form: on each page that lists widgets, the widgets leave <c>/Annots</c> and a content stream appended
    /// to the page draws the normal appearance of each visible one (its <c>/AS</c> state for a button), mapping the form's
    /// <c>/BBox</c>, turned by its <c>/Matrix</c>, onto the widget's <c>/Rect</c> (ISO 32000-1 §12.5.5). A shared
    /// <c>q</c> stream before the page's own content keeps its graphics state from leaking into the drawing. The page's
    /// <c>/Resources</c> becomes a copy, inherited entries included, with the appearances added as XObjects, and the
    /// catalog loses <c>/AcroForm</c>. Hidden widgets (<c>/F</c> 2) and widgets without an area are removed, not drawn.
    /// </summary>
    private void Flatten(Dictionary<IndirectReference, (int Id, FieldAppearance Appearance)> drawn)
    {
        int? save = null;
        foreach (IndirectReference pageReference in form.PageReferences)
        {
            if (form.Resolve(new IndirectReferenceToken(pageReference)) is not DictionaryToken page
                || form.Resolve(page.Data.GetValueOrDefault("Annots")) is not ArrayToken annotations
                || !annotations.Data.Any(IsWidget))
            {
                continue;
            }

            DictionaryToken? resources = null;
            for (DictionaryToken? node = page; node is not null && resources is null; node = form.Resolve(node.Data.GetValueOrDefault("Parent")) as DictionaryToken)
            {
                resources = form.Resolve(node.Data.GetValueOrDefault("Resources")) as DictionaryToken;
            }

            DictionaryToken? xObjects = form.Resolve(resources?.Data.GetValueOrDefault("XObject")) as DictionaryToken;
            List<KeyValuePair<string, string?>> added = [];
            int index = 0;
            StringBuilder content = new("Q\n");
            List<string> kept = [];
            foreach (IToken entry in annotations.Data)
            {
                if (!IsWidget(entry))
                {
                    // An entry that names no object reads as null (ISO 32000-1 §7.3.10): it is dropped, not copied.
                    if (form.Resolve(entry) is not null)
                    {
                        kept.Add(PdfTokens.Serialize(entry));
                    }

                    continue;
                }

                DictionaryToken widget = (DictionaryToken)form.Resolve(entry)!;
                if (form.Resolve(widget.Data.GetValueOrDefault("F")) is NumericToken { Long: var flags } && (flags & 2) != 0
                    || Appearance(entry, widget, drawn) is not (string reference, double[] box, double[] matrix))
                {
                    continue;
                }

                (double left, double bottom, double width, double height) = new AcroFormWidget(default, widget, null).Box(form);
                (double x0, double y0, double x1, double y1) = Transform(box, matrix);
                if (width <= 0 || height <= 0 || x1 - x0 <= 0 || y1 - y0 <= 0)
                {
                    continue;
                }

                string name;
                do
                {
                    name = string.Create(CultureInfo.InvariantCulture, $"MoretusFlat{++index}");
                }
                while (xObjects?.Data.ContainsKey(name) == true);

                added.Add(new(name, reference));
                double sx = width / (x1 - x0);
                double sy = height / (y1 - y0);
                content.Append(CultureInfo.InvariantCulture, $"q {Num(sx)} 0 0 {Num(sy)} {Num(left - (x0 * sx))} {Num(bottom - (y0 * sy))} cm {Name(name)} Do Q\n");
            }

            save ??= update.AddStream(string.Empty, "q\n"u8);
            int flat = update.AddStream(string.Empty, Encoding.ASCII.GetBytes(content.ToString()));
            IToken? contents = page.Data.GetValueOrDefault("Contents");
            IEnumerable<string> streams = form.Resolve(contents) is ArrayToken array ? array.Data.Select(PdfTokens.Serialize) : contents is null ? [] : [PdfTokens.Serialize(contents)];
            Change(pageReference, page, "Contents", string.Create(CultureInfo.InvariantCulture, $"[{save} 0 R {string.Concat(streams.Select(stream => stream + " "))}{flat} 0 R]"));
            if (added.Count > 0)
            {
                string xObjectEntry = xObjects is null ? $"<< {string.Join(' ', added.Select(pair => $"{Name(pair.Key)} {pair.Value}"))} >>" : PdfTokens.WithChanges(xObjects, added);
                Change(pageReference, page, "Resources", resources is null ? $"<< /XObject {xObjectEntry} >>" : PdfTokens.WithChanges(resources, [new("XObject", xObjectEntry)]));
            }

            Change(pageReference, page, "Annots", kept.Count == 0 ? null : $"[{string.Join(' ', kept)}]");
        }

        Change(update.Root, form.Catalog, "AcroForm", null);

        bool IsWidget(IToken annotation) => form.Resolve(annotation) is DictionaryToken dictionary && dictionary.Data.GetValueOrDefault("Subtype") is NameToken { Data: "Widget" };
    }

    /// <summary>
    /// The normal appearance a flattened widget draws, as an object reference with its <c>/BBox</c> and <c>/Matrix</c>:
    /// the one this fill drew, else the widget's own <c>/AP /N</c>, picking the <c>/AS</c> state (as this fill set it, or
    /// as read) when <c>/N</c> is a state dictionary. Null when there is none to draw.
    /// </summary>
    private (string Reference, double[] Box, double[] Matrix)? Appearance(IToken entry, DictionaryToken widget, Dictionary<IndirectReference, (int Id, FieldAppearance Appearance)> drawn)
    {
        IndirectReference? reference = (entry as IndirectReferenceToken)?.Data;
        if (reference is IndirectReference own && drawn.TryGetValue(own, out (int Id, FieldAppearance Appearance) fresh))
        {
            return (string.Create(CultureInfo.InvariantCulture, $"{fresh.Id} 0 R"), [0, 0, fresh.Appearance.Width, fresh.Appearance.Height], fresh.Appearance.Matrix);
        }

        IToken? normal = form.Resolve(widget.Data.GetValueOrDefault("AP")) is DictionaryToken ap ? ap.Data.GetValueOrDefault("N") : null;
        if (form.Resolve(normal) is DictionaryToken stateDictionary)
        {
            string? state = reference is IndirectReference widgetReference && states.TryGetValue(widgetReference, out string? set)
                ? set
                : (form.Resolve(widget.Data.GetValueOrDefault("AS")) as NameToken)?.Data;
            normal = state is null ? null : stateDictionary.Data.GetValueOrDefault(state);
        }

        if (normal is not IndirectReferenceToken stream || form.Resolve(stream) is not StreamToken { StreamDictionary: var dictionary })
        {
            return null;
        }

        double[]? box = Numbers(dictionary.Data.GetValueOrDefault("BBox"), 4);
        return box is null ? null : (PdfTokens.Serialize(stream), box, Numbers(dictionary.Data.GetValueOrDefault("Matrix"), 6) ?? [1, 0, 0, 1, 0, 0]);
    }

    /// <summary>The numbers of an array of exactly <paramref name="count"/> numbers, or null.</summary>
    private double[]? Numbers(IToken? token, int count)
    {
        if (form.Resolve(token) is not ArrayToken array)
        {
            return null;
        }

        double[] values = [.. array.Data.Select(form.Resolve).OfType<NumericToken>().Select(number => number.Double)];
        return values.Length == count ? values : null;
    }

    /// <summary>The bounding box of the rectangle <paramref name="box"/> (two corners) transformed by <paramref name="matrix"/>.</summary>
    private static (double X0, double Y0, double X1, double Y1) Transform(double[] box, double[] matrix)
    {
        (double X, double Y)[] corners = [(box[0], box[1]), (box[2], box[1]), (box[0], box[3]), (box[2], box[3])];
        double[] xs = [.. corners.Select(c => (matrix[0] * c.X) + (matrix[2] * c.Y) + matrix[4])];
        double[] ys = [.. corners.Select(c => (matrix[1] * c.X) + (matrix[3] * c.Y) + matrix[5])];
        return (xs.Min(), ys.Min(), xs.Max(), ys.Max());
    }

    /// <summary>The parts of a <c>/DA</c> string a fill uses: font name, size (0 = auto) and fill colour.</summary>
    private sealed record DefaultAppearance(string? Font, double Size, string ColorOperator, PdfColor Color)
    {
        public static DefaultAppearance Parse(string? da)
        {
            string[] tokens = (da ?? string.Empty).Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            string? font = null;
            double size = 0;
            string color = "0 g";
            PdfColor rgb = PdfColor.Black;
            for (int i = 0; i < tokens.Length; i++)
            {
                switch (tokens[i])
                {
                    case "Tf" when i >= 2 && tokens[i - 2].Length > 1 && tokens[i - 2][0] == '/':
                        font = tokens[i - 2][1..];
                        size = Number(tokens[i - 1]) ?? 0;
                        break;
                    case "g" when i >= 1 && Number(tokens[i - 1]) is double gray:
                        color = $"{tokens[i - 1]} g";
                        rgb = Rgb(gray, gray, gray);
                        break;
                    case "rg" when i >= 3 && Number(tokens[i - 3]) is double r && Number(tokens[i - 2]) is double g && Number(tokens[i - 1]) is double b:
                        color = $"{tokens[i - 3]} {tokens[i - 2]} {tokens[i - 1]} rg";
                        rgb = Rgb(r, g, b);
                        break;
                    case "k" when i >= 4 && Number(tokens[i - 4]) is double c && Number(tokens[i - 3]) is double m && Number(tokens[i - 2]) is double y && Number(tokens[i - 1]) is double k:
                        color = $"{tokens[i - 4]} {tokens[i - 3]} {tokens[i - 2]} {tokens[i - 1]} k";
                        rgb = Rgb((1 - c) * (1 - k), (1 - m) * (1 - k), (1 - y) * (1 - k));
                        break;
                    default:
                        break;
                }
            }

            return new DefaultAppearance(font, Math.Max(0, size), color, rgb);
        }

        private static double? Number(string token) =>
            double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : null;

        private static PdfColor Rgb(double r, double g, double b) => new(Channel(r), Channel(g), Channel(b), 255);

        private static byte Channel(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
    }
}
