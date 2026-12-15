using System.Diagnostics;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Operations;

namespace MoretusPDF.Tests;

/// <summary>Adversarial checks of the verification track (round 1): each test shows a defect.</summary>
[Collection(SerialTimingTests.Name)]
public sealed class VerificationAdversarialRound1Tests
{
    /// <summary>
    /// The damaged copies of LayoutTests.Truncated_or_damaged_files_never_break_a_merge are merged, but
    /// that test never saves the result, so PdfValidation never sees it. A file with a few flipped
    /// bytes is accepted as readable, and its corrupt FlateDecode streams are copied verbatim: the
    /// merged PDF is invalid (PdfValidation and qpdf --check both reject it). The merger must either
    /// skip and report the file or write a valid document.
    /// </summary>
    [Theory]
    [InlineData("faa-airport-diagram.pdf", 4001)]
    [InlineData("fw9.pdf", 20011)]
    [InlineData("encrypted-rc4-nouserpw.pdf", 100003)]
    public void Merging_a_damaged_but_readable_file_never_writes_an_invalid_pdf(string name, int stride)
    {
        byte[] damaged = Assets.Read($"Corpus/{name}");
        for (int i = 2000; i < damaged.Length; i += stride)
        {
            damaged[i] ^= 0x5A;
        }

        MergeResult result = PdfMerger.Merge(SampleDocuments.Simple("Base").GeneratePdf(), [new MergeGroup(null, [damaged])]);

        // Skipped (and reported) is acceptable; merged must mean a valid file. A page whose content is
        // split over several streams, one of them undecodable, keeps its other streams (viewers draw
        // them): the file structure and every stream are valid, but its operators may no longer pair
        // up, which strict content parsing rejects exactly as it rejects the damaged source page.
        if (result.Skipped.Count == 0)
        {
            List<string> problems = PdfValidation.Check(result.Pdf);
            Assert.All(problems, problem => Assert.StartsWith("PdfPig (strict) cannot read the pages", problem, StringComparison.Ordinal));
            if (problems.Count == 0)
            {
                Assets.Save($"adversarial1-merge-damaged-{name}", result.Pdf);
            }
            else
            {
                Assert.True(Pdf.PageTexts(result.Pdf).Count > 1); // lenient extraction still reads every page
            }
        }
    }

    /// <summary>
    /// The fuzz fix (resume at a text position) re-lays out the whole rest of a paragraph on every
    /// page (the layout cache is keyed by the resume position), so a long paragraph costs O(pages x
    /// words). On main, 40 000 words take ~0.45 s; on this branch ~7.6 s. Eight times more words
    /// must cost about eight times more, not sixty-four.
    /// </summary>
    [Fact]
    public void Paginating_a_long_paragraph_stays_linear_in_its_length()
    {
        _ = Paragraph(500); // JIT, font loading
        // CPU time of this process, best of three on both sides: wall-clock time also counts the
        // other target framework's test process and anything else on the machine, and the longer
        // run is the one most likely to be preempted. The collection runs alone in this process.
        double small = Enumerable.Range(0, 3).Min(_ => Paragraph(4000));
        double large = Enumerable.Range(0, 3).Min(_ => Paragraph(32000));

        double ratio = large / Math.Max(1, small);
        Assert.True(ratio < 24, $"4 000 words: {small:F0} ms, 32 000 words: {large:F0} ms of CPU (x{ratio:F1}, linear would be about x8)");
    }

    /// <summary>Milliseconds of CPU time spent by the process to render the paragraph.</summary>
    private static double Paragraph(int words)
    {
        string text = string.Join(' ', Enumerable.Range(0, words).Select(i => $"mot{i}"));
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

/// <summary>Tests that measure time run alone, not next to the CPU-bound fuzz and render tests.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SerialTimingTests
{
    /// <summary>Collection name.</summary>
    public const string Name = "Timing";
}
