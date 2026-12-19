using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.AcroForms;
using UglyToad.PdfPig.AcroForms.Fields;

namespace MoretusPDF.Tests;

/// <summary>
/// The AcroForm written for form fields: the field tree read back by PdfPig in strict mode, the
/// widget annotations and their appearance streams, the form font named by <c>/DA</c> and
/// <c>/DR</c>, and byte determinism. Every file goes through <see cref="Assets.Save"/> (qpdf).
/// </summary>
public sealed partial class FormFieldOutputTests
{
    private const string Url = "https://example.com/";

    [Fact]
    public void A_generated_form_reads_back_in_PdfPig_strict_with_its_names_types_values_and_flags()
    {
        byte[] pdf = Form().GeneratePdf();
        Assets.Save("form-field-output-all.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false });
        Assert.True(document.TryGetForm(out AcroForm form));
        Assert.False(form.NeedAppearances);
        Dictionary<string, AcroFieldBase> fields = Named(form.Fields, string.Empty).ToDictionary(f => f.Name, f => f.Field);
        Assert.Equal(
            ["applicant.name", "applicant.address", "reference", "country", "city", "language", "consent", "plan"],
            fields.Keys);

        AcroTextField name = Assert.IsType<AcroTextField>(fields["applicant.name"]);
        Assert.Equal("Jane Doe", name.Value);
        Assert.Equal(60, name.MaxLength);
        Assert.True(name.Flags.HasFlag(AcroTextFieldFlags.Required));
        Assert.False(name.Flags.HasFlag(AcroTextFieldFlags.ReadOnly));
        Assert.False(name.IsMultiline);
        Assert.Equal("Full name", name.Information.AlternateName);

        AcroTextField address = Assert.IsType<AcroTextField>(fields["applicant.address"]);
        Assert.True(address.IsMultiline);
        Assert.Equal("Line one\nLine two", address.Value);

        AcroTextField reference = Assert.IsType<AcroTextField>(fields["reference"]);
        Assert.Equal("REF-42", reference.Value);
        Assert.True(reference.Flags.HasFlag(AcroTextFieldFlags.ReadOnly));

        AcroComboBoxField country = Assert.IsType<AcroComboBoxField>(fields["country"]);
        Assert.Equal(["Belgium", "France", "Netherlands"], country.Options.Select(o => o.Name));
        Assert.Equal(["France"], country.SelectedOptions);
        Assert.False(country.Flags.HasFlag(AcroChoiceFieldFlags.Edit));

        AcroComboBoxField city = Assert.IsType<AcroComboBoxField>(fields["city"]);
        Assert.True(city.Flags.HasFlag(AcroChoiceFieldFlags.Edit));
        Assert.Equal(["Ghent"], city.SelectedOptions);

        AcroListBoxField language = Assert.IsType<AcroListBoxField>(fields["language"]);
        Assert.Equal(["EN", "FR", "NL"], language.Options.Select(o => o.Name));
        Assert.Equal(["FR"], language.SelectedOptions);
        Assert.True(language.Flags.HasFlag(AcroChoiceFieldFlags.ReadOnly));
        Assert.False(language.Flags.HasFlag(AcroChoiceFieldFlags.Combo));

        AcroCheckboxField consent = Assert.IsType<AcroCheckboxField>(fields["consent"]);
        Assert.True(consent.IsChecked);

        Assert.Equal(AcroFieldType.RadioButtons, fields["plan"].FieldType);
        Assert.Equal("/premium", Raw(pdf, "plan", "V"));
    }

    [Fact]
    public void Every_text_and_choice_field_names_a_form_font_present_in_the_AcroForm_resources()
    {
        byte[] pdf = Form().GeneratePdf();
        Dictionary<int, string> objects = Typography.Objects(pdf);

        string acroForm = AcroFormDictionary(pdf);
        Assert.DoesNotContain("NeedAppearances", acroForm, StringComparison.Ordinal);
        Match dr = DrFonts().Match(acroForm);
        Assert.True(dr.Success, acroForm);
        HashSet<string> declared = [.. FontEntry().Matches(dr.Groups[1].Value).Select(m => m.Groups[1].Value)];
        Assert.NotEmpty(declared);
        Assert.Matches(DefaultAppearance(), acroForm);
        Assert.Contains(DefaultAppearance().Match(acroForm).Groups[1].Value, declared);

        List<string> textAndChoice = [.. objects.Values.Where(o => o.Contains("/FT /Tx", StringComparison.Ordinal) || o.Contains("/FT /Ch", StringComparison.Ordinal))];
        Assert.Equal(6, textAndChoice.Count);
        foreach (string field in textAndChoice)
        {
            Match da = DefaultAppearance().Match(field);
            Assert.True(da.Success, field);
            Assert.Contains(da.Groups[1].Value, declared);
        }

        Assert.Contains(textAndChoice, f => f.Contains("/DA (/FormF1 10 Tf 0 0 0 rg)", StringComparison.Ordinal));
    }

    [Fact]
    public void The_form_font_is_a_simple_WinAnsi_TrueType_font_with_widths_and_a_windows_unicode_cmap()
    {
        byte[] pdf = Form().GeneratePdf();
        Dictionary<int, string> objects = Typography.Objects(pdf);
        string font = FormFontDictionary(pdf);

        Assert.Contains("/Subtype /TrueType", font, StringComparison.Ordinal);
        Assert.Contains("/Encoding /WinAnsiEncoding", font, StringComparison.Ordinal);
        Assert.Contains("/FirstChar 32 /LastChar 255", font, StringComparison.Ordinal);
        Match widths = WidthsArray().Match(font);
        Assert.True(widths.Success, font);
        string[] values = widths.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(224, values.Length);
        Assert.True(double.Parse(values['A' - 32], CultureInfo.InvariantCulture) > 0);

        string descriptor = objects[Reference(font, "FontDescriptor")];
        Assert.Matches(SubsetName(), font);
        Assert.Contains("/Flags 32", descriptor, StringComparison.Ordinal);
        byte[] program = Typography.Stream(pdf, Reference(descriptor, "FontFile2"));
        Dictionary<int, ushort> cmap = WindowsUnicodeCmap(program);
        foreach (char c in "AZaz09 é€’")
        {
            Assert.True(cmap.TryGetValue(c, out ushort glyph) && glyph != 0, $"U+{(int)c:X4} is not mapped by the (3,1) cmap");
        }
    }

    [Fact]
    public void The_form_font_of_a_CFF_face_embeds_the_whole_OpenType_program()
    {
        byte[] pdf = Build(c => c.DefaultTextStyle(s => s.FontFamily("Source Sans 3")).TextField("name").Value("Jane"));
        Assets.Save("form-field-output-cff.pdf", pdf);
        Dictionary<int, string> objects = Typography.Objects(pdf);
        string font = FormFontDictionary(pdf);

        Assert.Contains("/BaseFont /SourceSans3-Regular", font, StringComparison.Ordinal);
        string descriptor = objects[Reference(font, "FontDescriptor")];
        string program = objects[Reference(descriptor, "FontFile3")];
        Assert.Contains("/Subtype /OpenType", program, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_text_and_choice_value_is_drawn_in_its_widget_appearance_stream()
    {
        byte[] pdf = Form().GeneratePdf();

        Assert.Equal("Jane Doe", AppearanceText(pdf, "name"));
        Assert.Equal("Line oneLine two", AppearanceText(pdf, "address"));
        Assert.Equal("REF-42", AppearanceText(pdf, "reference"));
        Assert.Equal("France", AppearanceText(pdf, "country"));
        Assert.Equal("Ghent", AppearanceText(pdf, "city"));
        Assert.Contains("FR", AppearanceText(pdf, "language"), StringComparison.Ordinal);

        string stream = Encoding.ASCII.GetString(Typography.Stream(pdf, Reference(Field(pdf, "name"), "N")));
        Assert.StartsWith("/Tx BMC\nq\n", stream, StringComparison.Ordinal);
        Assert.EndsWith("Q\nEMC\n", stream, StringComparison.Ordinal);
    }

    [Fact]
    public void A_right_aligned_value_ends_near_the_right_edge_and_a_single_line_is_vertically_centred()
    {
        byte[] pdf = Build(c => c.Column(column =>
        {
            column.Item().Height(30).TextField("left").Value("Value");
            column.Item().Height(30).TextField("right").Value("Value").AlignRight();
        }));

        (double leftX, double leftBaseline) = TextOrigin(pdf, "left");
        (double rightX, double rightBaseline) = TextOrigin(pdf, "right");
        Assert.Equal(2, leftX, 0.01);
        Assert.True(rightX > 200, $"right-aligned text starts at {rightX}");
        Assert.Equal(leftBaseline, rightBaseline, 0.01);
        Assert.True(leftBaseline is > 10 and < 22, $"baseline at {leftBaseline} in a 30 pt field");
    }

    [Fact]
    public void Every_widget_prints_and_has_only_a_normal_appearance_with_a_form_bounding_box()
    {
        byte[] pdf = Form().GeneratePdf();
        Dictionary<int, string> objects = Typography.Objects(pdf);
        List<string> widgets = [.. objects.Values.Where(o => o.Contains("/Subtype /Widget", StringComparison.Ordinal))];

        Assert.Equal(9, widgets.Count);
        foreach (string widget in widgets)
        {
            Assert.Contains("/F 4", widget, StringComparison.Ordinal);
            Match ap = AppearanceEntry().Match(widget);
            Assert.True(ap.Success, widget);
            Assert.StartsWith("/N", ap.Groups[1].Value.Trim(), StringComparison.Ordinal);
            Assert.DoesNotContain("/D ", ap.Groups[1].Value, StringComparison.Ordinal);
            Assert.DoesNotContain("/R ", ap.Groups[1].Value, StringComparison.Ordinal);
            Assert.DoesNotContain("/A <<", widget, StringComparison.Ordinal);
            Assert.DoesNotContain("/AA", widget, StringComparison.Ordinal);
        }

        string appearance = objects[Reference(Field(pdf, "name"), "N")];
        Assert.Contains("/Subtype /Form", appearance, StringComparison.Ordinal);
        Assert.Matches(BoundingBox(), appearance);
        Assert.Contains($"/Resources {Reference(objects.Values.First(o => o.Contains("/Type /Page ", StringComparison.Ordinal)), "Resources")} 0 R", appearance, StringComparison.Ordinal);
    }

    [Fact]
    public void A_field_in_a_repeated_header_is_one_field_with_a_widget_per_page_and_a_single_widget_field_is_merged()
    {
        byte[] pdf = Build(
            c => c.Column(column =>
            {
                column.Item().TextField("body").Value("once");
                column.Item().PageBreak();
                column.Item().Text("second page");
            }),
            p => p.Header().TextField("header.ref").Value("R-1"));
        Assets.Save("form-field-output-header.pdf", pdf);
        Dictionary<int, string> objects = Typography.Objects(pdf);

        string parent = objects.Values.Single(o => o.Contains("/T (header)", StringComparison.Ordinal));
        Assert.DoesNotContain("/FT", parent, StringComparison.Ordinal);
        string field = objects.Values.Single(o => o.Contains("/T (ref)", StringComparison.Ordinal));
        Assert.DoesNotContain("/Subtype /Widget", field, StringComparison.Ordinal);
        Assert.Contains("/V (R-1)", field, StringComparison.Ordinal);
        int[] kids = [.. ReferenceList().Match(field).Groups[1].Value.Split(" 0 R", StringSplitOptions.RemoveEmptyEntries).Select(s => int.Parse(s, CultureInfo.InvariantCulture))];
        Assert.Equal(2, kids.Length);
        int[] pages = [.. objects.Where(o => o.Value.Contains("/Type /Page ", StringComparison.Ordinal)).Select(o => o.Key)];
        for (int i = 0; i < 2; i++)
        {
            string widget = objects[kids[i]];
            Assert.Contains("/Subtype /Widget", widget, StringComparison.Ordinal);
            Assert.DoesNotContain("/T ", widget, StringComparison.Ordinal);
            Assert.Equal(pages[i], Reference(widget, "P"));
            Assert.Contains($"{kids[i]} 0 R", objects[pages[i]], StringComparison.Ordinal);
        }

        string body = Field(pdf, "body");
        Assert.Contains("/Subtype /Widget", body, StringComparison.Ordinal);
        Assert.Contains("/FT /Tx", body, StringComparison.Ordinal);
        Assert.DoesNotContain("/Parent", body, StringComparison.Ordinal);

        using PdfDocument document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false });
        Assert.True(document.TryGetForm(out AcroForm form));
        Assert.Equal(["header.ref", "body"], Named(form.Fields, string.Empty).Select(f => f.Name).Order(StringComparer.Ordinal).Reverse());
    }

    [Fact]
    public void Widgets_follow_the_links_of_their_page_in_drawing_order()
    {
        byte[] pdf = Build(c => c.Column(column =>
        {
            column.Item().TextField("first");
            column.Item().Hyperlink(Url).Text("link");
            column.Item().CheckBox("second");
        }));
        Assets.Save("form-field-output-annots.pdf", pdf);
        Dictionary<int, string> objects = Typography.Objects(pdf);

        string page = objects.Values.Single(o => o.Contains("/Type /Page ", StringComparison.Ordinal));
        int[] annots = [.. AnnotsArray().Match(page).Groups[1].Value.Split(" 0 R", StringSplitOptions.RemoveEmptyEntries).Select(s => int.Parse(s, CultureInfo.InvariantCulture))];
        Assert.Equal(3, annots.Length);
        Assert.Contains("/Subtype /Link", objects[annots[0]], StringComparison.Ordinal);
        Assert.Contains("/T (first)", objects[annots[1]], StringComparison.Ordinal);
        Assert.Contains("/T (second)", objects[annots[2]], StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_form_generated_twice_is_byte_identical()
    {
        Assert.Equal(Form().GeneratePdf(), Form().GeneratePdf());
    }

    [Fact]
    public void A_document_without_fields_writes_no_AcroForm_and_no_widget()
    {
        byte[] pdf = Build(c => c.Hyperlink(Url).Text("No fields"));

        Assert.DoesNotContain("/AcroForm", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
        Assert.DoesNotContain("/Widget", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
    }

    private static Document Form() => Document.Create(container => container.Page(p =>
    {
        p.Size(400, 600);
        p.Margin(20);
        p.Content().Column(column =>
        {
            column.Item().TextField("applicant.name").Value("Jane Doe").MaxLength(60).Required().Tooltip("Full name");
            column.Item().TextField("applicant.address").Multiline().Value("Line one\nLine two").FontSize(10);
            column.Item().TextField("reference").Value("REF-42").AlignRight().ReadOnly();
            column.Item().ComboBox("country", ["Belgium", "France", "Netherlands"]).Value("France");
            column.Item().ComboBox("city", ["Antwerp"]).Editable().Value("Ghent");
            column.Item().ListBox("language", ["EN", "FR", "NL"]).Value("FR").ReadOnly();
            column.Item().CheckBox("consent").Checked();
            column.Item().Row(row =>
            {
                row.ConstantItem(20).RadioButton("plan", "basic");
                row.ConstantItem(20).RadioButton("plan", "premium").Selected();
            });
        });
    }))
    .WithMetadata(new DocumentMetadata { TimeProvider = new FixedClock(Typography.Now) });

    private static byte[] Build(Action<IContainer> content, Action<PageDescriptor>? page = null)
    {
        byte[] pdf = Document.Create(container => container.Page(p =>
        {
            p.Size(300, 400);
            p.Margin(20);
            page?.Invoke(p);
            p.Content().Element(content);
        }))
        .WithMetadata(new DocumentMetadata { TimeProvider = new FixedClock(Typography.Now) })
        .GeneratePdf();
        return pdf;
    }

    /// <summary>Terminal fields with their fully qualified names (a radio group is one field).</summary>
    internal static IEnumerable<(string Name, AcroFieldBase Field)> Named(IEnumerable<AcroFieldBase> fields, string prefix)
    {
        foreach (AcroFieldBase field in fields)
        {
            string? partial = field.Information.PartialName;
            string name = partial is null ? prefix : prefix.Length == 0 ? partial : $"{prefix}.{partial}";
            if (field is AcroNonTerminalField group && field is not AcroRadioButtonsField)
            {
                foreach ((string Name, AcroFieldBase Field) kid in Named(group.Children, name))
                {
                    yield return kid;
                }
            }
            else
            {
                yield return (name, field);
            }
        }
    }

    /// <summary>The dictionary of the field whose partial name is <paramref name="partialName"/>.</summary>
    internal static string Field(byte[] pdf, string partialName) =>
        Typography.Objects(pdf).Values.Single(o => o.Contains($"/T ({partialName})", StringComparison.Ordinal));

    private static string Raw(byte[] pdf, string partialName, string key) =>
        Regex.Match(Field(pdf, partialName), $@"/{key} (/[^\s/>]+|\([^)]*\))").Groups[1].Value;

    internal static int Reference(string dictionary, string key) =>
        int.Parse(Regex.Match(dictionary, $@"/{key} (\d+) 0 R").Groups[1].Value, CultureInfo.InvariantCulture);

    private static string AcroFormDictionary(byte[] pdf)
    {
        Dictionary<int, string> objects = Typography.Objects(pdf);
        string catalog = objects.Values.Single(o => o.Contains("/Type /Catalog", StringComparison.Ordinal));
        return objects[Reference(catalog, "AcroForm")];
    }

    private static string FormFontDictionary(byte[] pdf)
    {
        Match dr = DrFonts().Match(AcroFormDictionary(pdf));
        Match entry = FontEntry().Match(dr.Groups[1].Value);
        return Typography.Objects(pdf)[int.Parse(entry.Groups[2].Value, CultureInfo.InvariantCulture)];
    }

    /// <summary>The text shown by the normal appearance of a field, decoded through the ToUnicode maps of its fonts.</summary>
    internal static string AppearanceText(byte[] pdf, string partialName)
    {
        Dictionary<int, string> objects = Typography.Objects(pdf);
        int stream = Reference(Field(pdf, partialName), "N");
        string resources = objects[Reference(objects[stream], "Resources")];
        string content = Encoding.ASCII.GetString(Typography.Stream(pdf, stream));
        StringBuilder text = new();
        foreach (Match show in TextShow().Matches(content))
        {
            int fontId = Reference(resources, show.Groups[1].Value);
            Dictionary<string, string> map = ToUnicode(Encoding.ASCII.GetString(Typography.Stream(pdf, Reference(objects[fontId], "ToUnicode"))));
            foreach (Match hex in HexString().Matches(show.Groups[2].Value))
            {
                for (int i = 0; i + 4 <= hex.Groups[1].Value.Length; i += 4)
                {
                    text.Append(map[hex.Groups[1].Value.Substring(i, 4)]);
                }
            }
        }

        return text.ToString();
    }

    /// <summary>The text matrix origin (x, baseline) of the first text shown by a field's appearance, in form space.</summary>
    private static (double X, double Baseline) TextOrigin(byte[] pdf, string partialName)
    {
        string content = Encoding.ASCII.GetString(Typography.Stream(pdf, Reference(Field(pdf, partialName), "N")));
        Match flip = Flip().Match(content);
        double height = double.Parse(flip.Groups[1].Value, CultureInfo.InvariantCulture);
        Match matrix = TextMatrix().Match(content);
        double x = double.Parse(matrix.Groups[1].Value, CultureInfo.InvariantCulture);
        double y = double.Parse(matrix.Groups[2].Value, CultureInfo.InvariantCulture);
        return (x, height - y);
    }

    private static Dictionary<string, string> ToUnicode(string cmap)
    {
        Dictionary<string, string> map = new(StringComparer.OrdinalIgnoreCase);
        foreach (Match entry in BfChar().Matches(cmap))
        {
            map[entry.Groups[1].Value] = Encoding.BigEndianUnicode.GetString(Convert.FromHexString(entry.Groups[2].Value));
        }

        return map;
    }

    /// <summary>The (3,1) format 4 subtable of a TrueType program, as code point to glyph id.</summary>
    private static Dictionary<int, ushort> WindowsUnicodeCmap(byte[] font)
    {
        int tableCount = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        int cmap = -1;
        for (int i = 0; i < tableCount; i++)
        {
            int record = 12 + (i * 16);
            if (Encoding.ASCII.GetString(font, record, 4) == "cmap")
            {
                cmap = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 8));
            }
        }

        Assert.True(cmap >= 0, "the font program has no cmap table");
        int subtables = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(cmap + 2));
        for (int i = 0; i < subtables; i++)
        {
            int record = cmap + 4 + (i * 8);
            if (BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(record)) != 3 || BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(record + 2)) != 1)
            {
                continue;
            }

            int table = cmap + (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 4));
            Assert.Equal(4, BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(table)));
            int segments = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(table + 6)) / 2;
            int ends = table + 14;
            int starts = ends + (2 * segments) + 2;
            int deltas = starts + (2 * segments);
            int offsets = deltas + (2 * segments);
            Dictionary<int, ushort> map = [];
            for (int s = 0; s < segments; s++)
            {
                int end = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(ends + (2 * s)));
                int start = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(starts + (2 * s)));
                short delta = BinaryPrimitives.ReadInt16BigEndian(font.AsSpan(deltas + (2 * s)));
                int rangeOffset = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(offsets + (2 * s)));
                for (int c = start; c <= end && c != 0xFFFF; c++)
                {
                    ushort glyph = rangeOffset == 0
                        ? (ushort)(c + delta)
                        : BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(offsets + (2 * s) + rangeOffset + (2 * (c - start))));
                    if (glyph != 0)
                    {
                        map[c] = glyph;
                    }
                }
            }

            return map;
        }

        Assert.Fail("the font program has no (3,1) cmap subtable");
        return [];
    }

    [GeneratedRegex(@"/DR << /Font <<((?: /\w+ \d+ 0 R)+) >>")]
    private static partial Regex DrFonts();

    [GeneratedRegex(@"/(\w+) (\d+) 0 R")]
    private static partial Regex FontEntry();

    [GeneratedRegex(@"/DA \(/(\w+) [\d.]+ Tf [\d.]+ [\d.]+ [\d.]+ rg\)")]
    private static partial Regex DefaultAppearance();

    [GeneratedRegex(@"/Widths \[([^\]]*)\]")]
    private static partial Regex WidthsArray();

    [GeneratedRegex(@"/BaseFont /[A-Z]{6}\+Roboto-Regular")]
    private static partial Regex SubsetName();

    [GeneratedRegex(@"/AP <<(.*?)>>")]
    private static partial Regex AppearanceEntry();

    [GeneratedRegex(@"/BBox \[0 0 [\d.]+ [\d.]+\]")]
    private static partial Regex BoundingBox();

    [GeneratedRegex(@"/Kids \[([^\]]*)\]")]
    private static partial Regex ReferenceList();

    [GeneratedRegex(@"/Annots \[([^\]]*)\]")]
    private static partial Regex AnnotsArray();

    [GeneratedRegex(@"BT /(\w+) [\d.]+ Tf .*? Tm (\[.*?\] TJ|<[0-9A-Fa-f]*> Tj)")]
    private static partial Regex TextShow();

    [GeneratedRegex(@"<([0-9A-Fa-f]*)>")]
    private static partial Regex HexString();

    [GeneratedRegex(@"<([0-9A-Fa-f]{4})> <([0-9A-Fa-f]+)>")]
    private static partial Regex BfChar();

    [GeneratedRegex(@"1 0 0 -1 0 ([\d.]+) cm")]
    private static partial Regex Flip();

    [GeneratedRegex(@"1 0 0 -1 ([\d.-]+) ([\d.-]+) Tm")]
    private static partial Regex TextMatrix();
}
