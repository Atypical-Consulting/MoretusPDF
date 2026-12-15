using MoretusPDF.Fluent;

namespace MoretusPDF.Tests;

/// <summary>Round 2 fixes: words split by chunk, resume points per span, EnsureSpace reporting its child's size.</summary>
public sealed class LayoutRound2FixTests
{
    private const string Alphabet = "abcdefghijklmnopqrstuvwxyz0123456789";

    [Fact]
    public void A_paragraph_without_spaces_over_many_pages_draws_every_character_once_in_order()
    {
        string body = string.Concat(Enumerable.Repeat(Alphabet, 2_000));
        byte[] pdf = Placed.Page(content => content.Text(body));
        Assets.Save("layout-round2-unspaced.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.True(Placed.PageCount(pdf) > 10);
        Assert.Equal(body, string.Concat(words.Select(w => w.Text)));
        Assert.All(words, w => Assert.True(w.Right <= 280 + Placed.Tolerance, $"'{w.Text}' ends at {w.Right}"));

        // Lines are filled: every line but the last of each page is followed by a character that did not fit.
        Assert.All(words.GroupBy(w => w.Page).SelectMany(p => p.SkipLast(1)), w => Assert.True(w.Right > 270, $"line '{w.Text}' ends at {w.Right}"));
    }

    [Fact]
    public void A_word_longer_than_a_chunk_that_fits_on_a_line_is_never_split()
    {
        string word = string.Concat(Enumerable.Repeat("abcdefghij", 10));
        byte[] pdf = Placed.Page(content => content.Text($"{word} {word}").FontSize(4));
        Assets.Save("layout-round2-long-fitting-word.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal([word, word], words.Select(w => w.Text));
        Assert.True(words[1].Baseline > words[0].Baseline, "the second word goes to the next line whole");
        Assert.Equal(words[0].Left, words[1].Left, Placed.Tolerance);
    }

    [Fact]
    public void A_word_made_of_spans_of_different_styles_resumes_in_the_right_span_on_each_page()
    {
        string[] pieces = [.. Enumerable.Range(0, 400).Select(i => Alphabet[(i % 26)..((i % 26) + 10)])];
        byte[] pdf = Placed.Page(content => content.Text(text =>
        {
            for (int i = 0; i < pieces.Length; i++)
            {
                TextSpanDescriptor span = text.Span(pieces[i]);
                if (i % 2 == 1)
                {
                    span.Bold();
                }
            }
        }));
        Assets.Save("layout-round2-styled-word.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.True(Placed.PageCount(pdf) >= 2);
        Assert.Equal(string.Concat(pieces), string.Concat(words.Select(w => w.Text)));

        // Each character keeps the style of the span it comes from, also after a page break.
        List<UglyToad.PdfPig.Content.Letter> letters = [.. words.SelectMany(w => w.Letters)];
        for (int i = 0; i < letters.Count; i++)
        {
            bool bold = i / 10 % 2 == 1;
            Assert.Equal(bold, (letters[i].FontName ?? string.Empty).Contains("Bold", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void A_line_split_paragraph_with_a_page_number_starts_page_10_at_the_top()
    {
        string body = string.Join("\n", Enumerable.Range(0, 40).Select(i => $"line{i}"));
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            for (int i = 0; i < 8; i++)
            {
                column.Item().Text($"filler{i}");
                column.Item().PageBreak();
            }

            column.Item().Height(300).Text("spacer");
            column.Item().Text(text =>
            {
                text.Span("Page ");
                text.CurrentPageNumber();
                text.Span("\n" + body);
            });
        }));
        Assets.Save("layout-round2-dynamic-lines.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Contains(words, w => w.Page == 10);
        Assert.Equal(
            ["spacer", "Page", "9", .. Enumerable.Range(0, 40).Select(i => $"line{i}")],
            words.Where(w => w.Page >= 9).Select(w => w.Text));
        PlacedWord firstOnPage10 = words.First(w => w.Page == 10);
        Assert.Equal(words.Single("spacer").Baseline, firstOnPage10.Baseline, Placed.Tolerance);
    }

    [Fact]
    public void EnsureSpace_in_a_row_does_not_stretch_its_siblings()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Height(190).Text("filler");
            column.Item().Row(row =>
            {
                row.RelativeItem().EnsureSpace(150).Column(section =>
                {
                    section.Item().Text("heading");
                    section.Item().ShowEntire().Text(string.Join("\n", Enumerable.Range(0, 20).Select(i => $"line{i}")));
                });
                row.RelativeItem().Background("#00FF00").Text("side");
            });
        }));
        Assets.Save("layout-round2-ensurespace-row.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal(1, words.Single("heading").Page);
        PlacedRect side = Assert.Single(Placed.Rects(pdf), r => r.Color == "#00FF00" && r.Page == 1);
        Assert.True(side.Height < 30, $"the sibling is {side.Height} pt tall for one line of text");
        Assert.Equal(Enumerable.Range(0, 20).Select(i => $"line{i}"), words.Where(w => w.Text.StartsWith("line", StringComparison.Ordinal)).Select(w => w.Text));
    }

    [Theory]
    [InlineData(150, 1)]
    [InlineData(250, 2)]
    public void EnsureSpace_in_a_nested_column_drawn_at_its_own_height_keeps_its_decision(float minHeight, int headingPage)
    {
        byte[] pdf = Placed.Page(content => content.Column(outer =>
        {
            outer.Item().Height(190).Text("filler");
            outer.Item().Background("#0000FF").Column(inner =>
            {
                inner.Item().EnsureSpace(minHeight).Column(section =>
                {
                    section.Item().Text("heading");
                    section.Item().ShowEntire().Text(string.Join("\n", Enumerable.Range(0, 20).Select(i => $"line{i}")));
                });
            });
        }));
        Assets.Save($"layout-round2-ensurespace-nested-{minHeight}.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal(headingPage, words.Single("heading").Page);
        Assert.Equal(2, words.Single("line0").Page);
        Assert.Equal(Enumerable.Range(0, 20).Select(i => $"line{i}"), words.Where(w => w.Text.StartsWith("line", StringComparison.Ordinal)).Select(w => w.Text));
        if (headingPage == 1)
        {
            // Accepted with 170 pt left: the split is drawn, and the box around it is as tall as the heading only.
            PlacedRect box = Assert.Single(Placed.Rects(pdf), r => r.Color == "#0000FF" && r.Page == 1);
            Assert.True(box.Height < 30, $"the box around the heading is {box.Height} pt tall");
        }
        else
        {
            Assert.DoesNotContain(Placed.Rects(pdf), r => r.Color == "#0000FF" && r.Page == 1);
        }
    }
}
