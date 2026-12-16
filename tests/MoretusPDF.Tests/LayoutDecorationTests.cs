using System.Globalization;
using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;

namespace MoretusPDF.Tests;

/// <summary>Decoration repeats its Before and After blocks on every page its content spans.</summary>
public sealed class LayoutDecorationTests
{
    private const int Items = 120;

    private static void Numbered(ColumnDescriptor column)
    {
        for (int i = 0; i < Items; i++)
        {
            column.Item().Text($"item{i}");
        }
    }

    [Fact]
    public void Before_and_after_repeat_on_every_page_around_the_content()
    {
        byte[] pdf = Placed.Page(content => content.Decoration(decoration =>
        {
            decoration.Before().Text("TOP");
            decoration.Content().Column(Numbered);
            decoration.After().Text("BOTTOM");
        }));
        Assets.Save("layout-decoration.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        int pages = Placed.PageCount(pdf);
        Assert.True(pages >= 3);
        Assert.Equal(Enumerable.Range(1, pages), words.Where(w => w.Text == "TOP").Select(w => w.Page));
        Assert.Equal(Enumerable.Range(1, pages), words.Where(w => w.Text == "BOTTOM").Select(w => w.Page));
        for (int page = 1; page <= pages; page++)
        {
            List<PlacedWord> body = [.. words.Where(w => w.Page == page && w.Text.StartsWith("item", StringComparison.Ordinal))];
            Assert.NotEmpty(body);
            PlacedWord top = words.Single(w => w.Page == page && w.Text == "TOP");
            PlacedWord bottom = words.Single(w => w.Page == page && w.Text == "BOTTOM");
            Assert.True(top.Bottom <= body.Min(w => w.Top) + Placed.Tolerance);
            Assert.True(bottom.Top >= body.Max(w => w.Bottom) - Placed.Tolerance);
            Assert.True(bottom.Bottom <= 380.5);
        }

        int[] order = [.. words.Where(w => w.Text.StartsWith("item", StringComparison.Ordinal)).Select(w => int.Parse(w.Text[4..], CultureInfo.InvariantCulture))];
        Assert.Equal(Enumerable.Range(0, Items), order);
        Placed.AssertInsideContentArea(pdf);
    }

    [Fact]
    public void Empty_before_and_after_leave_the_content_where_it_would_be_alone()
    {
        byte[] bare = Placed.Page(content => content.Column(Numbered));
        byte[] decorated = Placed.Page(content => content.Decoration(decoration =>
            decoration.Content().Column(Numbered)));
        Assets.Save("layout-decoration-empty.pdf", decorated);

        List<PlacedWord> expected = Placed.Words(bare);
        List<PlacedWord> actual = Placed.Words(decorated);
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].Page, actual[i].Page);
            Assert.Equal(expected[i].Left, actual[i].Left, Placed.Tolerance);
            Assert.Equal(expected[i].Baseline, actual[i].Baseline, Placed.Tolerance);
        }
    }

    [Fact]
    public void Decoration_inside_a_column_item_paginates_through_the_parent()
    {
        byte[] pdf = Placed.Page(content => content.Column(outer =>
        {
            outer.Item().Text("INTRO");
            outer.Item().Decoration(decoration =>
            {
                decoration.Before().Text("TOP");
                decoration.Content().Column(Numbered);
            });
        }));
        Assets.Save("layout-decoration-nested.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal(Enumerable.Range(1, Placed.PageCount(pdf)), words.Where(w => w.Text == "TOP").Select(w => w.Page));
        Assert.Equal(Items, words.Count(w => w.Text.StartsWith("item", StringComparison.Ordinal)));
    }

    [Fact]
    public void Before_and_after_taller_than_the_page_cannot_be_laid_out()
    {
        Assert.Throws<DocumentLayoutException>(() => Placed.Page(content => content.Decoration(decoration =>
        {
            decoration.Before().Height(200);
            decoration.Content().Text("never");
            decoration.After().Height(200);
        })));
    }

    [Fact]
    public void Each_slot_is_the_same_container_when_asked_twice()
    {
        Placed.Page(content => content.Decoration(decoration =>
        {
            Assert.Same(decoration.Before(), decoration.Before());
            Assert.Same(decoration.Content(), decoration.Content());
            Assert.Same(decoration.After(), decoration.After());
        }));
    }

    [Fact]
    public void Decoration_inside_a_table_cell_paginates_through_the_table()
    {
        byte[] pdf = Placed.Page(content => content.Table(table =>
        {
            table.ColumnsDefinition(columns => columns.RelativeColumn());
            table.Cell().Text("INTRO");
            table.Cell().Decoration(decoration =>
            {
                decoration.Before().Text("TOP");
                decoration.Content().Column(Numbered);
                decoration.After().Text("BOTTOM");
            });
        }));
        Assets.Save("layout-decoration-table-cell.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        int pages = Placed.PageCount(pdf);
        Assert.True(pages >= 3);
        Assert.Equal(Enumerable.Range(1, pages), words.Where(w => w.Text == "TOP").Select(w => w.Page));
        Assert.Equal(Enumerable.Range(1, pages), words.Where(w => w.Text == "BOTTOM").Select(w => w.Page));
        int[] order = [.. words.Where(w => w.Text.StartsWith("item", StringComparison.Ordinal)).Select(w => int.Parse(w.Text[4..], CultureInfo.InvariantCulture))];
        Assert.Equal(Enumerable.Range(0, Items), order);
    }
}
