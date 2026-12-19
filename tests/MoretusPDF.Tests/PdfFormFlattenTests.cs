using System.Text;
using System.Text.RegularExpressions;
using MoretusPDF.Fluent;
using MoretusPDF.Operations;
using MoretusPDF.Pdf;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Tokens;
using static MoretusPDF.Tests.FormFillSupport;

namespace MoretusPDF.Tests;

/// <summary>
/// <see cref="FormFillOptions.Flatten"/>: the widgets leave the pages and the catalog loses
/// <c>/AcroForm</c>, while an appended content stream draws each visible appearance where its widget
/// was. Read back by PdfPig in strict mode (page text) and qpdf (<see cref="Assets.Save"/>), on a
/// generated form, an IRS corpus form and hand-built files (rotation, hidden and password fields,
/// signed signatures).
/// </summary>
public sealed class PdfFormFlattenTests
{
    private static readonly ParsingOptions Strict = new() { UseLenientParsing = false };
    private static readonly FormFillOptions Flatten = new() { Flatten = true };

    [Fact]
    public void Flattening_a_generated_form_removes_every_widget_and_the_form_and_draws_the_values()
    {
        byte[] original = GeneratedForm();
        Dictionary<string, string> values = new() { ["applicant.name"] = "Zoe Nunez", ["country"] = "Netherlands", ["plan"] = "premium" };

        byte[] flattened = PdfForm.Fill(original, values, Flatten);
        Assets.Save("form-flatten-generated.pdf", flattened);

        Assert.True(flattened.AsSpan().StartsWith(original));
        Assert.Empty(PdfForm.GetFields(flattened));
        using PdfDocument document = PdfDocument.Open(flattened, Strict);
        Assert.False(document.TryGetForm(out _));
        Assert.All(document.GetPages(), page => Assert.DoesNotContain(page.GetAnnotations(), annotation => annotation.Type == UglyToad.PdfPig.Annotations.AnnotationType.Widget));
        string first = document.GetPage(1).Text;
        Assert.Contains("Zoe Nunez", first, StringComparison.Ordinal);
        Assert.Contains("Netherlands", first, StringComparison.Ordinal);
        Assert.Contains("REF-42", first, StringComparison.Ordinal);
        Assert.Contains("EN", document.GetPage(2).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_checked_box_and_the_selected_radio_button_draw_their_on_state()
    {
        byte[] original = GeneratedForm();
        string consentOn = OnStateStream(original, "consent", "Yes");
        string premiumOn = OnStateStream(original, "plan", "premium");

        byte[] flattened = PdfForm.Fill(original, new Dictionary<string, string> { ["plan"] = "premium" }, Flatten);
        Assets.Save("form-flatten-buttons.pdf", flattened);

        string resources = PageResources(flattened, 1);
        Assert.Contains(consentOn, resources, StringComparison.Ordinal);
        Assert.Contains(premiumOn, resources, StringComparison.Ordinal);
    }

    [Fact]
    public void Flattening_a_corpus_form_draws_the_filled_value_as_page_text()
    {
        byte[] original = Assets.Read("Corpus/fw4.pdf");
        FormField text = PdfForm.GetFields(original).First(f => f.Type == FormFieldType.Text && f.MaxLength is null && !f.IsReadOnly);

        byte[] flattened = PdfForm.Fill(original, new Dictionary<string, string> { [text.Name] = "Jane Public" }, Flatten);
        Assets.Save("form-flatten-fw4.pdf", flattened);

        Assert.True(flattened.AsSpan().StartsWith(original));
        using PdfDocument document = PdfDocument.Open(flattened, Strict);
        Assert.False(document.TryGetForm(out _));
        Assert.Contains("Jane Public", document.GetPage(text.PageNumber!.Value).Text, StringComparison.Ordinal);
        Assert.All(document.GetPages(), page => Assert.DoesNotContain(page.GetAnnotations(), annotation => annotation.Type == UglyToad.PdfPig.Annotations.AnnotationType.Widget));
    }

    [Theory]
    [InlineData(90, "/BBox [0 0 190 30] /Matrix [0 1 -1 0 30 0]")]
    [InlineData(180, "/BBox [0 0 30 190] /Matrix [-1 0 0 -1 30 190]")]
    [InlineData(270, "/BBox [0 0 190 30] /Matrix [0 -1 1 0 0 190]")]
    [InlineData(-90, "/BBox [0 0 190 30] /Matrix [0 -1 1 0 0 190]")]
    public void A_rotated_widget_is_drawn_upright_and_turned_and_a_hidden_widget_is_not_drawn(int rotation, string form)
    {
        byte[] pdf = Form(
            $"<< /Type /Annot /Subtype /Widget /F 4 /P 3 0 R /FT /Tx /T (turned) /MK << /R {rotation} >> /Rect [10 10 40 200] >>",
            "<< /Type /Annot /Subtype /Widget /F 6 /P 3 0 R /FT /Tx /T (hidden) /Rect [60 10 200 30] >>");

        byte[] flattened = PdfForm.Fill(pdf, new Dictionary<string, string> { ["turned"] = "Turned", ["hidden"] = "Secret" }, Flatten);
        Assets.Save(Assets.ForCase("form-flatten-rotated.pdf", rotation.ToString(System.Globalization.CultureInfo.InvariantCulture)), flattened);

        string tail = Encoding.Latin1.GetString(flattened, pdf.Length, flattened.Length - pdf.Length);
        Assert.Contains(form, tail, StringComparison.Ordinal);
        string drawing = Encoding.Latin1.GetString(Typography.Stream(flattened, LastContentStream(flattened)));
        Assert.Equal("Q\nq 1 0 0 1 10 10 cm /MoretusFlat1 Do Q\n", drawing);
        Assert.DoesNotContain("/Annots", Typography.Objects(flattened)[3], StringComparison.Ordinal);
    }

    [Fact]
    public void Flatten_keeps_the_page_content_wrapped_in_q_and_Q_and_the_other_annotations()
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(300, 200);
            page.Margin(20);
            page.Content().Column(column =>
            {
                column.Item().Text("Body text");
                column.Item().TextField("name").Value("Jane Doe");
                column.Item().Hyperlink("https://example.com").Text("A link");
            });
        })).GeneratePdf();

        byte[] flattened = PdfForm.Fill(pdf, new Dictionary<string, string>(), Flatten);
        Assets.Save("form-flatten-keeps-content.pdf", flattened);

        using PdfDocument document = PdfDocument.Open(flattened, Strict);
        Page page = document.GetPage(1);
        Assert.Contains("Body text", page.Text, StringComparison.Ordinal);
        Assert.Contains("Jane Doe", page.Text, StringComparison.Ordinal);
        UglyToad.PdfPig.Annotations.Annotation link = Assert.Single(page.GetAnnotations());
        Assert.Equal(UglyToad.PdfPig.Annotations.AnnotationType.Link, link.Type);
        ArrayToken contents = (ArrayToken)page.Dictionary.Data["Contents"];
        Assert.Equal(3, contents.Length);
        Assert.Equal("q\n", Encoding.Latin1.GetString(Typography.Stream(flattened, (int)((IndirectReferenceToken)contents.Data[0]).Data.ObjectNumber)));
        Assert.StartsWith("Q\n", Encoding.Latin1.GetString(Typography.Stream(flattened, LastContentStream(flattened))), StringComparison.Ordinal);
    }

    [Fact]
    public void A_password_field_shows_one_asterisk_per_character_and_its_value_is_not_stored()
    {
        byte[] pdf = Form("<< /Type /Annot /Subtype /Widget /F 4 /P 3 0 R /FT /Tx /Ff 8192 /T (secret) /V (old) /Rect [10 10 150 30] >>");

        byte[] filled = PdfForm.Fill(pdf, new Dictionary<string, string> { ["secret"] = "hunter2\U0001F600" });
        Assets.Save("form-fill-password.pdf", filled);

        Assert.Null(Assert.Single(PdfForm.GetFields(filled)).Value);
        Assert.DoesNotContain("hunter2", Encoding.Latin1.GetString(filled), StringComparison.Ordinal);
        Assert.Equal(["********"], AppearanceTexts(filled, "secret"));
    }

    [Fact]
    public void A_field_that_relied_on_NeedAppearances_gets_an_appearance_when_another_is_filled()
    {
        byte[] pdf = Form(
            "<< /Type /Annot /Subtype /Widget /F 4 /P 3 0 R /FT /Tx /T (kept) /V (Kept value) /Rect [10 10 150 30] >>",
            "<< /Type /Annot /Subtype /Widget /F 4 /P 3 0 R /FT /Tx /T (other) /Rect [10 40 150 60] >>");

        byte[] filled = PdfForm.Fill(pdf, new Dictionary<string, string> { ["other"] = "New" });
        Assets.Save("form-fill-need-appearances.pdf", filled);

        Assert.Equal(["Keptvalue"], AppearanceTexts(filled, "kept"));
        Assert.Equal("Kept value", PigValue(filled, "kept"));
    }

    [Fact]
    public void Flattened_widgets_get_distinct_names_beside_an_existing_XObject_name()
    {
        byte[] pdf = FormWith(
            "<< /XObject << /MoretusFlat2 7 0 R >> >>",
            string.Empty,
            "<< /Type /Annot /Subtype /Widget /F 4 /P 3 0 R /FT /Tx /T (a) /Rect [10 10 90 30] >>",
            "<< /Type /Annot /Subtype /Widget /F 4 /P 3 0 R /FT /Tx /T (b) /Rect [10 40 90 60] >>",
            "<< /Type /Annot /Subtype /Widget /F 4 /P 3 0 R /FT /Tx /T (c) /Rect [10 70 90 90] >>");

        byte[] flattened = PdfForm.Fill(pdf, new Dictionary<string, string> { ["a"] = "A", ["b"] = "B", ["c"] = "C" }, Flatten);
        Assets.Save("form-flatten-names.pdf", flattened);

        string drawing = Encoding.Latin1.GetString(Typography.Stream(flattened, LastContentStream(flattened)));
        Assert.Equal(["/MoretusFlat1", "/MoretusFlat3", "/MoretusFlat4"], Regex.Matches(drawing, @"/MoretusFlat\d+").Select(match => match.Value));
        Assert.Contains("/MoretusFlat2 7 0 R", PageResources(flattened, 1), StringComparison.Ordinal);
    }

    [Fact]
    public void A_reference_to_a_missing_object_reads_as_null()
    {
        byte[] pdf = FormWith("<< >>", " 99 0 R", "<< /Type /Annot /Subtype /Widget /F 4 /P 3 0 R /FT /Tx /T (name) /Rect [10 10 150 30] >>");

        Assert.Equal("name", Assert.Single(PdfForm.GetFields(pdf)).Name);
        byte[] flattened = PdfForm.Fill(pdf, new Dictionary<string, string> { ["name"] = "Jane" }, Flatten);
        Assets.Save("form-flatten-missing-object.pdf", flattened);
        Assert.Contains("Jane", PageText(flattened, 1), StringComparison.Ordinal);
    }

    [Fact]
    public void Flatten_draws_the_value_of_a_field_that_has_no_appearance()
    {
        byte[] pdf = Form("<< /Type /Annot /Subtype /Widget /F 4 /P 3 0 R /FT /Tx /T (kept) /V (Kept value) /Rect [10 10 150 30] >>");

        byte[] flattened = PdfForm.Fill(pdf, new Dictionary<string, string>(), Flatten);
        Assets.Save("form-flatten-no-appearance.pdf", flattened);

        Assert.Contains("Kept value", PageText(flattened, 1), StringComparison.Ordinal);
        Assert.Empty(PdfForm.GetFields(flattened));
    }

    [Fact]
    public void A_signed_signature_field_cannot_be_flattened()
    {
        byte[] pdf = Form(
            "<< /Type /Annot /Subtype /Widget /F 4 /P 3 0 R /FT /Tx /T (name) /Rect [10 10 150 30] >>",
            "<< /Type /Annot /Subtype /Widget /F 4 /P 3 0 R /FT /Sig /T (signed) /V << /Type /Sig >> /Rect [10 40 150 60] >>");
        Dictionary<string, string> values = new() { ["name"] = "Jane" };

        NotSupportedException error = Assert.Throws<NotSupportedException>(() => PdfForm.Fill(pdf, values, Flatten));
        Assert.Contains("'signed'", error.Message, StringComparison.Ordinal);
        Assert.Equal("Jane", PigValue(PdfForm.Fill(pdf, values), "name"));
    }

    [Fact]
    public void Flatten_without_values_still_flattens_and_a_file_without_a_form_is_returned_unchanged()
    {
        byte[] original = GeneratedForm();
        byte[] flattened = PdfForm.Fill(original, new Dictionary<string, string>(), Flatten);
        byte[] plain = Document.Create(container => container.Page(page => page.Content().Text("No form"))).GeneratePdf();

        Assert.Equal(flattened, PdfForm.Fill(original, new Dictionary<string, string>(), Flatten));
        Assert.Empty(PdfForm.GetFields(flattened));
        Assert.Contains("Jane Doe", PageText(flattened, 1), StringComparison.Ordinal);
        Assert.Equal(plain, PdfForm.Fill(plain, new Dictionary<string, string>(), Flatten));
    }
    /// <summary>A one-page form whose fields are <paramref name="widgets"/> (objects 4 and up), on /Helv at 10 pt.</summary>
    private static byte[] Form(params string[] widgets) => FormWith("<< >>", string.Empty, widgets);

    /// <summary>
    /// <see cref="Form"/> with the page's <paramref name="resources"/> and <paramref name="extraAnnotations"/> appended to
    /// its <c>/Annots</c> (and to <c>/Fields</c>). The font is object 4 + n and the content stream 5 + n, for n widgets.
    /// </summary>
    private static byte[] FormWith(string resources, string extraAnnotations, params string[] widgets)
    {
        int count = widgets.Length;
        string references = string.Join(' ', Enumerable.Range(4, count).Select(n => $"{n} 0 R")) + extraAnnotations;
        return HandPdf.Build(
        [
            $"<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [{references}] /DR << /Font << /Helv {4 + count} 0 R >> >> /DA (/Helv 10 Tf 0 g) >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources {resources} /Contents {5 + count} 0 R /Annots [{references}] >>",
            .. widgets,
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            HandPdf.Stream(string.Empty),
        ]);
    }

    private static string OnStateStream(byte[] pdf, string name, string state)
    {
        using PdfDocument document = PdfDocument.Open(pdf, Strict);
        AcroFormReader reader = new(document);
        AcroFormWidget widget = reader.Fields.Single(f => f.Name == name).Widgets.Single(w => w.States(reader).Contains(state));
        DictionaryToken normal = (DictionaryToken)reader.Resolve(((DictionaryToken)reader.Resolve(widget.Dictionary.Data["AP"])!).Data["N"])!;
        return $"{((IndirectReferenceToken)normal.Data[state]).Data.ObjectNumber} 0 R";
    }

    private static string PageResources(byte[] pdf, int pageNumber)
    {
        using PdfDocument document = PdfDocument.Open(pdf, Strict);
        Page page = document.GetPage(pageNumber);
        return PdfTokens.Serialize(page.Dictionary.Data["Resources"]);
    }

    private static string PageText(byte[] pdf, int pageNumber)
    {
        using PdfDocument document = PdfDocument.Open(pdf, Strict);
        return document.GetPage(pageNumber).Text;
    }

    private static int LastContentStream(byte[] pdf)
    {
        using PdfDocument document = PdfDocument.Open(pdf, Strict);
        ArrayToken contents = (ArrayToken)document.GetPage(1).Dictionary.Data["Contents"];
        return (int)((IndirectReferenceToken)contents.Data[^1]).Data.ObjectNumber;
    }

    [Fact]
    public void A_character_no_font_of_the_family_has_is_refused_rather_than_drawn_as_an_empty_box()
    {
        NotSupportedException error = Assert.Throws<NotSupportedException>(() =>
            PdfForm.Fill(GeneratedForm(), new Dictionary<string, string> { ["applicant.name"] = "Private \uE000 use" }, new FormFillOptions { FontFamily = "Roboto" }));

        Assert.Contains("'applicant.name'", error.Message, StringComparison.Ordinal);
    }
}
