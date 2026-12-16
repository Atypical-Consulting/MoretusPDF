using System.Text;
using MoretusPDF.Fluent;
using MoretusPDF.Fonts;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

/// <summary>Break opportunities: hyphens, soft hyphens, zero-width spaces; no-break spaces never break.</summary>
public sealed class TypographyTextBreakingTests
{
    private static readonly OpenTypeFont Roboto = Typography.Font("Roboto-Regular.ttf");

    [Theory]
    [InlineData('-')]
    [InlineData('‐')]
    public void Lines_break_after_a_hyphen_inside_a_word(char hyphen)
    {
        string word = $"Moretus{hyphen}Plantin";
        float width = Width($"Moretus{hyphen}") + 1;
        byte[] pdf = Typography.Render(c => c.Width(width).Text(word));
        Assets.Save($"typography-text-break-hyphen-{(int)hyphen:X4}.pdf", pdf);

        Assert.Equal([$"Moretus{hyphen}", "Plantin"], TextLayout.Lines(pdf).Select(TextLayout.Text));

        // With room for the whole word, it stays on one line with its natural spacing.
        byte[] wide = Typography.Render(c => c.Text(word));
        List<Letter> line = Assert.Single(TextLayout.Lines(wide));
        Assert.Equal(Typography.Margin + Width(word), line[^1].EndBaseLine.X, 0.01);
    }

    [Fact]
    public void A_leading_minus_sign_is_not_a_break_opportunity()
    {
        // "-5" must not be split into "-" and "5" even when only "-" would fit after "x".
        float width = Width("x -") + 0.5f;
        byte[] pdf = Typography.Render(c => c.Width(width).Text("x -5"));
        Assert.Equal(["x", "-5"], TextLayout.Lines(pdf).Select(TextLayout.Text));
    }

    [Fact]
    public void A_soft_hyphen_is_invisible_and_never_extracted_when_the_line_does_not_break_there()
    {
        const string word = "Donau­dampf­schiff";
        byte[] pdf = Typography.Render(c => c.Text(word));
        Assets.Save("typography-text-soft-hyphen-unbroken.pdf", pdf);

        Assert.Equal("Donaudampfschiff", Pdf.PageTexts(pdf).Single());
        List<Letter> line = Assert.Single(TextLayout.Lines(pdf));
        Assert.Equal(16, line.Count);
        Assert.Equal(Typography.Margin + Width("Donaudampfschiff"), line[^1].EndBaseLine.X, 0.01);
        Assert.DoesNotContain("­", string.Concat(Pdf.Letters(pdf).Select(l => l.Value)), StringComparison.Ordinal);
    }

    [Fact]
    public void A_soft_hyphen_shows_a_hyphen_where_the_line_breaks()
    {
        const string word = "Donau­dampf­schiff";
        float width = Width("Donaudampf-") + 1;
        byte[] pdf = Typography.Render(c => c.Width(width).Text(word));
        Assets.Save("typography-text-soft-hyphen-broken.pdf", pdf);

        Assert.Equal(["Donaudampf-", "schiff"], TextLayout.Lines(pdf).Select(TextLayout.Text));
        Assert.DoesNotContain("­", string.Concat(Pdf.PageTexts(pdf)), StringComparison.Ordinal);
    }

    [Fact]
    public void A_soft_hyphen_break_backs_off_when_the_visible_hyphen_would_not_fit()
    {
        // "Donaudampf" fits but "Donaudampf-" does not: the line must break at the previous soft hyphen.
        const string word = "Donau­dampf­schiff";
        float width = (Width("Donaudampf") + Width("Donaudampf-")) / 2;
        byte[] pdf = Typography.Render(c => c.Width(width).Text(word));
        Assets.Save("typography-text-soft-hyphen-backoff.pdf", pdf);

        List<List<Letter>> lines = TextLayout.Lines(pdf);
        Assert.Equal("Donau-", TextLayout.Text(lines[0]));

        // Every line but the last ends with the hyphen of a soft hyphen; removing them gives the word back.
        Assert.All(lines.SkipLast(1), l => Assert.Equal("-", l[^1].Value));
        Assert.Equal("Donaudampfschiff", string.Concat(lines.Select(l => TextLayout.Text(l).TrimEnd('-'))));
        Assert.All(lines, l => Assert.True(l[^1].EndBaseLine.X <= Typography.Margin + width + 0.01));
    }

    [Fact]
    public void A_zero_width_space_breaks_without_drawing_anything()
    {
        const string text = "Typography​matters";
        byte[] wide = Typography.Render(c => c.Text(text));
        List<Letter> line = Assert.Single(TextLayout.Lines(wide));
        Assert.Equal("Typographymatters", TextLayout.Text(line));
        Assert.Equal(Typography.Margin + Width("Typography") + Width("matters"), line[^1].EndBaseLine.X, 0.01);
        Assert.DoesNotContain("​", Pdf.PageTexts(wide).Single(), StringComparison.Ordinal);

        byte[] narrow = Typography.Render(c => c.Width(Width("Typography") + 1).Text(text));
        Assets.Save("typography-text-zero-width-space.pdf", narrow);
        Assert.Equal(["Typography", "matters"], TextLayout.Lines(narrow).Select(TextLayout.Text));
    }

    [Theory]
    [InlineData(' ')]
    [InlineData(' ')]
    [InlineData(' ')]
    public void No_break_spaces_never_break(char space)
    {
        string text = $"Total 10{space}000{space}km";
        float width = Width("Total 10 000") + 1;
        byte[] pdf = Typography.Render(c => c.Width(width).Text(text));
        Assets.Save($"typography-text-no-break-{(int)space:X4}.pdf", pdf);

        Assert.Equal(["Total", "10000km"], TextLayout.Lines(pdf).Select(TextLayout.Text));
    }

    [Fact]
    public void A_word_wider_than_the_line_is_still_cut_between_glyphs()
    {
        byte[] pdf = Typography.Render(c => c.Width(40).Text("Incomprehensibilities"));
        List<List<Letter>> lines = TextLayout.Lines(pdf);
        Assert.True(lines.Count > 2);
        Assert.Equal("Incomprehensibilities", string.Concat(lines.Select(TextLayout.Text)));
        Assert.All(lines, l => Assert.True(l[^1].EndBaseLine.X <= Typography.Margin + 40 + 0.01));
    }

    [Fact]
    public void Break_opportunities_work_across_spans_of_different_styles()
    {
        float width = Width("Moretus-") + 5;
        byte[] pdf = Typography.Render(c => c.Width(width).Text(t =>
        {
            t.Span("Moretus").Bold();
            t.Span("-Plan");
            t.Span("tin").Italic();
        }));
        List<List<Letter>> lines = TextLayout.Lines(pdf);
        Assert.Equal(["Moretus-", "Plantin"], lines.Select(TextLayout.Text));
        Assert.EndsWith("Roboto-Bold", lines[0][0].FontName, StringComparison.Ordinal);
        Assert.EndsWith("Roboto-Italic", lines[1][^1].FontName, StringComparison.Ordinal);
    }

    [Fact]
    public void Spaces_lines_and_empty_lines_keep_their_previous_behaviour()
    {
        byte[] pdf = Typography.Render(c => c.Text(t =>
        {
            t.Line("  first");
            t.EmptyLine();
            t.Span("third   with  spaces");
        }));
        List<List<Letter>> lines = TextLayout.Lines(pdf);
        Assert.Equal(["first", "thirdwithspaces"], lines.Select(TextLayout.Text));
        Assert.Equal(Typography.Margin, lines[0][0].StartBaseLine.X, 0.001);
        double lineHeight = (1900 + 500) / 2048.0 * 12;
        Assert.Equal(2 * lineHeight, lines[0][0].StartBaseLine.Y - lines[1][0].StartBaseLine.Y, 0.001);
    }

    /// <summary>Natural width at 12 pt with Roboto Regular, kerning included (the oracle of the layout).</summary>
    private static float Width(string text)
    {
        int units = 0;
        ushort previous = 0;
        bool first = true;
        foreach (Rune rune in text.EnumerateRunes())
        {
            ushort glyph = Roboto.GetGlyph(rune.Value);
            units += Roboto.GetAdvance(glyph) + (first ? 0 : Roboto.GetKerning(previous, glyph));
            previous = glyph;
            first = false;
        }

        return units * 12f / Roboto.UnitsPerEm;
    }
}
