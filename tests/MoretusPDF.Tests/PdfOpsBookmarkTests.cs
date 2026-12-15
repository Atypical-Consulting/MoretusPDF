using System.Text;
using MoretusPDF.Fluent;
using MoretusPDF.Operations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Outline;
using UglyToad.PdfPig.Tokens;

namespace MoretusPDF.Tests;

/// <summary>Merge keeps the base document's bookmarks and adds one per named group.</summary>
public sealed class PdfOpsBookmarkTests
{
    [Fact]
    public void Base_bookmarks_are_kept_and_named_groups_get_a_bookmark_to_their_first_page()
    {
        byte[] external = SampleDocuments.Simple("External document").GeneratePdf();
        byte[] broken = "%PDF-1.7 broken"u8.ToArray();
        MergeGroup[] groups =
        [
            new(SampleDocuments.Simple("Separator A").GeneratePdf(), [external, external], "Annexe A – Cartes é€"),
            new(null, [broken, external], "Formulaires"),
            new(null, [broken], "Empty group"),
            new(SampleDocuments.Simple("Unnamed separator").GeneratePdf(), [external], null),
        ];

        MergeResult result = PdfMerger.Merge(BaseWithOutline(), groups);
        Assets.Save("pdfops-bookmarks.pdf", result.Pdf);
        Assert.Equal(result.Pdf, PdfMerger.Merge(BaseWithOutline(), groups).Pdf);

        // Pages: 3 base, then separator A (4), two externals (5, 6), Formulaires (7), unnamed (8, 9).
        IReadOnlyList<string> texts = PdfPigCheck.ReopenStrictAndLenient(result.Pdf);
        Assert.Equal(9, texts.Count);
        Assert.Contains("Separator A", texts[3], StringComparison.Ordinal);
        Assert.Contains("External document", texts[6], StringComparison.Ordinal);

        using PdfDocument document = PdfDocument.Open(result.Pdf);
        Assert.True(document.TryGetBookmarks(out Bookmarks? bookmarks));
        Assert.Equal(
            [("Chapter 1", 1), ("Chapter 2", 2), ("Annexe A – Cartes é€", 4), ("Formulaires", 7)],
            bookmarks.Roots.Select(n => (n.Title, PageOf(n))));
        BookmarkNode section = Assert.Single(bookmarks.Roots[1].Children);
        Assert.Equal(("Section 2.1", 3, 1), (section.Title, PageOf(section), section.Level));

        // PdfPig 0.1.16 drops bookmarks whose /Dest is a string of the /Dests name tree (PDFium
        // resolves it to page 2), so prove that one through the objects: the copied tree maps
        // "second" onto the merged document's second page.
        Assert.Contains("/Dest <7365636F6E64>", Encoding.Latin1.GetString(result.Pdf), StringComparison.Ordinal);
        DictionaryToken catalog = document.Structure.Catalog.CatalogDictionary;
        DictionaryToken tree = Resolve<DictionaryToken>(document, Resolve<DictionaryToken>(document, catalog.Data["Names"]).Data["Dests"]);
        ArrayToken entries = Resolve<ArrayToken>(document, tree.Data["Names"]);
        Assert.Equal("second", Assert.IsType<HexToken>(entries.Data[0]).Data);
        ArrayToken kids = Resolve<ArrayToken>(document, Resolve<DictionaryToken>(document, catalog.Data["Pages"]).Data["Kids"]);
        Assert.Equal(kids.Data[1], Resolve<ArrayToken>(document, entries.Data[1]).Data[0]);

        // Root count: 5 top-level items plus the open child of Chapter 2.
        Assert.Contains("/Type /Outlines", Encoding.Latin1.GetString(result.Pdf), StringComparison.Ordinal);
        Assert.Matches(@"/Type /Outlines /First \d+ 0 R /Last \d+ 0 R /Count 6 >>", Encoding.Latin1.GetString(result.Pdf));
    }

    [Fact]
    public void Without_names_and_base_bookmarks_no_outline_is_written()
    {
        byte[] external = SampleDocuments.Simple("External").GeneratePdf();
        MergeResult result = PdfMerger.Merge(SampleDocuments.Simple("Base").GeneratePdf(), [new MergeGroup(null, [external])]);
        Assert.DoesNotContain("/Outlines", Encoding.Latin1.GetString(result.Pdf), StringComparison.Ordinal);
        using PdfDocument document = PdfDocument.Open(result.Pdf);
        Assert.False(document.TryGetBookmarks(out _));
    }

    [Fact]
    public void A_cyclic_outline_in_the_base_document_is_copied_once_without_hanging()
    {
        byte[] cyclic = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R /Outlines 5 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
            HandPdf.Stream(HandPdf.Texts(("Cyclic", 10, 100))),
            "<< /Type /Outlines /First 6 0 R /Last 7 0 R /Count 2 >>",
            "<< /Title (One) /Parent 5 0 R /Next 7 0 R /Dest [3 0 R /Fit] >>",
            "<< /Title (Two) /Parent 5 0 R /Prev 6 0 R /Next 6 0 R /Dest [3 0 R /Fit] >>");

        MergeResult result = PdfMerger.Merge(cyclic, [new MergeGroup(null, [cyclic], "Again")]);
        Assets.Save("pdfops-bookmarks-cyclic.pdf", result.Pdf);
        _ = PdfPigCheck.ReopenStrictAndLenient(result.Pdf);
        using PdfDocument document = PdfDocument.Open(result.Pdf);
        Assert.True(document.TryGetBookmarks(out Bookmarks? bookmarks));
        Assert.Equal([("One", 1), ("Two", 1), ("Again", 2)], bookmarks.Roots.Select(n => (n.Title, PageOf(n))));
    }

    private static T Resolve<T>(PdfDocument document, IToken token)
        where T : IToken =>
        Assert.IsType<T>(token is IndirectReferenceToken reference ? document.Structure.GetObject(reference.Data).Data : token);

    private static int PageOf(BookmarkNode node) => node switch
    {
        DocumentBookmarkNode document => document.PageNumber,
        _ => throw new InvalidOperationException($"{node.Title} is not a page bookmark: {node.GetType().Name}"),
    };

    /// <summary>
    /// Three pages with an outline using every kind of destination: an explicit array, a GoTo
    /// action, a name from the catalog /Dests dictionary and a string from the /Dests name tree.
    /// </summary>
    private static byte[] BaseWithOutline() => HandPdf.Build(
        "<< /Type /Catalog /Pages 2 0 R /Outlines 9 0 R /Dests 14 0 R /Names << /Dests 15 0 R >> >>",
        "<< /Type /Pages /Kids [3 0 R 4 0 R 5 0 R] /Count 3 /MediaBox [0 0 300 300] >>",
        $"<< /Type /Page /Parent 2 0 R /Resources {HandPdf.Helvetica} /Contents 6 0 R >>",
        $"<< /Type /Page /Parent 2 0 R /Resources {HandPdf.Helvetica} /Contents 7 0 R >>",
        $"<< /Type /Page /Parent 2 0 R /Resources {HandPdf.Helvetica} /Contents 8 0 R >>",
        HandPdf.Stream(HandPdf.Texts(("Base page one", 10, 150))),
        HandPdf.Stream(HandPdf.Texts(("Base page two", 10, 150))),
        HandPdf.Stream(HandPdf.Texts(("Base page three", 10, 150))),
        "<< /Type /Outlines /First 10 0 R /Last 12 0 R /Count 4 >>",
        "<< /Title (Chapter 1) /Parent 9 0 R /Next 11 0 R /Dest [3 0 R /XYZ 0 300 0] >>",
        "<< /Title (Chapter 2) /Parent 9 0 R /Prev 10 0 R /Next 12 0 R /First 13 0 R /Last 13 0 R /Count 1 /A << /S /GoTo /D [4 0 R /Fit] >> >>",
        "<< /Title (Old named destination) /Parent 9 0 R /Prev 11 0 R /Dest (second) >>",
        "<< /Title (Section 2.1) /Parent 11 0 R /Dest /third >>",
        "<< /third [5 0 R /Fit] >>",
        "<< /Names [(second) [4 0 R /Fit]] >>");
}
