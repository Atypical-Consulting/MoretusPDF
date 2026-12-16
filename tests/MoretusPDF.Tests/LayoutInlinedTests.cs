using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;

namespace MoretusPDF.Tests;

/// <summary>Inlined wraps items into lines, aligns them in each line and breaks pages between lines.</summary>
public sealed class LayoutInlinedTests
{
    private const string Fill = "#0000FF";

    // A 300 pt wide content area at (20, 20); its height is the page height minus 40.
    private static byte[] Inlined(Action<InlinedDescriptor> handler, float pageHeight = 400) =>
        Placed.Page(content => content.Inlined(handler), page => page.Size(340, pageHeight));

    private static void Box(InlinedDescriptor inlined, float height = 20) =>
        inlined.Item().Width(50).Height(height).Background(Fill);

    private static List<PlacedRect> Boxes(byte[] pdf) =>
        [.. Placed.Rects(pdf).Where(r => r.Color == Fill).OrderBy(r => r.Page).ThenBy(r => Math.Round(r.Top)).ThenBy(r => r.Left)];

    [Fact]
    public void Items_wrap_into_lines_and_continue_on_the_next_page_between_lines()
    {
        // 200 pt of content height: 7 lines of 20 pt, 10 pt apart, fit on a page.
        byte[] pdf = Inlined(
            inlined =>
            {
                inlined.Spacing(10);
                for (int i = 0; i < 40; i++)
                {
                    Box(inlined);
                }
            },
            pageHeight: 240);
        Assets.Save("layout-inlined-pages.pdf", pdf);

        List<PlacedRect> boxes = Boxes(pdf);
        Assert.Equal(2, Placed.PageCount(pdf));
        Assert.Equal(40, boxes.Count);
        Assert.Equal(35, boxes.Count(b => b.Page == 1));
        for (int i = 0; i < boxes.Count; i++)
        {
            int index = i < 35 ? i : i - 35;
            Assert.Equal(50, boxes[i].Width, Placed.Tolerance);
            Assert.Equal(20, boxes[i].Height, Placed.Tolerance);
            Assert.Equal(20 + (60 * (index % 5)), boxes[i].Left, Placed.Tolerance);
            Assert.Equal(20 + (30 * (index / 5)), boxes[i].Top, Placed.Tolerance);
            Assert.True(boxes[i].Bottom <= 220 + Placed.Tolerance);
        }
    }

    [Theory]
    [InlineData("left", 20, 80, 140)]
    [InlineData("center", 85, 145, 205)]
    [InlineData("right", 150, 210, 270)]
    [InlineData("justify", 20, 145, 270)]
    [InlineData("space-around", 41.667, 145, 248.333)]
    public void Alignment_distributes_the_free_width_of_a_line(string alignment, double a, double b, double c)
    {
        byte[] pdf = Inlined(inlined =>
        {
            inlined.HorizontalSpacing(10);
            switch (alignment)
            {
                case "left":
                    inlined.AlignLeft();
                    break;
                case "center":
                    inlined.AlignCenter();
                    break;
                case "right":
                    inlined.AlignRight();
                    break;
                case "justify":
                    inlined.AlignJustify();
                    break;
                default:
                    inlined.AlignSpaceAround();
                    break;
            }

            Box(inlined);
            Box(inlined);
            Box(inlined);
        });
        Assets.Save($"layout-inlined-align-{alignment}.pdf", pdf);

        Assert.Equal([a, b, c], Boxes(pdf).Select(r => Math.Round(r.Left, 3)));
    }

    [Theory]
    [InlineData("top", 20)]
    [InlineData("middle", 30)]
    [InlineData("bottom", 40)]
    public void Baseline_places_shorter_items_in_the_line(string baseline, double shortTop)
    {
        byte[] pdf = Inlined(inlined =>
        {
            switch (baseline)
            {
                case "top":
                    inlined.BaselineTop();
                    break;
                case "middle":
                    inlined.BaselineMiddle();
                    break;
                default:
                    inlined.BaselineBottom();
                    break;
            }

            Box(inlined, 40);
            Box(inlined, 20);
            Box(inlined, 40);
        });
        Assets.Save($"layout-inlined-baseline-{baseline}.pdf", pdf);

        List<PlacedRect> boxes = [.. Placed.Rects(pdf).Where(r => r.Color == Fill).OrderBy(r => r.Left)];
        Assert.Equal(20, boxes[0].Top, Placed.Tolerance);
        Assert.Equal(shortTop, boxes[1].Top, Placed.Tolerance);
        Assert.Equal(20, boxes[2].Top, Placed.Tolerance);
        Assert.Equal(boxes[0].Right, boxes[1].Left, Placed.Tolerance);
    }

    [Fact]
    public void No_items_take_no_space()
    {
        byte[] alone = Placed.Page(content => content.Column(column => column.Item().Text("after")));
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Inlined(_ => { });
            column.Item().Text("after");
        }));
        Assets.Save("layout-inlined-empty.pdf", pdf);

        Assert.Equal(Placed.Words(alone).Single("after").Baseline, Placed.Words(pdf).Single("after").Baseline, Placed.Tolerance);
    }

    [Fact]
    public void An_item_taller_than_the_page_cannot_be_laid_out()
    {
        Assert.Throws<DocumentLayoutException>(() => Inlined(inlined => Box(inlined, 500)));
    }

    [Fact]
    public void Invalid_spacing_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Inlined(inlined => inlined.Spacing(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Inlined(inlined => inlined.VerticalSpacing(float.NaN)));
    }

    [Fact]
    public void A_full_line_stays_on_the_page_when_the_next_item_does_not_fit_there()
    {
        // 200 pt of content height, 100 pt of it taken: the 150 pt item cannot be placed here, but it would not
        // have joined the first line anyway, so that line stays on page 1.
        byte[] pdf = Placed.Page(
            content => content.Column(column =>
            {
                column.Item().Height(100);
                column.Item().Inlined(inlined =>
                {
                    inlined.Spacing(10);
                    for (int i = 0; i < 5; i++)
                    {
                        Box(inlined);
                    }

                    inlined.Item().Width(280).Height(150).Background(Fill);
                });
            }),
            page => page.Size(340, 240));
        Assets.Save("layout-inlined-tall-next-line.pdf", pdf);

        List<PlacedRect> boxes = Boxes(pdf);
        Assert.Equal(6, boxes.Count);
        Assert.All(boxes.Take(5), b => Assert.Equal((1, 120d), (b.Page, Math.Round(b.Top, 2))));
        Assert.Equal((2, 20d), (boxes[5].Page, Math.Round(boxes[5].Top, 2)));
    }

    [Fact]
    public void Inlined_drawn_on_every_page_repeats_in_full()
    {
        byte[] pdf = Placed.Page(content => content.Decoration(decoration =>
        {
            decoration.Before().Inlined(inlined =>
            {
                inlined.Item().Text("tag");
                inlined.Item().Text("chip");
            });
            decoration.Content().Column(column =>
            {
                for (int i = 0; i < 60; i++)
                {
                    column.Item().Text($"item{i}");
                }
            });
        }));
        Assets.Save("layout-inlined-repeated.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        int pages = Placed.PageCount(pdf);
        Assert.True(pages >= 2);
        Assert.Equal(Enumerable.Range(1, pages), words.Where(w => w.Text == "tag").Select(w => w.Page));
        Assert.Equal(Enumerable.Range(1, pages), words.Where(w => w.Text == "chip").Select(w => w.Page));
    }
}
