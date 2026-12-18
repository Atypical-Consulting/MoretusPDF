using System.IO.Compression;
using MoretusPDF.Demo.Documents.Tools;
using UglyToad.PdfPig;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class MailMergeTests
{
    private static MailMergeOptions Sample(MailLayout layout = MailLayout.Certificate) => new()
    {
        Layout = layout,
        Title = MailMergeSample.Title,
        Body = MailMergeSample.Body,
        Signature = MailMergeSample.Signature,
        FileNameColumn = "name",
    };

    private static CsvTable SampleTable => CsvTable.Parse(MailMergeSample.Csv);

    private static byte[] Valid(byte[] pdf)
    {
        PdfValidation.Validate(pdf, $"mail-merge-{Guid.NewGuid():N}");
        return pdf;
    }

    [Theory]
    [InlineData(MailLayout.Letter)]
    [InlineData(MailLayout.Certificate)]
    public void Three_rows_give_three_pages_with_each_rows_values(MailLayout layout)
    {
        IReadOnlyList<string> pages = PdfText.Pages(Valid(MailMerge.Create(SampleTable, Sample(layout))));

        Assert.Equal(3, pages.Count);
        Assert.Contains("Ada Lovelace", pages[0], StringComparison.Ordinal);
        Assert.Contains("Analytical Engines", pages[0], StringComparison.Ordinal);
        Assert.Contains("Hopper, Grace", pages[1], StringComparison.Ordinal);
        Assert.Contains("score of 91 points", pages[2], StringComparison.Ordinal);
        Assert.DoesNotContain("Grace", pages[0], StringComparison.Ordinal);
        Assert.All(pages, page => Assert.Contains("{like this}", page, StringComparison.Ordinal));
        Assert.All(pages, page => Assert.Contains("Programme director", page, StringComparison.Ordinal));
    }

    [Fact]
    public void The_page_size_applies_and_a_certificate_is_landscape()
    {
        using PdfDocument letter = PdfText.Open(Valid(MailMerge.Create(SampleTable, Sample(MailLayout.Letter))));
        using PdfDocument a4 = PdfText.Open(Valid(MailMerge.Create(SampleTable, new MailMergeOptions { Body = "x", PageSize = MailPageSize.Letter })));
        using PdfDocument certificate = PdfText.Open(Valid(MailMerge.Create(SampleTable, Sample())));

        Assert.Equal(595, letter.GetPage(1).Width, 0);
        Assert.Equal(612, a4.GetPage(1).Width, 0);
        Assert.True(certificate.GetPage(1).Width > certificate.GetPage(1).Height);
    }

    [Fact]
    public void A_svg_logo_and_a_png_logo_are_drawn()
    {
        ImageInput svg = new("logo.svg", System.Text.Encoding.UTF8.GetBytes(MailMergeSample.LogoSvg));
        MailMergeOptions options = Sample(MailLayout.Letter);
        options.Logo = svg;
        byte[] withSvg = Valid(MailMerge.Create(SampleTable, options));
        byte[] without = Valid(MailMerge.Create(SampleTable, Sample(MailLayout.Letter)));

        Assert.Null(svg.Problem);
        Assert.True(withSvg.Length > without.Length);

        options.Logo = new ImageInput("logo.png", OnePixelPng);
        byte[] withPng = Valid(MailMerge.Create(SampleTable, options));
        Assert.All(PdfText.ImageCounts(withPng), count => Assert.Equal(1, count));
    }

    [Fact]
    public void A_logo_that_cannot_be_read_is_left_out()
    {
        MailMergeOptions options = Sample(MailLayout.Letter);
        options.Logo = new ImageInput("logo.png", [1, 2, 3]);

        Assert.NotNull(options.Logo.Problem);
        Assert.Equal(3, PdfText.Pages(Valid(MailMerge.Create(SampleTable, options))).Count);
    }

    [Fact]
    public void Unknown_columns_are_reported_before_anything_is_made()
    {
        MailMergeOptions options = Sample();
        options.Body = "Hello {name} {phone} {Phone} {Zip}";

        Assert.Equal(["phone", "Zip"], MailMerge.MissingColumns(SampleTable, options));
        Assert.Contains("{phone}", MailMerge.Problem(SampleTable, options), StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => MailMerge.Create(SampleTable, options));
        Assert.Throws<InvalidOperationException>(() => MailMerge.CreateZip(SampleTable, options, null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void More_rows_than_the_cap_are_refused()
    {
        string csv = "name\n" + string.Join('\n', Enumerable.Range(1, MailMerge.MaxRows + 1).Select(i => "P" + i));
        CsvTable table = CsvTable.Parse(csv);

        Assert.Contains("at most 500", MailMerge.Problem(table, new MailMergeOptions { Body = "{name}" }), StringComparison.Ordinal);
    }

    [Fact]
    public void A_table_at_the_cap_is_merged_in_order()
    {
        string csv = "name\n" + string.Join('\n', Enumerable.Range(1, MailMerge.MaxRows).Select(i => "Person" + i));
        IReadOnlyList<string> pages = PdfText.Pages(Valid(MailMerge.Create(CsvTable.Parse(csv), new MailMergeOptions { Body = "Hi {name}" })));

        Assert.Equal(500, pages.Count);
        Assert.Contains("Person1", pages[0], StringComparison.Ordinal);
        Assert.Contains("Person500", pages[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void The_zip_has_one_valid_pdf_per_row_named_from_the_column_in_row_order()
    {
        byte[] zip = MailMerge.CreateZip(SampleTable, Sample(), null, TestContext.Current.CancellationToken);

        using ZipArchive archive = new(new MemoryStream(zip), ZipArchiveMode.Read);
        Assert.Equal(["Ada Lovelace.pdf", "Hopper, Grace.pdf", "Linus T-orvalds.pdf"], archive.Entries.Select(entry => entry.FullName));
        for (int i = 0; i < archive.Entries.Count; i++)
        {
            using Stream stream = archive.Entries[i].Open();
            using MemoryStream copy = new();
            stream.CopyTo(copy);
            string text = PdfText.All(Valid(copy.ToArray()));
            Assert.Single(PdfText.Pages(copy.ToArray()));
            Assert.Contains(SampleTable.Rows[i][0], text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_zip_is_deterministic_and_reports_progress()
    {
        List<int> seen = [];
        byte[] first = MailMerge.CreateZip(SampleTable, Sample(), new Progress(seen.Add), TestContext.Current.CancellationToken);
        byte[] second = MailMerge.CreateZip(SampleTable, Sample(), null, TestContext.Current.CancellationToken);

        Assert.Equal(first, second);
        Assert.Equal([1, 2, 3], seen);
    }

    [Fact]
    public void A_cancelled_zip_stops()
    {
        using CancellationTokenSource source = new();
        source.Cancel();

        Assert.Throws<OperationCanceledException>(() => MailMerge.CreateZip(SampleTable, Sample(), null, source.Token));
    }

    [Fact]
    public void File_names_are_sanitised_unique_and_never_empty()
    {
        CsvTable table = CsvTable.Parse("id,name\n1,Ada\n2,ada\n3,ADA\n4,\n5,../../etc/passwd\n6,\"  \"\n7,CON\n8,Ada\n9,a:b*c?\n");
        IReadOnlyList<string> names = MailMerge.FileNames(table, new MailMergeOptions { FileNameColumn = "NAME" });

        Assert.Equal(["Ada.pdf", "ada-2.pdf", "ADA-3.pdf", "row-4.pdf", "etc-passwd.pdf", "row-6.pdf", "CON-.pdf", "Ada-4.pdf", "a-b-c.pdf"], names);
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Without_a_usable_column_files_are_named_by_row()
    {
        Assert.Equal(["row-1.pdf", "row-2.pdf", "row-3.pdf"], MailMerge.FileNames(SampleTable, new MailMergeOptions()));
        Assert.Equal(["row-1.pdf", "row-2.pdf", "row-3.pdf"], MailMerge.FileNames(SampleTable, new MailMergeOptions { FileNameColumn = "nope" }));
    }

    [Fact]
    public void Reserved_device_names_and_old_mac_line_ends_are_handled()
    {
        Assert.Equal("com9-", MailMerge.SanitizeFileName("com9"));
        CsvTable table = CsvTable.Parse("name,note\nAda,\"one\rtwo\"");

        string text = PdfText.All(Valid(MailMerge.Create(table, new MailMergeOptions { Body = "{note}" })));
        Assert.Contains("one", text, StringComparison.Ordinal);
        Assert.Contains("two", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_long_name_is_capped_and_sanitising_is_idempotent()
    {
        string name = MailMerge.SanitizeFileName(new string('x', 300) + "  ");

        Assert.Equal(80, name.Length);
        Assert.Equal(name, MailMerge.SanitizeFileName(name));
        Assert.Equal("a b", MailMerge.SanitizeFileName("  a \t  b. "));
    }

    [Fact]
    public void Empty_cells_render_empty_and_the_same_input_gives_the_same_bytes()
    {
        CsvTable table = CsvTable.Parse("name,note\nAda,\nBob,hi");
        MailMergeOptions options = new() { Body = "[{note}]" };

        Assert.Contains("[]", PdfText.Pages(Valid(MailMerge.Create(table, options)))[0], StringComparison.Ordinal);
        Assert.Equal(MailMerge.Create(table, options), MailMerge.Create(table, options));
    }

    private sealed class Progress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    private static readonly byte[] OnePixelPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
}
