using MoretusPDF.Demo.Documents.Merging;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Outline;

namespace MoretusPDF.Demo.Tests.Merging;

public sealed class PdfMergeServiceTests
{
    private static int Pages(byte[] pdf)
    {
        using PdfDocument document = PdfText.Open(pdf);
        return document.NumberOfPages;
    }

    private static IReadOnlyList<string> Bookmarks(byte[] pdf)
    {
        using PdfDocument document = PdfText.Open(pdf);
        return document.TryGetBookmarks(out Bookmarks? bookmarks)
            ? [.. bookmarks.GetNodes().Select(node => node.Title)]
            : [];
    }

    [Fact]
    public void The_samples_are_two_readable_pdfs_and_one_damaged_file()
    {
        IReadOnlyList<MergeInput> samples = MergeSamples.Create();

        Assert.Equal(3, samples.Count);
        Assert.Equal(2, samples.Count(input => MoretusPDF.Operations.PdfMerger.IsReadable(input.Data)));
        Assert.All(samples, input => Assert.EndsWith(".pdf", input.FileName, StringComparison.Ordinal));
        Assert.Equal(MergeSamples.Create()[0].Data, samples[0].Data);
    }

    [Fact]
    public void A_damaged_file_is_skipped_with_its_name_and_a_reason_and_the_rest_is_merged()
    {
        IReadOnlyList<MergeInput> inputs = MergeSamples.Create();
        int readablePages = inputs.Where(input => MoretusPDF.Operations.PdfMerger.IsReadable(input.Data)).Sum(input => Pages(input.Data));

        MergeOutcome outcome = PdfMergeService.Merge(inputs, new MergeOptions { AddCoverPage = true, CoverTitle = "Quarterly pack" });

        PdfValidation.Validate(outcome.Pdf, "merge-with-cover");
        MergeSkip skip = Assert.Single(outcome.Skipped);
        Assert.Equal(inputs.Single(input => !MoretusPDF.Operations.PdfMerger.IsReadable(input.Data)).FileName, skip.FileName);
        Assert.False(string.IsNullOrWhiteSpace(skip.Reason));
        Assert.Equal(2, outcome.IncludedCount);
        Assert.Equal(readablePages + 1, Pages(outcome.Pdf));

        string cover = PdfText.Pages(outcome.Pdf)[0];
        Assert.Contains("Quarterly pack", cover, StringComparison.Ordinal);
        Assert.Contains("Merged in your browser with MoretusPDF", cover, StringComparison.Ordinal);
        Assert.Contains(inputs[0].Title!, cover, StringComparison.Ordinal);
        Assert.DoesNotContain(skip.FileName, cover, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_included_file_gets_a_bookmark_named_after_its_title_or_file_name()
    {
        byte[] a = MergeSamples.Create()[0].Data;
        byte[] b = MergeSamples.Create()[1].Data;
        MergeInput[] inputs =
        [
            new("first.pdf", "Opening statement", a),
            new("second-file.pdf", null, b),
            new("third.PDF", "  ", a),
        ];

        MergeOutcome outcome = PdfMergeService.Merge(inputs, new MergeOptions { AddCoverPage = true });

        PdfValidation.Validate(outcome.Pdf, "merge-bookmarks");
        Assert.Equal(["Opening statement", "second-file", "third"], Bookmarks(outcome.Pdf));
        Assert.Empty(outcome.Skipped);
        Assert.Equal(3, outcome.IncludedCount);
    }

    [Fact]
    public void Without_a_cover_the_first_readable_file_is_the_base_and_has_no_bookmark()
    {
        IReadOnlyList<MergeInput> samples = MergeSamples.Create();
        MergeInput damaged = samples.Single(input => !MoretusPDF.Operations.PdfMerger.IsReadable(input.Data));
        MergeInput[] inputs = [damaged, samples[0], samples[1]];

        MergeOutcome outcome = PdfMergeService.Merge(inputs, new MergeOptions { AddCoverPage = false });

        PdfValidation.Validate(outcome.Pdf, "merge-without-cover");
        Assert.Equal(damaged.FileName, Assert.Single(outcome.Skipped).FileName);
        Assert.Equal(2, outcome.IncludedCount);
        Assert.Equal(Pages(samples[0].Data) + Pages(samples[1].Data), Pages(outcome.Pdf));
        Assert.Equal([samples[1].Title!], Bookmarks(outcome.Pdf));
    }

    [Fact]
    public void The_same_inputs_give_the_same_bytes()
    {
        MergeOptions options = new() { AddCoverPage = true, CoverTitle = "Pack" };

        Assert.Equal(
            PdfMergeService.Merge(MergeSamples.Create(), options).Pdf,
            PdfMergeService.Merge(MergeSamples.Create(), options).Pdf);
    }

    [Fact]
    public void No_readable_input_throws_a_friendly_exception()
    {
        MergeInput damaged = MergeSamples.Create().Single(input => !MoretusPDF.Operations.PdfMerger.IsReadable(input.Data));

        MergeException exception = Assert.Throws<MergeException>(() =>
            PdfMergeService.Merge([damaged, new MergeInput("empty.pdf", null, [])], new MergeOptions { AddCoverPage = true }));

        Assert.Contains("None of the files", exception.Message, StringComparison.Ordinal);
        Assert.Equal(2, exception.Skipped.Count);
        Assert.Contains(exception.Skipped, skip => skip.FileName == "empty.pdf");
    }

    [Fact]
    public void Zero_inputs_throw_a_friendly_exception()
    {
        MergeException exception = Assert.Throws<MergeException>(() => PdfMergeService.Merge([], new MergeOptions()));

        Assert.Contains("Add at least one PDF", exception.Message, StringComparison.Ordinal);
        Assert.Empty(exception.Skipped);
    }

    [Fact]
    public void A_blank_cover_title_falls_back_to_a_default()
    {
        MergeOutcome outcome = PdfMergeService.Merge(MergeSamples.Create(), new MergeOptions { AddCoverPage = true, CoverTitle = " " });

        Assert.Contains(MergeOptions.DefaultCoverTitle, PdfText.Pages(outcome.Pdf)[0], StringComparison.Ordinal);
    }
}
