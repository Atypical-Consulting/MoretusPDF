using System.Text;
using MoretusPDF.Operations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

/// <summary>MergeOptions.Info sets, keeps, removes and clears the information dictionary entries.</summary>
public sealed class PdfOpsInfoOverrideTests
{
    [Fact]
    public void Fields_are_set_kept_and_removed_and_other_entries_stay()
    {
        DocumentInfoOverride overrides = new() { Title = "Nouveau titre – été €", Author = string.Empty, Keywords = "merge, pdf", Producer = "MoretusPDF" };
        MergeResult result = PdfMerger.Merge(WithInfo(), [], new MergeOptions { Info = overrides });
        Assets.Save("pdfops-info-override.pdf", result.Pdf);
        Assert.Equal(result.Pdf, MergeAgain(overrides));

        using PdfDocument document = PdfDocument.Open(result.Pdf);
        DocumentInformation info = document.Information;
        Assert.Equal("Nouveau titre – été €", info.Title);
        Assert.Null(info.Author);
        Assert.Equal("Old subject", info.Subject);
        Assert.Equal("merge, pdf", info.Keywords);
        Assert.Equal("Old creator", info.Creator);
        Assert.Equal("MoretusPDF", info.Producer);
        Assert.Equal("D:20240102030405Z", info.CreationDate);
        Assert.True(info.DocumentInformationDictionary!.Data.ContainsKey("Custom"));

        // A replaced entry keeps its place; a new one is appended.
        string raw = Encoding.Latin1.GetString(result.Pdf);
        const string Value = @"(<[0-9A-F]+>|\([^)]*\))";
        Assert.Matches($"<< /Title {Value} /Subject {Value} /Keywords {Value} /Creator {Value} /CreationDate {Value} /Custom {Value} /Producer {Value} >>", raw);
        Assert.DoesNotContain("/Metadata", raw, StringComparison.Ordinal);
    }

    [Fact]
    public void ClearAll_drops_the_dictionary_and_writes_only_the_fields_set()
    {
        MergeResult cleared = PdfMerger.Merge(WithInfo(), [], new MergeOptions { Info = new DocumentInfoOverride { ClearAll = true } });
        MergeResult titled = PdfMerger.Merge(WithInfo(), [], new MergeOptions { Info = new DocumentInfoOverride { ClearAll = true, Title = "Only", Author = string.Empty } });
        Assets.Save("pdfops-info-clear.pdf", cleared.Pdf);
        Assets.Save("pdfops-info-clear-title.pdf", titled.Pdf);

        using PdfDocument clearedDocument = PdfDocument.Open(cleared.Pdf);
        Assert.Null(clearedDocument.Structure.Trailer.Info);
        string raw = Encoding.Latin1.GetString(cleared.Pdf);
        Assert.DoesNotContain("/Metadata", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("/Info", raw, StringComparison.Ordinal);

        using PdfDocument titledDocument = PdfDocument.Open(titled.Pdf);
        Assert.Equal("Only", titledDocument.Information.Title);
        Assert.Equal(["Title"], titledDocument.Information.DocumentInformationDictionary!.Data.Keys);
    }

    [Fact]
    public void A_base_without_information_gets_only_the_fields_set()
    {
        byte[] bare = PdfOpsPageSelectionMergeTests.ThreePages();
        MergeResult titled = PdfMerger.Merge(bare, [], new MergeOptions { Info = new DocumentInfoOverride { Title = "Title", Subject = string.Empty } });
        MergeResult empty = PdfMerger.Merge(bare, [], new MergeOptions { Info = new DocumentInfoOverride() });
        Assets.Save("pdfops-info-new.pdf", titled.Pdf);
        Assets.Save("pdfops-info-none.pdf", empty.Pdf);

        using PdfDocument titledDocument = PdfDocument.Open(titled.Pdf);
        Assert.Equal(["Title"], titledDocument.Information.DocumentInformationDictionary!.Data.Keys);
        using PdfDocument emptyDocument = PdfDocument.Open(empty.Pdf);
        Assert.Null(emptyDocument.Structure.Trailer.Info);
        Assert.Equal(PdfMerger.Merge(bare, []).Pdf, empty.Pdf);
    }

    [Fact]
    public void Without_an_override_the_base_information_is_copied_as_it_is()
    {
        Assert.Equal(PdfMerger.Merge(WithInfo(), []).Pdf, PdfMerger.Merge(WithInfo(), [], new MergeOptions { Info = null }).Pdf);
        using PdfDocument document = PdfDocument.Open(PdfMerger.Merge(WithInfo(), []).Pdf);
        Assert.Equal("Old title", document.Information.Title);
    }

    [Fact]
    public void A_removed_or_replaced_value_held_in_its_own_object_is_not_copied()
    {
        string author = Convert.ToHexString(Encoding.Latin1.GetBytes("Jane Doe"));
        string title = Convert.ToHexString(Encoding.Latin1.GetBytes("Secret title"));
        byte[] pdf = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 /MediaBox [0 0 300 300] >>",
            $"<< /Type /Page /Parent 2 0 R /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
            HandPdf.Stream(HandPdf.Texts(("Page one", 10, 150))),
            "<< /Author 6 0 R /Title 7 0 R /Subject 8 0 R >>",
            "(Jane Doe)",
            "(Secret title)",
            "(Kept subject)");
        pdf = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(pdf).Replace("/Root 1 0 R", "/Root 1 0 R /Info 5 0 R", StringComparison.Ordinal));

        string kept = Encoding.Latin1.GetString(PdfMerger.Merge(pdf, []).Pdf);
        Assert.Contains(author, kept, StringComparison.Ordinal);
        MergeResult result = PdfMerger.Merge(pdf, [], new MergeOptions { Info = new DocumentInfoOverride { Author = string.Empty, Title = "Public title" } });
        Assets.Save("pdfops-info-indirect.pdf", result.Pdf);
        string raw = Encoding.Latin1.GetString(result.Pdf);
        Assert.DoesNotContain(author, raw, StringComparison.Ordinal);
        Assert.DoesNotContain(title, raw, StringComparison.Ordinal);
        using PdfDocument document = PdfDocument.Open(result.Pdf);
        Assert.Equal(("Public title", null, "Kept subject"), (document.Information.Title, document.Information.Author, document.Information.Subject));
    }

    private static byte[] MergeAgain(DocumentInfoOverride overrides) =>
        PdfMerger.Merge(WithInfo(), [], new MergeOptions { Info = overrides with { } }).Pdf;

    /// <summary>One page, an information dictionary held in an indirect object, and a catalog XMP packet.</summary>
    private static byte[] WithInfo()
    {
        byte[] pdf = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R /Metadata 5 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 /MediaBox [0 0 300 300] >>",
            $"<< /Type /Page /Parent 2 0 R /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
            HandPdf.Stream(HandPdf.Texts(("Page one", 10, 150))),
            HandPdf.Stream("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>", " /Type /Metadata /Subtype /XML"),
            "<< /Title (Old title) /Author (Old author) /Subject (Old subject) /Keywords (old) /Creator (Old creator) /CreationDate (D:20240102030405Z) /Custom (kept) >>");
        string text = Encoding.Latin1.GetString(pdf).Replace("/Root 1 0 R", "/Root 1 0 R /Info 6 0 R", StringComparison.Ordinal);
        return Encoding.Latin1.GetBytes(text);
    }
}
