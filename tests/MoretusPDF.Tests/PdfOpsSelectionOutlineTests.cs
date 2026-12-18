using System.Text;
using MoretusPDF.Fluent;
using MoretusPDF.Operations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Annotations;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Outline;
using UglyToad.PdfPig.Tokens;

namespace MoretusPDF.Tests;

/// <summary>A page selection keeps the bookmarks, named destinations, links and layers of kept pages only.</summary>
public sealed class PdfOpsSelectionOutlineTests
{
    [Fact]
    public void Bookmarks_and_destinations_to_removed_pages_are_dropped_and_the_rest_point_at_the_copies()
    {
        MergeOptions options = new() { BasePages = PageSelection.Of(1, 3, 4) };
        MergeResult result = PdfMerger.Merge(Fixture(), [], options);
        Assets.Save("pdfops-selection-outline.pdf", result.Pdf);
        Assert.Equal(result.Pdf, PdfMerger.Merge(Fixture(), [], options).Pdf);

        IReadOnlyList<string> texts = PdfPigCheck.ReopenStrictAndLenient(result.Pdf);
        Assert.Equal(3, texts.Count);
        string raw = Encoding.Latin1.GetString(result.Pdf);
        Assert.DoesNotContain("Page two", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("[null", raw, StringComparison.Ordinal);

        // Chapter 2 (page 2) is gone and its kept child takes its place; Section 2.2 and the
        // bookmark naming (second) pointed at page 2 too. Appendix stays closed with its child.
        using PdfDocument document = PdfDocument.Open(result.Pdf);
        Assert.True(document.TryGetBookmarks(out Bookmarks? bookmarks));
        Assert.Equal([("Chapter 1", 1), ("Section 2.1", 2), ("Appendix", 3)], bookmarks.Roots.Select(n => (n.Title, PageOf(n))));
        Assert.Empty(bookmarks.Roots[1].Children);
        BookmarkNode child = Assert.Single(bookmarks.Roots[2].Children);
        Assert.Equal(("Appendix A", 3), (child.Title, PageOf(child)));
        Assert.Matches(@"/Type /Outlines /First \d+ 0 R /Last \d+ 0 R /Count 3 >>", raw);
        Assert.Contains("/Count -1", raw, StringComparison.Ordinal);

        // Named destinations: /third (page 3, now 2) and (fourth) stay; /second2, /wrapped and (second) go.
        DictionaryToken catalog = document.Structure.Catalog.CatalogDictionary;
        ArrayToken kids = Resolve<ArrayToken>(document, Resolve<DictionaryToken>(document, catalog.Data["Pages"]).Data["Kids"]);
        DictionaryToken dests = Resolve<DictionaryToken>(document, catalog.Data["Dests"]);
        Assert.Equal(["third"], dests.Data.Keys);
        Assert.Equal(kids.Data[1], Resolve<ArrayToken>(document, dests.Data["third"]).Data[0]);
        ArrayToken names = Resolve<ArrayToken>(document, Resolve<DictionaryToken>(document, Resolve<DictionaryToken>(document, catalog.Data["Names"]).Data["Dests"]).Data["Names"]);
        Assert.Equal(2, names.Length);
        Assert.Equal("fourth", Assert.IsType<HexToken>(names.Data[0]).Data);
        Assert.Equal(kids.Data[2], Resolve<ArrayToken>(document, names.Data[1]).Data[0]);

        // Links on page 1: the three pointing at page 2 lose their target, the one to (fourth) keeps it.
        List<Annotation> links = [.. document.GetPage(1).GetAnnotations()];
        Assert.Equal(5, links.Count);
        Assert.All(links, link => Assert.False(link.AnnotationDictionary.Data.ContainsKey("Dest")));
        Assert.Equal([false, true, false, false, false], links.Select(link => link.AnnotationDictionary.Data.ContainsKey("A")));

        // The form field keeps only its widget on a kept page, and the removed page's appearance is
        // not copied; the article bead on page 2 is still reached through the thread, with no page.
        DictionaryToken field = Resolve<DictionaryToken>(document, links[4].AnnotationDictionary.Data["Parent"]);
        Assert.Single(Resolve<ArrayToken>(document, field.Data["Kids"]).Data);
        Assert.Contains("WidgetOneAppearance", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("WidgetTwoAppearance", raw, StringComparison.Ordinal);
        Assert.Contains("/Type /Bead /T ", raw, StringComparison.Ordinal);
        Assert.Contains("/P null", raw, StringComparison.Ordinal);

        // The layer survives.
        DictionaryToken layers = Resolve<DictionaryToken>(document, catalog.Data["OCProperties"]);
        Assert.Single(Resolve<ArrayToken>(document, layers.Data["OCGs"]).Data);
    }

    [Fact]
    public void An_external_selection_drops_links_to_removed_pages_through_inlined_names()
    {
        MergeResult result = PdfMerger.Merge(
            SampleDocuments.Simple("Base").GeneratePdf(),
            [MergeGroup.From(null, [new MergeDocument(Fixture(), PageSelection.Of(1, 4))])]);
        Assets.Save("pdfops-selection-external-links.pdf", result.Pdf);

        Assert.Equal(3, PdfPigCheck.ReopenStrictAndLenient(result.Pdf).Count);
        string raw = Encoding.Latin1.GetString(result.Pdf);
        Assert.DoesNotContain("Page two", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("[null", raw, StringComparison.Ordinal);

        // External names are replaced by the explicit destination: (fourth) becomes page 3 of the output.
        using PdfDocument document = PdfDocument.Open(result.Pdf);
        List<Annotation> links = [.. document.GetPage(2).GetAnnotations()];
        Assert.Equal([false, true, false, false, false], links.Select(link => link.AnnotationDictionary.Data.ContainsKey("A")));
        Assert.All(links, link => Assert.False(link.AnnotationDictionary.Data.ContainsKey("Dest")));
    }

    [Fact]
    public void Keeping_every_page_keeps_every_bookmark_and_destination()
    {
        MergeResult result = PdfMerger.Merge(Fixture(), [], new MergeOptions { BasePages = PageSelection.Parse("1-") });
        Assets.Save("pdfops-selection-all.pdf", result.Pdf);

        using PdfDocument document = PdfDocument.Open(result.Pdf);
        Assert.True(document.TryGetBookmarks(out Bookmarks? bookmarks));
        Assert.Equal(["Chapter 1", "Chapter 2", "Appendix"], bookmarks.Roots.Select(n => n.Title));
        Assert.Equal(["Section 2.1", "Section 2.2"], bookmarks.Roots[1].Children.Select(n => n.Title));
        Assert.Matches(@"/Type /Outlines /First \d+ 0 R /Last \d+ 0 R /Count 6 >>", Encoding.Latin1.GetString(result.Pdf));
        DictionaryToken dests = Resolve<DictionaryToken>(document, document.Structure.Catalog.CatalogDictionary.Data["Dests"]);
        Assert.Equal(["third", "second2", "wrapped"], dests.Data.Keys);
    }

    [Fact]
    public void A_page_selected_twice_gets_its_own_annotations()
    {
        MergeResult result = PdfMerger.Merge(Fixture(), [], new MergeOptions { BasePages = PageSelection.Of(1, 1) });
        Assets.Save("pdfops-selection-repeated-annotations.pdf", result.Pdf);

        using PdfDocument document = PdfDocument.Open(result.Pdf);
        DictionaryToken catalog = document.Structure.Catalog.CatalogDictionary;
        ArrayToken kids = Resolve<ArrayToken>(document, Resolve<DictionaryToken>(document, catalog.Data["Pages"]).Data["Kids"]);
        IndirectReference[][] annotations =
        [
            .. kids.Data.Select(kid => Resolve<ArrayToken>(document, Resolve<DictionaryToken>(document, kid).Data["Annots"]).Data.Select(a => ((IndirectReferenceToken)a).Data).ToArray()),
        ];
        Assert.Equal(5, annotations[0].Length);
        Assert.Equal(5, annotations[1].Length);
        Assert.Empty(annotations[0].Intersect(annotations[1]));

        // /P of each copy names its own page; what the copies refer to (the field) is shared.
        DictionaryToken first = Resolve<DictionaryToken>(document, new IndirectReferenceToken(annotations[0][0]));
        DictionaryToken second = Resolve<DictionaryToken>(document, new IndirectReferenceToken(annotations[1][0]));
        Assert.Equal(kids.Data[0], first.Data["P"]);
        Assert.Equal(kids.Data[1], second.Data["P"]);
        DictionaryToken firstWidget = Resolve<DictionaryToken>(document, new IndirectReferenceToken(annotations[0][4]));
        DictionaryToken secondWidget = Resolve<DictionaryToken>(document, new IndirectReferenceToken(annotations[1][4]));
        Assert.Equal(firstWidget.Data["Parent"], secondWidget.Data["Parent"]);
    }

    private static T Resolve<T>(PdfDocument document, IToken token) where T : IToken =>
        token is IndirectReferenceToken reference ? (T)document.Structure.GetObject(reference.Data).Data : (T)token;

    private static int PageOf(BookmarkNode node) => node switch
    {
        DocumentBookmarkNode document => document.PageNumber,
        _ => throw new InvalidOperationException($"{node.Title} is not a page bookmark: {node.GetType().Name}"),
    };

    /// <summary>
    /// Four pages; an outline with explicit, GoTo, named and string destinations, one open and one
    /// closed parent; a /Dests dictionary and name tree; links on page 1; one layer.
    /// </summary>
    private static byte[] Fixture() => HandPdf.Build(
        "<< /Type /Catalog /Pages 2 0 R /Outlines 11 0 R /Dests 19 0 R /Names << /Dests 20 0 R >> /OCProperties << /OCGs [21 0 R] /D << /Order [21 0 R] >> >> >>",
        "<< /Type /Pages /Kids [3 0 R 4 0 R 5 0 R 6 0 R] /Count 4 /MediaBox [0 0 300 300] >>",
        $"<< /Type /Page /Parent 2 0 R /Resources {HandPdf.Helvetica} /Contents 7 0 R /Annots [22 0 R 23 0 R 24 0 R 33 0 R 28 0 R] /B [25 0 R] >>",
        $"<< /Type /Page /Parent 2 0 R /Resources {HandPdf.Helvetica} /Contents 8 0 R /Annots [29 0 R] /B [27 0 R] >>",
        $"<< /Type /Page /Parent 2 0 R /Resources {HandPdf.Helvetica} /Contents 9 0 R >>",
        $"<< /Type /Page /Parent 2 0 R /Resources {HandPdf.Helvetica} /Contents 10 0 R >>",
        HandPdf.Stream(HandPdf.Texts(("Page one", 10, 150))),
        HandPdf.Stream(HandPdf.Texts(("Page two", 10, 150))),
        HandPdf.Stream(HandPdf.Texts(("Page three", 10, 150))),
        HandPdf.Stream(HandPdf.Texts(("Page four", 10, 150))),
        "<< /Type /Outlines /First 12 0 R /Last 15 0 R /Count 6 >>",
        "<< /Title (Chapter 1) /Parent 11 0 R /Next 13 0 R /Dest [3 0 R /XYZ 0 300 0] >>",
        "<< /Title (Chapter 2) /Parent 11 0 R /Prev 12 0 R /Next 16 0 R /First 14 0 R /Last 18 0 R /Count 2 /A << /S /GoTo /D [4 0 R /Fit] >> >>",
        "<< /Title (Section 2.1) /Parent 13 0 R /Next 18 0 R /Dest /third >>",
        "<< /Title (Appendix) /Parent 11 0 R /Prev 16 0 R /First 17 0 R /Last 17 0 R /Count -1 /Dest [6 0 R /Fit] >>",
        "<< /Title (Old named destination) /Parent 11 0 R /Prev 13 0 R /Next 15 0 R /Dest (second) >>",
        "<< /Title (Appendix A) /Parent 15 0 R /Dest [6 0 R /XYZ 0 300 0] >>",
        "<< /Title (Section 2.2) /Parent 13 0 R /Prev 14 0 R /Dest [4 0 R /Fit] >>",
        "<< /third [5 0 R /Fit] /second2 [4 0 R /Fit] /wrapped << /D [4 0 R /Fit] >> >>",
        "<< /Names [(fourth) [6 0 R /Fit] (second) [4 0 R /Fit]] >>",
        "<< /Type /OCG /Name (Layer) >>",
        "<< /Type /Annot /Subtype /Link /Rect [0 0 10 10] /Border [0 0 0] /P 3 0 R /Dest [4 0 R /Fit] >>",
        "<< /Type /Annot /Subtype /Link /Rect [10 0 20 10] /Border [0 0 0] /A << /S /GoTo /D (fourth) >> >>",
        "<< /Type /Annot /Subtype /Link /Rect [20 0 30 10] /Border [0 0 0] /Dest /second2 >>",
        "<< /Type /Bead /T 26 0 R /P 3 0 R /R [0 0 100 100] /N 27 0 R /V 27 0 R >>",
        "<< /Type /Thread /F 25 0 R >>",
        "<< /Type /Bead /T 26 0 R /P 4 0 R /R [0 0 100 100] /N 25 0 R /V 25 0 R >>",
        "<< /Type /Annot /Subtype /Widget /Rect [40 0 50 10] /P 3 0 R /Parent 30 0 R /AP << /N 31 0 R >> >>",
        "<< /Type /Annot /Subtype /Widget /Rect [40 0 50 10] /P 4 0 R /Parent 30 0 R /AP << /N 32 0 R >> >>",
        "<< /FT /Tx /T (field) /Kids [28 0 R 29 0 R] >>",
        HandPdf.Stream("% WidgetOneAppearance", " /Type /XObject /Subtype /Form /BBox [0 0 10 10]"),
        HandPdf.Stream("% WidgetTwoAppearance", " /Type /XObject /Subtype /Form /BBox [0 0 10 10]"),
        "<< /Type /Annot /Subtype /Link /Rect [30 0 40 10] /Border [0 0 0] /A << /S /GoTo /D [4 0 R /Fit] >> >>");
}
