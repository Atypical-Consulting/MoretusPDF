using System.Globalization;
using System.Text;
using MoretusPDF.Elements;
using MoretusPDF.Fonts;
using MoretusPDF.Pdf;
using static MoretusPDF.Pdf.PdfFormat;

namespace MoretusPDF.Rendering;

/// <summary>
/// Writes the form of a generated document: one field dictionary per field of the
/// <see cref="FormRegistry"/> (a field with a single widget is one merged field and widget
/// dictionary), the non-terminal parents of dotted names, a widget annotation for every drawn
/// occurrence, their appearance streams and the catalog's <c>/AcroForm</c>. Widgets print
/// (<c>/F 4</c>) and carry only a normal appearance (<c>/AP /N</c>); <c>NeedAppearances</c> is never
/// written. It works in three steps, called by the document writer in this order:
/// the constructor draws every appearance (registering fonts before the shared resources are
/// written), <see cref="Annotations"/> numbers each page's widgets for its <c>/Annots</c>, and
/// <see cref="Write"/> writes every object once the page ids are known.
/// </summary>
internal sealed class AcroFormWriter
{
    /// <summary>The prefix of form font resource names; the page fonts are named <c>F</c>n.</summary>
    public const string FontPrefix = "FormF";

    private const int ReadOnlyFlag = 1;
    private const int RequiredFlag = 1 << 1;
    private const int MultilineFlag = 1 << 12;
    private const int NoToggleToOffFlag = 1 << 14;
    private const int RadioFlag = 1 << 15;
    private const int ComboFlag = 1 << 17;
    private const int EditFlag = 1 << 18;
    private const string Off = "Off";

    private readonly FormRegistry forms;
    private readonly List<FormFont> fonts = [];
    private readonly Dictionary<OpenTypeFont, FormFont> fontsByFace = [];
    private readonly Dictionary<FormNode, List<WidgetSlot>> slotsByField = [];
    private readonly Dictionary<(int Page, FieldWidget Widget), Queue<WidgetSlot>> slotsByWidget = [];

    /// <summary>Draws the appearance of every widget into <paramref name="resources"/>, which must not be written yet.</summary>
    public AcroFormWriter(FormRegistry forms, DocumentResources resources)
    {
        ArgumentNullException.ThrowIfNull(forms);
        this.forms = forms;
        foreach (FormNode field in forms.Fields)
        {
            FieldDefinition definition = field.Definition!;
            List<WidgetSlot> slots = [];
            foreach (PlacedWidget placed in field.Widgets)
            {
                FieldWidget widget = placed.Widget;
                WidgetSlot slot = new(placed.PageIndex, widget, Appearances(resources, definition, widget));
                slots.Add(slot);
                if (!slotsByWidget.TryGetValue((placed.PageIndex, widget), out Queue<WidgetSlot>? queue))
                {
                    queue = new Queue<WidgetSlot>();
                    slotsByWidget.Add((placed.PageIndex, widget), queue);
                }

                queue.Enqueue(slot);
            }

            slotsByField.Add(field, slots);
            if (definition.Kind is FieldKind.Text or FieldKind.ComboBox or FieldKind.ListBox)
            {
                FontFor(field.Widgets[0].Widget);
            }
        }
    }

    /// <summary>The form fonts, in the order the fields first use them.</summary>
    public IReadOnlyList<FormFont> Fonts => fonts;

    /// <summary>
    /// Reserves an object number for each widget of a page, in drawing order, and returns them for
    /// the page's <c>/Annots</c> (after its links).
    /// </summary>
    public IReadOnlyList<int> Annotations(PdfWriter writer, int pageIndex, IReadOnlyList<FieldWidget> widgets)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(widgets);
        List<int> ids = [];
        foreach (FieldWidget widget in widgets)
        {
            WidgetSlot slot = slotsByWidget[(pageIndex, widget)].Dequeue();
            slot.Id = writer.Reserve();
            ids.Add(slot.Id);
        }

        return ids;
    }

    /// <summary>
    /// Writes the form fonts, the appearance streams, the field tree and the widgets, then the
    /// <c>/AcroForm</c> dictionary; returns the catalog entry that points to it.
    /// </summary>
    /// <param name="writer">The document being written; every widget was numbered by <see cref="Annotations"/>.</param>
    /// <param name="pageIds">The page object numbers, by page index.</param>
    /// <param name="resourcesId">The shared resources dictionary the appearances were drawn with.</param>
    public string Write(PdfWriter writer, IReadOnlyList<int> pageIds, int resourcesId)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(pageIds);
        string resources = string.Create(CultureInfo.InvariantCulture, $"{resourcesId} 0 R");
        List<int> fontIds = [.. fonts.Select(font => font.Write(writer))];

        Dictionary<string, int> written = new(StringComparer.Ordinal);
        foreach (WidgetSlot slot in forms.Fields.SelectMany(field => slotsByField[field]))
        {
            foreach ((string _, FieldAppearance appearance) in slot.Appearances)
            {
                if (!written.ContainsKey(appearance.Key))
                {
                    written.Add(appearance.Key, appearance.Write(writer, resources));
                }
            }
        }

        // Object numbers of the dictionaries that are not widgets: parents and fields with several widgets.
        Dictionary<FormNode, int> ids = [];
        void Number(FormNode node)
        {
            if (!node.IsTerminal)
            {
                ids[node] = writer.Reserve();
                foreach (FormNode kid in node.Kids)
                {
                    Number(kid);
                }
            }
            else
            {
                List<WidgetSlot> slots = slotsByField[node];
                ids[node] = slots.Count == 1 ? slots[0].Id : writer.Reserve();
            }
        }

        foreach (FormNode root in forms.Roots)
        {
            Number(root);
        }

        foreach (FormNode root in forms.Roots)
        {
            WriteNode(writer, root, ids, written, pageIds);
        }

        StringBuilder acroForm = new("<< /Fields [");
        acroForm.AppendJoin(' ', forms.Roots.Select(root => string.Create(CultureInfo.InvariantCulture, $"{ids[root]} 0 R"))).Append(']');
        if (fonts.Count > 0)
        {
            acroForm.Append(" /DR << /Font <<");
            for (int i = 0; i < fonts.Count; i++)
            {
                acroForm.Append(CultureInfo.InvariantCulture, $" /{fonts[i].Name} {fontIds[i]} 0 R");
            }

            acroForm.Append(" >> >> /DA ").Append(TextString(fonts[0].DefaultAppearance(0, PdfColor.Black)));
        }

        return string.Create(CultureInfo.InvariantCulture, $" /AcroForm {writer.Add(acroForm.Append(" >>").ToString())} 0 R");
    }

    private void WriteNode(PdfWriter writer, FormNode node, Dictionary<FormNode, int> ids, Dictionary<string, int> written, IReadOnlyList<int> pageIds)
    {
        string parent = node.Parent is null ? string.Empty : string.Create(CultureInfo.InvariantCulture, $" /Parent {ids[node.Parent]} 0 R");
        if (!node.IsTerminal)
        {
            string kids = string.Join(' ', node.Kids.Select(kid => string.Create(CultureInfo.InvariantCulture, $"{ids[kid]} 0 R")));
            writer.Set(ids[node], $"<< /T {TextString(node.PartialName)} /Kids [{kids}]{parent} >>");
            foreach (FormNode kid in node.Kids)
            {
                WriteNode(writer, kid, ids, written, pageIds);
            }

            return;
        }

        List<WidgetSlot> slots = slotsByField[node];
        string field = FieldEntries(node);
        if (slots.Count == 1)
        {
            writer.Set(slots[0].Id, $"<< /Type /Annot /Subtype /Widget {field}{parent}{WidgetEntries(slots[0], node, written, pageIds)} >>");
            return;
        }

        string widgets = string.Join(' ', slots.Select(slot => string.Create(CultureInfo.InvariantCulture, $"{slot.Id} 0 R")));
        writer.Set(ids[node], $"<< {field} /Kids [{widgets}]{parent} >>");
        string self = string.Create(CultureInfo.InvariantCulture, $" /Parent {ids[node]} 0 R");
        foreach (WidgetSlot slot in slots)
        {
            writer.Set(slot.Id, $"<< /Type /Annot /Subtype /Widget{self}{WidgetEntries(slot, node, written, pageIds)} >>");
        }
    }

    /// <summary>The field entries: type, partial name, value, flags and the field type's own entries.</summary>
    private string FieldEntries(FormNode node)
    {
        FieldDefinition definition = node.Definition!;
        StringBuilder entries = new();
        entries.Append(definition.Kind switch
        {
            FieldKind.Text => "/FT /Tx",
            FieldKind.ComboBox or FieldKind.ListBox => "/FT /Ch",
            FieldKind.Signature => "/FT /Sig",
            _ => "/FT /Btn",
        });
        entries.Append(" /T ").Append(TextString(node.PartialName));
        if (definition.Tooltip is string tooltip)
        {
            entries.Append(" /TU ").Append(TextString(tooltip));
        }

        int flags = (definition.IsReadOnly ? ReadOnlyFlag : 0) | (definition.IsRequired ? RequiredFlag : 0) | definition.Kind switch
        {
            FieldKind.Text when definition.IsMultiline => MultilineFlag,
            FieldKind.ComboBox => ComboFlag | (definition.IsEditable ? EditFlag : 0),
            FieldKind.RadioButton => RadioFlag | NoToggleToOffFlag,
            _ => 0,
        };
        if (flags != 0)
        {
            entries.Append(CultureInfo.InvariantCulture, $" /Ff {flags}");
        }

        // An empty signature field has no /V (signing adds it) and no /DA: its appearance draws no text.
        if (definition.Kind is FieldKind.Signature)
        {
            return entries.ToString();
        }

        string? value = node.Value;
        if (definition.Kind is FieldKind.CheckBox or FieldKind.RadioButton)
        {
            string state = Name(value ?? Off);
            entries.Append(" /V ").Append(state).Append(" /DV ").Append(state);
            return entries.ToString();
        }

        if (value is not null)
        {
            string text = TextString(value);
            entries.Append(" /V ").Append(text).Append(" /DV ").Append(text);
        }

        if (definition.Kind is FieldKind.ComboBox or FieldKind.ListBox)
        {
            entries.Append(" /Opt [").AppendJoin(' ', definition.Options.Select(TextString)).Append(']');
        }

        FieldWidget first = node.Widgets[0].Widget;
        if (definition.Kind is FieldKind.ListBox && SelectedIndex(definition) is int selected and >= 0)
        {
            int topIndex = TopIndex(first, selected);
            if (topIndex > 0)
            {
                entries.Append(CultureInfo.InvariantCulture, $" /TI {topIndex}");
            }

            entries.Append(CultureInfo.InvariantCulture, $" /I [{selected}]");
        }

        if (definition.MaxLength is int maxLength)
        {
            entries.Append(CultureInfo.InvariantCulture, $" /MaxLen {maxLength}");
        }

        if (definition.Alignment != FieldAlignment.Left)
        {
            entries.Append(CultureInfo.InvariantCulture, $" /Q {(int)definition.Alignment}");
        }

        entries.Append(" /DA ").Append(TextString(FontFor(first).DefaultAppearance(first.FontSize, first.Style.Color)));
        return entries.ToString();
    }

    /// <summary>The widget entries: box, print flag, page, appearance state and normal appearance.</summary>
    private static string WidgetEntries(WidgetSlot slot, FormNode node, Dictionary<string, int> written, IReadOnlyList<int> pageIds)
    {
        FieldWidget widget = slot.Widget;
        StringBuilder entries = new();
        entries.Append(CultureInfo.InvariantCulture, $" /Rect [{Num(widget.Left)} {Num(widget.Bottom)} {Num(widget.Right)} {Num(widget.Top)}] /F 4 /P {pageIds[slot.Page]} 0 R");
        if (node.Definition!.Kind is FieldKind.CheckBox or FieldKind.RadioButton)
        {
            // The border colour (/MK /BC) is the one the appearance draws, for viewers that redraw a button.
            entries.Append(CultureInfo.InvariantCulture, $" /MK << /BC [{widget.Style.Color.Operands}] >>");
            string state = widget.Definition.IsOn ? widget.Definition.ExportValue : Off;
            entries.Append(" /AS ").Append(Name(state)).Append(" /AP << /N <<");
            foreach ((string name, FieldAppearance appearance) in slot.Appearances)
            {
                entries.Append(' ').Append(Name(name)).Append(CultureInfo.InvariantCulture, $" {written[appearance.Key]} 0 R");
            }

            return entries.Append(" >> >>").ToString();
        }

        return entries.Append(CultureInfo.InvariantCulture, $" /AP << /N {written[slot.Appearances[0].Appearance.Key]} 0 R >>").ToString();
    }

    /// <summary>
    /// The appearances of one widget: the normal appearance of a text or choice field, or one per
    /// state (on, then <c>Off</c>) for a button.
    /// </summary>
    private static List<(string State, FieldAppearance Appearance)> Appearances(DocumentResources resources, FieldDefinition field, FieldWidget widget)
    {
        float width = widget.Width;
        float height = widget.Height;
        PdfColor color = widget.Style.Color;
        return field.Kind switch
        {
            FieldKind.Text => [(string.Empty, FormAppearance.Text(resources, widget.Style, widget.FontSize, width, height, field.Value, field.Alignment, field.IsMultiline))],
            FieldKind.ComboBox => [(string.Empty, FormAppearance.Text(resources, widget.Style, widget.FontSize, width, height, field.Value, FieldAlignment.Left, multiline: false))],
            FieldKind.ListBox => [(string.Empty, ListAppearance(resources, field, widget))],
            FieldKind.Signature => [(string.Empty, FormAppearance.Signature(width, height, color))],
            FieldKind.CheckBox => [(widget.Definition.ExportValue, FormAppearance.CheckBox(width, height, color, on: true)), (Off, FormAppearance.CheckBox(width, height, color, on: false))],
            _ => [(widget.Definition.ExportValue, FormAppearance.RadioButton(width, height, color, on: true)), (Off, FormAppearance.RadioButton(width, height, color, on: false))],
        };
    }

    /// <summary>The list box appearance of one widget, scrolled to <see cref="TopIndex"/> with the selected option highlighted.</summary>
    private static FieldAppearance ListAppearance(DocumentResources resources, FieldDefinition field, FieldWidget widget)
    {
        int selected = SelectedIndex(field);
        return FormAppearance.Options(resources, widget.Style, widget.FontSize, widget.Width, widget.Height, field.Options, selected, TopIndex(widget, selected));
    }

    /// <summary>The index of the value among the options (/I), or -1 when there is none.</summary>
    private static int SelectedIndex(FieldDefinition field) => field.Value is string value ? field.Options.ToList().IndexOf(value) : -1;

    /// <summary>The first option a list box widget shows (/TI), so its selected option is visible.</summary>
    private static int TopIndex(FieldWidget widget, int selected) => FormAppearance.TopIndex(widget.Style, widget.FontSize, widget.Height, selected);

    /// <summary>The form font of a widget's primary face, created (named in order of first use) when new.</summary>
    private FormFont FontFor(FieldWidget widget)
    {
        OpenTypeFont face = widget.Style.Fonts.Primary.Font;
        if (!fontsByFace.TryGetValue(face, out FormFont? font))
        {
            font = new FormFont(face, string.Create(CultureInfo.InvariantCulture, $"{FontPrefix}{fonts.Count + 1}"));
            fontsByFace.Add(face, font);
            fonts.Add(font);
        }

        return font;
    }

    /// <summary>One drawn widget: where it is, its appearances and, once numbered, its object number.</summary>
    private sealed class WidgetSlot(int page, FieldWidget widget, List<(string State, FieldAppearance Appearance)> appearances)
    {
        public int Page { get; } = page;

        public FieldWidget Widget { get; } = widget;

        public List<(string State, FieldAppearance Appearance)> Appearances { get; } = appearances;

        public int Id { get; set; }
    }
}
