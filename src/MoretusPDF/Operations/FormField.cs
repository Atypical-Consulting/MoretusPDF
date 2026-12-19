namespace MoretusPDF.Operations;

/// <summary>The type of an AcroForm field, as <see cref="PdfForm.GetFields"/> reads it.</summary>
public enum FormFieldType
{
    /// <summary>A text field (<c>/FT /Tx</c>), single-line or multi-line.</summary>
    Text,

    /// <summary>A check box (<c>/FT /Btn</c> without the radio and push-button flags).</summary>
    CheckBox,

    /// <summary>A group of radio buttons sharing one value (<c>/FT /Btn</c> with the radio flag).</summary>
    RadioGroup,

    /// <summary>A combo box (<c>/FT /Ch</c> with the combo flag), possibly editable.</summary>
    ComboBox,

    /// <summary>A list box (<c>/FT /Ch</c> without the combo flag).</summary>
    ListBox,

    /// <summary>A push button (<c>/FT /Btn</c> with the push-button flag); it has no value and cannot be filled.</summary>
    PushButton,

    /// <summary>A signature field (<c>/FT /Sig</c>); it cannot be filled.</summary>
    Signature,
}

/// <summary>
/// One terminal field of a PDF form: what <see cref="PdfForm.GetFields"/> returns and the name
/// <see cref="PdfForm.Fill"/> takes. A radio group is one field whatever the number of its buttons.
/// </summary>
public sealed record FormField
{
    /// <summary>The fully qualified name: the partial names (<c>/T</c>) from the root of the field tree, joined with dots.</summary>
    public required string Name { get; init; }

    /// <summary>The field type.</summary>
    public FormFieldType Type { get; init; }

    /// <summary>
    /// The current value (<c>/V</c>): the text of a text field, the selected option of a choice
    /// field, the state name of a check box or radio group (<c>Off</c> when none is on); null when
    /// a text or choice field has no value, and for push buttons and signatures.
    /// </summary>
    public string? Value { get; init; }

    /// <summary>
    /// The values <see cref="PdfForm.Fill"/> accepts besides free text: the export values of a choice
    /// field's options (<c>/Opt</c>), or the on-state names of a check box or radio group (from its
    /// widgets' normal appearances, without <c>Off</c>). Empty for the other types.
    /// </summary>
    public IReadOnlyList<string> Options { get; init; } = [];

    /// <summary>True when the read-only flag is set: such a field cannot be filled.</summary>
    public bool IsReadOnly { get; init; }

    /// <summary>True when the required flag is set.</summary>
    public bool IsRequired { get; init; }

    /// <summary>True for a multi-line text field: only such a field takes a value with line breaks.</summary>
    public bool IsMultiline { get; init; }

    /// <summary>The maximum length of a text field's value (<c>/MaxLen</c>), or null when it has none.</summary>
    public int? MaxLength { get; init; }

    /// <summary>The 1-based number of the page holding the field's first widget, or null when no page lists one.</summary>
    public int? PageNumber { get; init; }
}

/// <summary>Options of <see cref="PdfForm.Fill"/>.</summary>
public sealed record FormFillOptions
{
    /// <summary>
    /// A registered font family to draw the new appearances with: any character the registered fonts
    /// have then prints, and the font is embedded in the update (which a PDF/A source needs when its
    /// own field fonts are not embedded). When null, each field's own <c>/DA</c> font is used; it must
    /// be a simple font with a WinAnsi, Standard or MacRoman encoding that can encode the value.
    /// </summary>
    public string? FontFamily { get; init; }

    /// <summary>
    /// When true, every field is turned into page content, filled or not: each visible widget's appearance
    /// is drawn where the widget was, the widgets leave the pages and the form leaves the document,
    /// within the same incremental update. A form with a signed signature field cannot be flattened.
    /// </summary>
    public bool Flatten { get; init; }
}
