using System.Globalization;
using MoretusPDF.Demo.Documents.Tools;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class CsvToPdfTests
{
    private static string Big(int rows) =>
        "Item,Qty,Price\n" + string.Join('\n', Enumerable.Range(1, rows).Select(i => string.Create(CultureInfo.InvariantCulture, $"Row number {i},{i},{i}.50")));

    private static byte[] Create(string csv, CsvToPdfOptions? options = null, bool hasHeader = true)
    {
        byte[] pdf = CsvToPdf.Create(CsvTable.Parse(csv, hasHeader: hasHeader), options ?? new CsvToPdfOptions());
        PdfValidation.Validate(pdf, $"csv-to-pdf-{Guid.NewGuid():N}");
        return pdf;
    }

    [Fact]
    public void A_300_row_table_breaks_across_pages_and_repeats_its_header()
    {
        IReadOnlyList<string> pages = PdfText.Pages(Create(Big(300)));

        Assert.True(pages.Count > 1);
        Assert.All(pages, page => Assert.Contains("Item", page, StringComparison.Ordinal));
        Assert.Contains("Row number 1", pages[0], StringComparison.Ordinal);
        Assert.Contains("Row number 300", pages[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_header_row_none_is_drawn()
    {
        string text = PdfText.All(Create("alpha,1\nbeta,2", hasHeader: false));

        Assert.DoesNotContain("Column 1", text, StringComparison.Ordinal);
        Assert.Contains("alpha", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Numeric_columns_are_right_aligned_and_text_columns_left_aligned()
    {
        byte[] pdf = Create("Name,Amount\nAnn,5\nBob,1234.50");

        using PdfDocument document = PdfText.Open(pdf);
        Page page = document.GetPage(1);
        Word[] words = [.. page.GetWords()];
        double RightEdge(string text) => words.Single(word => word.Text == text).BoundingBox.Right;
        double LeftEdge(string text) => words.Single(word => word.Text == text).BoundingBox.Left;

        Assert.Equal(RightEdge("5"), RightEdge("1234.50"), 0.5);
        Assert.Equal(LeftEdge("Ann"), LeftEdge("Bob"), 0.5);
        Assert.Equal(RightEdge("Amount"), RightEdge("1234.50"), 0.5);
        Assert.Equal(LeftEdge("Name"), LeftEdge("Ann"), 0.5);
    }

    [Fact]
    public void The_title_and_page_numbers_are_drawn_and_can_be_left_out()
    {
        byte[] with = Create(Big(300), new CsvToPdfOptions { Title = "Sales 2026" });
        byte[] without = Create(Big(300), new CsvToPdfOptions { PageNumbers = false });

        IReadOnlyList<string> pages = PdfText.Pages(with);
        Assert.Contains("Sales 2026", pages[0], StringComparison.Ordinal);
        Assert.Contains($"Page 1 of {pages.Count}", pages[0], StringComparison.Ordinal);
        Assert.Contains($"Page {pages.Count} of {pages.Count}", pages[^1], StringComparison.Ordinal);
        Assert.DoesNotContain("Sales 2026", PdfText.Pages(without)[0], StringComparison.Ordinal);
        Assert.DoesNotContain("Page 1 of", PdfText.All(without), StringComparison.Ordinal);
    }

    [Fact]
    public void Landscape_turns_the_page()
    {
        using PdfDocument portrait = PdfText.Open(Create(Big(5)));
        using PdfDocument landscape = PdfText.Open(Create(Big(5), new CsvToPdfOptions { Landscape = true }));

        Assert.True(portrait.GetPage(1).Height > portrait.GetPage(1).Width);
        Assert.True(landscape.GetPage(1).Width > landscape.GetPage(1).Height);
    }

    [Fact]
    public void Zebra_rows_change_the_drawing_but_not_the_text()
    {
        byte[] zebra = Create(Big(20), new CsvToPdfOptions { ZebraRows = true });
        byte[] plain = Create(Big(20), new CsvToPdfOptions { ZebraRows = false });

        Assert.NotEqual(zebra, plain);
        Assert.Equal(PdfText.All(plain), PdfText.All(zebra));
    }

    [Fact]
    public void A_header_only_table_and_a_one_cell_table_make_a_valid_pdf()
    {
        Assert.Contains("Item", PdfText.All(Create("Item,Qty")), StringComparison.Ordinal);
        Assert.Contains("solo", PdfText.All(Create("solo", hasHeader: false)), StringComparison.Ordinal);
    }

    [Fact]
    public void Quoted_cells_with_line_breaks_and_non_latin_text_survive()
    {
        string text = PdfText.All(Create("Name,Note\n\"Zoë\",\"first line\nsecond line\"\nÉmile,œuvre"));

        Assert.Contains("Zoë", text, StringComparison.Ordinal);
        Assert.Contains("second line", text, StringComparison.Ordinal);
        Assert.Contains("œuvre", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_input_gives_the_same_bytes() =>
        Assert.Equal(Create(Big(40)), Create(Big(40)));

    [Fact]
    public void Column_widths_follow_the_content_within_caps()
    {
        CsvTable table = CsvTable.Parse("a,b,c\nx,a much longer value here,\"" + new string('z', 200) + "\"");

        IReadOnlyList<int> weights = CsvToPdf.ColumnWeights(table);

        Assert.Equal([4, 24, 40], weights);
    }

    [Fact]
    public void A_wide_table_suggests_landscape_and_a_narrow_one_does_not()
    {
        Assert.False(CsvToPdf.SuggestLandscape(CsvTable.Parse("a,b,c\n1,2,3")));
        Assert.True(CsvToPdf.SuggestLandscape(CsvTable.Parse(string.Join(',', Enumerable.Range(1, 12).Select(i => $"column number {i}")))));
    }

    [Fact]
    public void Options_out_of_range_are_refused()
    {
        CsvTable table = CsvTable.Parse("a\n1");

        Assert.Throws<ArgumentOutOfRangeException>(() => CsvToPdf.Create(table, new CsvToPdfOptions { FontSize = 1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => CsvToPdf.Create(table, new CsvToPdfOptions { Title = new string('t', CsvToPdfOptions.MaxTitleLength + 1) }));
    }
}

public sealed class CsvToPdfCodeAndSamplesTests
{
    [Fact]
    public void The_sales_sample_parses_and_breaks_across_pages()
    {
        CsvTable table = CsvTable.Parse(CsvSamples.Sales());

        Assert.Equal(';', table.Delimiter);
        Assert.Equal(7, table.ColumnCount);
        Assert.Equal(120, table.Rows.Count);
        Assert.Equal("Gift; wrap, please", table.Rows[2][6]);
        Assert.Equal("Said \"urgent\"\nship today", table.Rows[6][6]);
        Assert.True(table.IsNumericColumn(3));
        Assert.True(table.IsNumericColumn(5));
        Assert.False(table.IsNumericColumn(1));

        byte[] pdf = CsvToPdf.Create(table, new CsvToPdfOptions());
        PdfValidation.Validate(pdf, "csv-sales-sample");
        Assert.True(PdfText.Pages(pdf).Count > 1);
    }

    [Fact]
    public void The_code_follows_the_settings()
    {
        CsvTable table = CsvTable.Parse("Name,Qty\nAnn \"A\",5\nBob,7\nCy,1\nDee,2\nEd,3\nFay,4\nGus,5");

        string plain = CsvToPdfCode.Build(table, new CsvToPdfOptions { ZebraRows = false, PageNumbers = false });
        string full = CsvToPdfCode.Build(table, new CsvToPdfOptions { Title = "Q\"1", Landscape = true });

        Assert.Contains("[\"Ann \\\"A\\\"\", \"5\"]", full, StringComparison.Ordinal);
        Assert.Contains("// ... 2 more rows", full, StringComparison.Ordinal);
        Assert.Contains("bool[] rightAligned = [false, true];", full, StringComparison.Ordinal);
        Assert.Contains("PageSizes.A4.Landscape()", full, StringComparison.Ordinal);
        Assert.Contains("Text(\"Q\\\"1\")", full, StringComparison.Ordinal);
        Assert.Contains("grid.Header", full, StringComparison.Ordinal);
        Assert.Contains("TotalPages", full, StringComparison.Ordinal);
        Assert.DoesNotContain("TotalPages", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("r % 2", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("grid.Header", CsvToPdfCode.Build(CsvTable.Parse("a,b", hasHeader: false), new CsvToPdfOptions()), StringComparison.Ordinal);
    }
}
