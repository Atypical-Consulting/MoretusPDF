using MoretusPDF.Operations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Actions;
using UglyToad.PdfPig.Annotations;

namespace MoretusPDF.Tests;

/// <summary>Regression tests next to the adversarial round 1 fixes of the pdfops track.</summary>
public sealed class PdfOpsRound1FixTests
{
    /// <summary>
    /// A merged document's GoTo actions naming a destination of its /Names /Dests tree land on its
    /// own page; a name it does not define never resolves into the base document's names.
    /// </summary>
    [Fact]
    public void Merged_goto_actions_resolve_through_their_own_name_tree()
    {
        byte[] basePdf = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R /Dests << /intro [3 0 R /Fit] /annex [3 0 R /Fit] >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
            HandPdf.Stream(HandPdf.Texts(("Base", 10, 100))));
        byte[] annex = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R /Names << /Dests 8 0 R >> >>",
            "<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources {HandPdf.Helvetica} /Contents 5 0 R /Annots [7 0 R 9 0 R] >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources {HandPdf.Helvetica} /Contents 6 0 R >>",
            HandPdf.Stream(HandPdf.Texts(("Annex links", 10, 100))),
            HandPdf.Stream(HandPdf.Texts(("Annex introduction", 10, 100))),
            "<< /Type /Annot /Subtype /Link /Rect [10 90 200 115] /Border [0 0 0] /A << /S /GoTo /D (intro) >> >>",
            "<< /Kids [10 0 R] >>",
            "<< /Type /Annot /Subtype /Link /Rect [10 50 200 75] /Border [0 0 0] /Dest /annex >>",
            "<< /Limits [(intro) (intro)] /Names [(intro) << /D [4 0 R /Fit] >>] >>");

        MergeResult result = PdfMerger.Merge(basePdf, [new MergeGroup(null, [annex])]);
        Assets.Save("pdfops-round1-name-tree.pdf", result.Pdf);
        using PdfDocument merged = PdfDocument.Open(result.Pdf);
        Annotation[] links = [.. merged.GetPage(2).GetAnnotations().Where(a => a.Type == AnnotationType.Link)];
        Assert.Equal(2, links.Length);
        Assert.Equal(3, Target(links[0]));
        Assert.Equal(0, Target(links[1])); // "annex" is a base name, not one of the annex's
        Assert.Equal("Annex introduction", merged.GetPage(3).Text);
    }

    /// <summary>
    /// Garbage can inflate to nothing by chance (here the empty fixed-Huffman block 03 00). It does
    /// not make a page with a corrupt Flate stream displayable, so the file is still rejected.
    /// </summary>
    [Fact]
    public void A_stream_inflating_to_nothing_does_not_rescue_a_corrupt_page()
    {
        Assert.Equal(0, MoretusPDF.Pdf.PdfRepair.InflatedLength([0x03, 0x00]));
        byte[] pdf = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources {HandPdf.Helvetica} /Contents [4 0 R 5 0 R] >>",
            HandPdf.Stream("\u0003\u0000", " /Filter /FlateDecode"),
            HandPdf.Stream("x\u009cÿþý this is not deflate data at all", " /Filter /FlateDecode"));

        Assert.False(PdfMerger.IsReadable(pdf, out string? reason));
        Assert.Contains("FlateDecode", reason, StringComparison.Ordinal);
    }

    private static int Target(Annotation? link) =>
        link?.Action is AbstractGoToAction { Destination: { } destination } ? destination.PageNumber : 0;
}
