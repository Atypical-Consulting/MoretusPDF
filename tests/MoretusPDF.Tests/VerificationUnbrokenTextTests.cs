using System.Text;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

/// <summary>
/// A word longer than a line is split as it is read, so a page stops at the lines it shows. These
/// tests prove the lines are the greedy character split of the whole word: every character drawn
/// once and in order, every line full, every page full.
/// </summary>
public sealed class VerificationUnbrokenTextTests
{
    private const float Margin = 20;

    [Fact]
    public void An_unbroken_word_over_many_pages_draws_every_character_once_on_full_lines()
    {
        string text = Alphabet(60_000);
        byte[] pdf = Render(t => t.Span(text));
        Assets.Save("verification-unbroken-word.pdf", pdf);

        List<List<string>> pages = Lines(pdf);
        Assert.True(pages.Count > 10);
        Assert.Equal(text, string.Concat(pages.SelectMany(p => p)));
        Assert.Single(pages.Take(pages.Count - 1).Select(p => p.Count).Distinct());
        Assert.Equal(pdf, Render(t => t.Span(text)));
    }

    [Fact]
    public void A_long_word_after_a_short_one_starts_on_its_own_line_and_the_next_word_follows_its_tail()
    {
        string word = Alphabet(3_000);
        byte[] pdf = Render(t => t.Span($"Réf. {word} fin du texte"));
        Assets.Save("verification-unbroken-mixed.pdf", pdf);

        List<string> lines = [.. Lines(pdf, firstFull: 1).SelectMany(p => p)];
        Assert.Equal("Réf.", lines[0]);
        Assert.Equal(word + "findutexte", string.Concat(lines.Skip(1)));
        Assert.EndsWith(" fin du texte", Text(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void A_word_made_of_several_styled_spans_is_split_across_pages_in_order()
    {
        string[] parts = [Alphabet(4_000), "MIDDLE", Alphabet(5_000)];
        byte[] pdf = Render(t =>
        {
            t.Span(parts[0]);
            t.Span(parts[1]).Bold().FontColor(Colors.Red.Medium);
            t.Span(parts[2]).Italic();
        });
        Assets.Save("verification-unbroken-spans.pdf", pdf);

        Assert.Equal(string.Concat(parts), string.Concat(Lines(pdf).SelectMany(p => p)));
    }

    private static string Alphabet(int length) =>
        string.Concat(Enumerable.Range(0, length).Select(i => (char)('a' + ((i * 7) % 26))));

    private static byte[] Render(Action<TextDescriptor> content) =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Margin(Margin);
            page.DefaultTextStyle(x => x.FontFamily("Roboto").FontSize(9));
            page.Content().Text(content);
        })).GeneratePdf();

    private static string Text(byte[] pdf)
    {
        StringBuilder text = new();
        foreach (string page in Pdf.PageTexts(pdf))
        {
            text.Append(page);
        }

        return text.ToString();
    }

    /// <summary>Lines of each page: letters grouped by baseline, top to bottom, spaces dropped.</summary>
    private static List<List<string>> Lines(byte[] pdf, int firstFull = 0)
    {
        using PdfDocument document = PdfDocument.Open(pdf);
        List<List<Letter>> all = [];
        List<List<string>> pages = [];
        foreach (Page page in document.GetPages())
        {
            List<List<Letter>> lines = [.. page.Letters
                .Where(l => !string.IsNullOrWhiteSpace(l.Value))
                .GroupBy(l => Math.Round(l.StartBaseLine.Y, 1))
                .OrderByDescending(g => g.Key)
                .Select(g => g.OrderBy(l => l.StartBaseLine.X).ToList())];
            all.AddRange(lines);
            pages.Add([.. lines.Select(l => string.Concat(l.Select(x => x.Value)))]);
        }

        // Every line fits the content width; every line of the split word except its last is full:
        // the first letter of the next line would not have fitted (greedy split).
        double width = PageSizes.A5.Width - (2 * Margin);
        for (int i = 0; i < all.Count; i++)
        {
            double used = all[i][^1].EndBaseLine.X - all[i][0].StartBaseLine.X;
            Assert.True(used <= width + 0.01, $"line {i} is {used} wide, more than {width}");
            if (i >= firstFull && i + 2 < all.Count)
            {
                double next = all[i + 1][0].EndBaseLine.X - all[i + 1][0].StartBaseLine.X;
                Assert.True(used + next > width - 0.01, $"line {i} ({used}) had room for the next letter ({next})");
            }
        }

        return pages;
    }
}
