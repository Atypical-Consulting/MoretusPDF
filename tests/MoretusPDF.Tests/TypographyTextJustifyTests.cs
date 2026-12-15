using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

/// <summary>Justified text, paragraph spacing and first-line indentation, proven from letter positions.</summary>
public sealed class TypographyTextJustifyTests
{
    public const string Paragraph =
        "Christophe Plantin set up his printing workshop in Antwerp in 1555, and his son-in-law Jan Moretus " +
        "carried it on after him. The house printed bibles, atlases, herbals and scholarly editions for the " +
        "whole of Europe, with type cut by the best punchcutters of the time, and its presses kept running " +
        "for three centuries before the workshop became the museum that now bears both their names.";

    /// <summary>Natural line height of Roboto at 12 pt: (1900 + 500 + 0) / 2048 em.</summary>
    private const double LineHeight = (1900 + 500) / 2048.0 * 12;

    [Fact]
    public void Justified_lines_end_exactly_at_the_right_edge_and_the_last_line_stays_left()
    {
        byte[] justified = Typography.Render(c => c.Text(t =>
        {
            t.Justify();
            t.Span(Paragraph);
        }));
        byte[] left = Typography.Render(c => c.Text(t => t.Span(Paragraph)));
        Assets.Save("typography-text-justify.pdf", justified);

        List<List<Letter>> lines = TextLayout.Lines(justified);
        List<List<Letter>> natural = TextLayout.Lines(left);
        Assert.True(lines.Count >= 4, $"expected several lines, got {lines.Count}");

        // Justification never changes where lines break.
        Assert.Equal(natural.Select(TextLayout.Text), lines.Select(TextLayout.Text));
        for (int i = 0; i < lines.Count - 1; i++)
        {
            Assert.Equal(Typography.Margin, lines[i][0].StartBaseLine.X, 0.05);
            Assert.Equal(TextLayout.Right, lines[i][^1].EndBaseLine.X, 0.05);
            Assert.True(natural[i][^1].EndBaseLine.X < TextLayout.Right - 1, "the natural line must be shorter, or the test proves nothing");
        }

        // The last line is laid out exactly as left-aligned text.
        Assert.Equal(natural[^1].Select(l => l.StartBaseLine.X), lines[^1].Select(l => l.StartBaseLine.X), (a, b) => Math.Abs(a - b) < 0.001);
        Assert.Equal(Paragraph.Replace(" ", "", StringComparison.Ordinal), string.Concat(lines.Select(TextLayout.Text)));
    }

    [Fact]
    public void Justification_widens_every_gap_of_a_line_by_the_same_amount_and_keeps_glyph_advances()
    {
        byte[] justified = Typography.Render(c => c.Text(t =>
        {
            t.Justify();
            t.Span(Paragraph);
        }));
        byte[] left = Typography.Render(c => c.Text(t => t.Span(Paragraph)));
        List<List<Letter>> lines = TextLayout.Lines(justified);
        List<List<Letter>> natural = TextLayout.Lines(left);

        for (int i = 0; i < lines.Count - 1; i++)
        {
            List<double> gaps = Gaps(lines[i]);
            List<double> naturalGaps = Gaps(natural[i]);
            Assert.Equal(naturalGaps.Count, gaps.Count);
            Assert.NotEmpty(gaps);
            double extra = gaps[0] - naturalGaps[0];
            Assert.True(extra > 0);
            for (int g = 0; g < gaps.Count; g++)
            {
                Assert.Equal(naturalGaps[g] + extra, gaps[g], 0.01);
            }

            // Inside a word, letters keep their natural (kerned) advances.
            List<double> advances = Advances(lines[i]);
            Assert.Equal(Advances(natural[i]), advances, (a, b) => Math.Abs(a - b) < 0.001);
        }
    }

    [Fact]
    public void A_line_ending_with_a_line_feed_stays_left_aligned()
    {
        const string text = "A short first paragraph\n" + Paragraph;
        byte[] justified = Typography.Render(c => c.Text(t =>
        {
            t.Justify();
            t.Span(text);
        }));
        byte[] left = Typography.Render(c => c.Text(t => t.Span(text)));
        Assets.Save("typography-text-justify-hard-break.pdf", justified);

        List<List<Letter>> lines = TextLayout.Lines(justified);
        List<List<Letter>> natural = TextLayout.Lines(left);
        Assert.Equal("Ashortfirstparagraph", TextLayout.Text(lines[0]));
        Assert.Equal(natural[0].Select(l => l.StartBaseLine.X), lines[0].Select(l => l.StartBaseLine.X), (a, b) => Math.Abs(a - b) < 0.001);
        Assert.Equal(TextLayout.Right, lines[1][^1].EndBaseLine.X, 0.05);
        Assert.Equal(natural[^1].Select(l => l.StartBaseLine.X), lines[^1].Select(l => l.StartBaseLine.X), (a, b) => Math.Abs(a - b) < 0.001);
    }

    [Fact]
    public void Text_block_Justify_matches_the_descriptor_and_another_alignment_cancels_it()
    {
        byte[] descriptor = Typography.Render(c => c.Text(t =>
        {
            t.Justify();
            t.Span(Paragraph);
        }));
        byte[] block = Typography.Render(c => c.Text(Paragraph).Justify());
        Assert.Equal(Pdf.Letters(descriptor).Select(l => l.StartBaseLine.X), Pdf.Letters(block).Select(l => l.StartBaseLine.X));

        byte[] right = Typography.Render(c => c.Text(t =>
        {
            t.Justify();
            t.AlignRight();
            t.Span(Paragraph);
        }));
        byte[] blockRight = Typography.Render(c => c.Text(Paragraph).Justify().AlignRight());
        foreach (byte[] pdf in new[] { right, blockRight })
        {
            List<List<Letter>> lines = TextLayout.Lines(pdf);
            Assert.All(lines, line => Assert.Equal(TextLayout.Right, line[^1].EndBaseLine.X, 0.05));
            Assert.True(lines[0][0].StartBaseLine.X > Typography.Margin + 1, "right-aligned lines must not be stretched");
        }
    }

    [Fact]
    public void Justified_text_split_across_pages_and_with_mixed_styles_still_fills_each_line()
    {
        byte[] pdf = Typography.Render(c => c.Text(t =>
        {
            t.Justify();
            t.Span(Paragraph[..120]);
            t.Span(Paragraph[120..200]).Bold().FontSize(14);
            t.Span(Paragraph[200..]).Italic();
        }), height: 100);
        Assets.Save("typography-text-justify-pages.pdf", pdf);

        int pages = TextLayout.PageCount(pdf);
        Assert.True(pages >= 2);
        List<List<Letter>> all = [];
        for (int page = 1; page <= pages; page++)
        {
            all.AddRange(TextLayout.Lines(pdf, page));
        }

        for (int i = 0; i < all.Count - 1; i++)
        {
            Assert.Equal(Typography.Margin, all[i][0].StartBaseLine.X, 0.05);
            Assert.Equal(TextLayout.Right, all[i][^1].EndBaseLine.X, 0.05);
        }

        Assert.Equal(Paragraph.Replace(" ", "", StringComparison.Ordinal), string.Concat(all.Select(TextLayout.Text)));
    }

    [Fact]
    public void Paragraph_spacing_separates_paragraphs_but_not_the_lines_inside_one()
    {
        const string text = Paragraph + "\nSecond paragraph.\nThird.";
        byte[] spaced = Typography.Render(c => c.Text(t =>
        {
            t.ParagraphSpacing(10);
            t.Span(text);
        }));
        byte[] plain = Typography.Render(c => c.Text(t => t.Span(text)));
        Assets.Save("typography-text-paragraph-spacing.pdf", spaced);

        List<double> spacedBaselines = [.. TextLayout.Lines(spaced).Select(l => l[0].StartBaseLine.Y)];
        List<double> plainBaselines = [.. TextLayout.Lines(plain).Select(l => l[0].StartBaseLine.Y)];
        Assert.Equal(plainBaselines.Count, spacedBaselines.Count);
        int n = spacedBaselines.Count;
        for (int i = 0; i < n - 2; i++)
        {
            Assert.Equal(spacedBaselines[i], plainBaselines[i], 0.001);
        }

        Assert.Equal(plainBaselines[n - 2] - 10, spacedBaselines[n - 2], 0.001);
        Assert.Equal(plainBaselines[n - 1] - 20, spacedBaselines[n - 1], 0.001);
        for (int i = 1; i < n - 2; i++)
        {
            Assert.Equal(LineHeight, plainBaselines[i - 1] - plainBaselines[i], 0.001);
        }
    }

    [Fact]
    public void Paragraph_spacing_is_dropped_at_the_top_of_a_page()
    {
        // Two lines plus one spacing fit; the third paragraph moves to page 2.
        float height = (2 * Typography.Margin) + (float)(2 * LineHeight) + 5 + 1;
        byte[] pdf = Typography.Render(c => c.Text(t =>
        {
            t.ParagraphSpacing(5);
            t.Span("Alpha\nBravo\nCharlie\nDelta");
        }), height: height);
        Assets.Save("typography-text-paragraph-spacing-pages.pdf", pdf);

        List<List<Letter>> first = TextLayout.Lines(pdf, 1);
        List<List<Letter>> second = TextLayout.Lines(pdf, 2);
        Assert.Equal(["Alpha", "Bravo"], first.Select(TextLayout.Text));
        Assert.Equal(["Charlie", "Delta"], second.Select(TextLayout.Text));
        Assert.Equal(LineHeight + 5, first[0][0].StartBaseLine.Y - first[1][0].StartBaseLine.Y, 0.001);
        Assert.Equal(first[0][0].StartBaseLine.Y, second[0][0].StartBaseLine.Y, 0.001);
    }

    [Fact]
    public void First_line_indentation_shifts_the_first_line_of_every_paragraph_only()
    {
        const string text = Paragraph + "\n" + Paragraph;
        byte[] pdf = Typography.Render(c => c.Text(t =>
        {
            t.ParagraphFirstLineIndentation(30);
            t.Span(text);
        }));
        byte[] justified = Typography.Render(c => c.Text(t =>
        {
            t.ParagraphFirstLineIndentation(30);
            t.Justify();
            t.Span(text);
        }));
        Assets.Save("typography-text-indentation.pdf", justified);

        foreach (byte[] document in new[] { pdf, justified })
        {
            List<List<Letter>> lines = TextLayout.Lines(document);
            int second = lines.FindIndex(1, l => TextLayout.Text(l).StartsWith("ChristophePlantin", StringComparison.Ordinal));
            Assert.True(second > 1);
            for (int i = 0; i < lines.Count; i++)
            {
                double expected = i == 0 || i == second ? Typography.Margin + 30 : Typography.Margin;
                Assert.Equal(expected, lines[i][0].StartBaseLine.X, 0.001);
                Assert.True(lines[i][^1].EndBaseLine.X <= TextLayout.Right + 0.05);
            }

            if (document == justified)
            {
                Assert.Equal(TextLayout.Right, lines[0][^1].EndBaseLine.X, 0.05);
                Assert.Equal(TextLayout.Right, lines[second][^1].EndBaseLine.X, 0.05);
            }
        }
    }

    [Fact]
    public void Text_block_paragraph_settings_accept_units()
    {
        byte[] pdf = Typography.Render(c => c.Text("Alpha\nBravo").ParagraphSpacing(1, Unit.Centimetre).ParagraphFirstLineIndentation(1, Unit.Centimetre));
        List<List<Letter>> lines = TextLayout.Lines(pdf);
        Assert.Equal(Typography.Margin + 28.3465, lines[0][0].StartBaseLine.X, 0.001);
        Assert.Equal(Typography.Margin + 28.3465, lines[1][0].StartBaseLine.X, 0.001);
        Assert.Equal(LineHeight + 28.3465, lines[0][0].StartBaseLine.Y - lines[1][0].StartBaseLine.Y, 0.001);
    }

    [Fact]
    public void Invalid_paragraph_distances_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Typography.Render(c => c.Text(t => t.ParagraphSpacing(-1))));
        Assert.Throws<ArgumentOutOfRangeException>(() => Typography.Render(c => c.Text(t => t.ParagraphFirstLineIndentation(float.NaN))));
        Assert.Throws<ArgumentOutOfRangeException>(() => Typography.Render(c => c.Text("x").ParagraphSpacing(float.PositiveInfinity)));
    }

    [Fact]
    public void Justified_output_is_deterministic()
    {
        byte[] Build() => Typography.Render(c => c.Text(t =>
        {
            t.Justify();
            t.ParagraphSpacing(4);
            t.ParagraphFirstLineIndentation(12);
            t.Span(Paragraph + "\n" + Paragraph);
        }));
        Assert.Equal(Build(), Build());
    }

    /// <summary>Distances between consecutive visible letters wider than half a point: the word gaps.</summary>
    private static List<double> Gaps(List<Letter> line) =>
        [.. line.Zip(line.Skip(1)).Select(p => p.Second.StartBaseLine.X - p.First.EndBaseLine.X).Where(d => d > 0.5)];

    /// <summary>Distances between the starts of consecutive letters of the same word.</summary>
    private static List<double> Advances(List<Letter> line) =>
        [.. line.Zip(line.Skip(1)).Where(p => p.Second.StartBaseLine.X - p.First.EndBaseLine.X <= 0.5).Select(p => p.Second.StartBaseLine.X - p.First.StartBaseLine.X)];
}
