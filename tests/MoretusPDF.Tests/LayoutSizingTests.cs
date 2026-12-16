using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>Extend, Unconstrained and AspectRatio, proven by where glyphs and backgrounds land.</summary>
public sealed class LayoutSizingTests
{
    [Fact]
    public void ExtendHorizontal_takes_the_full_width_so_inner_alignment_reaches_the_right_edge()
    {
        double Right(bool extend) => Placed.Words(Placed.Page(content =>
        {
            // Padding(0) separates the two alignments, which would otherwise merge into one element.
            IContainer centred = content.AlignCenter().Padding(0);
            (extend ? centred.ExtendHorizontal() : centred).AlignRight().Text("X");
        })).Single("X").Right;

        Assert.Equal(280, Right(extend: true), Placed.Tolerance);
        Assert.True(Right(extend: false) < 160);
    }

    [Fact]
    public void ExtendVertical_takes_the_full_height_so_inner_alignment_reaches_the_bottom()
    {
        static double Baseline(byte[] pdf) => Placed.Words(pdf).Single("Y").Baseline;
        byte[] extended = Placed.Page(content => content.Height(200).AlignMiddle().ExtendVertical().AlignBottom().Text("Y"));
        byte[] top = Placed.Page(content => content.Text("Y"));
        byte[] twoLines = Placed.Page(content => content.Column(c =>
        {
            c.Item().Text("A");
            c.Item().Text("Y");
        }));
        double ascent = Baseline(top) - 20;
        double lineHeight = Baseline(twoLines) - Baseline(top);

        Assert.Equal(220 - lineHeight + ascent, Baseline(extended), Placed.Tolerance);
    }

    [Fact]
    public void Extend_fills_the_content_area_and_pushes_the_next_item_to_the_next_page()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().AlignLeft().AlignTop().Extend().Background("#00FF00").Text("FILL");
            column.Item().Text("NEXT");
        }));
        Assets.Save("layout-extend.pdf", pdf);

        PlacedRect fill = Assert.Single(Placed.Rects(pdf), r => r.Color == "#00FF00");
        Assert.Equal((1, 20d, 20d, 260d, 360d), (fill.Page, fill.Left, fill.Top, fill.Width, fill.Height));
        Assert.Equal(2, Placed.Words(pdf).Single("NEXT").Page);
    }

    [Fact]
    public void Unconstrained_draws_at_natural_size_and_takes_no_space()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Width(10).Unconstrained().Text("WIDE TEXT HERE");
            column.Item().Text("NEXT");
        }));
        Assets.Save("layout-unconstrained.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        PlacedWord wide = words.Single("WIDE");
        Assert.Equal(wide.Baseline, words.Single("HERE").Baseline, Placed.Tolerance);
        Assert.True(words.Single("HERE").Right > 60, "the text was wrapped to the 10 pt constraint");
        Assert.Equal(wide.Baseline, words.Single("NEXT").Baseline, Placed.Tolerance);
    }

    [Theory]
    [InlineData(AspectRatioOption.FitWidth, 200, 120, 200, 100)]
    [InlineData(AspectRatioOption.FitHeight, 260, 80, 160, 80)]
    [InlineData(AspectRatioOption.FitArea, 200, 80, 160, 80)]
    [InlineData(AspectRatioOption.FitArea, 200, 150, 200, 100)]
    public void AspectRatio_box_follows_the_option(AspectRatioOption option, float boxWidth, float boxHeight, double width, double height)
    {
        byte[] pdf = Placed.Page(content => content.AlignLeft().AlignTop().Width(boxWidth).Height(boxHeight).AspectRatio(2, option).Background("#FF0000"));
        Assets.Save($"layout-aspectratio-{option}-{boxHeight}.pdf", pdf);

        PlacedRect box = Assert.Single(Placed.Rects(pdf), r => r.Color == "#FF0000");
        Assert.Equal((20d, 20d), (box.Left, box.Top));
        Assert.Equal(width, box.Width, Placed.Tolerance);
        Assert.Equal(height, box.Height, Placed.Tolerance);
    }

    [Fact]
    public void AspectRatio_element_takes_the_height_of_its_box_in_a_column()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Text("REF");
            column.Item().AspectRatio(4).Background("#FF0000");
            column.Item().Text("NEXT");
        }));

        PlacedRect box = Assert.Single(Placed.Rects(pdf), r => r.Color == "#FF0000");
        Assert.Equal((260d, 65d), (box.Width, box.Height));
        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal(words.Single("REF").Baseline + (box.Bottom - 20), words.Single("NEXT").Baseline, Placed.Tolerance);
    }

    [Fact]
    public void AspectRatio_moves_to_the_next_page_when_its_box_does_not_fit()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Height(300);
            column.Item().AspectRatio(2).Background("#0000FF");
        }));

        PlacedRect box = Assert.Single(Placed.Rects(pdf), r => r.Color == "#0000FF");
        Assert.Equal((2, 20d, 260d, 130d), (box.Page, box.Top, box.Width, box.Height));
    }

    [Fact]
    public void AspectRatio_rejects_non_positive_ratios() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Placed.Page(content => content.AspectRatio(0)));
}
