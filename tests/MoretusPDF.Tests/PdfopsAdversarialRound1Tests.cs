using System.Text;
using MoretusPDF.Fluent;
using MoretusPDF.Operations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Actions;
using UglyToad.PdfPig.Annotations;

namespace MoretusPDF.Tests;

/// <summary>Adversarial round 1 on the pdfops track: each test demonstrates a defect.</summary>
public sealed class PdfopsAdversarialRound1Tests
{
    /// <summary>
    /// PdfRepair.StreamLengths walks into the data of streams whose /Length is indirect and treats
    /// any "/Length N ... stream" text it finds there as a stream header. In a perfectly valid file
    /// (uncompressed content with an indirect length, as many generators write) it then rewrites
    /// the page's own text in place, so the merged copy no longer says what the source says.
    /// </summary>
    [Fact]
    public void Stream_length_repair_never_rewrites_the_content_of_a_valid_file()
    {
        const string content = "BT /F1 12 Tf 10 100 Td (/Length 99999 >>stream) Tj ET";
        byte[] valid = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
            $"<< /Length 5 0 R >>\nstream\n{content}\nendstream",
            Encoding.Latin1.GetByteCount(content).ToString(System.Globalization.CultureInfo.InvariantCulture));
        string original = PdfPigCheck.ReopenStrictAndLenient(valid)[0];
        Assert.Equal("/Length 99999 >>stream", original);

        MergeResult result = PdfMerger.Merge(valid, []);
        Assets.Save("pdfops-adversarial-length-text.pdf", result.Pdf);

        Assert.Equal(original, PdfPigCheck.ReopenStrictAndLenient(result.Pdf)[0]);
    }

    /// <summary>
    /// The new rule "a content stream whose first filter is Flate and which yields nothing is
    /// rejected" (justified by filter-flate-corrupt.pdf, rejected) only checks that one byte can
    /// be inflated. The same kind of garbage whose first byte happens to inflate (a fixed-Huffman block) passes:
    /// qpdf reports the same decode error and PDFium shows the same blank page, yet it is accepted.
    /// </summary>
    [Fact]
    public void Corrupt_flate_content_is_rejected_whatever_its_first_byte()
    {
        byte[] corpusCase = Assets.Read("Corpus/Synthetic/filter-flate-corrupt.pdf");
        Assert.False(PdfMerger.IsReadable(corpusCase));

        // Same file shape, garbage after a valid zlib header; zlib: "invalid distance too far back" after one byte. qpdf: "errors while decoding content stream"; PDFium: no text, no objects.
        byte[] sameDamage = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
            HandPdf.Stream("x\u009cK this is not deflate data at all", " /Filter /FlateDecode"));

        Assert.False(PdfMerger.IsReadable(sameDamage));
    }

    /// <summary>
    /// The Flate rule rejects the whole document when any one content stream of a page is corrupt,
    /// even when the page's other stream draws its text: PDFium displays "Visible text" on this
    /// page (qpdf only warns about the second stream). Before the branch the file was merged.
    /// </summary>
    [Fact]
    public void Page_whose_other_content_stream_displays_fine_is_not_rejected()
    {
        byte[] pdf = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources {HandPdf.Helvetica} /Contents [4 0 R 5 0 R] >>",
            HandPdf.Stream(HandPdf.Texts(("Visible text", 10, 100))),
            HandPdf.Stream("x\u009cÿþý this is not deflate data at all", " /Filter /FlateDecode"));

        Assert.True(PdfMerger.IsReadable(pdf, out string? reason), reason);
        MergeResult result = PdfMerger.Merge(SampleDocuments.Simple("Base").GeneratePdf(), [new MergeGroup(null, [pdf])]);
        Assert.Empty(result.Skipped);
    }

    /// <summary>
    /// Merge now copies the base document's named destinations into the output catalog, but a
    /// merged document's own links keep their destination names. When a merged document uses the
    /// same name as the base (very common: "page.1", "section.1", "intro"...), its link now jumps
    /// into the base document instead of its own page.
    /// </summary>
    [Fact]
    public void A_merged_documents_named_link_does_not_jump_into_the_base_document()
    {
        byte[] basePdf = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R /Dests << /intro [3 0 R /Fit] >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
            HandPdf.Stream(HandPdf.Texts(("Base introduction", 10, 100))));
        byte[] annex = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R /Dests << /intro [4 0 R /Fit] >> >>",
            "<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources {HandPdf.Helvetica} /Contents 5 0 R /Annots [7 0 R] >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources {HandPdf.Helvetica} /Contents 6 0 R >>",
            HandPdf.Stream(HandPdf.Texts(("Annex: see introduction", 10, 100))),
            HandPdf.Stream(HandPdf.Texts(("Annex introduction", 10, 100))),
            "<< /Type /Annot /Subtype /Link /Rect [10 90 200 115] /Border [0 0 0] /Dest /intro >>");

        // In the annex alone, the link goes to the annex's own second page.
        using (PdfDocument alone = PdfDocument.Open(annex))
        {
            Assert.Equal(2, Target(alone, 1));
        }

        MergeResult result = PdfMerger.Merge(basePdf, [new MergeGroup(null, [annex], "Annex")]);
        Assets.Save("pdfops-adversarial-named-link.pdf", result.Pdf);
        using PdfDocument merged = PdfDocument.Open(result.Pdf);
        Assert.Equal(3, merged.NumberOfPages);

        // The annex's link (merged page 2) must not lead to the base document's page 1.
        Assert.NotEqual(1, Target(merged, 2));
    }

    /// <summary>
    /// A page object listed twice in /Kids (/Count 2) is shown twice by PDFium and qpdf ("appears
    /// more than once in the pages tree; creating a new page object as a copy"). The walk treats
    /// the second occurrence as a cycle and silently drops it, so the merge loses a page while
    /// reporting nothing (the README rejects kid-missing.pdf precisely because "a page would be
    /// silently lost").
    /// </summary>
    [Fact]
    public void A_page_listed_twice_in_kids_is_merged_twice()
    {
        byte[] pdf = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R 3 0 R] /Count 2 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
            HandPdf.Stream(HandPdf.Texts(("Same page", 10, 100))));
        byte[] basePdf = SampleDocuments.Simple("Base").GeneratePdf();
        int basePages = PdfPigCheck.ReopenStrictAndLenient(basePdf).Count;

        MergeResult result = PdfMerger.Merge(basePdf, [new MergeGroup(null, [pdf])]);
        Assert.Empty(result.Skipped);
        Assert.Equal(basePages + 2, PdfPigCheck.ReopenStrictAndLenient(result.Pdf).Count);
    }

    /// <summary>Page number the first link of the page leads to, or 0 when it does not resolve.</summary>
    private static int Target(PdfDocument document, int page)
    {
        Annotation link = Assert.Single(document.GetPage(page).GetAnnotations(), a => a.Type == AnnotationType.Link);
        return link.Action is AbstractGoToAction { Destination: { } destination } ? destination.PageNumber : 0;
    }
}
