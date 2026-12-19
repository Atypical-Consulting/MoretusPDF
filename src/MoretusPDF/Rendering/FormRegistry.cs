using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Elements;

namespace MoretusPDF.Rendering;

/// <summary>
/// One drawn occurrence of a form field, in PDF user space (origin bottom-left), like a
/// <see cref="LinkAnnotation"/>. <see cref="FontSize"/> is the field's font size times the uniform
/// scale it was drawn under; <see cref="Style"/> carries its fonts and colour.
/// </summary>
internal readonly record struct FieldWidget(float Left, float Bottom, float Right, float Top, FieldDefinition Definition, ResolvedStyle Style, float FontSize)
{
    public float Width => Right - Left;

    public float Height => Top - Bottom;
}

/// <summary>A widget and the 0-based index of the page that holds it.</summary>
internal readonly record struct PlacedWidget(int PageIndex, FieldWidget Widget);

/// <summary>
/// A node of the field tree. A terminal node is a field: it has a <see cref="Definition"/> and its
/// widgets (a radio group has one per button). A non-terminal node only groups the fields whose
/// dotted names continue its own, and becomes a field dictionary with <c>/Kids</c> but no widget.
/// </summary>
internal sealed class FormNode(string partialName, FormNode? parent)
{
    private readonly List<FormNode> kids = [];
    private readonly List<PlacedWidget> widgets = [];

    /// <summary>The partial name (<c>/T</c>), the text between two dots.</summary>
    public string PartialName { get; } = partialName;

    public FormNode? Parent { get; } = parent;

    /// <summary>The fully qualified name.</summary>
    public string FullName => Parent is null ? PartialName : $"{Parent.FullName}.{PartialName}";

    /// <summary>The children, in the order they were first drawn.</summary>
    public IReadOnlyList<FormNode> Kids => kids;

    /// <summary>The settings of a terminal field: those of its first drawn widget (for a radio group, the group settings).</summary>
    public FieldDefinition? Definition { get; private set; }

    public bool IsTerminal => Definition is not null;

    /// <summary>Every widget of a terminal field, in page order and then drawing order.</summary>
    public IReadOnlyList<PlacedWidget> Widgets => widgets;

    /// <summary>
    /// The field value (<c>/V</c>): the text or option of a text or choice field, the export value
    /// of a checked check box or of the selected radio button, or <see langword="null"/> (Off, or empty).
    /// </summary>
    public string? Value => Definition?.Kind switch
    {
        null => null,
        FieldKind.CheckBox => Definition.IsOn ? Definition.ExportValue : null,
        FieldKind.RadioButton => widgets.Select(w => w.Widget.Definition).FirstOrDefault(d => d.IsOn)?.ExportValue,
        _ => Definition.Value,
    };

    internal FormNode Child(string name)
    {
        FormNode? existing = kids.Find(kid => kid.PartialName == name);
        if (existing is not null)
        {
            return existing;
        }

        FormNode created = new(name, this);
        kids.Add(created);
        return created;
    }

    internal void Add(PlacedWidget widget)
    {
        Definition ??= widget.Widget.Definition;
        widgets.Add(widget);
    }
}

/// <summary>
/// The fields of one generation, built from every widget of the final pass. It enforces the naming
/// and consistency rules (a <see cref="DocumentComposeException"/> names the field) and builds the
/// field tree from the dotted names. Nodes keep the order in which they were first drawn, so the
/// output is deterministic.
/// </summary>
internal sealed class FormRegistry
{
    private readonly List<FormNode> roots = [];
    private readonly List<FormNode> fields = [];
    private readonly Dictionary<string, FormNode> byName = new(StringComparer.Ordinal);

    private FormRegistry()
    {
    }

    /// <summary>The top-level nodes (<c>/AcroForm /Fields</c>), in first-drawn order.</summary>
    public IReadOnlyList<FormNode> Roots => roots;

    /// <summary>Every terminal field, in first-drawn order.</summary>
    public IReadOnlyList<FormNode> Fields => fields;

    /// <summary>No field was drawn: the document has no form.</summary>
    public bool IsEmpty => roots.Count == 0;

    /// <summary>The terminal field with this fully qualified name.</summary>
    public FormNode Field(string fullName) => byName[fullName];

    /// <summary>Builds the field tree from the widgets of every page, in page order and then drawing order.</summary>
    public static FormRegistry Build(IReadOnlyList<RenderedPage> pages)
    {
        FormRegistry registry = new();
        for (int page = 0; page < pages.Count; page++)
        {
            foreach (FieldWidget widget in pages[page].Widgets)
            {
                registry.Add(new PlacedWidget(page, widget));
            }
        }

        foreach (FormNode field in registry.fields)
        {
            Check(field);
        }

        return registry;
    }

    /// <summary>Refuses an empty name or an empty partial name (two dots in a row, or a dot at either end).</summary>
    public static void CheckName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DocumentComposeException($"A form field name must not be empty ('{name}').");
        }

        if (name.Split('.').Any(string.IsNullOrWhiteSpace))
        {
            throw new DocumentComposeException($"Form field '{name}' has an empty partial name: a dotted name such as 'applicant.name' needs text on both sides of every dot.");
        }
    }

    private void Add(PlacedWidget placed)
    {
        FieldDefinition definition = placed.Widget.Definition;
        if (byName.TryGetValue(definition.Name, out FormNode? field))
        {
            Agree(field.Definition!, definition);
            field.Add(placed);
            return;
        }

        CheckName(definition.Name);
        string[] parts = definition.Name.Split('.');
        FormNode? node = null;
        foreach (string part in parts)
        {
            if (node is { IsTerminal: true })
            {
                throw new DocumentComposeException($"Form field '{node.FullName}' is used both as a field and as the parent of '{definition.Name}': a name is either a field or a group of fields.");
            }

            node = node is null ? Root(part) : node.Child(part);
        }

        if (node!.Kids.Count > 0)
        {
            throw new DocumentComposeException($"Form field '{definition.Name}' is used both as a field and as the parent of '{node.Kids[0].FullName}': a name is either a field or a group of fields.");
        }

        node.Add(placed);
        byName.Add(definition.Name, node);
        fields.Add(node);
    }

    private FormNode Root(string name)
    {
        FormNode? existing = roots.Find(root => root.PartialName == name);
        if (existing is not null)
        {
            return existing;
        }

        FormNode created = new(name, null);
        roots.Add(created);
        return created;
    }

    private static void Agree(FieldDefinition first, FieldDefinition other)
    {
        if (ReferenceEquals(first, other))
        {
            return;
        }

        if (first.Kind != other.Kind)
        {
            throw new DocumentComposeException($"Form field '{first.Name}' is drawn both as a {first.KindName} and as a {other.KindName}: one name is one field of one type.");
        }

        if (!first.SameSettings(other))
        {
            throw new DocumentComposeException($"Form field '{first.Name}' is drawn twice with different settings: every widget of a field shares its value, options, flags and font.");
        }
    }

    private static void Check(FormNode field)
    {
        FieldDefinition definition = field.Definition!;
        string name = definition.Name;
        if (definition.Kind == FieldKind.RadioButton)
        {
            List<FieldDefinition> buttons = field.Widgets.Select(w => w.Widget.Definition).Distinct().ToList();
            string? duplicate = buttons.GroupBy(b => b.ExportValue, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1)?.Key;
            if (duplicate is not null)
            {
                throw new DocumentComposeException($"Radio group '{name}' has two buttons with the export value '{duplicate}': each button of a group needs its own value.");
            }

            List<string> selected = buttons.Where(b => b.IsOn).Select(b => b.ExportValue).ToList();
            if (selected.Count > 1)
            {
                throw new DocumentComposeException($"Radio group '{name}' has more than one selected button ('{selected[0]}' and '{selected[1]}'): at most one button of a group is selected.");
            }

            return;
        }

        if (definition.Value is not string value)
        {
            return;
        }

        bool choice = definition.Kind is FieldKind.ComboBox or FieldKind.ListBox;
        if (choice && !(definition.Kind == FieldKind.ComboBox && definition.IsEditable) && !definition.Options.Contains(value, StringComparer.Ordinal))
        {
            throw new DocumentComposeException($"Form field '{name}' has the value '{value}', which is not one of its options ({string.Join(", ", definition.Options.Select(o => $"'{o}'"))}). Only an editable combo box accepts other text.");
        }

        if (definition.MaxLength is int max && value.Length > max)
        {
            throw new DocumentComposeException($"Form field '{name}' has a value of {value.Length} characters, more than its MaxLength of {max}.");
        }
    }
}
