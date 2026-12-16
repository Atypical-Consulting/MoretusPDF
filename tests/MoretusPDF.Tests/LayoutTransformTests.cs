using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

/// <summary>Rotate, Scale, Flip and Translate: glyph positions and directions read back from the PDF.</summary>
public sealed class LayoutTransformTests
{
    private const double PageHeight = 400;

    private static readonly Lazy<(double Ascent, double LineHeight)> Metrics = new(() =>
    {
        List<PlacedWord> words = Placed.Words(Placed.Page(content => content.Column(c =>
        {
            c.Item().Text("A");
            c.Item().Text("B");
        })));
        double first = words.Single("A").Baseline;
        return (first - 20, words.Single("B").Baseline - first);
    });

    private static double Ascent => Metrics.Value.Ascent;

    private static double LineHeight => Metrics.Value.LineHeight;

    [Fact]
    public void Translate_moves_the_drawing_but_not_the_layout()
    {
        static List<PlacedWord> Render(Func<IContainer, IContainer> transform) => Placed.Words(Placed.Page(content => content.Column(column =>
        {
            transform(column.Item()).Text("MOVED");
            column.Item().Text("STILL");
        })));

        List<PlacedWord> reference = Render(c => c);
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().TranslateX(30).TranslateY(-5).TranslateX(1, Unit.Inch).Text("MOVED");
            column.Item().Text("STILL");
        }));
        Assets.Save("layout-translate.pdf", pdf);
        List<PlacedWord> moved = Placed.Words(pdf);

        Assert.Equal(reference.Single("MOVED").Left + 102, moved.Single("MOVED").Left, Placed.Tolerance);
        Assert.Equal(reference.Single("MOVED").Baseline - 5, moved.Single("MOVED").Baseline, Placed.Tolerance);
        Assert.Equal(reference.Single("STILL").Baseline, moved.Single("STILL").Baseline, Placed.Tolerance);
        Placed.AssertBalancedGraphicsState(pdf);
    }

    [Theory]
    [InlineData(90)]
    [InlineData(30)]
    [InlineData(-45)]
    [InlineData(180)]
    public void Rotate_turns_the_text_clockwise_around_the_top_left_corner_without_changing_layout(float angle)
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Rotate(angle).Text("SPIN");
            column.Item().Text("NEXT");
        }));
        Assets.Save($"layout-rotate-{angle}.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        Letter first = words.Single("SPIN").Letters[0];
        double radians = angle * Math.PI / 180;

        // Baseline start (0, ascent) in the element, rotated clockwise in y-down page space, then moved to (20, 20).
        double expectedX = 20 - (Ascent * Math.Sin(radians));
        double expectedY = 20 + (Ascent * Math.Cos(radians));
        Assert.Equal(expectedX, first.StartBaseLine.X, 0.01);
        Assert.Equal(expectedY, PageHeight - first.StartBaseLine.Y, 0.01);

        // The baseline direction, in y-down page space, is the rotation of (1, 0).
        double direction = Math.Atan2(-(first.EndBaseLine.Y - first.StartBaseLine.Y), first.EndBaseLine.X - first.StartBaseLine.X);
        Assert.Equal(0, Math.IEEERemainder(direction - radians, 2 * Math.PI), 3);

        Assert.Equal(20 + LineHeight + Ascent, words.Single("NEXT").Baseline, Placed.Tolerance);
        Placed.AssertBalancedGraphicsState(pdf);
    }

    [Fact]
    public void RotateRight_runs_text_down_the_right_side_of_a_swapped_box()
    {
        byte[] pdf = Placed.Page(content => content.AlignLeft().AlignTop().Width(40).Height(100).RotateRight().Text("ABC"));
        Assets.Save("layout-rotate-right.pdf", pdf);

        IReadOnlyList<Letter> letters = Placed.Words(pdf).Single("ABC").Letters;
        Assert.Equal(20 + 40 - Ascent, letters[0].StartBaseLine.X, 0.01);
        Assert.Equal(20, PageHeight - letters[0].StartBaseLine.Y, 0.01);
        Assert.All(letters, l => Assert.Equal(letters[0].StartBaseLine.X, l.StartBaseLine.X, 0.01));
        Assert.True(letters[1].StartBaseLine.Y < letters[0].StartBaseLine.Y && letters[2].StartBaseLine.Y < letters[1].StartBaseLine.Y, "letters must run downwards");
        Placed.AssertInsideContentArea(pdf);
    }

    [Fact]
    public void RotateLeft_runs_text_up_from_the_bottom_left_corner()
    {
        byte[] pdf = Placed.Page(content => content.AlignLeft().AlignTop().Width(40).Height(100).RotateLeft().Text("ABC"));
        Assets.Save("layout-rotate-left.pdf", pdf);

        IReadOnlyList<Letter> letters = Placed.Words(pdf).Single("ABC").Letters;
        Assert.Equal(20 + Ascent, letters[0].StartBaseLine.X, 0.01);
        Assert.Equal(120, PageHeight - letters[0].StartBaseLine.Y, 0.01);
        Assert.True(letters[1].StartBaseLine.Y > letters[0].StartBaseLine.Y, "letters must run upwards");
        Placed.AssertInsideContentArea(pdf);
    }

    [Fact]
    public void Quarter_turns_swap_width_and_height_for_layout()
    {
        byte[] reference = Placed.Page(content => content.Text("ABCDEF"));
        PlacedWord flat = Placed.Words(reference).Single("ABCDEF");
        double textWidth = flat.Right - flat.Left;

        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().RotateRight().Text("ABCDEF");
            column.Item().Text("NEXT");
            column.Item().RotateLeft().RotateLeft().RotateRight().Text("XYZ");
            column.Item().Text("LAST");
        }));
        Assets.Save("layout-quarter-turns.pdf", pdf);
        List<PlacedWord> words = Placed.Words(pdf);

        Assert.Equal(20 + textWidth + Ascent, words.Single("NEXT").Baseline, Placed.Tolerance);

        // Left + left + right = one left turn: the letters run upwards.
        IReadOnlyList<Letter> xyz = words.Single("XYZ").Letters;
        Assert.True(xyz[1].StartBaseLine.Y > xyz[0].StartBaseLine.Y);
        Placed.AssertBalancedGraphicsState(pdf);
        Placed.AssertInsideContentArea(pdf);
    }

    [Fact]
    public void Two_right_turns_draw_upside_down_inside_the_same_box()
    {
        byte[] pdf = Placed.Page(content => content.AlignLeft().AlignTop().Width(100).Height(50).RotateRight().RotateRight().Text("UP"));

        IReadOnlyList<Letter> letters = Placed.Words(pdf).Single("UP").Letters;
        Assert.Equal(120, letters[0].StartBaseLine.X, 0.01);
        Assert.Equal(70 - Ascent, PageHeight - letters[0].StartBaseLine.Y, 0.01);
        Assert.True(letters[1].StartBaseLine.X < letters[0].StartBaseLine.X);
    }

    [Fact]
    public void Scale_enlarges_glyphs_and_the_space_they_take()
    {
        byte[] reference = Placed.Page(content => content.Text("SCALE"));
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Scale(2).Text("SCALE");
            column.Item().Text("NEXT");
        }));
        Assets.Save("layout-scale.pdf", pdf);

        PlacedWord flat = Placed.Words(reference).Single("SCALE");
        List<PlacedWord> words = Placed.Words(pdf);
        PlacedWord big = words.Single("SCALE");
        Assert.Equal(2 * (flat.Right - flat.Left), big.Right - big.Left, 0.01);
        Assert.Equal(2 * (flat.Bottom - flat.Top), big.Bottom - big.Top, 0.01);
        Assert.Equal(20 + (2 * Ascent), big.Baseline, Placed.Tolerance);
        Assert.Equal(20 + (2 * LineHeight) + Ascent, words.Single("NEXT").Baseline, Placed.Tolerance);
        Placed.AssertBalancedGraphicsState(pdf);
    }

    [Fact]
    public void ScaleHorizontal_and_ScaleVertical_scale_one_axis()
    {
        byte[] reference = Placed.Page(content => content.Text("WIDE"));
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().ScaleHorizontal(0.5f).Text("WIDE");
            column.Item().ScaleVertical(3).Text("TALL");
        }));
        Assets.Save("layout-scale-axes.pdf", pdf);

        PlacedWord flat = Placed.Words(reference).Single("WIDE");
        List<PlacedWord> words = Placed.Words(pdf);
        PlacedWord narrow = words.Single("WIDE");
        Assert.Equal(0.5 * (flat.Right - flat.Left), narrow.Right - narrow.Left, 0.01);
        Assert.Equal(flat.Bottom - flat.Top, narrow.Bottom - narrow.Top, 0.01);
        Assert.Equal(20 + LineHeight + (3 * Ascent), words.Single("TALL").Baseline, Placed.Tolerance);
    }

    [Fact]
    public void FlipHorizontal_mirrors_inside_the_same_box()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().FlipHorizontal().Text("AB");
            column.Item().Text("NEXT");
        }));
        Assets.Save("layout-flip-horizontal.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        IReadOnlyList<Letter> letters = words.Single("AB").Letters;
        Assert.Equal(280, letters[0].StartBaseLine.X, 0.01);
        Assert.True(letters[1].StartBaseLine.X < letters[0].StartBaseLine.X, "mirrored text runs right to left");
        Assert.Equal(20 + Ascent, PageHeight - letters[0].StartBaseLine.Y, 0.01);
        Assert.Equal(20 + LineHeight + Ascent, words.Single("NEXT").Baseline, Placed.Tolerance);
        Placed.AssertInsideContentArea(pdf);
    }

    [Fact]
    public void FlipVertical_mirrors_inside_the_same_box()
    {
        byte[] pdf = Placed.Page(content => content.AlignTop().FlipVertical().Text("AB"));
        Assets.Save("layout-flip-vertical.pdf", pdf);

        Letter first = Placed.Words(pdf).Single("AB").Letters[0];
        Assert.Equal(20, first.StartBaseLine.X, 0.01);
        Assert.Equal(20 + LineHeight - Ascent, PageHeight - first.StartBaseLine.Y, 0.01);
        Placed.AssertBalancedGraphicsState(pdf);
    }

    [Fact]
    public void Invalid_factors_and_angles_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Placed.Page(content => content.Scale(0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Placed.Page(content => content.ScaleVertical(float.NaN)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Placed.Page(content => content.Rotate(float.PositiveInfinity)));
    }
}
