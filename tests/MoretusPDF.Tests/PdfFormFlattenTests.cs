using System.Text;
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

    [Fact]
    public void A_rotated_widget_is_drawn_upright_and_turned_and_a_hidden_widget_is_not_drawn()
    {
        byte[] pdf = Form(
            "<< /Type /Annot /Subtype /Widget /F 4 /P 3 0 R /FT /Tx /T (turned) /MK << /R 90 >> /Rect [10 10 40 200] >>",
            "<< /Type /Annot /Subtype /Widget /F 6 /P 3 0 R /FT /Tx /T (hidden) /Rect [60 10 200 30] >>");

        byte[] flattened = PdfForm.Fill(pdf, new Dictionary<string, string> { ["turned"] = "Turned", ["hidden"] = "Secret" }, Flatten);
        Assets.Save("form-flatten-rotated.pdf", flattened);

        string tail = Encoding.Latin1.GetString(flattened, pdf.Length, flattened.Length - pdf.Length);
        Assert.Contains("/BBox [0 0 190 30] /Matrix [0 1 -1 0 30 0]", tail, StringComparison.Ordinal);
        string drawing = Encoding.Latin1.GetString(Typography.Stream(flattened, LastContentStream(flattened)));
        Assert.Equal("Q\nq 1 0 0 1 10 10 cm /MoretusFlat1 Do Q\n", drawing);
        Assert.DoesNotContain("/Annots", Typography.Objects(flattened)[3], StringComparison.Ordinal);
    }

    [Fact]
    public void A_password_field_shows_asterisks_not_its_value()
    {
        byte[] pdf = Form("<< /Type /Annot /Subtype /Widget /F 4 /P 3 0 R /FT /Tx /Ff 8192 /T (secret) /Rect [10 10 150 30] >>");

        byte[] filled = PdfForm.Fill(pdf, new Dictionary<string, string> { ["secret"] = "hunter2" });
        Assets.Save("form-fill-password.pdf", filled);

        Assert.Equal("hunter2", PigValue(filled, "secret"));
        Assert.Equal(["*******"], AppearanceTexts(filled, "secret"));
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
    private static byte[] Form(params string[] widgets)
    {
        int count = widgets.Length;
        string references = string.Join(' ', Enumerable.Range(4, count).Select(n => $"{n} 0 R"));
        return HandPdf.Build(
        [
            $"<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [{references}] /DR << /Font << /Helv {4 + count} 0 R >> >> /DA (/Helv 10 Tf 0 g) >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources << >> /Contents {5 + count} 0 R /Annots [{references}] >>",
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
}
