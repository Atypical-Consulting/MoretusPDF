using MoretusPDF.Fluent;
using MoretusPDF.Fonts;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace MoretusPDF.Tests;

/// <summary>Cases around the round 2 fixes: positioned content under a container link, kerning across spaces, UAX #14 LB25.</summary>
public sealed class TypographyRound2FixTests
{
    private const string Url = "https://example.com/";

    [Fact]
    public void A_hyperlink_container_over_centred_text_is_as_wide_as_its_longest_line_and_covers_every_line()
    {
        byte[] pdf = Typography.Render(c => c.Hyperlink(Url).Text("A rather longer first line\nshort").AlignCenter());
        Assets.Save("typography-round2-hyperlink-centred-text.pdf", pdf);

        PdfRectangle link = SingleLink(pdf);
        List<List<Letter>> lines = TextLayout.Lines(pdf);
        Assert.Equal(["Aratherlongerfirstline", "short"], lines.Select(TextLayout.Text));
        Assert.All(lines.SelectMany(l => l), letter => TextLayout.Inside(letter.BoundingBox, link, 0.5));

        // Exactly the measured box, moved to where the lines are drawn: the longest line spans the link.
        Assert.Equal(lines[0][0].StartBaseLine.X, link.Left, 0.01);
        Assert.Equal(lines[0][^1].EndBaseLine.X, link.Right, 0.01);
        Assert.Equal((Typography.Margin + TextLayout.Right) / 2, (link.Left + link.Right) / 2, 0.01);
    }

    [Fact]
    public void A_hyperlink_container_follows_an_alignment_container_below_it()
    {
        byte[] pdf = Typography.Render(c => c.Height(200).Hyperlink(Url).AlignRight().AlignBottom().Text("Corner"));
        Assets.Save("typography-round2-hyperlink-alignment.pdf", pdf);

        PdfRectangle link = SingleLink(pdf);
        List<Letter> line = Assert.Single(TextLayout.Lines(pdf));
        Assert.All(line, letter => TextLayout.Inside(letter.BoundingBox, link, 0.5));
        Assert.Equal(TextLayout.Right, link.Right, 0.01);
        Assert.Equal(line[0].StartBaseLine.X, link.Left, 0.01);
        Assert.True(link.Height < 20, $"link {TextLayout.Describe(link)} is taller than one line");
    }

    [Fact]
    public void Kerning_with_the_space_glyph_also_holds_on_a_justified_line()
    {
        // On a justified line the word after a widened gap starts a new run: its kerning against the space must
        // still move it. Every gap gets the same extra width, so the gap before "T" is narrower than the others
        // by exactly the "space T" kerning (Roboto: -40 units, checked with HarfBuzz).
        OpenTypeFont font = Typography.Font("Roboto-Regular.ttf");
        ushort space = font.GetGlyph(' ');
        Assert.Equal(-40, font.GetKerning(space, font.GetGlyph('T')));
        Assert.Equal(0, font.GetKerning(space, font.GetGlyph('n')));
        Assert.Equal(0, font.GetKerning(font.GetGlyph('n'), space));

        byte[] pdf = Typography.Render(c => c.Width(150).Text(t =>
        {
            t.Justify();
            t.Span(string.Join(' ', ["nn", "Tn", "nn", "nn", "nn", "nn", "nn", "nn", "nn", "nn", "nn", "nn", "nn", "nn", "nn", "nn"]));
        }));
        Assets.Save("typography-round2-justified-space-kerning.pdf", pdf);

        List<Letter> line = TextLayout.Lines(pdf)[0];
        List<double> gaps = [.. Enumerable.Range(1, line.Count - 1)
            .Where(i => line[i].StartBaseLine.X - line[i - 1].EndBaseLine.X > 1)
            .Select(i => line[i].StartBaseLine.X - line[i - 1].EndBaseLine.X)];
        Assert.True(gaps.Count >= 3);
        double kern = -40 * 12.0 / font.UnitsPerEm;
        Assert.Equal(gaps[1], gaps[0] - kern, 0.01);
        Assert.All(gaps.Skip(2), gap => Assert.Equal(gaps[1], gap, 0.01));

        // The justified line still ends exactly at the right edge of the box.
        Assert.Equal(Typography.Margin + 150, line[^1].EndBaseLine.X, 0.02);
    }

    [Theory]
    [InlineData("Years 2020-", "Years 2020-2021", new[] { "Years", "2020-2021" })]
    [InlineData("Years well-", "Years well-known", new[] { "Yearswell-", "known" })]
    [InlineData("Years well‐", "Years well‐2021", new[] { "Yearswell‐", "2021" })]
    public void A_hyphen_minus_never_breaks_before_a_digit_but_still_breaks_before_letters(string head, string text, string[] expected)
    {
        // UAX #14: HY x NU (LB25) keeps "2020-2021" whole; the U+2010 hyphen is class BA, which may break before a digit.
        ArgumentNullException.ThrowIfNull(expected);
        byte[] probe = Typography.Render(c => c.Text(head));
        List<Letter> letters = Assert.Single(TextLayout.Lines(probe));
        float width = (float)(letters[^1].EndBaseLine.X - letters[0].StartBaseLine.X) + 2;

        byte[] pdf = Typography.Render(c => c.Width(width).Text(text));
        Assets.Save($"typography-round2-hyphen-digit-{expected[1]}.pdf", pdf);

        Assert.Equal(expected, TextLayout.Lines(pdf).Select(TextLayout.Text));
    }

    [Fact]
    public void Text_styles_with_different_font_families_or_order_are_not_equal()
    {
        TextStyle both = TextStyle.Default.FontFamily("Roboto", "Noto Sans");
        Assert.Equal(both, TextStyle.Default.FontFamily("Roboto", "Noto Sans"));
        Assert.NotEqual(both, TextStyle.Default.FontFamily("Noto Sans", "Roboto"));
        Assert.NotEqual(both, TextStyle.Default.FontFamily("Roboto"));
        Assert.NotEqual(TextStyle.Default.FontFamily("Roboto"), TextStyle.Default);
    }

    private static PdfRectangle SingleLink(byte[] pdf)
    {
        using PdfDocument document = PdfDocument.Open(pdf);
        return Assert.Single(document.GetPage(1).GetHyperlinks()).Bounds;
    }
}
