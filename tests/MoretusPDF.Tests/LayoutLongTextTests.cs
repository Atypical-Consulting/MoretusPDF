using MoretusPDF.Fluent;

namespace MoretusPDF.Tests;

/// <summary>A paragraph over many pages is laid out page by page: linear time, every word exactly once, in order.</summary>
[Collection(SerialTimingTests.Name)]
public sealed class LayoutLongTextTests
{
    private static string Words(int count) => string.Join(" ", Enumerable.Range(0, count).Select(i => $"w{i}"));

    private static void AssertReadingOrder(byte[] pdf, int count)
    {
        List<string> read = [.. Placed.Words(pdf).OrderBy(w => w.Page).ThenBy(w => Math.Round(w.Baseline, 1)).ThenBy(w => w.Left).Select(w => w.Text)];
        Assert.Equal(Enumerable.Range(0, count).Select(i => $"w{i}"), read);
    }

    /// <summary>
    /// AlignCenter measures the text at the full width, then draws it at the width of the page's widest line:
    /// a different width on every page, which used to lay out the whole remaining paragraph each time.
    /// Measured in CPU time of this process, best of three, in the serial timing collection: a wall-clock
    /// deadline also counts the other target framework's test process running at the same time.
    /// </summary>
    [Fact]
    public void A_long_centred_paragraph_renders_in_linear_time()
    {
        _ = CentredCpuMilliseconds(500); // JIT, font loading
        double small = Enumerable.Range(0, 3).Min(_ => CentredCpuMilliseconds(4_000));
        double large = Enumerable.Range(0, 3).Min(_ => CentredCpuMilliseconds(32_000));

        double ratio = large / Math.Max(1, small);
        Assert.True(ratio < 24, $"4 000 words: {small:F0} ms, 32 000 words: {large:F0} ms of CPU (x{ratio:F1}, linear would be about x8)");
    }

    private static double CentredCpuMilliseconds(int words)
    {
        string text = Words(words);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        using System.Diagnostics.Process process = System.Diagnostics.Process.GetCurrentProcess();
        TimeSpan start = process.TotalProcessorTime;
        byte[] pdf = Placed.Page(content => content.AlignCenter().Text(text));
        process.Refresh();
        double elapsed = (process.TotalProcessorTime - start).TotalMilliseconds;
        Assert.True(Placed.PageCount(pdf) > words / 1_000);
        return elapsed;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_paragraph_split_over_pages_keeps_every_word_once_in_order(bool centred)
    {
        const int count = 3_000;
        byte[] pdf = Placed.Page(content => (centred ? content.AlignCenter() : content).Text(Words(count)));
        Assets.Save($"layout-long-text-{(centred ? "centred" : "left")}.pdf", pdf);

        Assert.True(Placed.PageCount(pdf) > 5);
        AssertReadingOrder(pdf, count);
        Placed.AssertInsideContentArea(pdf);
    }

    [Fact]
    public void A_split_paragraph_fills_each_page_like_an_unsplit_layout_would()
    {
        // Every page but the last ends with as many lines as fit: the first word of each page would not fit on the previous one.
        byte[] pdf = Placed.Page(content => content.Text(Words(3_000)));
        List<PlacedWord> words = Placed.Words(pdf);
        int pages = Placed.PageCount(pdf);
        double[] lastBaselines = [.. Enumerable.Range(1, pages).Select(p => words.Where(w => w.Page == p).Max(w => w.Baseline))];

        for (int page = 1; page < pages - 1; page++)
        {
            Assert.Equal(lastBaselines[0], lastBaselines[page], 0.01);
        }
    }

    [Fact]
    public void The_same_long_paragraph_is_byte_identical_twice()
    {
        byte[] first = Placed.Page(content => content.AlignCenter().Text(Words(5_000)));
        byte[] second = Placed.Page(content => content.AlignCenter().Text(Words(5_000)));

        Assert.Equal(first, second);
    }
}
