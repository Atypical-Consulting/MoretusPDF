using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MoretusPDF.Operations;
using UglyToad.PdfPig.Tokens;
using static MoretusPDF.Tests.FormFillSupport;

namespace MoretusPDF.Tests;

/// <summary>
/// <see cref="PdfForm.Fill"/>: an incremental update whose prefix is the original file, read back by
/// PdfPig in strict mode and qpdf (<see cref="Assets.Save"/>), with regenerated appearances, on a
/// generated form, the IRS corpus forms and hand-built files; every refusal; determinism; and a fill
/// of a filled file (two chained updates).
/// </summary>
public sealed partial class PdfFormFillTests
{
    private const string NonLatin = "Zoë Ñúñez Łódź";

    [Fact]
    public void Filling_a_generated_form_appends_an_update_that_PdfPig_strict_reads_with_new_appearances()
    {
        byte[] original = GeneratedForm();
        Dictionary<string, string> values = new()
        {
            ["applicant.name"] = "Zoë Ñúñez",
            ["applicant.address"] = "First line\nSecond line",
            ["country"] = "Netherlands",
            ["city"] = "Ghent",
            ["consent"] = "Off",
            ["plan"] = "premium",
            ["language"] = "IT",
        };

        byte[] filled = PdfForm.Fill(original, values);
        Assets.Save("form-fill-generated.pdf", filled);

        Assert.True(filled.AsSpan().StartsWith(original));
        foreach ((string name, string value) in values.Where(v => v.Key is not ("consent" or "plan")))
        {
            Assert.Equal(value, PigValue(filled, name));
        }

        Assert.Equal("Off", PigValue(filled, "consent"));
        Assert.Equal("premium", PigValue(filled, "plan"));
        Assert.Equal(["ZoëÑúñez"], AppearanceTexts(filled, "applicant.name"));
        Assert.Equal(["FirstlineSecondline"], AppearanceTexts(filled, "applicant.address"));
        Assert.Equal(["Netherlands"], AppearanceTexts(filled, "country"));
        Assert.Equal(["Ghent"], AppearanceTexts(filled, "city"));
        Assert.EndsWith("IT", AppearanceTexts(filled, "language")[0], StringComparison.Ordinal);
        Assert.Matches(@"/AS /Off", FieldDictionary(filled, "consent"));

        string language = FieldDictionary(filled, "language");
        Assert.Contains("/I [5]", language, StringComparison.Ordinal);
        Assert.Matches(@"/TI [1-5]", language);

        // The fields not named keep their objects: the update does not rewrite the read-only reference.
        string tail = Encoding.Latin1.GetString(filled, original.Length, filled.Length - original.Length);
        int reference = ObjectNumber(original, "reference");
        Assert.DoesNotContain($"\n{reference} 0 obj", tail, StringComparison.Ordinal);
        Assert.Equal("Ghent", PdfForm.GetFields(filled).Single(f => f.Name == "city").Value);
    }

    [Theory]
    [InlineData("Corpus/f1040.pdf")]
    [InlineData("Corpus/fw4.pdf")]
    public void Filling_a_corpus_form_keeps_its_bytes_and_drops_XFA_and_NeedAppearances(string file)
    {
        byte[] original = Assets.Read(file);
        IReadOnlyList<FormField> fields = PdfForm.GetFields(original);
        FormField text = fields.First(f => f.Type == FormFieldType.Text && f.MaxLength is null && !f.IsReadOnly);
        FormField limited = fields.First(f => f.Type == FormFieldType.Text && f.MaxLength is >= 4 && !f.IsReadOnly);
        FormField box = fields.First(f => f.Type == FormFieldType.CheckBox);
        Dictionary<string, string> values = new()
        {
            [text.Name] = "Jane Q. Public",
            [limited.Name] = "1234",
            [box.Name] = box.Options[0],
        };

        byte[] filled = PdfForm.Fill(original, values);
        Assets.Save(Assets.ForCase("form-fill-corpus.pdf", file), filled);

        Assert.True(filled.AsSpan().StartsWith(original));
        Assert.Equal("Jane Q. Public", PigValue(filled, text.Name));
        Assert.Equal("1234", PigValue(filled, limited.Name));
        Assert.Equal(box.Options[0], PigValue(filled, box.Name));
        Assert.Equal(["JaneQ.Public"], AppearanceTexts(filled, text.Name));
        Assert.Equal(["1234"], AppearanceTexts(filled, limited.Name));
        DictionaryToken acroForm = AcroFormOf(filled);
        Assert.False(acroForm.Data.ContainsKey("XFA"));
        Assert.False(acroForm.Data.ContainsKey("NeedAppearances"));
        Assert.True(AcroFormOf(original).Data.ContainsKey("XFA"));
        Assert.Matches($@"/AS /{Regex.Escape(box.Options[0])}\b", Typography.Objects(filled)[ObjectNumber(filled, box.Name)]);
    }

    [Fact]
    public void A_non_Latin_value_is_drawn_with_the_registered_family_which_the_update_embeds()
    {
        byte[] original = GeneratedForm();

        byte[] filled = PdfForm.Fill(original, new Dictionary<string, string> { ["applicant.name"] = NonLatin, ["language"] = "FR", ["applicant.address"] = NonLatin },
            new FormFillOptions { FontFamily = "Roboto" });
        Assets.Save("form-fill-font-family.pdf", filled);

        Assert.Equal(NonLatin, PigValue(filled, "applicant.name"));
        Assert.Equal([NonLatin.Replace(" ", string.Empty, StringComparison.Ordinal)], AppearanceTexts(filled, "applicant.name"));
        Assert.Equal([NonLatin.Replace(" ", string.Empty, StringComparison.Ordinal)], AppearanceTexts(filled, "applicant.address"));
        Assert.Contains("FR", AppearanceTexts(filled, "language")[0], StringComparison.Ordinal);
        string tail = Encoding.Latin1.GetString(filled, original.Length, filled.Length - original.Length);
        Assert.Contains("/FontFile2", tail, StringComparison.Ordinal);
        Assert.Contains("(/FormF2 ", FieldDictionary(filled, "applicant.name"), StringComparison.Ordinal);
        Assert.Matches(@"/FormF1 \d+ 0 R /FormF2 \d+ 0 R", Typography.Objects(filled).Values.Last(o => o.Contains("/Fields", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_non_Latin_value_on_a_Helv_field_without_a_font_family_names_the_field_and_the_character()
    {
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => PdfForm.Fill(HandForm(), new Dictionary<string, string> { ["name"] = NonLatin }));

        Assert.Contains("'name'", error.Message, StringComparison.Ordinal);
        Assert.Contains("'Ł'", error.Message, StringComparison.Ordinal);
        Assert.Contains("FontFamily", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_standard_14_font_is_measured_from_its_AFM_metrics_and_auto_sized()
    {
        byte[] original = HandForm();

        byte[] filled = PdfForm.Fill(original, new Dictionary<string, string>
        {
            ["name"] = "Zoë Ñúñez, a rather long name for this box",
            ["notes"] = "Short",
            ["mac"] = "Café",
        });
        Assets.Save("form-fill-standard14.pdf", filled);

        double size = Assert.Single(AppearanceSizes(filled, "name"));
        Assert.InRange(size, 4, 11.99);
        Assert.Equal(["Zoë Ñúñez, a rather long name for this box".Replace(" ", string.Empty, StringComparison.Ordinal)], AppearanceTexts(filled, "name"));
        Assert.Equal(12, Assert.Single(AppearanceSizes(filled, "notes")));
        Assert.Equal(10, Assert.Single(AppearanceSizes(filled, "mac")));
        Assert.Contains("<4361668E> Tj", AppearanceContent(filled, "mac"), StringComparison.Ordinal);
        Assert.Contains("0.2 0.4 0.6 rg", AppearanceContent(filled, "mac"), StringComparison.Ordinal);
        Assert.Contains("0 0 0 1 k", AppearanceContent(filled, "notes"), StringComparison.Ordinal);
        Assert.False(AcroFormOf(filled).Data.ContainsKey("NeedAppearances"));
    }

    [Fact]
    public void A_long_multi_line_value_shrinks_until_its_lines_fit_and_never_below_4_pt()
    {
        string words = string.Join(' ', Enumerable.Repeat("word", 150));
        string many = string.Join('\n', Enumerable.Repeat("line", 80));

        byte[] filled = PdfForm.Fill(HandForm(), new Dictionary<string, string> { ["notes"] = words });
        byte[] tiny = PdfForm.Fill(HandForm(), new Dictionary<string, string> { ["notes"] = many });

        Assert.All(AppearanceSizes(filled, "notes"), size => Assert.InRange(size, 4.5, 11.5));
        Assert.Equal(4, AppearanceSizes(tiny, "notes").Distinct().Single());
        Assets.Save("form-fill-multiline.pdf", filled);
    }

    [Fact]
    public void Every_unknown_name_is_listed_in_one_ArgumentException()
    {
        ArgumentException error = Assert.Throws<ArgumentException>(() => PdfForm.Fill(GeneratedForm(), new Dictionary<string, string>
        {
            ["nope"] = "x",
            ["applicant.name"] = "fine",
            ["also.missing"] = "y",
        }));

        Assert.Equal("values", error.ParamName);
        Assert.Contains("'also.missing', 'nope'", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("reference", "x", "read-only")]
    [InlineData("applicant.name", "two\nlines", "single-line")]
    [InlineData("applicant.name", "0123456789012345678901234567890123456789012345678901234567890", "at most 60")]
    [InlineData("consent", "On", "takes Off or 'Yes'")]
    [InlineData("plan", "gold", "'basic', 'premium'")]
    [InlineData("country", "Spain", "'Belgium', 'France', 'Netherlands'")]
    [InlineData("language", "PT", "'EN'")]
    [InlineData("applicant.name", null, "null")]
    public void An_invalid_value_throws_an_ArgumentException_naming_the_field(string name, string? value, string reason)
    {
        ArgumentException error = Assert.Throws<ArgumentException>(() => PdfForm.Fill(GeneratedForm(), new Dictionary<string, string> { [name] = value! }));

        Assert.Contains($"'{name}'", error.Message, StringComparison.Ordinal);
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("push", "push button")]
    [InlineData("sig", "signature")]
    public void Push_buttons_and_signature_fields_cannot_be_filled(string name, string reason)
    {
        ArgumentException error = Assert.Throws<ArgumentException>(() => PdfForm.Fill(HandForm(), new Dictionary<string, string> { [name] = "x" }));

        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_font_family_that_is_not_registered_is_refused()
    {
        ArgumentException error = Assert.Throws<ArgumentException>(() =>
            PdfForm.Fill(GeneratedForm(), new Dictionary<string, string> { ["applicant.name"] = "x" }, new FormFillOptions { FontFamily = "No Such Family" }));

        Assert.Equal("options", error.ParamName);
    }

    [Theory]
    [InlineData("wide", "Type0")]
    [InlineData("lost", "not in the form's /DR")]
    public void A_field_font_that_is_not_a_usable_simple_font_needs_a_font_family(string name, string reason)
    {
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => PdfForm.Fill(HandForm(), new Dictionary<string, string> { [name] = "x" }));
        byte[] filled = PdfForm.Fill(HandForm(), new Dictionary<string, string> { [name] = "x" }, new FormFillOptions { FontFamily = "Roboto" });

        Assert.Contains($"'{name}'", error.Message, StringComparison.Ordinal);
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
        Assert.Equal(["x"], AppearanceTexts(filled, name));
    }

    [Fact]
    public void A_PDFA_source_refuses_a_font_that_is_not_embedded_unless_a_family_is_given()
    {
        byte[] pdfA = HandForm(" /Metadata 14 0 R", extraObjects: HandPdf.Stream(Xmp, " /Type /Metadata /Subtype /XML"));
        Dictionary<string, string> values = new() { ["name"] = "Jane" };

        NotSupportedException error = Assert.Throws<NotSupportedException>(() => PdfForm.Fill(pdfA, values));
        byte[] filled = PdfForm.Fill(pdfA, values, new FormFillOptions { FontFamily = "Roboto" });
        byte[] plain = PdfForm.Fill(HandForm(" /Metadata 14 0 R", extraObjects: HandPdf.Stream("<not xml", " /Type /Metadata /Subtype /XML")), values);

        Assert.Contains("PDF/A", error.Message, StringComparison.Ordinal);
        Assert.Contains("/Helv", error.Message, StringComparison.Ordinal);
        Assert.Equal(["Jane"], AppearanceTexts(filled, "name"));
        Assert.Equal(["Jane"], AppearanceTexts(plain, "name"));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void A_document_certified_with_no_changes_allowed_is_refused(int permission, bool refused)
    {
        string signature = string.Create(CultureInfo.InvariantCulture,
            $"<< /Type /Sig /Reference [<< /Type /SigRef /TransformMethod /DocMDP /TransformParams << /Type /TransformParams /P {permission} /V /1.2 >> >>] >>");
        byte[] pdf = HandForm(" /Perms << /DocMDP 14 0 R >>", extraObjects: signature);
        Dictionary<string, string> values = new() { ["name"] = "Jane" };

        if (refused)
        {
            Assert.Contains("/DocMDP", Assert.Throws<NotSupportedException>(() => PdfForm.Fill(pdf, values)).Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal("Jane", PigValue(PdfForm.Fill(pdf, values), "name"));
        }
    }

    [Fact]
    public void Encrypted_and_unreadable_files_are_refused()
    {
        Dictionary<string, string> values = new() { ["x"] = "y" };

        Assert.Throws<NotSupportedException>(() => PdfForm.Fill(Assets.Read("Corpus/encrypted-aes256-nouserpw.pdf"), values));
        Assert.Throws<InvalidDataException>(() => PdfForm.Fill("not a pdf"u8.ToArray(), values));
        Assert.Throws<ArgumentNullException>(() => PdfForm.Fill(null!, values));
        Assert.Throws<ArgumentNullException>(() => PdfForm.Fill(HandForm(), null!));
    }

    [Fact]
    public void A_form_written_inside_the_catalog_is_filled_by_replacing_the_catalog()
    {
        byte[] pdf = HandForm(acroFormExtra: " /AcroForm << /Fields [5 0 R 6 0 R 7 0 R 8 0 R 9 0 R 10 0 R 12 0 R] /DR << /Font << /Helv 11 0 R >> >> /DA (/Helv 9 Tf 0 g) /NeedAppearances true >>");

        byte[] filled = PdfForm.Fill(pdf, new Dictionary<string, string> { ["name"] = "Jane" }, new FormFillOptions { FontFamily = "Roboto" });
        Assets.Save("form-fill-inline-acroform.pdf", filled);

        Assert.Equal("Jane", PigValue(filled, "name"));
        Assert.False(AcroFormOf(filled).Data.ContainsKey("NeedAppearances"));
        Assert.Contains("/FormF1", Typography.Objects(filled)[1], StringComparison.Ordinal);
    }

    [Fact]
    public void Filling_the_same_input_twice_gives_the_same_bytes_and_no_value_returns_the_file()
    {
        byte[] original = GeneratedForm();
        Dictionary<string, string> values = new() { ["applicant.name"] = NonLatin, ["plan"] = "premium" };
        FormFillOptions options = new() { FontFamily = "Roboto" };

        Assert.Equal(PdfForm.Fill(original, values, options), PdfForm.Fill(original, values, options));
        Assert.Equal(PdfForm.Fill(Assets.Read("Corpus/fw4.pdf"), values.Where(v => false).ToDictionary()), Assets.Read("Corpus/fw4.pdf"));
    }

    [Fact]
    public void A_filled_file_can_be_filled_again_with_a_second_chained_update()
    {
        byte[] original = Assets.Read("Corpus/fw4.pdf");
        FormField[] texts = [.. PdfForm.GetFields(original).Where(f => f.Type == FormFieldType.Text && f.MaxLength is null).Take(2)];

        byte[] first = PdfForm.Fill(original, new Dictionary<string, string> { [texts[0].Name] = "First" });
        byte[] second = PdfForm.Fill(first, new Dictionary<string, string> { [texts[1].Name] = "Second", [texts[0].Name] = "Changed" }, new FormFillOptions { FontFamily = "Roboto" });
        Assets.Save("form-fill-chained.pdf", second);

        Assert.True(second.AsSpan().StartsWith(first));
        Assert.Equal("Changed", PigValue(second, texts[0].Name));
        Assert.Equal("Second", PigValue(second, texts[1].Name));
        Assert.Equal(["Changed"], AppearanceTexts(second, texts[0].Name));
        Assert.Equal(2, Regex.Count(Encoding.Latin1.GetString(second, original.Length, second.Length - original.Length), "startxref"));
    }

    private static int ObjectNumber(byte[] pdf, string name)
    {
        using UglyToad.PdfPig.PdfDocument document = UglyToad.PdfPig.PdfDocument.Open(pdf, new UglyToad.PdfPig.ParsingOptions { UseLenientParsing = false });
        return (int)new MoretusPDF.Pdf.AcroFormReader(document).Fields.Single(f => f.Name == name).Reference.ObjectNumber;
    }

    private static string AppearanceContent(byte[] pdf, string name)
    {
        string widget = FieldDictionary(pdf, name);
        int stream = int.Parse(Regex.Match(widget, @"/AP << /N (\d+) 0 R").Groups[1].Value, CultureInfo.InvariantCulture);
        return Encoding.Latin1.GetString(Typography.Stream(pdf, stream));
    }
}
