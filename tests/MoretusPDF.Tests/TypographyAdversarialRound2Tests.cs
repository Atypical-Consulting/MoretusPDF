using MoretusPDF.Fluent;
using MoretusPDF.Fonts;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace MoretusPDF.Tests;

/// <summary>Adversarial checks, round 2, of the typography track: each test demonstrates a defect.</summary>
public sealed class TypographyAdversarialRound2Tests
{
    private const string Url = "https://example.com/";

    [Fact]
    public void A_hyperlink_container_covers_its_text_when_the_text_is_right_aligned()
    {
        // The link takes the measured size of its content at (0, 0), but a right-aligned (or centred) text
        // block measures as wide as its longest line and draws it at the right of the space offered: the
        // link sits at the left edge and the drawn words are not clickable.
        byte[] pdf = Typography.Render(c => c.Hyperlink(Url).Text("Click here").AlignRight());
        Assets.Save("typography-adversarial2-hyperlink-aligned-text.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        PdfRectangle link = Assert.Single(document.GetPage(1).GetHyperlinks()).Bounds;
        foreach (Letter letter in Assert.Single(TextLayout.Lines(pdf)))
        {
            TextLayout.Inside(letter.BoundingBox, link, 0.5);
        }
    }

    [Fact]
    public void Kerning_pairs_with_the_space_glyph_are_applied()
    {
        // Roboto's GPOS 'kern' feature kerns "space T" (and "T space") by -40 units (HarfBuzz, kern feature
        // only). Spaces are shaped apart from the words, so the pair is never kerned: the gap before "T" is
        // 0.234 pt too wide at 12 pt.
        OpenTypeFont font = Typography.Font("Roboto-Regular.ttf");
        byte[] pdf = Typography.Render(c => c.Text("a Ta"));
        Assets.Save("typography-adversarial2-kerning-space.pdf", pdf);

        List<Letter> line = Assert.Single(TextLayout.Lines(pdf));
        Assert.Equal("aTa", TextLayout.Text(line));
        double expected = (font.GetAdvance(font.GetGlyph(' ')) - 40) * 12.0 / font.UnitsPerEm;
        Assert.Equal(expected, line[1].StartBaseLine.X - line[0].EndBaseLine.X, 0.01);
    }

    [Fact]
    public void A_negative_number_in_parentheses_is_not_split_from_its_sign()
    {
        // UAX #14 LB25 (HY x NU): no break between a hyphen-minus and the number after it. The layout only
        // protects a minus at the very start of a word, so "(-12345)" breaks into "(-" and "12345)".
        byte[] probe = Typography.Render(c => c.Text("Balance (-"));
        List<Letter> head = Assert.Single(TextLayout.Lines(probe));
        float width = (float)(head[^1].EndBaseLine.X - head[0].StartBaseLine.X) + 2;

        byte[] pdf = Typography.Render(c => c.Width(width).Text("Balance (-12345)"));
        Assets.Save("typography-adversarial2-negative-number.pdf", pdf);

        List<string> lines = [.. TextLayout.Lines(pdf).Select(TextLayout.Text)];
        Assert.Equal(["Balance", "(-12345)"], lines);
    }

    [Fact]
    public void A_soft_hyphen_followed_by_a_space_shows_no_hyphen_when_the_line_breaks_at_the_space()
    {
        // The break is at the space (UAX #14 LB7: no break before a space), not at the soft hyphen, so no
        // hyphen must be shown; the layout keeps the soft hyphen on the fragment and draws "Donau-".
        byte[] probe = Typography.Render(c => c.Text("Donau-"));
        List<Letter> head = Assert.Single(TextLayout.Lines(probe));
        float width = (float)(head[^1].EndBaseLine.X - head[0].StartBaseLine.X) + 2;

        byte[] pdf = Typography.Render(c => c.Width(width).Text("Donau­ dampf"));
        Assets.Save("typography-adversarial2-soft-hyphen-before-space.pdf", pdf);

        List<string> lines = [.. TextLayout.Lines(pdf).Select(TextLayout.Text)];
        Assert.Equal(["Donau", "dampf"], lines);
    }

    [Fact]
    public void Text_styles_with_the_same_font_family_are_still_equal()
    {
        // TextStyle is a public record. On main the family was a string, so two styles built the same way
        // were equal; the families are now an array compared by reference, which breaks value equality.
        TextStyle first = TextStyle.Default.FontFamily("Roboto").FontSize(12);
        TextStyle second = TextStyle.Default.FontFamily("Roboto").FontSize(12);

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }
}
