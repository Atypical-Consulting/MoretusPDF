using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>Grid packs items of a column span into rows of a 12-column (or custom) grid.</summary>
public sealed class LayoutGridTests
{
    private const string Fill = "#FF0000";

    // 340 pt page with 20 pt margins: a 300 pt wide content area starting at x = 20.
    private static byte[] Grid(Action<GridDescriptor> handler) =>
        Placed.Page(content => content.Grid(handler), page => page.Size(340, 400));

    private static List<PlacedRect> Boxes(byte[] pdf) =>
        [.. Placed.Rects(pdf).Where(r => r.Color == Fill).OrderBy(r => Math.Round(r.Top)).ThenBy(r => r.Left)];

    private static void Box(IContainer item) => item.Background(Fill).Height(20);

    [Fact]
    public void Items_pack_into_rows_by_their_column_span()
    {
        byte[] pdf = Grid(grid =>
        {
            grid.Columns(12);
            grid.Spacing(10);
            foreach (int span in new[] { 6, 6, 4, 4, 4 })
            {
                Box(grid.Item(span));
            }
        });
        Assets.Save("layout-grid-rows.pdf", pdf);

        List<PlacedRect> boxes = Boxes(pdf);
        Assert.Equal(5, boxes.Count);
        double rowTop = boxes[0].Top;
        Assert.All(boxes.Take(2), b => Assert.Equal(rowTop, b.Top, Placed.Tolerance));
        Assert.All(boxes.Take(2), b => Assert.Equal(145, b.Width, Placed.Tolerance));
        Assert.Equal(20, boxes[0].Left, Placed.Tolerance);
        Assert.Equal(175, boxes[1].Left, Placed.Tolerance);

        double[] lefts = [20, 123.333, 226.667];
        for (int i = 0; i < 3; i++)
        {
            PlacedRect box = boxes[2 + i];
            Assert.Equal(rowTop + 30, box.Top, Placed.Tolerance);
            Assert.Equal(93.333, box.Width, Placed.Tolerance);
            Assert.Equal(lefts[i], box.Left, Placed.Tolerance);
        }
    }

    [Theory]
    [InlineData("left", 20, 123.333)]
    [InlineData("center", 20 + 45 + 10, 20 + 45 + 10 + 90 + 10)]
    [InlineData("right", 20 + 103.333, 20 + 206.667)]
    public void Unused_columns_are_placed_by_the_alignment(string alignment, double first, double second)
    {
        byte[] pdf = Grid(grid =>
        {
            grid.Spacing(10);
            switch (alignment)
            {
                case "left":
                    grid.AlignLeft();
                    break;
                case "center":
                    grid.AlignCenter();
                    break;
                default:
                    grid.AlignRight();
                    break;
            }

            Box(grid.Item(4));
            Box(grid.Item(4));
        });
        Assets.Save($"layout-grid-align-{alignment}.pdf", pdf);

        List<PlacedRect> boxes = Boxes(pdf);
        Assert.Equal(2, boxes.Count);
        Assert.Equal(first, boxes[0].Left, Placed.Tolerance);
        Assert.Equal(second, boxes[1].Left, Placed.Tolerance);
    }

    [Fact]
    public void An_item_wider_than_the_grid_is_clamped_to_one_full_row()
    {
        byte[] pdf = Grid(grid =>
        {
            grid.Columns(4);
            Box(grid.Item(9));
            Box(grid.Item(2));
        });
        Assets.Save("layout-grid-clamp.pdf", pdf);

        List<PlacedRect> boxes = Boxes(pdf);
        Assert.Equal(300, boxes[0].Width, Placed.Tolerance);
        Assert.Equal(150, boxes[1].Width, Placed.Tolerance);
        Assert.Equal(boxes[0].Bottom, boxes[1].Top, Placed.Tolerance);
    }

    [Fact]
    public void Invalid_columns_and_spacing_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Grid(grid => grid.Columns(0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Grid(grid => grid.Item(0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Grid(grid => grid.Spacing(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Grid(grid => grid.HorizontalSpacing(float.NaN)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Grid(grid => grid.VerticalSpacing(float.PositiveInfinity)));
    }

    [Fact]
    public void Full_rows_are_placed_the_same_under_every_alignment()
    {
        List<double[]> layouts = [];
        foreach (Action<GridDescriptor> align in new Action<GridDescriptor>[] { g => g.AlignLeft(), g => g.AlignCenter(), g => g.AlignRight() })
        {
            byte[] pdf = Grid(grid =>
            {
                align(grid);
                grid.Spacing(10);
                foreach (int span in new[] { 6, 6, 4, 4, 4 })
                {
                    Box(grid.Item(span));
                }
            });
            layouts.Add([.. Boxes(pdf).SelectMany(b => new[] { Math.Round(b.Left, 2), Math.Round(b.Top, 2), Math.Round(b.Width, 2) })]);
        }

        Assert.Equal(15, layouts[0].Length);
        Assert.Equal(layouts[0], layouts[1]);
        Assert.Equal(layouts[0], layouts[2]);
    }
}
