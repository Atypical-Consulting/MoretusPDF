using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.AcroForms;
using UglyToad.PdfPig.AcroForms.Fields;

namespace MoretusPDF.Tests;

/// <summary>Check boxes, radio groups, combo and list boxes (#84 task 3): values, states, flags, appearances and widget order.</summary>
public sealed partial class FormFieldButtonTests
{
    private const string Url = "https://example.com/";

    [Fact]
    public void A_checked_box_has_its_export_value_as_value_and_state_and_draws_a_vector_check_mark()
    {
        byte[] pdf = Build(c => c.Column(column =>
        {
            column.Item().Width(14).Height(14).CheckBox("consent").Checked();
            column.Item().Width(14).Height(14).CheckBox("agreed").ExportValue("Agreed").Checked();
            column.Item().Width(14).Height(14).CheckBox("newsletter");
        }));
        Assets.Save("form-field-button-check-boxes.pdf", pdf);
        Dictionary<int, string> objects = Typography.Objects(pdf);

        string consent = FormFieldOutputTests.Field(pdf, "consent");
        Assert.Contains("/FT /Btn", consent, StringComparison.Ordinal);
        Assert.Contains("/V /Yes", consent, StringComparison.Ordinal);
        Assert.Contains("/AS /Yes", consent, StringComparison.Ordinal);
        Assert.Matches(BorderColour(), consent);
        Assert.DoesNotContain("/Ff", consent, StringComparison.Ordinal);

        Assert.Contains("/V /Agreed", FormFieldOutputTests.Field(pdf, "agreed"), StringComparison.Ordinal);
        Assert.Contains("/AS /Agreed", FormFieldOutputTests.Field(pdf, "agreed"), StringComparison.Ordinal);

        string newsletter = FormFieldOutputTests.Field(pdf, "newsletter");
        Assert.Contains("/V /Off", newsletter, StringComparison.Ordinal);
        Assert.Contains("/AS /Off", newsletter, StringComparison.Ordinal);

        string on = Content(pdf, StateReference(consent, "Yes"));
        string off = Content(pdf, StateReference(consent, "Off"));
        Assert.Contains(" re\n", off, StringComparison.Ordinal);
        Assert.Contains("\nS\n", off, StringComparison.Ordinal);
        Assert.StartsWith(off.TrimEnd(), on, StringComparison.Ordinal);
        Assert.Contains(" l\n", on[off.TrimEnd().Length..], StringComparison.Ordinal);
        foreach (string stream in new[] { on, off })
        {
            Assert.DoesNotContain("Tf", stream, StringComparison.Ordinal);
            Assert.DoesNotContain("BT", stream, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("ZapfDingbats", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
        Assert.Contains("/Subtype /Form", objects[StateReference(consent, "Yes")], StringComparison.Ordinal);

        using PdfDocument document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false });
        Assert.True(document.TryGetForm(out AcroForm form));
        Dictionary<string, AcroFieldBase> fields = FormFieldOutputTests.Named(form.Fields, string.Empty).ToDictionary(f => f.Name, f => f.Field);
        Assert.True(Assert.IsType<AcroCheckboxField>(fields["consent"]).IsChecked);
        Assert.True(Assert.IsType<AcroCheckboxField>(fields["agreed"]).IsChecked);
        Assert.False(Assert.IsType<AcroCheckboxField>(fields["newsletter"]).IsChecked);
    }

    [Fact]
    public void A_radio_group_has_one_widget_per_button_and_its_value_on_the_group()
    {
        byte[] pdf = Build(c => c.Row(row =>
        {
            row.ConstantItem(16).Height(16).RadioButton("plan", "basic");
            row.ConstantItem(16).Height(16).RadioButton("plan", "premium").Selected();
            row.ConstantItem(16).Height(16).RadioButton("plan", "gold");
        }));
        Assets.Save("form-field-button-radio.pdf", pdf);
        Dictionary<int, string> objects = Typography.Objects(pdf);

        string group = FormFieldOutputTests.Field(pdf, "plan");
        Assert.Contains("/FT /Btn", group, StringComparison.Ordinal);
        Assert.Contains("/V /premium", group, StringComparison.Ordinal);
        Assert.Contains("/Ff 49152", group, StringComparison.Ordinal);
        Assert.DoesNotContain("/AS", group, StringComparison.Ordinal);

        int[] kids = References(KidsArray().Match(group).Groups[1].Value);
        Assert.Equal(3, kids.Length);
        string[] exports = ["basic", "premium", "gold"];
        for (int i = 0; i < kids.Length; i++)
        {
            string widget = objects[kids[i]];
            Assert.Contains("/Subtype /Widget", widget, StringComparison.Ordinal);
            Assert.DoesNotContain("/V ", widget, StringComparison.Ordinal);
            Assert.Contains($"/AS /{(i == 1 ? exports[i] : "Off")}", widget, StringComparison.Ordinal);
            Assert.Matches(BorderColour(), widget);

            string on = Content(pdf, StateReference(widget, exports[i]));
            string off = Content(pdf, StateReference(widget, "Off"));
            Assert.Contains(" c\n", off, StringComparison.Ordinal);
            Assert.Contains("\nS\n", off, StringComparison.Ordinal);
            Assert.StartsWith(off.TrimEnd(), on, StringComparison.Ordinal);
            Assert.Contains("\nf\n", on[off.TrimEnd().Length..], StringComparison.Ordinal);
            Assert.DoesNotContain("Tf", on, StringComparison.Ordinal);
        }

        using PdfDocument document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false });
        Assert.True(document.TryGetForm(out AcroForm form));
        AcroRadioButtonsField radio = Assert.IsType<AcroRadioButtonsField>(Assert.Single(form.Fields));
        Assert.True(radio.Flags.HasFlag(AcroButtonFieldFlags.Radio));
        Assert.True(radio.Flags.HasFlag(AcroButtonFieldFlags.NoToggleToOff));
        Assert.Equal(3, radio.Children.Count);
    }

    [Fact]
    public void A_radio_group_without_a_selection_is_off_on_the_group_and_every_widget()
    {
        byte[] pdf = Build(c => c.Row(row =>
        {
            row.ConstantItem(16).Height(16).RadioButton("size", "s");
            row.ConstantItem(16).Height(16).RadioButton("size", "m");
        }));
        Assets.Save("form-field-button-radio-off.pdf", pdf);

        string group = FormFieldOutputTests.Field(pdf, "size");
        Assert.Contains("/V /Off", group, StringComparison.Ordinal);
        Dictionary<int, string> objects = Typography.Objects(pdf);
        Assert.All(References(KidsArray().Match(group).Groups[1].Value), kid => Assert.Contains("/AS /Off", objects[kid], StringComparison.Ordinal));
    }

    [Fact]
    public void Combo_and_list_boxes_write_their_flags_options_and_selected_index()
    {
        byte[] pdf = Build(c => c.Column(column =>
        {
            column.Item().ComboBox("country", ["Belgium", "France", "Netherlands"]).Value("France");
            column.Item().ComboBox("city", ["Antwerp"]).Editable().Value("Ghent");
            column.Item().ListBox("language", ["EN", "FR", "NL"]).Value("FR");
            column.Item().ListBox("empty", ["EN", "FR"]);
        }));
        Assets.Save("form-field-button-choices.pdf", pdf);

        string country = FormFieldOutputTests.Field(pdf, "country");
        Assert.Contains("/FT /Ch", country, StringComparison.Ordinal);
        Assert.Contains("/Ff 131072", country, StringComparison.Ordinal);
        Assert.Contains("/Opt [(Belgium) (France) (Netherlands)]", country, StringComparison.Ordinal);
        Assert.Contains("/V (France)", country, StringComparison.Ordinal);
        Assert.DoesNotContain("/I ", country, StringComparison.Ordinal);

        Assert.Contains("/Ff 393216", FormFieldOutputTests.Field(pdf, "city"), StringComparison.Ordinal);

        string language = FormFieldOutputTests.Field(pdf, "language");
        Assert.Contains("/FT /Ch", language, StringComparison.Ordinal);
        Assert.DoesNotContain("/Ff", language, StringComparison.Ordinal);
        Assert.Contains("/Opt [(EN) (FR) (NL)]", language, StringComparison.Ordinal);
        Assert.Contains("/V (FR)", language, StringComparison.Ordinal);
        Assert.Contains("/I [1]", language, StringComparison.Ordinal);
        Assert.DoesNotContain("/TI", language, StringComparison.Ordinal);

        string empty = FormFieldOutputTests.Field(pdf, "empty");
        Assert.DoesNotContain("/I ", empty, StringComparison.Ordinal);
        Assert.DoesNotContain("/V ", empty, StringComparison.Ordinal);
    }

    [Fact]
    public void A_list_box_highlights_its_selected_option_only()
    {
        byte[] pdf = Build(c => c.Column(column =>
        {
            column.Item().ListBox("language", ["EN", "FR", "NL"]).Value("FR");
            column.Item().ListBox("empty", ["EN", "FR"]);
        }));
        Assets.Save("form-field-button-list-highlight.pdf", pdf);

        Assert.Equal("ENFRNL", FormFieldOutputTests.AppearanceText(pdf, "language"));
        string selected = Content(pdf, FormFieldOutputTests.Reference(FormFieldOutputTests.Field(pdf, "language"), "N"));
        string empty = Content(pdf, FormFieldOutputTests.Reference(FormFieldOutputTests.Field(pdf, "empty"), "N"));
        Assert.Single(Fill().Matches(selected));
        Assert.Empty(Fill().Matches(empty));
        // The bar is drawn after the first option and before the second (the selected one), so the text stays on top.
        Assert.Matches(Fill(), selected.Split("BT ")[1]);
    }

    [Fact]
    public void A_list_box_scrolls_so_its_selected_option_is_visible()
    {
        byte[] pdf = Build(c => c.Height(30).ListBox("letter", ["A", "B", "C", "D", "E", "F"]).Value("E").FontSize(10));
        Assets.Save("form-field-button-list-scroll.pdf", pdf);

        string letter = FormFieldOutputTests.Field(pdf, "letter");
        Assert.Contains("/I [4]", letter, StringComparison.Ordinal);
        Assert.Contains("/TI 3", letter, StringComparison.Ordinal);
        Assert.Equal("DE", FormFieldOutputTests.AppearanceText(pdf, "letter"));
    }

    [Fact]
    public void Read_only_and_required_flags_read_back_in_PdfPig_for_every_button_and_choice_field()
    {
        byte[] pdf = Build(c => c.Column(column =>
        {
            column.Item().Width(14).Height(14).CheckBox("locked").Checked().ReadOnly();
            column.Item().Width(14).Height(14).CheckBox("mandatory").Required();
            column.Item().Row(row =>
            {
                row.ConstantItem(14).Height(14).RadioButton("plan", "a").ReadOnly().Required();
                row.ConstantItem(14).Height(14).RadioButton("plan", "b").ReadOnly().Required().Selected();
            });
            column.Item().ComboBox("country", ["Belgium", "France"]).Value("Belgium").Required();
            column.Item().ListBox("language", ["EN", "FR"]).Value("EN").ReadOnly().Required();
        }));
        Assets.Save("form-field-button-flags.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false });
        Assert.True(document.TryGetForm(out AcroForm form));
        Dictionary<string, AcroFieldBase> fields = FormFieldOutputTests.Named(form.Fields, string.Empty).ToDictionary(f => f.Name, f => f.Field);

        AcroCheckboxField locked = Assert.IsType<AcroCheckboxField>(fields["locked"]);
        Assert.True(locked.Flags.HasFlag(AcroButtonFieldFlags.ReadOnly));
        Assert.False(locked.Flags.HasFlag(AcroButtonFieldFlags.Required));
        AcroCheckboxField mandatory = Assert.IsType<AcroCheckboxField>(fields["mandatory"]);
        Assert.True(mandatory.Flags.HasFlag(AcroButtonFieldFlags.Required));
        Assert.False(mandatory.Flags.HasFlag(AcroButtonFieldFlags.ReadOnly));

        AcroRadioButtonsField plan = Assert.IsType<AcroRadioButtonsField>(fields["plan"]);
        Assert.True(plan.Flags.HasFlag(AcroButtonFieldFlags.ReadOnly));
        Assert.True(plan.Flags.HasFlag(AcroButtonFieldFlags.Required));
        Assert.True(plan.Flags.HasFlag(AcroButtonFieldFlags.Radio));

        AcroComboBoxField country = Assert.IsType<AcroComboBoxField>(fields["country"]);
        Assert.True(country.Flags.HasFlag(AcroChoiceFieldFlags.Required));
        Assert.False(country.Flags.HasFlag(AcroChoiceFieldFlags.ReadOnly));
        AcroListBoxField language = Assert.IsType<AcroListBoxField>(fields["language"]);
        Assert.True(language.Flags.HasFlag(AcroChoiceFieldFlags.Required));
        Assert.True(language.Flags.HasFlag(AcroChoiceFieldFlags.ReadOnly));
    }

    [Fact]
    public void Widgets_appear_in_Annots_in_layout_order_across_a_row_a_column_and_a_table()
    {
        byte[] pdf = Build(c => c.Column(column =>
        {
            column.Item().Hyperlink(Url).Text("link");
            column.Item().TextField("first");
            column.Item().Row(row =>
            {
                row.RelativeItem().TextField("left");
                row.ConstantItem(14).Height(14).RadioButton("pick", "x");
                row.RelativeItem().ComboBox("right", ["a", "b"]);
            });
            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                });
                table.Cell().Width(14).Height(14).CheckBox("cell1");
                table.Cell().TextField("cell2");
                table.Cell().Width(14).Height(14).RadioButton("pick", "y");
                table.Cell().ListBox("cell4", ["p", "q"]);
            });
            column.Item().TextField("last");
        }));
        Assets.Save("form-field-button-order.pdf", pdf);
        Dictionary<int, string> objects = Typography.Objects(pdf);

        string page = objects.Values.Single(o => o.Contains("/Type /Page ", StringComparison.Ordinal));
        int[] annots = References(AnnotsArray().Match(page).Groups[1].Value);
        Assert.Equal(
            ["link", "first", "left", "pick=x", "right", "cell1", "cell2", "pick=y", "cell4", "last"],
            annots.Select(id => Label(objects[id])));
    }

    private static string Label(string annotation)
    {
        if (annotation.Contains("/Subtype /Link", StringComparison.Ordinal))
        {
            return "link";
        }

        Match name = PartialName().Match(annotation);
        return name.Success ? name.Groups[1].Value : $"pick={OnState().Match(annotation).Groups[1].Value}";
    }

    private static byte[] Build(Action<IContainer> content) => Document.Create(container => container.Page(p =>
        {
            p.Size(300, 400);
            p.Margin(20);
            p.Content().Element(content);
        }))
        .WithMetadata(new DocumentMetadata { TimeProvider = new FixedClock(Typography.Now) })
        .GeneratePdf();

    private static int StateReference(string widget, string state) =>
        int.Parse(Regex.Match(widget, $@"/N <<[^>]*/{state} (\d+) 0 R").Groups[1].Value, CultureInfo.InvariantCulture);

    private static string Content(byte[] pdf, int stream) => Encoding.ASCII.GetString(Typography.Stream(pdf, stream));

    private static int[] References(string list) =>
        [.. list.Split(" 0 R", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(s => int.Parse(s, CultureInfo.InvariantCulture))];

    [GeneratedRegex(@"/MK << /BC \[[\d. ]+\] >>")]
    private static partial Regex BorderColour();

    [GeneratedRegex(@"/Kids \[([^\]]*)\]")]
    private static partial Regex KidsArray();

    [GeneratedRegex(@"/Annots \[([^\]]*)\]")]
    private static partial Regex AnnotsArray();

    [GeneratedRegex(@" re f\b")]
    private static partial Regex Fill();

    [GeneratedRegex(@"/T \(([^)]*)\)")]
    private static partial Regex PartialName();

    [GeneratedRegex(@"/N << /(\w+) ")]
    private static partial Regex OnState();
}
