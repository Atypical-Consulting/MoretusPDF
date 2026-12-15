using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>Timing tests run alone, so that they neither slow down nor are slowed down by other tests.</summary>
[CollectionDefinition(nameof(LayoutAdversarialRound2Timing), DisableParallelization = true)]
public sealed class LayoutAdversarialRound2TimingGroup;

/// <summary>Adversarial round 2 on the layout track: a timing defect, run outside the parallel tests.</summary>
[Collection(nameof(LayoutAdversarialRound2Timing))]
public sealed class LayoutAdversarialRound2Timing
{
    /// <summary>
    /// CPU time of this process, best of three: wall-clock time also counts the other target
    /// framework's test process, which runs the whole suite at the same time.
    /// </summary>
    private static long Milliseconds(Action<IContainer> content) => Enumerable.Range(0, 3).Min(_ =>
    {
        using System.Diagnostics.Process process = System.Diagnostics.Process.GetCurrentProcess();
        TimeSpan start = process.TotalProcessorTime;
        byte[] pdf = Placed.Page(content);
        process.Refresh();
        long elapsed = (long)(process.TotalProcessorTime - start).TotalMilliseconds;
        Assert.True(Placed.PageCount(pdf) > 30);
        return elapsed;
    });

    /// <summary>
    /// The round 1 fix keeps paragraphs linear only when they contain whitespace: TextElement.Layout checks
    /// "stop after the page is full" at whitespace characters only, so a paragraph without spaces (a long
    /// identifier, base64, a URL, CJK text) is laid out again in full from the resume point on every page.
    /// main lays it out once (cached), so both paragraphs below take about the same time there; on
    /// feat/layout the one without spaces is an order of magnitude slower (50,000 chars: ~0.3 s vs ~4.5 s,
    /// 200,000 chars: ~0.6 s on main vs ~36 s here, Debug). Compared with the same paragraph with spaces so
    /// that machine speed cancels out; the size is kept small so a failing run does not starve other tests.
    /// </summary>
    [Fact]
    public void A_long_paragraph_without_spaces_is_laid_out_as_fast_as_one_with_spaces()
    {
        string spaced = string.Concat(Enumerable.Repeat("abcdefghi ", 5_000));
        string unspaced = string.Concat(Enumerable.Repeat("abcdefghij", 5_000));

        Milliseconds(content => content.Text(spaced));
        long withSpaces = Milliseconds(content => content.Text(spaced));
        long withoutSpaces = Milliseconds(content => content.Text(unspaced));

        Assert.True(withoutSpaces <= (3 * withSpaces) + 200, $"without spaces {withoutSpaces} ms, with spaces {withSpaces} ms");
    }
}

/// <summary>Adversarial round 2 on the layout track: each test pins a defect found in feat/layout.</summary>
public sealed class LayoutAdversarialRound2Tests
{
    /// <summary>
    /// A split paragraph resumes by character offset, counted over the text of every span. A dynamic span
    /// (CurrentPageNumber) changes length between pages ("9" then "10"), so on page 10 every offset after it
    /// is off by one and the character before the resume point is drawn a second time.
    /// </summary>
    [Fact]
    public void A_paragraph_with_a_page_number_split_from_page_9_to_10_draws_every_character_once()
    {
        string body = string.Concat(Enumerable.Repeat("abcdefghij", 600));
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            for (int i = 0; i < 8; i++)
            {
                column.Item().Text($"filler{i}");
                column.Item().PageBreak();
            }

            column.Item().Text(text =>
            {
                text.Span("Page ");
                text.CurrentPageNumber();
                text.Span(" " + body);
            });
        }));
        Assets.Save("layout-adversarial2-dynamic-resume.pdf", pdf);

        string drawn = string.Concat(Placed.Words(pdf).Where(w => w.Page >= 9).Select(w => w.Text));
        Assert.Equal("Page9" + body, drawn);
    }

    /// <summary>
    /// Round 1 finding (EnsureSpace inflates an accepted split to MinHeight) is only half fixed: the child is
    /// now drawn at its own height, but EnsureSpace still reports MinHeight to its parent, so a decoration
    /// around it (here a Background applied before EnsureSpace) paints a 150 pt box for one line of text.
    /// QuestPDF returns the child's measurement unchanged.
    /// </summary>
    [Fact]
    public void EnsureSpace_reports_the_child_height_of_an_accepted_split_to_its_parent()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Height(190).Text("filler");
            column.Item().Background("#FF0000").EnsureSpace(150).Column(section =>
            {
                section.Item().Text("heading");
                section.Item().ShowEntire().Text(string.Join("\n", Enumerable.Range(0, 20).Select(i => $"line{i}")));
            });
        }));
        Assets.Save("layout-adversarial2-ensurespace-parent.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        PlacedRect background = Assert.Single(Placed.Rects(pdf), r => r.Color == "#FF0000" && r.Page == words.Single("heading").Page);
        Assert.True(background.Height < 30, $"the background around the heading is {background.Height} pt tall for one line of text");
    }
}
