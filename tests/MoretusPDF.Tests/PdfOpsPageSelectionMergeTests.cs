using System.Text;
using MoretusPDF.Fluent;
using MoretusPDF.Operations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Tokens;

namespace MoretusPDF.Tests;

/// <summary>Merge keeps, reorders, repeats and rotates the pages a selection names.</summary>
public sealed class PdfOpsPageSelectionMergeTests
{
    [Fact]
    public void A_selection_repeats_and_reorders_pages_as_separate_page_objects()
    {
        MergeResult result = PdfMerger.Merge(
            SampleDocuments.Simple("Base").GeneratePdf(),
            [MergeGroup.From(null, [new MergeDocument(ThreePages(), PageSelection.Of(3, 1, 1))])]);
        Assets.Save("pdfops-selection-repeat.pdf", result.Pdf);

        Assert.Empty(result.Skipped);
        IReadOnlyList<string> texts = PdfPigCheck.ReopenStrictAndLenient(result.Pdf);
        Assert.Equal(4, texts.Count);
        Assert.Contains("Page three", texts[1], StringComparison.Ordinal);
        Assert.Contains("Page one", texts[2], StringComparison.Ordinal);
        Assert.Contains("Page one", texts[3], StringComparison.Ordinal);

        using PdfDocument document = PdfDocument.Open(result.Pdf);
        DictionaryToken pages = (DictionaryToken)document.Structure.GetObject(((IndirectReferenceToken)document.Structure.Catalog.CatalogDictionary.Data["Pages"]).Data).Data;
        ArrayToken kids = (ArrayToken)pages.Data["Kids"];
        Assert.Equal(4, kids.Data.Select(kid => ((IndirectReferenceToken)kid).Data).Distinct().Count());
    }

    [Fact]
    public void Base_pages_left_out_and_their_content_are_not_written()
    {
        MergeResult result = PdfMerger.Merge(ThreePages(), [], new MergeOptions { BasePages = PageSelection.Parse("3,1") });
        Assets.Save("pdfops-selection-base.pdf", result.Pdf);

        IReadOnlyList<string> texts = PdfPigCheck.ReopenStrictAndLenient(result.Pdf);
        Assert.Equal(2, texts.Count);
        Assert.Contains("Page three", texts[0], StringComparison.Ordinal);
        Assert.Contains("Page one", texts[1], StringComparison.Ordinal);
        string raw = Encoding.Latin1.GetString(result.Pdf);
        Assert.Contains("Page one", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("Page two", raw, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(90, new[] { 0, 270, 90 })]
    [InlineData(180, new[] { 90, 0, 180 })]
    [InlineData(270, new[] { 180, 90, 270 })]
    public void Rotation_is_added_to_each_page_rotate(int rotation, int[] expected)
    {
        // Page one has /Rotate 270, page two inherits /Rotate 180 from the tree, page three has none.
        MergeResult external = PdfMerger.Merge(SampleDocuments.Simple("Base").GeneratePdf(), [MergeGroup.From(null, [new MergeDocument(RotatedPages(), null, rotation)])]);
        MergeResult based = PdfMerger.Merge(RotatedPages(), [], new MergeOptions { BaseRotation = rotation });
        Assets.Save($"pdfops-rotation-{rotation}.pdf", external.Pdf);
        Assets.Save($"pdfops-rotation-base-{rotation}.pdf", based.Pdf);

        using PdfDocument externalDocument = PdfDocument.Open(external.Pdf);
        Assert.Equal(expected, externalDocument.GetPages().Skip(1).Select(page => page.Rotation.Value));
        using PdfDocument baseDocument = PdfDocument.Open(based.Pdf);
        Assert.Equal(expected, baseDocument.GetPages().Select(page => page.Rotation.Value));

        // The rotation is written even when it comes back to 0: 270 + 90 on page one, 180 + 180 on page two.
        Assert.Equal(rotation is 90 or 180, Encoding.Latin1.GetString(based.Pdf).Contains("/Rotate 0 ", StringComparison.Ordinal));
    }

    [Fact]
    public void A_selected_page_outside_an_external_document_skips_it_with_a_reason()
    {
        byte[] external = ThreePages();
        MergeResult result = PdfMerger.Merge(
            SampleDocuments.Simple("Base").GeneratePdf(),
            [MergeGroup.From(null, [new MergeDocument(external, PageSelection.Parse("2-9")), new MergeDocument(external, PageSelection.Parse("5-")), null!, new MergeDocument(external, PageSelection.Of(2))], "Group")]);
        Assets.Save("pdfops-selection-skip.pdf", result.Pdf);

        Assert.Equal(
            [
                new SkippedDocument(0, "Group", 0, "Page 9 is outside the document, which has 3 page(s)."),
                new SkippedDocument(0, "Group", 1, "Page 5 is outside the document, which has 3 page(s)."),
                new SkippedDocument(0, "Group", 2, "Empty document."),
            ],
            result.Skipped);
        IReadOnlyList<string> texts = PdfPigCheck.ReopenStrictAndLenient(result.Pdf);
        Assert.Equal(2, texts.Count);
        Assert.Contains("Page two", texts[1], StringComparison.Ordinal);
    }

    [Fact]
    public void A_base_selection_outside_the_base_document_throws()
    {
        ArgumentOutOfRangeException exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => PdfMerger.Merge(ThreePages(), [], new MergeOptions { BasePages = PageSelection.Of(4) }));
        Assert.Equal("options", exception.ParamName);
        Assert.Contains("Page 4 is outside the document, which has 3 page(s).", exception.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>(() => PdfMerger.Merge(ThreePages(), [], null!));
    }

    [Fact]
    public void Without_options_the_output_is_byte_identical_to_the_legacy_overload()
    {
        byte[] basePdf = SampleDocuments.Simple("Base").GeneratePdf();
        byte[] external = ThreePages();
        MergeGroup[] legacy = [new(SampleDocuments.Simple("Separator").GeneratePdf(), [external, external], "Group")];
        MergeGroup[] items = [MergeGroup.From(legacy[0].Separator, [new MergeDocument(external), new MergeDocument(external)], "Group")];

        byte[] expected = PdfMerger.Merge(basePdf, legacy).Pdf;
        Assert.Equal(expected, PdfMerger.Merge(basePdf, legacy, new MergeOptions()).Pdf);
        Assert.Equal(expected, PdfMerger.Merge(basePdf, items, new MergeOptions()).Pdf);
        Assert.Equal(
            PdfMerger.Merge(basePdf, items, new MergeOptions { BasePages = PageSelection.Of(1) }).Pdf,
            PdfMerger.Merge(basePdf, items, new MergeOptions { BasePages = PageSelection.Of(1) }).Pdf);
    }

    internal static byte[] ThreePages() => HandPdf.Build(
        "<< /Type /Catalog /Pages 2 0 R >>",
        "<< /Type /Pages /Kids [3 0 R 4 0 R 5 0 R] /Count 3 /MediaBox [0 0 300 300] >>",
        $"<< /Type /Page /Parent 2 0 R /Resources {HandPdf.Helvetica} /Contents 6 0 R >>",
        $"<< /Type /Page /Parent 2 0 R /Resources {HandPdf.Helvetica} /Contents 7 0 R >>",
        $"<< /Type /Page /Parent 2 0 R /Resources {HandPdf.Helvetica} /Contents 8 0 R >>",
        HandPdf.Stream(HandPdf.Texts(("Page one", 10, 150))),
        HandPdf.Stream(HandPdf.Texts(("Page two", 10, 150))),
        HandPdf.Stream(HandPdf.Texts(("Page three", 10, 150))));

    private static byte[] RotatedPages() => HandPdf.Build(
        "<< /Type /Catalog /Pages 2 0 R >>",
        "<< /Type /Pages /Kids [3 0 R 9 0 R 5 0 R] /Count 3 /MediaBox [0 0 300 200] >>",
        $"<< /Type /Page /Parent 2 0 R /Rotate 270 /Resources {HandPdf.Helvetica} /Contents 6 0 R >>",
        $"<< /Type /Page /Parent 9 0 R /Resources {HandPdf.Helvetica} /Contents 7 0 R >>",
        $"<< /Type /Page /Parent 2 0 R /Resources {HandPdf.Helvetica} /Contents 8 0 R >>",
        HandPdf.Stream(HandPdf.Texts(("Page one", 10, 150))),
        HandPdf.Stream(HandPdf.Texts(("Page two", 10, 150))),
        HandPdf.Stream(HandPdf.Texts(("Page three", 10, 150))),
        "<< /Type /Pages /Parent 2 0 R /Kids [4 0 R] /Count 1 /Rotate 180 >>");
}
