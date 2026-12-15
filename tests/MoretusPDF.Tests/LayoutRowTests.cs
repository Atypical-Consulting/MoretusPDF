using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;

namespace MoretusPDF.Tests;

/// <summary>Row.AutoItem mixed with relative and constant items.</summary>
public sealed class LayoutRowTests
{
    [Fact]
    public void Auto_relative_and_constant_items_share_the_width_exactly()
    {
        byte[] pdf = Placed.Page(content => content.Row(row =>
        {
            row.Spacing(5);
            row.AutoItem().Text("AUTO");
            row.RelativeItem().Background("#00FF00").Text("REL");
            row.ConstantItem(50).Background("#0000FF").Text("CONST");
            row.RelativeItem(3).Background("#FF0000").Text("REL3");
            row.AutoItem().Text("Z");
        }));
        Assets.Save("layout-row-auto.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        List<PlacedRect> rects = Placed.Rects(pdf);
        PlacedWord auto = words.Single("AUTO");
        PlacedWord last = words.Single("Z");
        PlacedRect relative = Assert.Single(rects, r => r.Color == "#00FF00");
        PlacedRect constant = Assert.Single(rects, r => r.Color == "#0000FF");
        PlacedRect relative3 = Assert.Single(rects, r => r.Color == "#FF0000");

        Assert.Equal(20, auto.Left, Placed.Tolerance);
        Assert.Equal(auto.Right + 5, relative.Left, Placed.Tolerance);
        Assert.Equal(relative.Right + 5, constant.Left, Placed.Tolerance);
        Assert.Equal(50, constant.Width, Placed.Tolerance);
        Assert.Equal(constant.Right + 5, relative3.Left, Placed.Tolerance);
        Assert.Equal(relative3.Right + 5, last.Left, Placed.Tolerance);
        Assert.Equal(280, last.Right, Placed.Tolerance);
        Assert.Equal(3 * relative.Width, relative3.Width, 0.01);
    }

    [Fact]
    public void AutoItem_is_as_wide_as_its_longest_line()
    {
        byte[] pdf = Placed.Page(content => content.Row(row =>
        {
            row.AutoItem().Text("short\nmuch longer line");
            row.RelativeItem().Text("NEXT");
        }));

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal(words.Single("line").Right, words.Single("NEXT").Left, Placed.Tolerance);
        Assert.Equal(words.Single("short").Baseline, words.Single("NEXT").Baseline, Placed.Tolerance);
    }

    [Fact]
    public void AutoItem_content_flows_over_pages_exactly_once()
    {
        byte[] pdf = Placed.Page(content => content.Row(row =>
        {
            row.AutoItem().Column(column =>
            {
                for (int i = 0; i < 60; i++)
                {
                    column.Item().Text($"A{i}");
                }
            });
            row.RelativeItem().PaddingLeft(4).Text("RIGHT");
        }));
        Assets.Save("layout-row-auto-pages.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.True(Placed.PageCount(pdf) >= 3);
        int previousPage = 1;
        for (int i = 0; i < 60; i++)
        {
            PlacedWord word = words.Single($"A{i}");
            Assert.True(word.Page >= previousPage);
            previousPage = word.Page;
        }

        Assert.Equal(1, words.Single("RIGHT").Page);
        Placed.AssertInsideContentArea(pdf);
    }

    [Fact]
    public void AutoItem_wider_than_the_page_is_a_layout_error() =>
        Assert.Throws<DocumentLayoutException>(() => Placed.Page(content => content.Row(row =>
        {
            row.AutoItem().Text(new string('W', 40));
            row.RelativeItem().Text("x");
        })));
}
