using MoretusPDF.Demo.Documents.Merging;
using MoretusPDF.Operations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Outline;
using MergeOptions = MoretusPDF.Demo.Documents.Merging.MergeOptions;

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

    /// <summary>
    /// A one-page PDF whose pages copy fine (so <see cref="MoretusPDF.Operations.PdfMerger.IsReadable(byte[])"/> is true)
    /// but whose bookmark points at a corrupt FlateDecode stream: it fails only when it is the base document, whose
    /// bookmarks are copied too.
    /// </summary>
    private static byte[] PdfWithCorruptBookmark()
    {
        const string Garbage = "this is not zlib data";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R /Outlines 4 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources << >> >>",
            "<< /Type /Outlines /First 5 0 R /Last 5 0 R /Count 1 >>",
            "<< /Title (Broken) /Parent 4 0 R /Data 6 0 R >>",
            $"<< /Filter /FlateDecode /Length {Garbage.Length} >>\nstream\n{Garbage}\nendstream",
        ];

        System.Text.StringBuilder pdf = new("%PDF-1.7\n");
        List<int> offsets = [];
        for (int index = 0; index < objects.Length; index++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(System.Globalization.CultureInfo.InvariantCulture, $"{index + 1} 0 obj\n{objects[index]}\nendobj\n");
        }

        int xref = pdf.Length;
        pdf.Append(System.Globalization.CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets)
        {
            pdf.Append(System.Globalization.CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        }

        pdf.Append(System.Globalization.CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return System.Text.Encoding.ASCII.GetBytes(pdf.ToString());
    }

    [Fact]
    public void The_corrupt_bookmark_fixture_is_readable_but_cannot_be_a_base()
    {
        byte[] pdf = PdfWithCorruptBookmark();

        Assert.True(MoretusPDF.Operations.PdfMerger.IsReadable(pdf));
        Assert.Throws<InvalidDataException>(() => MoretusPDF.Operations.PdfMerger.Merge(pdf, []));
    }

    [Fact]
    public void Without_a_cover_a_first_file_that_fails_as_base_is_skipped_and_the_next_one_becomes_the_base()
    {
        IReadOnlyList<MergeInput> samples = MergeSamples.Create();
        MergeInput broken = new("broken-bookmarks.pdf", "Broken", PdfWithCorruptBookmark());
        MergeInput[] inputs = [broken, samples[0], samples[1]];

        MergeOutcome outcome = PdfMergeService.Merge(inputs, new MergeOptions { AddCoverPage = false });

        PdfValidation.Validate(outcome.Pdf, "merge-without-cover-bad-base");
        MergeSkip skip = Assert.Single(outcome.Skipped);
        Assert.Equal(broken.FileName, skip.FileName);
        Assert.False(string.IsNullOrWhiteSpace(skip.Reason));
        Assert.Equal(2, outcome.IncludedCount);
        Assert.Equal(Pages(samples[0].Data) + Pages(samples[1].Data), Pages(outcome.Pdf));
        Assert.Equal([samples[1].Title!], Bookmarks(outcome.Pdf));
    }

    [Fact]
    public void Without_a_cover_a_lone_file_that_fails_as_base_throws_a_friendly_exception()
    {
        MergeInput broken = new("broken-bookmarks.pdf", null, PdfWithCorruptBookmark());

        MergeException exception = Assert.Throws<MergeException>(() =>
            PdfMergeService.Merge([broken], new MergeOptions { AddCoverPage = false }));

        Assert.Equal(broken.FileName, Assert.Single(exception.Skipped).FileName);
    }

    [Fact]
    public void With_a_cover_a_file_that_cannot_be_a_base_is_still_appended()
    {
        IReadOnlyList<MergeInput> samples = MergeSamples.Create();
        MergeInput broken = new("broken-bookmarks.pdf", "Broken", PdfWithCorruptBookmark());

        MergeOutcome outcome = PdfMergeService.Merge([broken, samples[0]], new MergeOptions { AddCoverPage = true });

        PdfValidation.Validate(outcome.Pdf, "merge-cover-bad-base");
        Assert.Empty(outcome.Skipped);
        Assert.Equal(["Broken", samples[0].Title!], Bookmarks(outcome.Pdf));
    }

    /// <summary>
    /// Stands in for <see cref="PdfMerger.Merge(byte[], IEnumerable{MergeGroup})"/> with real behaviour: every group whose document is one of
    /// <paramref name="doomed"/> (compared by reference) is handed to the real merger as garbage, so the real merger
    /// skips it late and reports its own <see cref="SkippedDocument.GroupIndex"/>. A PDF that passes
    /// <see cref="PdfMerger.IsReadable(byte[])"/> and then fails in <see cref="PdfMerger.Merge(byte[], IEnumerable{MergeGroup})"/> cannot be built from
    /// real bytes, because both run the same import, so this is the deterministic way to reach that path.
    /// </summary>
    private static Func<byte[], IEnumerable<MergeGroup>, MergeResult> FailingLate(params byte[][] doomed) =>
        (basePdf, groups) => PdfMerger.Merge(
            basePdf,
            groups.Select(group => group with
            {
                Documents = [.. group.Documents.Select(document => doomed.Any(d => ReferenceEquals(d, document)) ? "not a pdf"u8.ToArray() : document)],
            }));

    [Fact]
    public void With_a_cover_a_file_that_fails_late_is_skipped_under_its_own_name_and_the_others_keep_their_bookmarks()
    {
        IReadOnlyList<MergeInput> samples = MergeSamples.Create();
        MergeInput first = new("first.pdf", "First", samples[0].Data);
        MergeInput doomed = new("doomed.pdf", "Doomed", samples[1].Data);
        MergeInput third = new("third.pdf", "Third", samples[0].Data.ToArray());
        Assert.True(PdfMerger.IsReadable(doomed.Data));

        MergeOutcome outcome = PdfMergeService.Merge([first, doomed, third], new MergeOptions { AddCoverPage = true }, FailingLate(doomed.Data));

        PdfValidation.Validate(outcome.Pdf, "merge-late-skip-cover");
        MergeSkip skip = Assert.Single(outcome.Skipped);
        Assert.Equal("doomed.pdf", skip.FileName);
        Assert.False(string.IsNullOrWhiteSpace(skip.Reason));
        Assert.Equal(2, outcome.IncludedCount);
        Assert.Equal(["First", "Third"], Bookmarks(outcome.Pdf));
        Assert.Equal(1 + Pages(first.Data) + Pages(third.Data), Pages(outcome.Pdf));

        string cover = PdfText.Pages(outcome.Pdf)[0];
        Assert.Contains("First", cover, StringComparison.Ordinal);
        Assert.Contains("Third", cover, StringComparison.Ordinal);
        Assert.DoesNotContain("Doomed", cover, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_cover_a_late_failure_is_mapped_past_the_base_document_to_the_right_file()
    {
        IReadOnlyList<MergeInput> samples = MergeSamples.Create();
        MergeInput baseFile = new("base.pdf", "Base", samples[0].Data);
        MergeInput doomed = new("doomed.pdf", "Doomed", samples[1].Data);
        MergeInput last = new("last.pdf", "Last", samples[0].Data.ToArray());

        MergeOutcome outcome = PdfMergeService.Merge([baseFile, doomed, last], new MergeOptions { AddCoverPage = false }, FailingLate(doomed.Data));

        PdfValidation.Validate(outcome.Pdf, "merge-late-skip-no-cover");
        Assert.Equal("doomed.pdf", Assert.Single(outcome.Skipped).FileName);
        Assert.Equal(2, outcome.IncludedCount);
        Assert.Equal(["Last"], Bookmarks(outcome.Pdf));
        Assert.Equal(Pages(baseFile.Data) + Pages(last.Data), Pages(outcome.Pdf));
    }

    [Fact]
    public void Two_late_failures_are_each_reported_under_their_own_file_name()
    {
        IReadOnlyList<MergeInput> samples = MergeSamples.Create();
        MergeInput a = new("a.pdf", "A", samples[0].Data);
        MergeInput b = new("b.pdf", "B", samples[1].Data);
        MergeInput c = new("c.pdf", "C", samples[0].Data.ToArray());
        MergeInput d = new("d.pdf", "D", samples[1].Data.ToArray());

        MergeOutcome outcome = PdfMergeService.Merge([a, b, c, d], new MergeOptions { AddCoverPage = true }, FailingLate(b.Data, d.Data));

        Assert.Equal(["b.pdf", "d.pdf"], outcome.Skipped.Select(skip => skip.FileName));
        Assert.Equal(1 + Pages(a.Data) + Pages(c.Data), Pages(outcome.Pdf));
        Assert.Equal(2, outcome.IncludedCount);
        Assert.Equal(["A", "C"], Bookmarks(outcome.Pdf));
    }
}
