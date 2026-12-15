using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>Adversarial round 1 on the layout track: each test pins a defect found in feat/layout.</summary>
[Collection(SerialTimingTests.Name)]
public sealed class LayoutAdversarialRound1Tests
{
    /// <summary>Runs the generation off the test thread so that a hang fails the test instead of the run.</summary>
    private static Task<byte[]> GenerateWithin(TimeSpan budget, Action<IContainer> content) =>
        Task.Run(() => Placed.Page(content), TestContext.Current.CancellationToken)
            .WaitAsync(budget, TestContext.Current.CancellationToken);

    /// <summary>
    /// A cell placed with Column() only, whose column (plus span) is outside the table, must be a compose
    /// error like the Row()+Column() case. TableGrid.Place loops forever instead: it moves to the next row,
    /// resets the column to Column()-1, which overflows again, and never reaches the overflow check.
    /// </summary>
    [Theory]
    [InlineData(3u, 1u)]
    [InlineData(2u, 2u)]
    public async Task Column_only_placement_outside_the_table_is_a_compose_error_not_a_hang(uint column, uint span)
    {
        Exception? error = await Record.ExceptionAsync(() => GenerateWithin(TimeSpan.FromSeconds(10), content => content.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.RelativeColumn();
                columns.RelativeColumn();
            });
            table.Cell().Column(column).ColumnSpan(span).Text("CELL");
        })));

        Assert.IsType<DocumentComposeException>(error);
    }

    /// <summary>
    /// EnsureSpace must not change the size of what it accepts (QuestPDF returns the child's measurement).
    /// Here a section (heading + a block that does not fit) is split with 170 pt left: the heading alone
    /// stays on page 1, so its background must be one line tall. EnsureSpaceElement inflates the plan to
    /// MinHeight, painting a 150 pt empty box.
    /// </summary>
    [Fact]
    public void EnsureSpace_does_not_inflate_the_height_of_an_accepted_split()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Height(190).Text("filler");
            column.Item().EnsureSpace(150).Background("#FF0000").Column(section =>
            {
                section.Item().Text("heading");
                section.Item().ShowEntire().Text(string.Join("\n", Enumerable.Range(0, 20).Select(i => $"line{i}")));
            });
        }));
        Assets.Save("layout-adversarial1-ensurespace-height.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        foreach (PlacedRect rect in Placed.Rects(pdf).Where(r => r.Color == "#FF0000" && r.Page == words.Single("heading").Page))
        {
            Assert.True(rect.Height < 30, $"the background on the heading's page is {rect.Height} pt tall for one line of text");
        }
    }

    /// <summary>
    /// Rotate/Scale reject non-finite values, TranslateX/TranslateY do not: the content stream then gets
    /// "1 0 0 1 NaN Infinity cm", which is not PDF syntax (pikepdf parses NaN and Infinity as operators).
    /// </summary>
    [Fact]
    public void Translate_rejects_non_finite_offsets()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Placed.Page(content => content.TranslateX(float.NaN).Text("x")));
        Assert.Throws<ArgumentOutOfRangeException>(() => Placed.Page(content => content.TranslateY(float.PositiveInfinity).Text("x")));
    }

    /// <summary>
    /// Resuming a split paragraph by character offset re-lays out the whole remaining paragraph on every
    /// page, so a long paragraph is quadratic: 80,000 words took about 0.6 s on main and about 30 s on
    /// feat/layout. Measured as a ratio of CPU time (4,000 vs 32,000 words, best of three, in the serial
    /// timing collection): a wall-clock budget also counts the other target framework's test process.
    /// </summary>
    [Fact]
    public void A_long_paragraph_over_many_pages_renders_in_linear_time()
    {
        _ = CpuMilliseconds(500); // JIT, font loading
        double small = Enumerable.Range(0, 3).Min(_ => CpuMilliseconds(4_000));
        double large = Enumerable.Range(0, 3).Min(_ => CpuMilliseconds(32_000));

        double ratio = large / Math.Max(1, small);
        Assert.True(ratio < 24, $"4 000 words: {small:F0} ms, 32 000 words: {large:F0} ms of CPU (x{ratio:F1}, linear would be about x8)");
    }

    private static double CpuMilliseconds(int words)
    {
        string text = string.Join(" ", Enumerable.Range(0, words).Select(i => $"w{i}"));
        GC.Collect();
        GC.WaitForPendingFinalizers();
        using System.Diagnostics.Process process = System.Diagnostics.Process.GetCurrentProcess();
        TimeSpan start = process.TotalProcessorTime;
        byte[] pdf = Placed.Page(content => content.Text(text));
        process.Refresh();
        double elapsed = (process.TotalProcessorTime - start).TotalMilliseconds;
        Assert.True(Placed.PageCount(pdf) > words / 1_000);
        return elapsed;
    }
}
