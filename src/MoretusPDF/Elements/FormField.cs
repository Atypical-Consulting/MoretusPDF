using MoretusPDF.Infrastructure;

namespace MoretusPDF.Elements;

/// <summary>The type of an AcroForm field created by the fluent API.</summary>
internal enum FieldKind
{
    Text,
    CheckBox,
    RadioButton,
    ComboBox,
    ListBox,

    /// <summary>A signature field (<c>/FT /Sig</c>), written empty: it has no value until it is signed.</summary>
    Signature,
}

/// <summary>The quadding (<c>/Q</c>) of a text field: the values are the PDF codes.</summary>
internal enum FieldAlignment
{
    Left = 0,
    Center = 1,
    Right = 2,
}

/// <summary>
/// What one field element declares: its fully qualified name, type, value and flags. Every widget
/// drawn from the same element shares this instance; two elements with the same name are the same
/// field and must agree (<see cref="SameSettings"/>), except that radio buttons of one group differ
/// by their export value and selection.
/// </summary>
internal sealed class FieldDefinition(FieldKind kind, string name)
{
    /// <summary>The export value of a check box when none is given, and the on-state name it writes.</summary>
    public const string DefaultExportValue = "Yes";

    public FieldKind Kind { get; } = kind;

    /// <summary>The fully qualified name: dotted partial names, for example <c>applicant.name</c>.</summary>
    public string Name { get; } = name;

    /// <summary>The value of a text field, a combo box or a list box; <see langword="null"/> when empty.</summary>
    public string? Value { get; set; }

    /// <summary>A check box is checked, or a radio button is the selected button of its group.</summary>
    public bool IsOn { get; set; }

    /// <summary>The on-state name of a check box, or the value a radio button gives its group.</summary>
    public string ExportValue { get; set; } = DefaultExportValue;

    /// <summary>The options of a combo box or a list box, in display order.</summary>
    public IReadOnlyList<string> Options { get; init; } = [];

    public bool IsReadOnly { get; set; }

    public bool IsRequired { get; set; }

    /// <summary>The alternate name shown by viewers (<c>/TU</c>).</summary>
    public string? Tooltip { get; set; }

    /// <summary>A font size set on the field itself; otherwise the inherited text style decides.</summary>
    public float? FontSize { get; set; }

    /// <summary>A font colour set on the field itself, as <c>#AARRGGBB</c>; otherwise the inherited text style decides.</summary>
    public string? FontColor { get; set; }

    public FieldAlignment Alignment { get; set; }

    public bool IsMultiline { get; set; }

    public int? MaxLength { get; set; }

    /// <summary>A combo box also accepts text that is not one of its options.</summary>
    public bool IsEditable { get; set; }

    /// <summary>The kind as written in messages.</summary>
    public string KindName => Kind switch
    {
        FieldKind.Text => "text field",
        FieldKind.CheckBox => "check box",
        FieldKind.RadioButton => "radio button",
        FieldKind.ComboBox => "combo box",
        FieldKind.Signature => "signature field",
        _ => "list box",
    };

    /// <summary>
    /// Whether two declarations of the same name describe the same field. Radio buttons of one group
    /// may differ by their export value and selection, which belong to each button.
    /// </summary>
    public bool SameSettings(FieldDefinition other) =>
        Kind == other.Kind
        && Value == other.Value
        && (Kind == FieldKind.RadioButton || (IsOn == other.IsOn && ExportValue == other.ExportValue))
        && Options.SequenceEqual(other.Options, StringComparer.Ordinal)
        && IsReadOnly == other.IsReadOnly
        && IsRequired == other.IsRequired
        && Tooltip == other.Tooltip
        && FontSize == other.FontSize
        && FontColor == other.FontColor
        && Alignment == other.Alignment
        && IsMultiline == other.IsMultiline
        && MaxLength == other.MaxLength
        && IsEditable == other.IsEditable;
}

/// <summary>
/// A form field leaf. It takes the width it is given and the height of its content: one line of its
/// font plus 2 pt padding at the top and bottom (three lines for a multi-line text field or a
/// signature field, four for a list box); a check box or a radio button is a square of its font size. A field squeezed by a
/// height constraint takes that height, down to its font size (half of it for a button); below that
/// it moves to the next page. Drawing records a widget on the canvas, in page coordinates.
/// </summary>
internal sealed class FormFieldElement(FieldDefinition definition) : Element
{
    /// <summary>The top plus bottom padding around the lines of a text or choice field.</summary>
    public const float Padding = 4;

    private TextStyle style = TextStyle.Default;
    private ResolvedStyle? resolved;

    public FieldDefinition Definition { get; } = definition;

    private bool IsButton => Definition.Kind is FieldKind.CheckBox or FieldKind.RadioButton;

    /// <summary>The inherited style, with the field's own font size and colour applied.</summary>
    private ResolvedStyle Style => resolved ??= ResolvedStyle.From(
        style with { Size = Definition.FontSize ?? style.Size, Color = Definition.FontColor ?? style.Color },
        url: null);

    public override void ApplyTextStyle(TextStyle style)
    {
        this.style = style;
        resolved = null;
    }

    public override SpacePlan Measure(RenderContext context, Size available)
    {
        ResolvedStyle font = Style;
        if (IsButton)
        {
            float side = Math.Min(font.NominalSize, Math.Min(available.Width, available.Height));
            return side + Epsilon < font.NominalSize / 2 ? SpacePlan.Wrap : SpacePlan.Full(side, side);
        }

        float lines = Definition.Kind switch
        {
            FieldKind.ListBox => 4,
            FieldKind.Text when Definition.IsMultiline => 3,
            FieldKind.Signature => 3,
            _ => 1,
        };
        float natural = (lines * font.LineHeight) + Padding;
        if (available.Width + Epsilon < font.NominalSize || available.Height + Epsilon < Math.Min(natural, font.NominalSize))
        {
            return SpacePlan.Wrap;
        }

        return SpacePlan.Full(available.Width, Math.Min(natural, available.Height));
    }

    /// <summary>The field fills the space it is given (a button, the largest square at its top left).</summary>
    public override void Draw(RenderContext context, Size available)
    {
        if (IsButton)
        {
            float side = Math.Min(available.Width, available.Height);
            context.Canvas.AddWidget(0, 0, side, side, Definition, Style);
        }
        else
        {
            context.Canvas.AddWidget(0, 0, available.Width, available.Height, Definition, Style);
        }
    }
}
