using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Demo.Documents.Tools;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using PageSize = MoretusPDF.Infrastructure.PageSize;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class PageLayoutTests
{
    /// <summary>A PDF whose page n says "Pn" in large type; the sizes cycle through the given ones.</summary>
    private static byte[] Source(int pages, params PageSize[] sizes) => Document.Create(container =>
    {
        for (int i = 1; i <= pages; i++)
        {
            int number = i;
            container.Page(page =>
            {
                page.Size(sizes.Length == 0 ? PageSizes.A4 : sizes[(number - 1) % sizes.Length]);
                page.Margin(20);
                page.DefaultTextStyle(style => style.FontFamily(DemoFonts.Roboto).FontSize(48));
                page.Content().Text($"P{number}");
            });
        }
    }).GeneratePdf();

    private static PageLayoutOptions NUp(int perSheet, ReadingOrder order = ReadingOrder.RowFirst, bool borders = false, float gap = PageLayout.DefaultGap) =>
        new() { Mode = LayoutMode.NUp, PagesPerSheet = perSheet, Order = order, Borders = borders, Gap = gap };

    /// <summary>The "Pn" markers of a page with the middle of their box, in reading order of the page (top to bottom, left to right).</summary>
    private static IReadOnlyList<(string Text, double X, double Y)> Markers(Page page) =>
    [
        .. page.GetWords()
            .Where(word => word.Text.Length > 1 && word.Text[0] == 'P' && char.IsDigit(word.Text[1]))
            .Select(word => (word.Text, X: word.BoundingBox.Centroid.X, Y: word.BoundingBox.Centroid.Y))
            .OrderByDescending(marker => Math.Round(marker.Y / 10))
            .ThenBy(marker => marker.X),
    ];

    private static IReadOnlyList<string> Order(Page page) => [.. Markers(page).Select(marker => marker.Text)];

    private static IReadOnlyList<Page> Pages(byte[] pdf, out PdfDocument document)
    {
        document = PdfText.Open(pdf);
        return [.. document.GetPages()];
    }

    [Theory]
    [InlineData(2, 1, true)]
    [InlineData(4, 1, false)]
    [InlineData(6, 2, true)]
    [InlineData(9, 2, false)]
    public void N_up_makes_ceil_n_over_k_sheets_of_the_right_orientation(int perSheet, int sheets, bool landscape)
    {
        byte[] pdf = PageLayout.Create(Source(perSheet == 2 ? 2 : perSheet == 4 ? 3 : perSheet == 6 ? 7 : 10), NUp(perSheet));

        PdfValidation.Validate(pdf, $"page-layout-{perSheet}-up");
        IReadOnlyList<Page> pages = Pages(pdf, out PdfDocument document);
        using (document)
        {
            Assert.Equal(sheets, pages.Count);
            Assert.All(pages, page => Assert.Equal(landscape, page.Width > page.Height));
            Assert.All(pages, page => Assert.Equal(595.28, Math.Min(page.Width, page.Height), 0.5));
        }
    }

    [Fact]
    public void Four_up_row_first_places_each_page_inside_its_own_cell()
    {
        byte[] pdf = PageLayout.Create(Source(4), NUp(4));

        PdfValidation.Validate(pdf, "page-layout-4up-row");
        IReadOnlyList<Page> pages = Pages(pdf, out PdfDocument document);
        using (document)
        {
            Page sheet = Assert.Single(pages);
            Assert.Equal(["P1", "P2", "P3", "P4"], Order(sheet));
            IReadOnlyList<(string Text, double X, double Y)> markers = Markers(sheet);
            double middleX = sheet.Width / 2;
            double middleY = sheet.Height / 2;
            Assert.True(markers[0].X < middleX && markers[0].Y > middleY, "P1 is top left");
            Assert.True(markers[1].X > middleX && markers[1].Y > middleY, "P2 is top right");
            Assert.True(markers[2].X < middleX && markers[2].Y < middleY, "P3 is bottom left");
            Assert.True(markers[3].X > middleX && markers[3].Y < middleY, "P4 is bottom right");
        }
    }

    [Fact]
    public void Six_up_column_first_reads_down_each_column()
    {
        byte[] pdf = PageLayout.Create(Source(6), NUp(6, ReadingOrder.ColumnFirst));

        PdfValidation.Validate(pdf, "page-layout-6up-column");
        IReadOnlyList<Page> pages = Pages(pdf, out PdfDocument document);
        using (document)
        {
            // The markers come back row by row: 1 3 5 above 2 4 6.
            Assert.Equal(["P1", "P3", "P5", "P2", "P4", "P6"], Order(Assert.Single(pages)));
        }
    }

    [Fact]
    public void Nine_up_keeps_every_page_inside_the_sheet_and_the_last_sheet_holds_the_rest()
    {
        byte[] pdf = PageLayout.Create(Source(10), NUp(9));

        PdfValidation.Validate(pdf, "page-layout-9up");
        IReadOnlyList<Page> pages = Pages(pdf, out PdfDocument document);
        using (document)
        {
            Assert.Equal(["P1", "P2", "P3", "P4", "P5", "P6", "P7", "P8", "P9"], Order(pages[0]));
            Assert.Equal(["P10"], Order(pages[1]));
            Assert.All(Markers(pages[0]), marker => Assert.True(marker.X > 0 && marker.X < pages[0].Width && marker.Y > 0 && marker.Y < pages[0].Height));
        }
    }

    [Fact]
    public void Borders_and_gap_change_the_output()
    {
        byte[] source = Source(4);

        byte[] plain = PageLayout.Create(source, NUp(4));
        byte[] bordered = PageLayout.Create(source, NUp(4, borders: true));
        byte[] wide = PageLayout.Create(source, NUp(4, gap: 40));

        PdfValidation.Validate(bordered, "page-layout-bordered");
        PdfValidation.Validate(wide, "page-layout-wide-gap");
        Assert.NotEqual(plain, bordered);
        Assert.NotEqual(plain, wide);
        // The gap moves the right-hand cells: P2 sits further right with a wider gap.
        using PdfDocument plainDocument = PdfText.Open(plain);
        using PdfDocument wideDocument = PdfText.Open(wide);
        double Gapless(PdfDocument document) => Markers(document.GetPage(1))[1].X - Markers(document.GetPage(1))[0].X;
        Assert.True(Gapless(wideDocument) > Gapless(plainDocument), "a wider gap pushes the second column away from the first");
    }

    [Fact]
    public void Booklet_of_five_pages_has_eight_slots_in_imposition_order_with_three_blanks()
    {
        byte[] pdf = PageLayout.Create(Source(5), new PageLayoutOptions { Mode = LayoutMode.Booklet });

        PdfValidation.Validate(pdf, "page-layout-booklet-5");
        IReadOnlyList<Page> pages = Pages(pdf, out PdfDocument document);
        using (document)
        {
            // 8 slots, 4 sides: [blank 1] [2 blank] [blank 3] [4 5], read left to right.
            Assert.Equal(4, pages.Count);
            Assert.Equal([["P1"], ["P2"], ["P3"], ["P4", "P5"]], pages.Select(page => (IReadOnlyList<string>)[.. Order(page)]));
            Assert.All(pages, page => Assert.True(page.Width > page.Height, "booklet sides are landscape"));
            // A single page of a pair sits on its own half: P1 is on the right, P2 on the left.
            Assert.True(Markers(pages[0])[0].X > pages[0].Width / 2);
            Assert.True(Markers(pages[1])[0].X < pages[1].Width / 2);
        }
    }

    [Theory]
    [InlineData(4, 2)]
    [InlineData(8, 4)]
    [InlineData(12, 6)]
    public void Booklet_sides_follow_the_formula(int pageCount, int sides)
    {
        byte[] pdf = PageLayout.Create(Source(pageCount), new PageLayoutOptions { Mode = LayoutMode.Booklet });

        PdfValidation.Validate(pdf, $"page-layout-booklet-{pageCount}");
        IReadOnlyList<Page> pages = Pages(pdf, out PdfDocument document);
        using (document)
        {
            Assert.Equal(sides, pages.Count);
            IReadOnlyList<string> text = [.. pages.SelectMany(Order)];
            IReadOnlyList<string> expected = [.. Imposition.Booklet(pageCount).Select(slot => $"P{slot}")];
            Assert.Equal(expected, text);
        }
    }

    [Fact]
    public void Fit_resizes_every_page_to_the_paper_keeping_the_aspect_ratio_landscape_included()
    {
        // A5 portrait, a wide landscape page and a square one.
        byte[] source = Source(3, PageSizes.A5, new PageSize(600, 300), new PageSize(300, 300));

        byte[] pdf = PageLayout.Create(source, new PageLayoutOptions { Mode = LayoutMode.Fit, Paper = PaperFormat.Letter });

        PdfValidation.Validate(pdf, "page-layout-fit");
        IReadOnlyList<Page> pages = Pages(pdf, out PdfDocument document);
        using (document)
        {
            Assert.Equal(3, pages.Count);
            Assert.Equal((612d, 792d), (Math.Round(pages[0].Width), Math.Round(pages[0].Height)));
            Assert.Equal((792d, 612d), (Math.Round(pages[1].Width), Math.Round(pages[1].Height)));
            Assert.Equal((612d, 792d), (Math.Round(pages[2].Width), Math.Round(pages[2].Height)));
            // The A5 page grows to the paper's width and is centred on the sheet.
            Marker(pages[0], "P1", out double x, out double y);
            Assert.InRange(x, 0, 612 / 2d);
            Assert.InRange(y, 792 / 2d, 792);
            // The square page is centred, so its marker (top left of the square) sits in the upper half.
            Marker(pages[2], "P3", out _, out double squareY);
            Assert.InRange(squareY, 792 / 2d, 792);
            Assert.Equal(["P2"], Order(pages[1]));
        }
    }

    private static void Marker(Page page, string text, out double x, out double y)
    {
        (string _, double markerX, double markerY) = Markers(page).Single(marker => marker.Text == text);
        x = markerX;
        y = markerY;
    }

    [Fact]
    public void Fit_to_A4_makes_portrait_pages_A4()
    {
        byte[] pdf = PageLayout.Create(Source(1, PageSizes.A5), new PageLayoutOptions { Mode = LayoutMode.Fit });

        PdfValidation.Validate(pdf, "page-layout-fit-a4");
        using PdfDocument document = PdfText.Open(pdf);
        Page page = document.GetPage(1);
        Assert.Equal(595.28, page.Width, 0.5);
        Assert.Equal(841.89, page.Height, 0.5);
    }

    [Fact]
    public void Letter_paper_is_used_for_n_up()
    {
        byte[] pdf = PageLayout.Create(Source(2), new PageLayoutOptions { Mode = LayoutMode.NUp, PagesPerSheet = 2, Paper = PaperFormat.Letter });

        PdfValidation.Validate(pdf, "page-layout-letter");
        using PdfDocument document = PdfText.Open(pdf);
        Assert.Equal((792d, 612d), (Math.Round(document.GetPage(1).Width), Math.Round(document.GetPage(1).Height)));
    }

    [Fact]
    public void A_rotated_source_page_is_laid_out_upright()
    {
        // 400 x 300 media box turned a quarter: 300 wide and 400 high as a viewer shows it.
        byte[] pdf = PageLayout.Create(RotatedSource(), new PageLayoutOptions { Mode = LayoutMode.Fit });

        PdfValidation.Validate(pdf, "page-layout-rotated");
        using PdfDocument document = PdfText.Open(pdf);
        Page page = document.GetPage(1);
        Assert.True(page.Height > page.Width, "the rotated page is portrait");
        Assert.Contains("Turned", page.Text, StringComparison.Ordinal);
    }

    private static byte[] RotatedSource()
    {
        const string content = "BT /F1 18 Tf 60 240 Td (Turned) Tj ET";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 300] /Rotate 90 /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        ];
        System.Text.StringBuilder pdf = new("%PDF-1.7\n");
        List<int> offsets = [];
        for (int i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(System.Globalization.CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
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
    public void The_output_is_deterministic()
    {
        byte[] source = Source(5);

        Assert.Equal(PageLayout.Create(source, NUp(4, borders: true)), PageLayout.Create(source, NUp(4, borders: true)));
    }

    [Fact]
    public void Too_many_pages_unreadable_bytes_and_bad_options_are_refused()
    {
        Assert.Throws<InvalidDataException>(() => PageLayout.Create(Source(PageLayout.MaxPages + 1), NUp(4)));
        Assert.Throws<InvalidDataException>(() => PageLayout.Create([1, 2, 3], NUp(4)));
        Assert.Throws<ArgumentOutOfRangeException>(() => PageLayout.Create(Source(1), NUp(3)));
        Assert.Throws<ArgumentOutOfRangeException>(() => PageLayout.Create(Source(1), NUp(4, gap: -1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => PageLayout.Create(Source(1), NUp(4, gap: 500)));
        Assert.Throws<ArgumentOutOfRangeException>(() => PageLayout.Create(Source(1), NUp(4, gap: float.NaN)));
    }

    [Fact]
    public void The_sample_is_a_five_page_pdf_and_the_code_shown_follows_the_settings()
    {
        byte[] sample = PageLayoutSamples.Create();

        PdfValidation.Validate(sample, "page-layout-sample");
        Assert.Equal(PageLayoutSamples.PageCount, PdfText.Pages(sample).Count);
        string fourUp = PageLayoutCode.For(new PageLayoutOptions { PagesPerSheet = 4 });
        string sixUp = PageLayoutCode.For(new PageLayoutOptions { PagesPerSheet = 6, Order = ReadingOrder.ColumnFirst, Borders = true, Paper = PaperFormat.Letter });
        Assert.Contains("columns = 2, rows = 2", fourUp, StringComparison.Ordinal);
        Assert.Contains("columns = 3, rows = 2", sixUp, StringComparison.Ordinal);
        Assert.Contains("PageSizes.Letter", sixUp, StringComparison.Ordinal);
        Assert.Contains("Border(", sixUp, StringComparison.Ordinal);
        Assert.DoesNotContain("Border(", fourUp, StringComparison.Ordinal);
        Assert.Contains("padded", PageLayoutCode.For(new PageLayoutOptions { Mode = LayoutMode.Booklet }), StringComparison.Ordinal);
        Assert.Contains("PageOverlay.Measure", PageLayoutCode.For(new PageLayoutOptions { Mode = LayoutMode.Fit }), StringComparison.Ordinal);
    }
}
