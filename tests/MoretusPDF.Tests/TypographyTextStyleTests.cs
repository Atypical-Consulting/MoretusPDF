using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace MoretusPDF.Tests;

/// <summary>
/// Span styles: underline, strikethrough, background, letter spacing, superscript and subscript.
/// Decoration geometry is checked against Roboto's own metrics, read with fontTools:
/// unitsPerEm 2048, post.underlinePosition -150, post.underlineThickness 100,
/// OS/2.yStrikeoutPosition 512, OS/2.yStrikeoutSize 102.
/// </summary>
public sealed class TypographyTextStyleTests
{
    private const double Em = 2048;

    [Fact]
    public void Underline_is_a_rectangle_under_the_span_with_the_font_metrics_in_the_text_colour()
    {
        byte[] pdf = Typography.Render(c => c.Text(t =>
        {
            t.Span("Plain ");
            t.Span("underlined").Underline().FontSize(20).FontColor("#1E88E5");
            t.Span(" plain");
        }));
        Assets.Save("typography-text-underline.pdf", pdf);

        List<Letter> word = Word(pdf, "underlined");
        (PdfRectangle box, (int R, int G, int B) color) = Assert.Single(TextLayout.Fills(pdf));
        Assert.Equal((0x1E, 0x88, 0xE5), color);
        double baseline = word[0].StartBaseLine.Y;
        Assert.Equal(word[0].StartBaseLine.X, box.Left, 0.01);
        Assert.Equal(word[^1].EndBaseLine.X, box.Right, 0.01);
        Assert.Equal(baseline - (150 / Em * 20), box.Top, 0.01);
        Assert.Equal(100 / Em * 20, box.Height, 0.01);
    }

    [Fact]
    public void Strikethrough_crosses_the_span_at_the_font_strikeout_position()
    {
        byte[] pdf = Typography.Render(c => c.Text(t =>
        {
            t.Span("Keep ");
            t.Span("struck").Strikethrough().FontSize(16);
        }));
        Assets.Save("typography-text-strikethrough.pdf", pdf);

        List<Letter> word = Word(pdf, "struck");
        (PdfRectangle box, (int R, int G, int B) color) = Assert.Single(TextLayout.Fills(pdf));
        Assert.Equal((0, 0, 0), color);
        Assert.Equal(word[0].StartBaseLine.X, box.Left, 0.01);
        Assert.Equal(word[^1].EndBaseLine.X, box.Right, 0.01);
        Assert.Equal(word[0].StartBaseLine.Y + (512 / Em * 16), box.Top, 0.01);
        Assert.Equal(102 / Em * 16, box.Height, 0.01);
    }

    [Fact]
    public void Decorations_are_drawn_after_the_glyphs_and_backgrounds_before_them()
    {
        byte[] pdf = Typography.Render(c => c.Text(t => t.Span("Both").Underline().BackgroundColor("#FFEB3B")));
        string content = Typography.Content(pdf);
        int background = content.IndexOf("re f", StringComparison.Ordinal);
        int text = content.IndexOf("BT", StringComparison.Ordinal);
        int underline = content.LastIndexOf("re f", StringComparison.Ordinal);
        Assert.True(background < text && text < underline, content);
    }

    [Fact]
    public void Background_colour_covers_every_glyph_of_the_span_from_ascent_to_descent()
    {
        byte[] pdf = Typography.Render(c => c.Text(t =>
        {
            t.Span("Before ");
            t.Span("Highlighted (gjpqy)").BackgroundColor("#FFEB3B");
            t.Span(" after");
        }));
        Assets.Save("typography-text-background.pdf", pdf);

        (PdfRectangle box, (int R, int G, int B) color) = Assert.Single(TextLayout.Fills(pdf));
        Assert.Equal((0xFF, 0xEB, 0x3B), color);
        List<Letter> line = Assert.Single(TextLayout.Lines(pdf));
        List<Letter> inside = [.. line.Where(l => l.StartBaseLine.X >= box.Left - 0.01 && l.StartBaseLine.X < box.Right - 0.01)];
        Assert.Equal("Highlighted(gjpqy)", TextLayout.Text(inside));
        Assert.All(inside, l => TextLayout.Inside(l.BoundingBox, box));
        double baseline = line[0].StartBaseLine.Y;
        Assert.Equal(baseline + (1900 / Em * 12), box.Top, 0.01);
        Assert.Equal(baseline - (500 / Em * 12), box.Bottom, 0.01);
    }

    [Fact]
    public void Letter_spacing_adds_a_fraction_of_the_font_size_after_every_glyph()
    {
        byte[] spaced = Typography.Render(c => c.Text(t => t.Span("Spacing").FontSize(20).LetterSpacing(0.1f)));
        byte[] plain = Typography.Render(c => c.Text(t => t.Span("Spacing").FontSize(20)));
        Assets.Save("typography-text-letter-spacing.pdf", spaced);

        List<Letter> a = Assert.Single(TextLayout.Lines(spaced));
        List<Letter> b = Assert.Single(TextLayout.Lines(plain));
        Assert.Equal("Spacing", TextLayout.Text(a));
        for (int i = 1; i < a.Count; i++)
        {
            Assert.Equal(b[i].StartBaseLine.X - b[i - 1].StartBaseLine.X + 2, a[i].StartBaseLine.X - a[i - 1].StartBaseLine.X, 0.01);
        }

        string content = Typography.Content(spaced);
        Assert.Contains(" 2 Tc ", content, StringComparison.Ordinal);
        Assert.Contains("0 Tc ET", content, StringComparison.Ordinal);
        Assert.Equal("Spacing", Pdf.PageTexts(spaced).Single());
    }

    [Fact]
    public void Letter_spacing_counts_in_the_measured_width_and_can_be_negative()
    {
        // Right-aligned: the line width (glyphs + 7 x 2 pt) must end exactly at the right edge.
        byte[] pdf = Typography.Render(c => c.AlignRight().Text(t => t.Span("Spacing").FontSize(20).LetterSpacing(0.1f)));
        List<Letter> line = Assert.Single(TextLayout.Lines(pdf));
        Assert.Equal(TextLayout.Right - 2, line[^1].EndBaseLine.X, 0.01);

        byte[] tight = Typography.Render(c => c.Text(t => t.Span("Spacing").FontSize(20).LetterSpacing(-0.05f)));
        byte[] plain = Typography.Render(c => c.Text(t => t.Span("Spacing").FontSize(20)));
        List<Letter> a = Assert.Single(TextLayout.Lines(tight));
        List<Letter> b = Assert.Single(TextLayout.Lines(plain));
        Assert.Equal(b[^1].StartBaseLine.X - (6 * 1), a[^1].StartBaseLine.X, 0.01);
    }

    [Fact]
    public void Letter_spacing_drives_line_wrapping()
    {
        const string text = "aaaa bbbb cccc dddd eeee ffff";
        byte[] plain = Typography.Render(c => c.Width(200).Text(t => t.Span(text)));
        byte[] spaced = Typography.Render(c => c.Width(200).Text(t => t.Span(text).LetterSpacing(0.5f)));
        Assert.Single(TextLayout.Lines(plain));
        List<List<Letter>> lines = TextLayout.Lines(spaced);
        Assert.True(lines.Count > 1);
        Assert.All(lines, l => Assert.True(l[^1].EndBaseLine.X + 6 <= Typography.Margin + 200 + 0.05));
    }

    [Fact]
    public void Superscript_and_subscript_are_smaller_shifted_and_keep_the_line_height()
    {
        byte[] pdf = Typography.Render(c => c.Text(t =>
        {
            t.Span("E=mc");
            t.Span("2").Superscript();
            t.Span(" H");
            t.Span("2").Subscript();
            t.Span("O\nnext line");
        }));
        byte[] reference = Typography.Render(c => c.Text(t => t.Span("E=mc2 H2O\nnext line")));
        Assets.Save("typography-text-scripts.pdf", pdf);

        List<Letter> letters = [.. Pdf.Letters(pdf).Where(l => !string.IsNullOrWhiteSpace(l.Value))];
        Letter c = letters.First(l => l.Value == "c");
        Letter sup = letters.First(l => l.Value == "2");
        Letter sub = letters.Last(l => l.Value == "2");
        double baseline = c.StartBaseLine.Y;
        Assert.Equal(12, c.PointSize, 0.01);
        Assert.Equal(12 * 0.65, sup.PointSize, 0.01);
        Assert.Equal(12 * 0.65, sub.PointSize, 0.01);
        Assert.Equal(baseline + (12 * 0.33), sup.StartBaseLine.Y, 0.01);
        Assert.Equal(baseline - (12 * 0.14), sub.StartBaseLine.Y, 0.01);
        Assert.Equal(c.EndBaseLine.X, sup.StartBaseLine.X, 0.01);

        // The line height does not change: the next line sits where it would without scripts.
        double next = letters.First(l => l.Value == "n").StartBaseLine.Y;
        double expected = Pdf.Letters(reference).First(l => l.Value == "n").StartBaseLine.Y;
        Assert.Equal(expected, next, 0.001);
        Assert.Equal(baseline, Pdf.Letters(reference).First(l => l.Value == "c").StartBaseLine.Y, 0.001);
    }

    [Fact]
    public void NormalPosition_cancels_an_inherited_superscript()
    {
        byte[] pdf = Typography.Render(c => c.DefaultTextStyle(x => x.Superscript()).Text(t =>
        {
            t.Span("a");
            t.Span("b").NormalPosition();
        }));
        IReadOnlyList<Letter> letters = Pdf.Letters(pdf);
        Assert.Equal(12 * 0.65, letters.Single(l => l.Value == "a").PointSize, 0.01);
        Assert.Equal(12, letters.Single(l => l.Value == "b").PointSize, 0.01);
    }

    [Fact]
    public void Styles_are_inherited_from_default_text_styles_and_can_be_switched_off()
    {
        byte[] pdf = Typography.Render(c => c.DefaultTextStyle(x => x.Underline().Strikethrough()).Text(t =>
        {
            t.Span("both ");
            t.Span("none").Underline(false).Strikethrough(false);
        }));
        List<(PdfRectangle Box, (int R, int G, int B) Color)> fills = TextLayout.Fills(pdf);
        Assert.Equal(2, fills.Count);
        double right = Word(pdf, "both")[^1].EndBaseLine.X;
        Assert.All(fills, f => Assert.True(f.Box.Right <= right + 3.5, "decorations must stop before the undecorated span"));

        TextStyle style = TextStyle.Default.Underline().Strikethrough().BackgroundColor("#FF0000").LetterSpacing(0.2f).Subscript();
        byte[] viaStyle = Typography.Render(c => c.Text(t => t.Span("Styled").Style(style)));
        byte[] viaSpan = Typography.Render(c => c.Text(t => t.Span("Styled").Underline().Strikethrough().BackgroundColor("#FF0000").LetterSpacing(0.2f).Subscript()));
        Assert.Equal(viaSpan, viaStyle);
    }

    [Fact]
    public void Invalid_style_values_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => TextStyle.Default.BackgroundColor("blue"));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextStyle.Default.LetterSpacing(float.NaN));
        Assert.Throws<ArgumentNullException>(() => TextStyleExtensions.Underline(null!));
    }

    [Fact]
    public void Decorated_output_is_deterministic()
    {
        byte[] Build() => Typography.Render(c => c.Text(t =>
        {
            t.Span("Under").Underline();
            t.Span(" struck").Strikethrough().BackgroundColor("#E0E0E0");
            t.Span(" x").Superscript().LetterSpacing(0.3f);
        }));
        Assert.Equal(Build(), Build());
    }

    private static List<Letter> Word(byte[] pdf, string word)
    {
        List<Letter> line = TextLayout.Lines(pdf).First(l => TextLayout.Text(l).Contains(word, StringComparison.Ordinal));
        int start = TextLayout.Text(line).IndexOf(word, StringComparison.Ordinal);
        return line.GetRange(start, word.Length);
    }
}
