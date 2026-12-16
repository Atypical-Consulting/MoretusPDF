using System.Text.RegularExpressions;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace MoretusPDF.Tests;

/// <summary>
/// Features of different tracks working together: typography's text engine inside layout's
/// pagination and transforms, and images' transparency around typography's text operators.
/// </summary>
public sealed partial class IntegrationTextLayoutTests
{
    private const string Url = "https://example.org/rotated";

    private static List<(PdfRectangle Bounds, string Uri)> Links(byte[] pdf, int page = 1)
    {
        using PdfDocument document = PdfDocument.Open(pdf);
        return [.. document.GetPage(page).GetHyperlinks().Select(h => (h.Bounds, h.Uri))];
    }

    private static bool Inside(PdfPoint point, PdfRectangle box, double tolerance = 0.05) =>
        point.X >= box.Left - tolerance && point.X <= box.Right + tolerance && point.Y >= box.Bottom - tolerance && point.Y <= box.Top + tolerance;

    /// <summary>
    /// Layout's RotateRight writes a rotation matrix; typography's link areas used to follow only
    /// translations and scales. The link must cover the text as drawn: vertical, inside the link box.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void A_link_in_a_rotated_container_covers_the_rotated_text(int turns)
    {
        byte[] pdf = Placed.Page(content =>
        {
            IContainer box = content.AlignLeft().AlignTop().Padding(10);
            (turns > 0 ? box.RotateRight() : box.RotateLeft()).Hyperlink(Url).Text("Rotated link").FontSize(14);
        });
        Assets.Save($"integration-rotated-link-{turns}.pdf", pdf);

        (PdfRectangle bounds, string uri) = Assert.Single(Links(pdf));
        Assert.Equal(Url, uri);
        List<Letter> letters = [.. Pdf.Letters(pdf).Where(l => !string.IsNullOrWhiteSpace(l.Value))];
        Assert.Equal("Rotatedlink", string.Concat(letters.Select(l => l.Value)));

        // Vertical text: the link is taller than wide, and every glyph's baseline lies inside it.
        Assert.True(bounds.Height > bounds.Width * 3, $"link {bounds} is not vertical");
        Assert.All(letters, l => Assert.True(Inside(l.StartBaseLine, bounds) && Inside(l.EndBaseLine, bounds), $"'{l.Value}' at {l.StartBaseLine}-{l.EndBaseLine} outside {bounds}"));

        // The baselines run along the link's long side, which is exactly as long as the text's advance.
        double advance = Math.Abs(letters[^1].EndBaseLine.Y - letters[0].StartBaseLine.Y);
        Assert.Equal(advance, bounds.Height, 0.05);
    }

    /// <summary>A flipped and scaled container keeps its link on the drawn text too.</summary>
    [Fact]
    public void A_link_in_a_flipped_and_scaled_container_covers_the_text()
    {
        byte[] pdf = Placed.Page(content => content.AlignLeft().AlignTop().Scale(1.5f).FlipHorizontal().Hyperlink(Url).Text("Flipped"));
        Assets.Save("integration-flipped-link.pdf", pdf);

        (PdfRectangle bounds, _) = Assert.Single(Links(pdf));
        List<Letter> letters = [.. Pdf.Letters(pdf).Where(l => !string.IsNullOrWhiteSpace(l.Value))];
        Assert.All(letters, l => Assert.True(Inside(l.StartBaseLine, bounds, 0.1) && Inside(l.EndBaseLine, bounds, 0.1), $"'{l.Value}' outside {bounds}"));
        double drawn = letters.Max(l => Math.Max(l.StartBaseLine.X, l.EndBaseLine.X)) - letters.Min(l => Math.Min(l.StartBaseLine.X, l.EndBaseLine.X));
        Assert.Equal(drawn, bounds.Width, 0.1);
    }

    /// <summary>
    /// Images' partial alpha wraps the text object in q/gs ... Q; typography's letter spacing (Tc,
    /// reset before ET) and kerning (TJ) must sit inside that wrapper, balanced.
    /// </summary>
    [Fact]
    public void Translucent_kerned_letter_spaced_text_sits_inside_its_opacity_state()
    {
        byte[] pdf = Typography.Render(content => content.Text(text => text.Span("AVATAR Tea").FontColor("#80102030").LetterSpacing(0.1f)));
        Assets.Save("integration-translucent-kerned-text.pdf", pdf);

        string content = Typography.Content(pdf);
        Match text = TranslucentText().Match(content);
        Assert.True(text.Success, content);
        Assert.Contains("] TJ", text.Value, StringComparison.Ordinal); // kerning adjustments
        Placed.AssertBalancedGraphicsState(pdf);
        Assert.Equal("AVATAR Tea", Pdf.PageTexts(pdf)[0]);
    }

    /// <summary>
    /// A justified, indented paragraph that continues on the next page resumes where it stopped (at a
    /// text position) and is not indented again there: only real paragraph starts are.
    /// </summary>
    [Fact]
    public void A_justified_paragraph_resumed_on_the_next_page_is_not_indented_again()
    {
        string first = string.Join(' ', Enumerable.Range(0, 400).Select(i => $"a{i}"));
        string second = string.Join(' ', Enumerable.Range(0, 30).Select(i => $"b{i}"));
        byte[] pdf = Placed.Page(content => content.Text(text =>
        {
            text.Justify();
            text.ParagraphFirstLineIndentation(30);
            text.ParagraphSpacing(8);
            text.Span(first + "\n" + second);
        }));
        Assets.Save("integration-justified-resume.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal([.. first.Split(' '), .. second.Split(' ')], words.Select(w => w.Text));
        Assert.True(Placed.PageCount(pdf) >= 2);

        // Line starts: indented (50 = 20 margin + 30) only for a0 and b0.
        List<PlacedWord> starts = [.. words.GroupBy(w => (w.Page, Math.Round(w.Baseline, 1))).Select(g => g.MinBy(w => w.Left)!)];
        Assert.All(starts, s => Assert.Equal(s.Text is "a0" or "b0" ? 50 : 20, s.Left, 0.05));
        PlacedWord resumed = words.First(w => w.Page == 2);
        Assert.StartsWith("a", resumed.Text, StringComparison.Ordinal);

        // Justified: every line but each paragraph's last ends at the right edge (280).
        List<IGrouping<(int Page, double), PlacedWord>> lines = [.. words.GroupBy(w => (w.Page, Math.Round(w.Baseline, 1)))];
        foreach (IGrouping<(int Page, double), PlacedWord> line in lines.Where(l => !l.Any(w => w.Text is "a399" or "b29")))
        {
            Assert.Equal(280, line.Max(w => w.Right), 0.05);
        }
    }

    /// <summary>
    /// A word wider than any line, after a short word, is cut between glyphs as it is read: it starts
    /// its own line (as a cut word always did), every line is as full as it can be, and no glyph
    /// leaves the box, on every page.
    /// </summary>
    [Fact]
    public void A_word_wider_than_the_line_starts_a_new_line_and_fills_each_line()
    {
        string word = string.Concat(Enumerable.Range(0, 3000).Select(i => (char)('a' + (i % 26))));
        byte[] pdf = Placed.Page(content => content.Text("Hello " + word + " end"));
        Assets.Save("integration-cut-word.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        List<List<Letter>> lines = [.. document.GetPages().SelectMany(p => TextLayout.Lines(p.Letters))];
        Assert.Equal("Hello", TextLayout.Text(lines[0]));
        Assert.Equal("Hello" + word + "end", string.Concat(lines.Select(TextLayout.Text)));
        Assert.True(document.NumberOfPages >= 2);
        for (int i = 1; i < lines.Count - 1; i++)
        {
            double right = lines[i][^1].EndBaseLine.X;
            Assert.InRange(right, 20, 280.01);

            // Full: the next glyph would not have fitted after the last one.
            double next = lines[i + 1][0].EndBaseLine.X - lines[i + 1][0].StartBaseLine.X;
            if (lines[i + 1][0].Value != "e" || i + 1 < lines.Count - 1)
            {
                Assert.True(right + next > 280 - 0.5, $"line {i} ends at {right}, next glyph {next} wide");
            }
        }
    }

    /// <summary>A page number span inside a paragraph split over pages: resuming by text position stays exact.</summary>
    [Fact]
    public void A_paragraph_with_page_numbers_split_over_pages_keeps_every_word_once()
    {
        byte[] pdf = Placed.Page(content => content.Text(text =>
        {
            for (int i = 0; i < 300; i++)
            {
                text.Span($"w{i} ");
                if (i % 50 == 0)
                {
                    text.CurrentPageNumber().Format(n => $"[p{n}]");
                    text.Span(" ");
                }
            }
        }));
        Assets.Save("integration-page-numbers-split.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal(Enumerable.Range(0, 300).Select(i => $"w{i}"), words.Where(w => w.Text[0] == 'w').Select(w => w.Text));
        Assert.All(words.Where(w => w.Text[0] == '['), w => Assert.Equal($"[p{w.Page}]", w.Text));
    }

    [GeneratedRegex(@"q /Ga80 gs BT /\w+ [\d.]+ Tf [\d. ]+ rg [\d.]+ Tc 1 0 0 -1 [\d.]+ [\d.]+ Tm \[<[0-9A-F]+>.*?\] TJ 0 Tc ET Q")]
    private static partial Regex TranslucentText();
}
