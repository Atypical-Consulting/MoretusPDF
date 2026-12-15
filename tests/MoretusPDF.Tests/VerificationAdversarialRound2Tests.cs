using System.Diagnostics;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using SkiaSharp;

namespace MoretusPDF.Tests;

/// <summary>Adversarial checks of the verification track (round 2): each test shows a defect.</summary>
[Collection(SerialTimingTests.Name)]
public sealed class VerificationAdversarialRound2Tests
{
    /// <summary>
    /// The round-1 perf fix stops laying out a paragraph once its lines overflow the page, but the
    /// stop is only checked at a space. Text without spaces (a URL, a hash, base64, CJK) is laid out
    /// to its end on every Measure/Draw of every page, so it is still quadratic. Measured on macOS
    /// arm64 (net10.0, wall clock): main 25 000 chars 34 ms, 200 000 chars 288 ms (x8.5); this
    /// branch 98 ms and 3 721 ms (x38).
    /// </summary>
    [Fact]
    public void Paginating_text_without_spaces_stays_linear_in_its_length()
    {
        _ = Unbroken(1000); // JIT, font loading
        double small = Enumerable.Range(0, 3).Min(_ => Unbroken(25_000));
        double large = Enumerable.Range(0, 3).Min(_ => Unbroken(200_000));

        double ratio = large / Math.Max(1, small);
        Assert.True(ratio < 24, $"25 000 chars: {small:F0} ms, 200 000 chars: {large:F0} ms of CPU (x{ratio:F1}, linear would be about x8)");
    }

    /// <summary>
    /// The visual tolerance (a channel must differ by more than 12 after a blur) is blind to any
    /// change of 12 levels or less, however large the area: a whole Grey.Lighten4 (#F5F5F5) band
    /// behind a table row disappearing, or turning Grey.Lighten3, gives 0 differing pixels. Zebra
    /// rows and light backgrounds are routine in reports, and a broken Background element would pass.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(Colors.Grey.Lighten3)]
    public void Visual_comparison_detects_a_light_background_band_that_changed(string? changed)
    {
        using SKBitmap reference = Visual.Render(Banded(Colors.Grey.Lighten4), 0);
        using SKBitmap actual = Visual.Render(Banded(changed), 0);

        VisualDiff diff = Visual.Compare(reference, actual);
        Assert.False(diff.Passes, $"a full-width band changed from #F5F5F5 to {changed ?? "nothing"} but the comparison passes: {diff}");
    }

    private static byte[] Banded(string? band) =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Margin(20);
            page.DefaultTextStyle(x => x.FontFamily("Roboto").FontSize(10));
            page.Content().Column(column =>
            {
                column.Item().Text("Montant total");
                IContainer row = column.Item();
                row = band is null ? row : row.Background(band);
                row.Padding(4).Text("ligne deux");
                column.Item().Text("fin");
            });
        })).GeneratePdf();

    /// <summary>Milliseconds of CPU time spent by the process to render one unbroken word.</summary>
    private static double Unbroken(int length)
    {
        string text = string.Concat(Enumerable.Range(0, length).Select(i => (char)('a' + (i % 26))));
        GC.Collect();
        GC.WaitForPendingFinalizers();
        using Process process = Process.GetCurrentProcess();
        TimeSpan start = process.TotalProcessorTime;
        _ = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Margin(20);
            page.DefaultTextStyle(x => x.FontFamily("Roboto").FontSize(9));
            page.Content().Text(text);
        })).GeneratePdf();
        process.Refresh();
        return (process.TotalProcessorTime - start).TotalMilliseconds;
    }
}
