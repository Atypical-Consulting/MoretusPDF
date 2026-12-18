using MoretusPDF.Demo.Documents.Pages;
using MoretusPDF.Demo.Documents.Tools;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using UglyToad.PdfPig;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class OrganizePlanTests
{
    /// <summary>A PDF whose page n reads "{prefix}{n}", so a readback names each page's origin.</summary>
    internal static OrganizeSource Source(string name, int pages, string prefix)
    {
        byte[] pdf = Document.Create(container =>
        {
            for (int n = 1; n <= pages; n++)
            {
                string text = $"{prefix}{n}";
                container.Page(page =>
                {
                    page.Size(PageSizes.A6);
                    page.Content().Text(text);
                });
            }
        }).GeneratePdf();
        return new OrganizeSource(name, pdf, pages);
    }

    /// <summary>The text and /Rotate of every page, read back with PdfPig.</summary>
    internal static IReadOnlyList<(string Text, int Rotation)> ReadBack(byte[] pdf)
    {
        using PdfDocument document = PdfText.Open(pdf);
        return [.. document.GetPages().Select(page => (page.Text.Trim(), page.Rotation.Value))];
    }

    private static byte[] Merge(OrganizePlan plan, string name)
    {
        byte[] pdf = plan.Merge();
        PdfValidation.Validate(pdf, $"organize-plan-{name}");
        return pdf;
    }

    [Fact]
    public void Everything_takes_every_page_of_every_file_in_order()
    {
        OrganizePlan plan = OrganizePlan.Everything([Source("a.pdf", 2, "A"), Source("b.pdf", 3, "B")]);

        Assert.Equal([new(0, 1), new(0, 2), new(1, 1), new(1, 2), new(1, 3)], plan.Pages);
        Assert.Equal(["A1", "A2", "B1", "B2", "B3"], ReadBack(Merge(plan, "everything")).Select(page => page.Text));
    }

    [Fact]
    public void Order_rotation_and_deletion_are_honoured()
    {
        OrganizeSource a = Source("a.pdf", 4, "A");
        OrganizePlan plan = new([a], [new(0, 3), new(0, 1, 90), new(0, 4, 180)]);

        IReadOnlyList<(string Text, int Rotation)> pages = ReadBack(Merge(plan, "order-rotation"));

        Assert.Equal([("A3", 0), ("A1", 90), ("A4", 180)], pages);
    }

    [Fact]
    public void Pages_of_two_files_can_be_interleaved()
    {
        OrganizePlan plan = new(
            [Source("a.pdf", 2, "A"), Source("b.pdf", 2, "B")],
            [new(1, 2), new(0, 1), new(1, 1, 270), new(0, 2)]);

        Assert.Equal([("B2", 0), ("A1", 0), ("B1", 270), ("A2", 0)], ReadBack(Merge(plan, "interleaved")));
    }

    [Fact]
    public void Compile_makes_the_file_with_most_pages_the_base_and_appends_the_rest_in_runs()
    {
        OrganizePlan plan = new(
            [Source("a.pdf", 3, "A"), Source("b.pdf", 3, "B")],
            [new(0, 1), new(0, 2), new(1, 1), new(1, 2), new(1, 3, 90), new(0, 3)]);

        OrganizeMerge merge = plan.Compile();

        Assert.Equal(0, merge.BaseSource);
        Assert.Equal("1-3", merge.BasePages.ToString());
        Assert.Equal(0, merge.BaseRotation);
        Assert.Equal([(1, "1-2", 0), (1, "3", 90)], merge.Appended.Select(run => (run.Source, run.Pages.ToString(), run.Rotation)));
        Assert.Equal("1-2,4-6,3", merge.Order?.ToString());
    }

    [Fact]
    public void Compile_needs_no_second_pass_when_the_pages_are_already_in_order()
    {
        OrganizePlan plan = new([Source("a.pdf", 3, "A"), Source("b.pdf", 1, "B")], [new(0, 3), new(0, 1), new(1, 1)]);

        OrganizeMerge merge = plan.Compile();

        Assert.Equal("3,1", merge.BasePages.ToString());
        Assert.Null(merge.Order);
    }

    [Fact]
    public void The_base_takes_the_rotation_most_of_its_pages_have()
    {
        OrganizePlan plan = new([Source("a.pdf", 3, "A")], [new(0, 1, 90), new(0, 2, 90), new(0, 3)]);

        OrganizeMerge merge = plan.Compile();

        Assert.Equal(90, merge.BaseRotation);
        Assert.Equal("1-2", merge.BasePages.ToString());
        Assert.Equal([(0, "3", 0)], merge.Appended.Select(run => (run.Source, run.Pages.ToString(), run.Rotation)));
        Assert.Equal([("A1", 90), ("A2", 90), ("A3", 0)], ReadBack(Merge(plan, "base-rotation")));
    }

    [Fact]
    public void A_rotation_adds_to_the_page_own_rotate()
    {
        OrganizeSource turned = new("turned.pdf", new OrganizePlan([Source("a.pdf", 1, "A")], [new(0, 1, 90)]).Merge(), 1);

        Assert.Equal([("A1", 270)], ReadBack(Merge(new OrganizePlan([turned], [new(0, 1, 180)]), "added-rotation")));
    }

    [Fact]
    public void The_preview_page_numbers_map_onto_the_files_in_order()
    {
        OrganizeSource[] sources = [Source("a.pdf", 2, "A"), Source("b.pdf", 3, "B")];
        PageList list = new(5);
        list.Delete([2]);
        list.Rotate([4], 90);
        list.MoveTo([5], 1);

        OrganizePlan plan = OrganizePlan.FromPreview(sources, list.Pages);

        Assert.Equal([new(1, 3), new(0, 1), new(1, 1), new(1, 2, 90)], plan.Pages);
    }

    [Fact]
    public void Take_keeps_the_chosen_positions_in_display_order()
    {
        OrganizePlan plan = OrganizePlan.Everything([Source("a.pdf", 4, "A")]);

        Assert.Equal([new(0, 2), new(0, 4)], plan.Take([3, 1]).Pages);
    }

    [Fact]
    public void A_plan_rejects_a_page_its_file_does_not_have()
    {
        OrganizeSource a = Source("a.pdf", 2, "A");

        Assert.Throws<ArgumentOutOfRangeException>(() => new OrganizePlan([a], [new(0, 3)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OrganizePlan([a], [new(1, 1)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OrganizePlan([a], [new(0, 1, 45)]));
        Assert.Throws<InvalidOperationException>(() => new OrganizePlan([a], []).Compile());
    }

    [Fact]
    public void Bookmarks_and_links_of_the_main_file_survive_for_kept_pages()
    {
        byte[] handbook = OrganizeSamples.Handbook();
        using (PdfDocument document = PdfText.Open(handbook))
        {
            Assert.Equal(6, document.NumberOfPages);
            Assert.Equal(["Appendix A", "Appendix B"], Bookmarks(document).Select(bookmark => bookmark.Title));
            Assert.Equal(3, LinkTargets(document, 1).Count);
        }

        // A foreign page first and turned, the "Working hours" chapter (page 2) deleted, the appendices swapped:
        // the handbook's pages are copied, not redrawn.
        OrganizePlan plan = new(
            [new OrganizeSource("handbook.pdf", handbook, 6), Source("extra.pdf", 1, "X")],
            [new(1, 1, 90), new(0, 1), new(0, 3), new(0, 4), new(0, 6), new(0, 5)]);
        byte[] pdf = Merge(plan, "bookmarks");

        using PdfDocument result = PdfText.Open(pdf);
        Assert.Equal(6, result.NumberOfPages);
        Assert.Equal([("Appendix A", 6), ("Appendix B", 5)], Bookmarks(result));
        Assert.StartsWith("Staff handbook", result.GetPage(2).Text, StringComparison.Ordinal);

        // The contents page keeps its three links; the two chapters still there are still their targets.
        IReadOnlyList<int?> targets = LinkTargets(result, 2);
        Assert.Equal(3, targets.Count);
        Assert.Equal([3, 4], targets.OfType<int>().Order());
    }

    /// <summary>Each bookmark's title and the page it opens.</summary>
    private static List<(string Title, int Page)> Bookmarks(PdfDocument document) =>
        document.TryGetBookmarks(out UglyToad.PdfPig.Outline.Bookmarks? bookmarks)
            ? [.. bookmarks.GetNodes().OfType<UglyToad.PdfPig.Outline.DocumentBookmarkNode>().Select(node => (node.Title, node.PageNumber))]
            : [];

    /// <summary>The page each link on <paramref name="page"/> goes to, null when it lost its target.</summary>
    private static List<int?> LinkTargets(PdfDocument document, int page) =>
        [.. document.GetPage(page).GetAnnotations()
            .Where(annotation => annotation.Type == UglyToad.PdfPig.Annotations.AnnotationType.Link)
            .Select(annotation => annotation.Action is UglyToad.PdfPig.Actions.GoToAction goTo ? goTo.Destination.PageNumber : (int?)null)];

    [Fact]
    public void Compile_imports_each_file_once_however_its_pages_are_interleaved()
    {
        OrganizePlan plan = new([Source("a.pdf", 3, "A"), Source("b.pdf", 2, "B")], [new(0, 1), new(1, 1), new(0, 2), new(1, 2), new(0, 3)]);

        OrganizeMerge merge = plan.Compile();

        Assert.Equal("1-3", merge.BasePages.ToString());
        Assert.Equal([(1, "1-2", 0)], merge.Appended.Select(run => (run.Source, run.Pages.ToString(), run.Rotation)));
        Assert.Equal("1,4,2,5,3", merge.Order?.ToString());
        Assert.Equal(["A1", "B1", "A2", "B2", "A3"], ReadBack(Merge(plan, "interleaved-once")).Select(page => page.Text));
    }

    [Fact]
    public void Links_of_an_appended_file_survive_interleaving()
    {
        byte[] handbook = OrganizeSamples.Handbook();
        PdfValidation.Validate(handbook, "organize-handbook");
        OrganizeSource main = Source("main.pdf", 7, "M");

        // main.pdf has the most pages, so it is the base; the handbook's contents and two of its chapters are
        // appended between its pages, the "Working hours" chapter left out.
        OrganizePlan plan = new(
            [main, new OrganizeSource("handbook.pdf", handbook, 6)],
            [new(0, 1), new(1, 1), new(0, 2), new(1, 3), new(0, 3), new(1, 4), new(0, 4), new(0, 5), new(0, 6), new(0, 7)]);

        using PdfDocument result = PdfText.Open(Merge(plan, "appended-links"));
        Assert.StartsWith("Staff handbook", result.GetPage(2).Text, StringComparison.Ordinal);
        IReadOnlyList<int?> targets = LinkTargets(result, 2);
        Assert.Equal(3, targets.Count);
        Assert.Equal([4, 6], targets.OfType<int>().Order());
    }

    [Fact]
    public void A_page_turned_unlike_the_rest_of_its_file_loses_its_links()
    {
        // The documented limit: a MergeDocument has one rotation, so the turned contents page is imported on its own.
        OrganizePlan plan = new([new OrganizeSource("handbook.pdf", OrganizeSamples.Handbook(), 6)], [new(0, 1, 90), new(0, 2), new(0, 3), new(0, 4)]);

        Assert.Equal([(0, "1", 90)], plan.Compile().Appended.Select(run => (run.Source, run.Pages.ToString(), run.Rotation)));
        using PdfDocument result = PdfText.Open(Merge(plan, "turned-links"));
        Assert.Equal(90, result.GetPage(1).Rotation.Value);
        Assert.All(LinkTargets(result, 1), Assert.Null);
    }
}
