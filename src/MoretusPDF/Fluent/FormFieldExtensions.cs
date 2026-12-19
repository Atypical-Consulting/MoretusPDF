using System.Globalization;
using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Elements;
using MoretusPDF.Infrastructure;
using MoretusPDF.Rendering;

namespace MoretusPDF.Fluent;

/// <summary>
/// Fillable form fields (AcroForm). A field is a leaf element: it fills the width it is given and,
/// unless a height constrains it, is one line of its font tall plus 2 pt padding at the top and
/// bottom (three lines for a multi-line text field or a signature field, four for a list box); a check box or a radio
/// button is a square of its font size. The font family comes from the inherited text style.
/// </summary>
/// <remarks>
/// A name is fully qualified: dots build the field hierarchy (<c>applicant.name</c> is the field
/// <c>name</c> under <c>applicant</c>). Each name is one field, and each time it is drawn it gets a
/// widget: a field in a repeated header has one widget per page. Every element drawn with the same
/// name must declare the same type and settings, except radio buttons, which share a group name and
/// differ by their value. A field cannot be rotated, flipped, skewed or scaled unevenly
/// (<see cref="DocumentDrawingException"/>); a uniform scale scales the box and the font size.
/// </remarks>
public static class FormFieldExtensions
{
    /// <summary>A text field, single-line unless <see cref="TextFieldDescriptor.Multiline"/> is set.</summary>
    /// <param name="element">The container.</param>
    /// <param name="name">The fully qualified field name, for example <c>applicant.name</c>.</param>
    public static TextFieldDescriptor TextField(this IContainer element, string name) => new(Add(element, FieldKind.Text, name, []));

    /// <summary>A check box, unchecked unless <see cref="CheckBoxDescriptor.Checked"/> is set.</summary>
    /// <param name="element">The container.</param>
    /// <param name="name">The fully qualified field name.</param>
    public static CheckBoxDescriptor CheckBox(this IContainer element, string name) => new(Add(element, FieldKind.CheckBox, name, []));

    /// <summary>One button of a radio group: every button drawn with the same group name belongs to the group.</summary>
    /// <param name="element">The container.</param>
    /// <param name="name">The fully qualified name of the group.</param>
    /// <param name="value">The value the group takes when this button is selected (its export value), unique in the group.</param>
    public static RadioButtonDescriptor RadioButton(this IContainer element, string name, string value)
    {
        CheckExportValue(value);
        FieldDefinition definition = Add(element, FieldKind.RadioButton, name, []);
        definition.ExportValue = value;
        return new(definition);
    }

    /// <summary>A combo box (drop-down list) offering <paramref name="options"/>.</summary>
    /// <param name="element">The container.</param>
    /// <param name="name">The fully qualified field name.</param>
    /// <param name="options">The options, in display order.</param>
    public static ComboBoxDescriptor ComboBox(this IContainer element, string name, IEnumerable<string> options) =>
        new(Add(element, FieldKind.ComboBox, name, Options(options)));

    /// <summary>A list box (scrollable list, one selection) offering <paramref name="options"/>.</summary>
    /// <param name="element">The container.</param>
    /// <param name="name">The fully qualified field name.</param>
    /// <param name="options">The options, in display order.</param>
    public static ListBoxDescriptor ListBox(this IContainer element, string name, IEnumerable<string> options) =>
        new(Add(element, FieldKind.ListBox, name, Options(options)));

    /// <summary>
    /// An empty signature field (<c>/FT /Sig</c>): a bordered box a signer fills in a viewer, or that a later signing
    /// step signs. It has no value, so it cannot be set here nor filled with <see cref="Operations.PdfForm.Fill"/>; an
    /// unsigned field does not mark the document as signed (no <c>/SigFlags</c>). Its border takes the inherited text
    /// colour (or <see cref="FormFieldDescriptor{TDescriptor}.FontColor"/>), and, unless a height constrains it, it is three
    /// lines of its font tall.
    /// </summary>
    /// <param name="element">The container.</param>
    /// <param name="name">The fully qualified field name, for example <c>approval.signature</c>.</param>
    public static SignatureFieldDescriptor SignatureField(this IContainer element, string name) =>
        new(Add(element, FieldKind.Signature, name, []));

    /// <summary>An export value is a PDF name: not empty, and not <c>Off</c>, the name of the off state.</summary>
    internal static void CheckExportValue(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        if (value == "Off")
        {
            throw new ArgumentException("'Off' is the name of the off state and cannot be an export value.", nameof(value));
        }
    }

    private static FieldDefinition Add(IContainer element, FieldKind kind, string name, string[] options)
    {
        FormRegistry.CheckName(name);
        FieldDefinition definition = new(kind, name) { Options = options };
        element.Set(new FormFieldElement(definition));
        return definition;
    }

    private static string[] Options(IEnumerable<string> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        string[] list = [.. options];
        return list.Any(option => option is null)
            ? throw new ArgumentException("An option must not be null.", nameof(options))
            : list;
    }
}

/// <summary>Settings shared by every form field: flags, tooltip and font.</summary>
/// <typeparam name="TDescriptor">The concrete descriptor, returned by every method so calls chain.</typeparam>
public abstract class FormFieldDescriptor<TDescriptor>
    where TDescriptor : FormFieldDescriptor<TDescriptor>
{
    internal FormFieldDescriptor(FieldDefinition definition) => Definition = definition;

    internal FieldDefinition Definition { get; }

    /// <summary>The user cannot change the value (<c>/Ff</c> bit 1).</summary>
    public TDescriptor ReadOnly(bool value = true)
    {
        Definition.IsReadOnly = value;
        return Self;
    }

    /// <summary>The field must have a value when the form is submitted (<c>/Ff</c> bit 2).</summary>
    public TDescriptor Required(bool value = true)
    {
        Definition.IsRequired = value;
        return Self;
    }

    /// <summary>The text viewers show when the pointer rests on the field (<c>/TU</c>).</summary>
    public TDescriptor Tooltip(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Definition.Tooltip = text;
        return Self;
    }

    /// <summary>Font size in points; the inherited text style's size otherwise.</summary>
    public TDescriptor FontSize(float value)
    {
        if (!float.IsFinite(value) || value <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "Expected a finite, positive font size.");
        }

        Definition.FontSize = value;
        return Self;
    }

    /// <summary>Text colour ("#RGB", "#ARGB", "#RRGGBB" or "#AARRGGBB"); the inherited text style's colour otherwise.</summary>
    public TDescriptor FontColor(string color)
    {
        PdfColor parsed = PdfColor.Parse(color);
        Definition.FontColor = string.Create(CultureInfo.InvariantCulture, $"#{parsed.A:X2}{parsed.R:X2}{parsed.G:X2}{parsed.B:X2}");
        return Self;
    }

    private TDescriptor Self => (TDescriptor)this;
}

/// <summary>Configures a text field.</summary>
public sealed class TextFieldDescriptor : FormFieldDescriptor<TextFieldDescriptor>
{
    internal TextFieldDescriptor(FieldDefinition definition)
        : base(definition)
    {
    }

    /// <summary>The initial value (<c>/V</c>).</summary>
    public TextFieldDescriptor Value(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Definition.Value = value;
        return this;
    }

    /// <summary>The field holds several lines; it is three lines tall unless a height constrains it.</summary>
    public TextFieldDescriptor Multiline(bool value = true)
    {
        Definition.IsMultiline = value;
        return this;
    }

    /// <summary>The largest number of characters the field holds (<c>/MaxLen</c>), at least 1.</summary>
    /// <exception cref="DocumentComposeException"><paramref name="value"/> is less than 1.</exception>
    public TextFieldDescriptor MaxLength(int value)
    {
        if (value < 1)
        {
            throw new DocumentComposeException($"Form field '{Definition.Name}' has MaxLength {value.ToString(CultureInfo.InvariantCulture)}: it must be at least 1.");
        }

        Definition.MaxLength = value;
        return this;
    }

    /// <summary>Aligns the text to the left (the default).</summary>
    public TextFieldDescriptor AlignLeft() => Align(FieldAlignment.Left);

    /// <summary>Centres the text.</summary>
    public TextFieldDescriptor AlignCenter() => Align(FieldAlignment.Center);

    /// <summary>Aligns the text to the right.</summary>
    public TextFieldDescriptor AlignRight() => Align(FieldAlignment.Right);

    private TextFieldDescriptor Align(FieldAlignment alignment)
    {
        Definition.Alignment = alignment;
        return this;
    }
}

/// <summary>Configures a check box.</summary>
public sealed class CheckBoxDescriptor : FormFieldDescriptor<CheckBoxDescriptor>
{
    internal CheckBoxDescriptor(FieldDefinition definition)
        : base(definition)
    {
    }

    /// <summary>The check box is checked.</summary>
    public CheckBoxDescriptor Checked(bool value = true)
    {
        Definition.IsOn = value;
        return this;
    }

    /// <summary>The name of the on state, the field value when checked: <c>Yes</c> unless set.</summary>
    public CheckBoxDescriptor ExportValue(string value)
    {
        FormFieldExtensions.CheckExportValue(value);
        Definition.ExportValue = value;
        return this;
    }
}

/// <summary>Configures one button of a radio group.</summary>
public sealed class RadioButtonDescriptor : FormFieldDescriptor<RadioButtonDescriptor>
{
    internal RadioButtonDescriptor(FieldDefinition definition)
        : base(definition)
    {
    }

    /// <summary>This button is the selected one: the group takes its value. At most one button of a group is selected.</summary>
    public RadioButtonDescriptor Selected(bool value = true)
    {
        Definition.IsOn = value;
        return this;
    }
}

/// <summary>Configures a combo box.</summary>
public sealed class ComboBoxDescriptor : FormFieldDescriptor<ComboBoxDescriptor>
{
    internal ComboBoxDescriptor(FieldDefinition definition)
        : base(definition)
    {
    }

    /// <summary>The selected option, or any text when the combo box is <see cref="Editable"/>.</summary>
    public ComboBoxDescriptor Value(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Definition.Value = value;
        return this;
    }

    /// <summary>The user may also type text that is not one of the options.</summary>
    public ComboBoxDescriptor Editable(bool value = true)
    {
        Definition.IsEditable = value;
        return this;
    }
}

/// <summary>Configures a list box.</summary>
public sealed class ListBoxDescriptor : FormFieldDescriptor<ListBoxDescriptor>
{
    internal ListBoxDescriptor(FieldDefinition definition)
        : base(definition)
    {
    }

    /// <summary>The selected option.</summary>
    public ListBoxDescriptor Value(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Definition.Value = value;
        return this;
    }
}

/// <summary>
/// Configures an empty signature field: the shared settings (<see cref="FormFieldDescriptor{TDescriptor}.Tooltip"/>,
/// <see cref="FormFieldDescriptor{TDescriptor}.Required"/>, <see cref="FormFieldDescriptor{TDescriptor}.ReadOnly"/>) and
/// nothing else, since a signature field holds no value until it is signed.
/// </summary>
public sealed class SignatureFieldDescriptor : FormFieldDescriptor<SignatureFieldDescriptor>
{
    internal SignatureFieldDescriptor(FieldDefinition definition)
        : base(definition)
    {
    }
}
