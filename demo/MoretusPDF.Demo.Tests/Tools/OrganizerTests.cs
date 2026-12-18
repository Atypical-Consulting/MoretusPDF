using System.IO.Compression;
using MoretusPDF.Demo.Documents.Tools;
using static MoretusPDF.Demo.Tests.Tools.OrganizePlanTests;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class OrganizerTests
{
    private static OrganizePlan FivePages() => OrganizePlan.Everything([Source("a.pdf", 3, "A"), Source("b.pdf", 2, "B")]);

    private static OrganizeExport Export(OrganizePlan plan, OrganizeExportOptions options)
    {
        OrganizeExport export = Organizer.Export(plan, options);
        if (export.MediaType == Organizer.PdfMediaType)
        {
            PdfValidation.Validate(export.Bytes, $"organizer-{Guid.NewGuid():N}");
        }

        return export;
    }

    /// <summary>Every entry of the ZIP, validated, with the text of its pages joined by spaces.</summary>
    private static List<(string Name, string Pages)> Entries(byte[] zip)
    {
        using ZipArchive archive = new(new MemoryStream(zip), ZipArchiveMode.Read);
        List<(string, string)> entries = [];
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            using MemoryStream pdf = new();
            using (Stream stream = entry.Open())
            {
                stream.CopyTo(pdf);
            }

            PdfValidation.Validate(pdf.ToArray(), $"organizer-{Path.GetFileNameWithoutExtension(entry.Name)}-{Guid.NewGuid():N}");
            entries.Add((entry.FullName, string.Join(' ', ReadBack(pdf.ToArray()).Select(page => page.Text))));
        }

        return entries;
    }

    [Fact]
    public void All_pages_make_one_pdf_named_after_the_first_file()
    {
        OrganizeExport export = Export(FivePages(), new OrganizeExportOptions { Name = Organizer.BaseName("a.pdf") });

        Assert.Equal("a-organized.pdf", export.FileName);
        Assert.Equal(Organizer.PdfMediaType, export.MediaType);
        Assert.Equal(["A1", "A2", "A3", "B1", "B2"], ReadBack(export.Bytes).Select(page => page.Text));
        Assert.Equal([new OrganizePart("a-organized.pdf", 5)], export.Parts);
    }

    [Fact]
    public void Selected_pages_are_exported_in_display_order()
    {
        OrganizeExport export = Export(FivePages(), new OrganizeExportOptions { Output = OrganizeOutput.SelectedPages, Selected = [4, 0, 2] });

        Assert.Equal("organized-selection.pdf", export.FileName);
        Assert.Equal(["A1", "A3", "B2"], ReadBack(export.Bytes).Select(page => page.Text));
    }

    [Fact]
    public void Selected_pages_need_a_selection()
    {
        Assert.Throws<InvalidOperationException>(() => Organizer.Export(FivePages(), new OrganizeExportOptions { Output = OrganizeOutput.SelectedPages }));
    }

    [Fact]
    public void Split_every_two_pages_makes_a_zip_of_numbered_parts()
    {
        OrganizeExport export = Export(FivePages(), new OrganizeExportOptions { Output = OrganizeOutput.Split, Split = SplitMode.EveryN, Every = 2, Name = "a" });

        Assert.Equal("a-split.zip", export.FileName);
        Assert.Equal(Organizer.ZipMediaType, export.MediaType);
        Assert.Equal([("a-part-1.pdf", "A1 A2"), ("a-part-2.pdf", "A3 B1"), ("a-part-3.pdf", "B2")], Entries(export.Bytes));
        Assert.Equal([2, 2, 1], export.Parts.Select(part => part.PageCount));
    }

    [Fact]
    public void Split_by_ranges_makes_one_part_per_range()
    {
        OrganizeExport export = Export(FivePages(), new OrganizeExportOptions { Output = OrganizeOutput.Split, Split = SplitMode.Ranges, Ranges = " 1-3, 4-5 " });

        Assert.Equal([("organized-part-1.pdf", "A1 A2 A3"), ("organized-part-2.pdf", "B1 B2")], Entries(export.Bytes));
    }

    [Fact]
    public void Split_one_file_per_page_pads_the_part_numbers()
    {
        OrganizePlan plan = OrganizePlan.Everything([Source("long.pdf", 11, "L")]);

        OrganizeExport export = Export(plan, new OrganizeExportOptions { Output = OrganizeOutput.Split, Split = SplitMode.OnePerPage, Name = "long" });

        List<(string Name, string Pages)> entries = Entries(export.Bytes);
        Assert.Equal(11, entries.Count);
        Assert.Equal(("long-part-01.pdf", "L1"), entries[0]);
        Assert.Equal(("long-part-11.pdf", "L11"), entries[10]);
        Assert.All(export.Parts, part => Assert.Equal(1, part.PageCount));
    }

    [Fact]
    public void Split_keeps_order_and_rotation()
    {
        OrganizePlan plan = new([Source("a.pdf", 2, "A")], [new(0, 2, 90), new(0, 1)]);

        OrganizeExport export = Organizer.Export(plan, new OrganizeExportOptions { Output = OrganizeOutput.Split, Split = SplitMode.OnePerPage });

        using ZipArchive archive = new(new MemoryStream(export.Bytes), ZipArchiveMode.Read);
        using MemoryStream first = new();
        using (Stream stream = archive.Entries[0].Open())
        {
            stream.CopyTo(first);
        }

        Assert.Equal([("A2", 90)], ReadBack(first.ToArray()));
    }

    [Fact]
    public void The_zip_is_deterministic()
    {
        OrganizeExportOptions options = new() { Output = OrganizeOutput.Split, Split = SplitMode.EveryN, Every = 3 };

        Assert.Equal(Organizer.Export(FivePages(), options).Bytes, Organizer.Export(FivePages(), options).Bytes);
    }

    [Theory]
    [InlineData("", "Type the page ranges, for example 1-3,4-6.")]
    [InlineData("1-3,x", "\"x\" is not a page or a range like 4-6.")]
    [InlineData("4-2", "The range 4-2 goes backwards: write it 2-4.")]
    [InlineData("1-9", "There are only 5 pages.")]
    [InlineData("0", "Pages are numbered from 1.")]
    public void Bad_ranges_are_explained(string ranges, string error)
    {
        Assert.False(Organizer.TryParseRanges(ranges, 5, out _, out string message));
        Assert.Equal(error, message);
        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            Organizer.Export(FivePages(), new OrganizeExportOptions { Output = OrganizeOutput.Split, Split = SplitMode.Ranges, Ranges = ranges }));
        Assert.StartsWith(error, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Ranges_accept_single_pages_and_overlaps()
    {
        Assert.True(Organizer.TryParseRanges("2, 1-3 ,5", 5, out IReadOnlyList<(int First, int Last)> ranges, out _));
        Assert.Equal([(2, 2), (1, 3), (5, 5)], ranges);
    }

    [Fact]
    public void Every_n_needs_a_positive_n()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Organizer.Export(FivePages(), new OrganizeExportOptions { Output = OrganizeOutput.Split, Split = SplitMode.EveryN, Every = 0 }));
    }

    [Fact]
    public void A_file_that_cannot_be_read_is_reported_and_the_others_open()
    {
        IReadOnlyList<(string FileName, byte[] Data)> samples = OrganizeSamples.Create();

        List<(string Name, bool Opened, OrganizeSource? Source, string Reason)> opened =
            [.. samples.Select(sample => (sample.FileName, Organizer.TryOpen(sample.FileName, sample.Data, out OrganizeSource? source, out string reason), source, reason))];

        Assert.Equal([("handbook.pdf", true, 6), ("budget-2027.pdf", true, 2), ("scan-damaged.pdf", false, 0)],
            opened.Select(item => (item.Name, item.Opened, item.Source?.PageCount ?? 0)));
        Assert.NotEmpty(opened[2].Reason);
        Assert.DoesNotContain("Exception", opened[2].Reason, StringComparison.Ordinal);
        Assert.False(Organizer.TryOpen("empty.pdf", [], out _, out string empty));
        Assert.Equal("The file is empty.", empty);
    }

    [Theory]
    [InlineData("Report 2027.PDF", "Report 2027")]
    [InlineData("scan.final.pdf", "scan.final")]
    [InlineData("a/b\\c:d.pdf", "c-d")]
    [InlineData(".pdf", "organized")]
    public void The_base_name_is_the_file_name_without_extension(string fileName, string expected) =>
        Assert.Equal(expected, Organizer.BaseName(fileName));
}
