using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Elements;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using MoretusPDF.Rendering;

namespace MoretusPDF.Tests;

/// <summary>
/// Form field elements: their measured sizes, the widgets they record on each page, the field tree
/// built from their names and the composition errors. Widgets are observed through the final layout
/// pass (<see cref="DocumentRenderer.Layout"/>); errors through the public generation path.
/// </summary>
public sealed class FormFieldLayoutTests
{
    private const float Margin = 20;
    private const float PageWidth = 300;
    private const float PageHeight = 400;
    private const float ContentWidth = PageWidth - (2 * Margin);

    [Fact]
    public void Each_field_fills_its_width_and_is_one_line_of_its_font_tall_and_a_button_is_a_square_of_its_font_size()
    {
        DocumentLayout layout = Lay(c => c.Column(column =>
        {
            column.Item().TextField("single");
            column.Item().TextField("multi").Multiline();
            column.Item().ComboBox("combo", ["A", "B"]);
            column.Item().ListBox("list", ["A", "B"]);
            column.Item().CheckBox("check");
            column.Item().RadioButton("radio", "x");
            column.Item().CheckBox("big").FontSize(20);
            column.Item().SignatureField("sign");
        }));

        float line = LineHeight(12);
        List<FieldWidget> widgets = Assert.Single(layout.Pages).Widgets;
        Assert.Equal(["single", "multi", "combo", "list", "check", "radio", "big", "sign"], widgets.Select(w => w.Definition.Name));
        AssertSize(widgets[0], ContentWidth, line + 4);
        AssertSize(widgets[1], ContentWidth, (3 * line) + 4);
        AssertSize(widgets[2], ContentWidth, line + 4);
        AssertSize(widgets[3], ContentWidth, (4 * line) + 4);
        AssertSize(widgets[4], 12, 12);
        AssertSize(widgets[5], 12, 12);
        AssertSize(widgets[6], 20, 20);

        // A signature field without a height is three lines of its font tall, to hold the signer, date and reason.
        AssertSize(widgets[7], ContentWidth, (3 * line) + 4);
        Assert.All(widgets.Take(6).Append(widgets[7]), w => Assert.Equal(12, w.FontSize));
        Assert.Equal(20, widgets[6].FontSize);

        // In page space (origin bottom-left): the first field starts at the top-left corner of the content area,
        // and each next one starts where the previous one ends.
        Assert.Equal(Margin, widgets[0].Left, 0.001);
        Assert.Equal(PageHeight - Margin, widgets[0].Top, 0.001);
        for (int i = 1; i < widgets.Count; i++)
        {
            Assert.Equal(widgets[i - 1].Bottom, widgets[i].Top, 0.001);
        }
    }

    [Fact]
    public void A_height_or_width_constraint_sets_the_size_of_the_field()
    {
        DocumentLayout layout = Lay(c => c.Column(column =>
        {
            column.Item().Height(30).TextField("tall");
            column.Item().Height(48).ListBox("list", ["EN", "FR", "NL"]);
            column.Item().Width(12).Height(12).CheckBox("small").FontSize(14);
            column.Item().Height(30).CheckBox("square");
            column.Item().Width(100).TextField("narrow");
        }));

        List<FieldWidget> widgets = Assert.Single(layout.Pages).Widgets;
        AssertSize(widgets[0], ContentWidth, 30);
        AssertSize(widgets[1], ContentWidth, 48);
        AssertSize(widgets[2], 12, 12);
        AssertSize(widgets[3], 30, 30);
        AssertSize(widgets[4], 100, LineHeight(12) + 4);
    }

    [Fact]
    public void A_field_takes_its_font_from_the_inherited_text_style_unless_it_sets_its_own()
    {
        DocumentLayout layout = Lay(
            c => c.Column(column =>
            {
                column.Item().TextField("inherited");
                column.Item().TextField("own").FontSize(8).FontColor("#336699");
                column.Item().CheckBox("check");
            }),
            page => page.DefaultTextStyle(x => x.FontSize(20).FontColor("#FF0000")));

        List<FieldWidget> widgets = Assert.Single(layout.Pages).Widgets;
        AssertSize(widgets[0], ContentWidth, LineHeight(20) + 4);
        Assert.Equal(20, widgets[0].FontSize);
        Assert.Equal(PdfColor.Parse("#FF0000"), widgets[0].Style.Color);
        AssertSize(widgets[1], ContentWidth, LineHeight(8) + 4);
        Assert.Equal(8, widgets[1].FontSize);
        Assert.Equal(PdfColor.Parse("#336699"), widgets[1].Style.Color);
        AssertSize(widgets[2], 20, 20);
    }

    [Fact]
    public void A_field_in_a_repeated_header_has_one_widget_per_page_under_one_field()
    {
        IDocument document = Build(
            c => c.Column(column =>
            {
                for (int i = 0; i < 60; i++)
                {
                    column.Item().Text($"Row {i}");
                }
            }),
            page =>
            {
                page.Header().Height(20).TextField("form.title").Value("Header");
                page.Footer().Text(text => text.TotalPages());
            });

        DocumentLayout layout = DocumentRenderer.Layout(document);
        Assert.True(layout.Pages.Count >= 3);
        Assert.All(layout.Pages, page => Assert.Equal("form.title", Assert.Single(page.Widgets).Definition.Name));

        FormNode root = Assert.Single(layout.Forms.Roots);
        Assert.Equal("form", root.PartialName);
        Assert.False(root.IsTerminal);
        FormNode title = Assert.Single(layout.Forms.Fields);
        Assert.Same(title, Assert.Single(root.Kids));
        Assert.Equal("form.title", title.FullName);
        Assert.Equal("Header", title.Value);
        Assert.Equal(Enumerable.Range(0, layout.Pages.Count), title.Widgets.Select(w => w.PageIndex));

        Assets.Save("form-field-layout-header.pdf", document.GeneratePdf());
    }

    [Fact]
    public void Dotted_names_build_the_field_tree_in_drawing_order()
    {
        DocumentLayout layout = Lay(c => c.Column(column =>
        {
            column.Item().TextField("applicant.name").Value("Jane Doe");
            column.Item().CheckBox("consent").Checked();
            column.Item().TextField("applicant.address.street");
            column.Item().TextField("applicant.address.city");
        }));

        FormRegistry forms = layout.Forms;
        Assert.False(forms.IsEmpty);
        Assert.Equal(["applicant", "consent"], forms.Roots.Select(r => r.PartialName));
        FormNode applicant = forms.Roots[0];
        Assert.Equal(["name", "address"], applicant.Kids.Select(k => k.PartialName));
        Assert.Equal(["street", "city"], applicant.Kids[1].Kids.Select(k => k.PartialName));
        Assert.Equal("applicant.address.city", applicant.Kids[1].Kids[1].FullName);
        Assert.Equal(["applicant.name", "consent", "applicant.address.street", "applicant.address.city"], forms.Fields.Select(f => f.FullName));
        Assert.Equal("Jane Doe", forms.Field("applicant.name").Value);
        Assert.Equal("Yes", forms.Field("consent").Value);
        Assert.Null(forms.Field("applicant.address.city").Value);
    }

    [Fact]
    public void Radio_buttons_with_one_name_form_one_group_with_a_widget_per_button()
    {
        DocumentLayout layout = Lay(c => c.Row(row =>
        {
            row.ConstantItem(12).Height(12).RadioButton("plan", "basic");
            row.ConstantItem(12).Height(12).RadioButton("plan", "premium").Selected();
            row.ConstantItem(12).Height(12).RadioButton("plan", "gold");
            row.ConstantItem(12).Height(12).CheckBox("same").ExportValue("On");
            row.ConstantItem(12).Height(12).CheckBox("same").ExportValue("On");
        }));

        FormNode plan = layout.Forms.Field("plan");
        Assert.Equal(["basic", "premium", "gold"], plan.Widgets.Select(w => w.Widget.Definition.ExportValue));
        Assert.Equal("premium", plan.Value);
        FormNode same = layout.Forms.Field("same");
        Assert.Equal(2, same.Widgets.Count);
        Assert.Null(same.Value);
        Assert.Equal(2, layout.Forms.Fields.Count);
    }

    [Fact]
    public void An_editable_combo_box_accepts_a_value_that_is_not_an_option()
    {
        DocumentLayout layout = Lay(c => c.ComboBox("country", ["Belgium", "France"]).Editable().Value("Luxembourg"));

        Assert.Equal("Luxembourg", layout.Forms.Field("country").Value);
    }

    [Fact]
    public void A_document_without_fields_has_an_empty_form()
    {
        DocumentLayout layout = Lay(c => c.Text("No fields"));

        Assert.True(layout.Forms.IsEmpty);
        Assert.Empty(layout.Forms.Fields);
        Assert.Empty(Assert.Single(layout.Pages).Widgets);
    }

    [Theory]
    [InlineData("empty name", "must not be empty")]
    [InlineData("blank name", "must not be empty")]
    [InlineData("double dot", "'a..b' has an empty partial name")]
    [InlineData("leading dot", "'.a' has an empty partial name")]
    [InlineData("trailing dot", "'a.' has an empty partial name")]
    [InlineData("field then parent", "'a' is used both as a field and as the parent of 'a.b'")]
    [InlineData("parent then field", "'a' is used both as a field and as the parent of 'a.b'")]
    [InlineData("other type", "'x' is drawn both as a text field and as a check box")]
    [InlineData("other value", "'x' is drawn twice with different settings")]
    [InlineData("other flags", "'x' is drawn twice with different settings")]
    [InlineData("other button state", "'x' is drawn twice with different settings")]
    [InlineData("duplicate export value", "Radio group 'plan' has two buttons with the export value 'basic'")]
    [InlineData("two selected", "Radio group 'plan' has more than one selected button ('basic' and 'premium')")]
    [InlineData("combo value not an option", "'country' has the value 'Spain', which is not one of its options")]
    [InlineData("list value not an option", "'language' has the value 'DE', which is not one of its options")]
    [InlineData("value longer than MaxLength", "'code' has a value of 6 characters, more than its MaxLength of 3")]
    [InlineData("MaxLength below 1", "'code' has MaxLength 0")]
    public void A_composition_error_throws_naming_the_field(string error, string message)
    {
        Action<IContainer> content = error switch
        {
            "empty name" => c => c.TextField(string.Empty),
            "blank name" => c => c.TextField("  "),
            "double dot" => c => c.TextField("a..b"),
            "leading dot" => c => c.TextField(".a"),
            "trailing dot" => c => c.TextField("a."),
            "field then parent" => c => c.Column(column =>
            {
                column.Item().TextField("a");
                column.Item().TextField("a.b");
            }),
            "parent then field" => c => c.Column(column =>
            {
                column.Item().TextField("a.b");
                column.Item().TextField("a");
            }),
            "other type" => c => c.Column(column =>
            {
                column.Item().TextField("x");
                column.Item().CheckBox("x");
            }),
            "other value" => c => c.Column(column =>
            {
                column.Item().TextField("x").Value("1");
                column.Item().TextField("x").Value("2");
            }),
            "other flags" => c => c.Column(column =>
            {
                column.Item().TextField("x");
                column.Item().TextField("x").ReadOnly();
            }),
            "other button state" => c => c.Column(column =>
            {
                column.Item().CheckBox("x").Checked();
                column.Item().CheckBox("x");
            }),
            "duplicate export value" => c => c.Column(column =>
            {
                column.Item().RadioButton("plan", "basic");
                column.Item().RadioButton("plan", "basic");
            }),
            "two selected" => c => c.Column(column =>
            {
                column.Item().RadioButton("plan", "basic").Selected();
                column.Item().RadioButton("plan", "premium").Selected();
            }),
            "combo value not an option" => c => c.ComboBox("country", ["Belgium", "France"]).Value("Spain"),
            "list value not an option" => c => c.ListBox("language", ["EN", "FR", "NL"]).Value("DE"),
            "value longer than MaxLength" => c => c.TextField("code").Value("ABCDEF").MaxLength(3),
            "MaxLength below 1" => c => c.TextField("code").MaxLength(0),
            _ => throw new ArgumentOutOfRangeException(nameof(error)),
        };

        DocumentComposeException exception = Assert.Throws<DocumentComposeException>(() => Build(content).GeneratePdf());
        Assert.Contains(message, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("rotate 15")]
    [InlineData("rotate left")]
    [InlineData("rotate right")]
    [InlineData("flip horizontal")]
    [InlineData("flip vertical")]
    [InlineData("scale horizontal")]
    [InlineData("scale vertical")]
    public void A_rotated_flipped_or_unevenly_scaled_field_is_refused(string transform)
    {
        Func<IContainer, IContainer> modifier = transform switch
        {
            "rotate 15" => c => c.Rotate(15),
            "rotate left" => c => c.RotateLeft(),
            "rotate right" => c => c.RotateRight(),
            "flip horizontal" => c => c.FlipHorizontal(),
            "flip vertical" => c => c.FlipVertical(),
            "scale horizontal" => c => c.ScaleHorizontal(2),
            "scale vertical" => c => c.ScaleVertical(0.5f),
            _ => throw new ArgumentOutOfRangeException(nameof(transform)),
        };

        DocumentDrawingException exception = Assert.Throws<DocumentDrawingException>(() =>
            Build(c => modifier(c.Width(100).Height(30)).TextField("turned")).GeneratePdf());
        Assert.Contains("'turned'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_uniform_scale_scales_the_box_and_the_font_size()
    {
        IDocument document = Build(c => c.Column(column =>
        {
            column.Item().Width(100).Scale(2).TextField("scaled");
            column.Item().Width(100).Height(15).ScaleToFit().Width(200).TextField("fitted");
        }));

        List<FieldWidget> widgets = Assert.Single(DocumentRenderer.Layout(document).Pages).Widgets;
        float line = LineHeight(12);
        AssertSize(widgets[0], 100, 2 * (line + 4));
        Assert.Equal(24, widgets[0].FontSize, 0.001);

        // ScaleToFit shrinks the 200 pt wide field into 100 pt: a scale of 1/2 to within its numerical search.
        Assert.Equal(100, widgets[1].Width, 0.1);
        Assert.Equal(6, widgets[1].FontSize, 0.05);
        Assets.Save("form-field-layout-scaled.pdf", document.GeneratePdf());
    }

    [Fact]
    public void A_document_with_fields_is_still_a_valid_pdf_and_generation_is_deterministic()
    {
        IDocument document = Build(c => c.Column(column =>
        {
            column.Item().Height(20).TextField("applicant.name").Value("Jane Doe").MaxLength(60).Required();
            column.Item().Height(60).TextField("applicant.address").Multiline().FontSize(10);
            column.Item().Width(12).Height(12).CheckBox("consent").Checked();
            column.Item().Row(row =>
            {
                row.ConstantItem(12).Height(12).RadioButton("plan", "basic").Selected();
                row.ConstantItem(12).Height(12).RadioButton("plan", "premium");
            });
            column.Item().Height(20).ComboBox("country", ["Belgium", "France", "Netherlands"]).Value("Belgium");
            column.Item().Height(48).ListBox("language", ["EN", "FR", "NL"]).Value("FR").ReadOnly().Tooltip("Language");
        }));

        byte[] pdf = document.GeneratePdf();
        Assets.Save("form-field-layout-all.pdf", pdf);
        Assert.Equal(pdf, document.GeneratePdf());
    }

    private static Document Build(Action<IContainer> content, Action<PageDescriptor>? page = null) =>
        Document.Create(container => container.Page(p =>
        {
            p.Size(PageWidth, PageHeight);
            p.Margin(Margin);
            page?.Invoke(p);
            p.Content().Element(content);
        }))
        .WithMetadata(new DocumentMetadata { TimeProvider = new FixedClock(Typography.Now) });

    private static DocumentLayout Lay(Action<IContainer> content, Action<PageDescriptor>? page = null) =>
        DocumentRenderer.Layout(Build(content, page));

    private static float LineHeight(float size) => ResolvedStyle.From(TextStyle.Default with { Size = size }, url: null).LineHeight;

    private static void AssertSize(FieldWidget widget, float width, float height)
    {
        Assert.Equal(width, widget.Width, 0.001);
        Assert.Equal(height, widget.Height, 0.001);
    }
}
