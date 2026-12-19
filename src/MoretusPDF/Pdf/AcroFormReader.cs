using MoretusPDF.Operations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

namespace MoretusPDF.Pdf;

/// <summary>
/// Reads the field tree of an existing PDF from its raw objects (PdfPig in strict mode): every
/// terminal field with its object reference, fully qualified name, inherited entries and widgets,
/// and the page each widget is on. The references are what an incremental update replaces.
/// </summary>
internal sealed class AcroFormReader
{
    /// <summary>The field flags (<c>/Ff</c>) the reader and the filler use (ISO 32000-1 §12.7.3.1, §12.7.4).</summary>
    public const int ReadOnlyFlag = 1;

    /// <inheritdoc cref="ReadOnlyFlag"/>
    public const int RequiredFlag = 1 << 1;

    /// <inheritdoc cref="ReadOnlyFlag"/>
    public const int MultilineFlag = 1 << 12;

    /// <inheritdoc cref="ReadOnlyFlag"/>
    public const int RadioFlag = 1 << 15;

    /// <inheritdoc cref="ReadOnlyFlag"/>
    public const int PushButtonFlag = 1 << 16;

    /// <inheritdoc cref="ReadOnlyFlag"/>
    public const int ComboFlag = 1 << 17;

    /// <inheritdoc cref="ReadOnlyFlag"/>
    public const int EditFlag = 1 << 18;

    private const int MaxDepth = 256;

    private readonly PdfDocument document;
    private readonly Dictionary<IndirectReference, int> annotationPages = [];
    private readonly Dictionary<IndirectReference, int> pages = [];
    private readonly HashSet<IndirectReference> visited = [];
    private readonly List<AcroFormField> fields = [];

    /// <summary>Reads the form of <paramref name="document"/> (none when the catalog has no <c>/AcroForm</c>).</summary>
    public AcroFormReader(PdfDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        this.document = document;
        Catalog = document.Structure.Catalog.CatalogDictionary;
        if (Catalog.Data.GetValueOrDefault("AcroForm") is IndirectReferenceToken reference)
        {
            AcroFormReference = reference.Data;
        }

        AcroForm = Resolve(Catalog.Data.GetValueOrDefault("AcroForm")) as DictionaryToken;
        if (AcroForm is null)
        {
            return;
        }

        int pageNumber = 0;
        WalkPages(Catalog.Data.GetValueOrDefault("Pages"), ref pageNumber, 0);
        if (Resolve(AcroForm.Data.GetValueOrDefault("Fields")) is ArrayToken roots)
        {
            foreach (IToken root in roots.Data)
            {
                Walk(root, string.Empty, [], 0);
            }
        }
    }

    /// <summary>The document catalog.</summary>
    public DictionaryToken Catalog { get; }

    /// <summary>The <c>/AcroForm</c> dictionary, or null when the document has no form.</summary>
    public DictionaryToken? AcroForm { get; }

    /// <summary>The object holding <c>/AcroForm</c>, or null when it is written inside the catalog (or absent).</summary>
    public IndirectReference? AcroFormReference { get; }

    /// <summary>The terminal fields, in the order of the field tree (depth first, <c>/Fields</c> then <c>/Kids</c> order).</summary>
    public IReadOnlyList<AcroFormField> Fields => fields;

    /// <summary>Follows indirect references to the object they name (null for a missing object).</summary>
    public IToken? Resolve(IToken? token)
    {
        for (int i = 0; token is IndirectReferenceToken reference && i < MaxDepth; i++)
        {
            try
            {
                token = document.Structure.GetObject(reference.Data)?.Data;
            }
            catch (InvalidOperationException)
            {
                // A reference to a missing or free object reads as null (ISO 32000-1 §7.3.10).
                return null;
            }
        }

        return token is IndirectReferenceToken ? null : token;
    }

    /// <summary>The text of a string or hexadecimal string token, or null.</summary>
    public static string? Text(IToken? token) => token switch
    {
        StringToken text => text.Data,
        HexToken hex => hex.Data,
        _ => null,
    };

    private void WalkPages(IToken? token, ref int pageNumber, int depth)
    {
        if (depth > MaxDepth || token is not IndirectReferenceToken reference || pages.ContainsKey(reference.Data) || Resolve(token) is not DictionaryToken node)
        {
            return;
        }

        if (node.Data.GetValueOrDefault("Type") is NameToken { Data: "Pages" } || Resolve(node.Data.GetValueOrDefault("Kids")) is ArrayToken)
        {
            pages[reference.Data] = 0;
            if (Resolve(node.Data.GetValueOrDefault("Kids")) is ArrayToken kids)
            {
                foreach (IToken kid in kids.Data)
                {
                    WalkPages(kid, ref pageNumber, depth + 1);
                }
            }

            return;
        }

        pageNumber++;
        pages[reference.Data] = pageNumber;
        if (Resolve(node.Data.GetValueOrDefault("Annots")) is ArrayToken annotations)
        {
            foreach (IndirectReferenceToken annotation in annotations.Data.OfType<IndirectReferenceToken>())
            {
                annotationPages.TryAdd(annotation.Data, pageNumber);
            }
        }
    }

    private void Walk(IToken token, string prefix, List<DictionaryToken> ancestors, int depth)
    {
        // A field is an indirect object (ISO 32000-1 §12.7.1): only those can be replaced by an update.
        if (depth > MaxDepth || token is not IndirectReferenceToken reference || !visited.Add(reference.Data) || Resolve(token) is not DictionaryToken dictionary)
        {
            return;
        }

        string? partial = Text(dictionary.Data.GetValueOrDefault("T"));
        string name = partial is null ? prefix : prefix.Length == 0 ? partial : $"{prefix}.{partial}";
        List<DictionaryToken> chain = [dictionary, .. ancestors];
        List<(IndirectReference Reference, DictionaryToken Dictionary)> kids = [];
        if (Resolve(dictionary.Data.GetValueOrDefault("Kids")) is ArrayToken kidArray)
        {
            foreach (IndirectReferenceToken kid in kidArray.Data.OfType<IndirectReferenceToken>())
            {
                if (Resolve(kid) is DictionaryToken kidDictionary)
                {
                    kids.Add((kid.Data, kidDictionary));
                }
            }
        }

        // Kids with a partial name (or kids of their own) are fields; the others are widgets.
        bool hasFieldKids = kids.Any(kid => kid.Dictionary.Data.ContainsKey("T") || kid.Dictionary.Data.ContainsKey("Kids"));
        if (hasFieldKids)
        {
            foreach ((IndirectReference kid, _) in kids)
            {
                Walk(new IndirectReferenceToken(kid), name, chain, depth + 1);
            }

            return;
        }

        List<AcroFormWidget> widgets = [];
        if (kids.Count > 0)
        {
            widgets.AddRange(kids.Where(kid => visited.Add(kid.Reference)).Select(kid => Widget(kid.Reference, kid.Dictionary)));
        }
        else if (dictionary.Data.ContainsKey("Rect") || dictionary.Data.GetValueOrDefault("Subtype") is NameToken { Data: "Widget" })
        {
            widgets.Add(Widget(reference.Data, dictionary));
        }

        AcroFormField field = new(this, reference.Data, dictionary, name, chain, widgets);
        if (field.Type is not null)
        {
            fields.Add(field);
        }
    }

    private AcroFormWidget Widget(IndirectReference reference, DictionaryToken dictionary)
    {
        int? page = annotationPages.TryGetValue(reference, out int listed) ? listed : null;
        if (page is null && dictionary.Data.GetValueOrDefault("P") is IndirectReferenceToken parent && pages.TryGetValue(parent.Data, out int number) && number > 0)
        {
            page = number;
        }

        return new AcroFormWidget(reference, dictionary, page);
    }

    /// <inheritdoc cref="ReadOnlyFlag"/>
    public const int PasswordFlag = 1 << 13;

    /// <summary>The page objects, in page order (only read when the document has a form).</summary>
    public IEnumerable<IndirectReference> PageReferences => pages.Where(page => page.Value > 0).OrderBy(page => page.Value).Select(page => page.Key);

    /// <summary>
    /// True when the document is certified with no changes allowed: the catalog's <c>/Perms /DocMDP</c>
    /// signature has a <c>/DocMDP</c> reference whose <c>/TransformParams /P</c> is 1.
    /// </summary>
    public bool ForbidsChanges()
    {
        if (Resolve(Catalog.Data.GetValueOrDefault("Perms")) is not DictionaryToken permissions
            || Resolve(permissions.Data.GetValueOrDefault("DocMDP")) is not DictionaryToken signature
            || Resolve(signature.Data.GetValueOrDefault("Reference")) is not ArrayToken references)
        {
            return false;
        }

        return references.Data.Select(Resolve).OfType<DictionaryToken>().Any(reference =>
            Resolve(reference.Data.GetValueOrDefault("TransformMethod")) is NameToken { Data: "DocMDP" }
            && Resolve(reference.Data.GetValueOrDefault("TransformParams")) is DictionaryToken parameters
            && Resolve(parameters.Data.GetValueOrDefault("P")) is NumericToken { Long: 1 });
    }
}

/// <summary>A widget annotation of a field: its object, its dictionary and its 1-based page number, if any page lists it.</summary>
internal sealed record AcroFormWidget(IndirectReference Reference, DictionaryToken Dictionary, int? PageNumber)
{
    /// <summary>The widget's box (<c>/Rect</c>, normalised), or an empty box when it has none.</summary>
    public (double Left, double Bottom, double Width, double Height) Box(AcroFormReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        if (reader.Resolve(Dictionary.Data.GetValueOrDefault("Rect")) is ArrayToken { Length: 4 } rect
            && rect.Data.Select(reader.Resolve).OfType<NumericToken>().Select(n => n.Double).ToArray() is { Length: 4 } v)
        {
            return (Math.Min(v[0], v[2]), Math.Min(v[1], v[3]), Math.Abs(v[2] - v[0]), Math.Abs(v[3] - v[1]));
        }

        return (0, 0, 0, 0);
    }

    /// <summary>The state names of the normal appearance (<c>/AP /N</c>) when it is a state dictionary, in their order.</summary>
    public IEnumerable<string> States(AcroFormReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return reader.Resolve(Dictionary.Data.GetValueOrDefault("AP")) is DictionaryToken appearance
            && reader.Resolve(appearance.Data.GetValueOrDefault("N")) is DictionaryToken normal
            ? normal.Data.Keys
            : [];
    }
}

/// <summary>A terminal field of an existing form, read by <see cref="AcroFormReader"/>.</summary>
internal sealed class AcroFormField
{
    private readonly AcroFormReader reader;
    private readonly IReadOnlyList<DictionaryToken> chain;

    /// <summary>Reads the field's type, flags and options from its dictionary and its ancestors.</summary>
    public AcroFormField(AcroFormReader reader, IndirectReference reference, DictionaryToken dictionary, string name, IReadOnlyList<DictionaryToken> chain, IReadOnlyList<AcroFormWidget> widgets)
    {
        this.reader = reader;
        this.chain = chain;
        Reference = reference;
        Dictionary = dictionary;
        Name = name;
        Widgets = widgets;
        Flags = Inherited("Ff") is NumericToken flags ? (int)flags.Long : 0;
        Type = (Inherited("FT") as NameToken)?.Data switch
        {
            "Tx" => FormFieldType.Text,
            "Btn" when (Flags & AcroFormReader.PushButtonFlag) != 0 => FormFieldType.PushButton,
            "Btn" when (Flags & AcroFormReader.RadioFlag) != 0 => FormFieldType.RadioGroup,
            "Btn" => FormFieldType.CheckBox,
            "Ch" when (Flags & AcroFormReader.ComboFlag) != 0 => FormFieldType.ComboBox,
            "Ch" => FormFieldType.ListBox,
            "Sig" => FormFieldType.Signature,
            _ => null,
        };
        Choices = Type is FormFieldType.ComboBox or FormFieldType.ListBox ? ReadChoices() : [];
    }

    /// <summary>The field dictionary's object (for a field with one widget, also the widget's).</summary>
    public IndirectReference Reference { get; }

    /// <summary>The field dictionary.</summary>
    public DictionaryToken Dictionary { get; }

    /// <summary>The fully qualified name.</summary>
    public string Name { get; }

    /// <summary>The field type, or null when neither the field nor its ancestors have a known <c>/FT</c>.</summary>
    public FormFieldType? Type { get; }

    /// <summary>The field flags (<c>/Ff</c>, inherited).</summary>
    public int Flags { get; }

    /// <summary>The widgets, in <c>/Kids</c> order (the field itself when it is a merged field and widget).</summary>
    public IReadOnlyList<AcroFormWidget> Widgets { get; }

    /// <summary>The options of a choice field: export value (the value <c>/V</c> holds) and the text shown.</summary>
    public IReadOnlyList<(string Export, string Display)> Choices { get; }

    /// <summary>True for an editable combo box, which takes any text.</summary>
    public bool IsEditable => Type is FormFieldType.ComboBox && (Flags & AcroFormReader.EditFlag) != 0;

    /// <summary>The value of an inheritable entry: from the field, else from its nearest ancestor that has it.</summary>
    public IToken? Inherited(string key)
    {
        foreach (DictionaryToken dictionary in chain)
        {
            if (dictionary.Data.TryGetValue(key, out IToken? value))
            {
                return reader.Resolve(value);
            }
        }

        return null;
    }

    /// <summary>The on-state names of a check box or radio group, from its widgets, in order and without <c>Off</c>.</summary>
    public IReadOnlyList<string> OnStates() =>
        [.. Widgets.SelectMany(widget => widget.States(reader)).Where(state => state != "Off").Distinct(StringComparer.Ordinal)];

    /// <summary>The public description of the field.</summary>
    public FormField Describe()
    {
        FormFieldType type = Type!.Value;
        IToken? value = Inherited("V");
        return new FormField
        {
            Name = Name,
            Type = type,
            Value = type switch
            {
                FormFieldType.CheckBox or FormFieldType.RadioGroup => (value as NameToken)?.Data ?? "Off",
                FormFieldType.Text or FormFieldType.ComboBox or FormFieldType.ListBox => AcroFormReader.Text(value is ArrayToken { Length: > 0 } array ? reader.Resolve(array.Data[0]) : value),
                _ => null,
            },
            Options = type switch
            {
                FormFieldType.CheckBox or FormFieldType.RadioGroup => OnStates(),
                FormFieldType.ComboBox or FormFieldType.ListBox => [.. Choices.Select(choice => choice.Export)],
                _ => [],
            },
            IsReadOnly = (Flags & AcroFormReader.ReadOnlyFlag) != 0,
            IsRequired = (Flags & AcroFormReader.RequiredFlag) != 0,
            IsMultiline = type is FormFieldType.Text && (Flags & AcroFormReader.MultilineFlag) != 0,
            MaxLength = type is FormFieldType.Text && Inherited("MaxLen") is NumericToken maxLength ? (int)maxLength.Long : null,
            PageNumber = Widgets.Select(widget => widget.PageNumber).FirstOrDefault(page => page is not null),
        };
    }

    private List<(string Export, string Display)> ReadChoices()
    {
        List<(string Export, string Display)> choices = [];
        if (Inherited("Opt") is ArrayToken options)
        {
            foreach (IToken? option in options.Data.Select(reader.Resolve))
            {
                if (option is ArrayToken { Length: >= 2 } pair && AcroFormReader.Text(reader.Resolve(pair.Data[0])) is string export)
                {
                    choices.Add((export, AcroFormReader.Text(reader.Resolve(pair.Data[1])) ?? export));
                }
                else if (AcroFormReader.Text(option) is string text)
                {
                    choices.Add((text, text));
                }
            }
        }

        return choices;
    }
}
