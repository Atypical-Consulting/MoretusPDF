namespace MoretusPDF.Tests;

/// <summary>
/// Allocation ceiling for the justified-text report (the benchmark's 30-paragraph document): the
/// managed bytes one warm GeneratePdf() call allocates on the calling thread. A change that makes the
/// text engine allocate more fails here before it shows up in a benchmark.
/// </summary>
public sealed class ReviewAllocationTests
{
    // Baseline, before #16 (main at 2efbd4c): 15,032,432 bytes on net10.0 and 15,037,144 on net11.0.
    // After #16: 8,384,936 bytes on net10.0 (44 % below the baseline). Ceiling = that measurement + 10 %.
    private const long Ceiling = 9_223_000;

    [Fact]
    public void Report_30_paragraphs_allocates_less_than_the_ceiling()
    {
        _ = ReviewOutputPinTests.Report(30);

        long before = GC.GetAllocatedBytesForCurrentThread();
        _ = ReviewOutputPinTests.Report(30);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated <= Ceiling, $"allocated {allocated:N0} bytes, ceiling {Ceiling:N0}");
    }
}
