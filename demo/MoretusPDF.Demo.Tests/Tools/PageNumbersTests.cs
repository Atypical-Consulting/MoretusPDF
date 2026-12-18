using System.Globalization;
using System.Text;
using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Demo.Documents.Tools;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using PageSize = MoretusPDF.Infrastructure.PageSize;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class PageNumbersTests
{
    private static byte[] Source(int pages, PageSize? size = null) => Document.Create(container =>
    {
        for (int i = 1; i <= pages; i++)
        {
            container.Page(page =>
            {
                page.Size(size ?? PageSizes.A4);
                page.Margin(40);
                page.DefaultTextStyle(style => style.FontFamily(DemoFonts.Roboto).FontSize(14));
                page.Content().Text("Body");
            });
        }
    }).GeneratePdf();

    /// <summary>A one-page PDF turned a quarter by /Rotate: media box 400 x 300, displayed 300 wide and 400 high.</summary>
    private static byte[] Rotated()
    {
        const string content = "BT /F1 18 Tf 60 240 Td (Turned) Tj ET";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 300] /Rotate 90 /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
            string.Create(CultureInfo.InvariantCulture, $"<< /Length {content.Length} >>\nstream\n{content}\nendstream"),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        ];
        StringBuilder pdf = new("%PDF-1.7\n");
        List<int> offsets = [];
        for (int i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        int xref = pdf.Length;
        pdf.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets)
        {
            pdf.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        }

        pdf.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private static IReadOnlyList<(double Width, double Height)> Sizes(byte[] pdf)
    {
        using PdfDocument document = PdfText.Open(pdf);
        return [.. document.GetPages().Select(page => (page.Width, page.Height))];
    }

    /// <summary>The words of a page other than the source's own "Body" and "Turned".</summary>
    private static List<Word> Stamps(byte[] pdf, int pageNumber)
    {
        using PdfDocument document = PdfText.Open(pdf);
        return [.. document.GetPage(pageNumber).GetWords().Where(word => word.Text is not ("Body" or "Turned"))];
    }

    private static string StampText(byte[] pdf, int pageNumber) => string.Join(" ", Stamps(pdf, pageNumber).Select(word => word.Text));

    [Fact]
    public void The_default_format_numbers_every_page_with_the_total()
    {
        byte[] pdf = PageNumbers.Create(Source(5), new PageNumbersOptions());

        PdfValidation.Validate(pdf, "page-numbers-default.pdf");
        for (int page = 1; page <= 5; page++)
        {
            Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"Page {page} of 5"), StampText(pdf, page));
        }

        Assert.Equal(Sizes(Source(5)), Sizes(pdf));
        Assert.All(PdfText.Pages(pdf), text => Assert.Contains("Body", text, StringComparison.Ordinal));
    }

    [Fact]
    public void A_start_number_offsets_the_numbers_and_the_total()
    {
        byte[] pdf = PageNumbers.Create(Source(3), new PageNumbersOptions { StartNumber = 10 });

        Assert.Equal(["Page 10 of 12", "Page 11 of 12", "Page 12 of 12"], Enumerable.Range(1, 3).Select(page => StampText(pdf, page)));
    }

    [Fact]
    public void Skipping_the_first_page_leaves_it_bare_and_the_second_shows_the_start_number()
    {
        byte[] pdf = PageNumbers.Create(
            Source(4),
            new PageNumbersOptions { Format = "{n}", StartNumber = 7, SkipFirstPage = true, HeaderText = "Top", FooterText = "Bottom" });

        PdfValidation.Validate(pdf, "page-numbers-skip-first.pdf");
        Assert.Equal(string.Empty, StampText(pdf, 1));
        Assert.Equal(["Top 7 Bottom", "Top 8 Bottom", "Top 9 Bottom"], Enumerable.Range(2, 3).Select(page => StampText(pdf, page).Replace("  ", " ", StringComparison.Ordinal)));
        Assert.Equal(4, PdfText.Pages(pdf).Count);
    }

    [Fact]
    public void A_custom_format_uses_both_tokens_and_leaves_other_braces_alone()
    {
        byte[] pdf = PageNumbers.Create(Source(2), new PageNumbersOptions { Format = "{n}/{total} {x}" });

        Assert.Equal("1/2 {x}", StampText(pdf, 1));
        Assert.Equal("2/2 {x}", StampText(pdf, 2));
    }

    [Fact]
    public void A_blank_format_falls_back_to_the_number_alone()
    {
        byte[] pdf = PageNumbers.Create(Source(2), new PageNumbersOptions { Format = "  " });

        Assert.Equal("2", StampText(pdf, 2));
    }

    [Theory]
    [InlineData(PageNumberPosition.TopLeft, true, 0)]
    [InlineData(PageNumberPosition.TopCenter, true, 1)]
    [InlineData(PageNumberPosition.TopRight, true, 2)]
    [InlineData(PageNumberPosition.BottomLeft, false, 0)]
    [InlineData(PageNumberPosition.BottomCenter, false, 1)]
    [InlineData(PageNumberPosition.BottomRight, false, 2)]
    public void Each_position_places_the_number_at_its_edge_inside_the_margins(PageNumberPosition position, bool top, int column)
    {
        PageSize[] sizes = [PageSizes.A4, PageSizes.A4.Landscape(), new PageSize(300, 200)];
        foreach (PageSize size in sizes)
        {
            byte[] pdf = PageNumbers.Create(Source(1, size), new PageNumbersOptions { Format = "{n}", Position = position, FontSize = 12 });

            PdfValidation.Validate(pdf, $"page-numbers-{position}-{size.Width:0}.pdf");
            Word word = Assert.Single(Stamps(pdf, 1));
            AssertInsideMargins(word, size.Width, size.Height, top, column);
        }
    }

    [Theory]
    [InlineData(PageNumberPosition.TopLeft, true, 0)]
    [InlineData(PageNumberPosition.TopCenter, true, 1)]
    [InlineData(PageNumberPosition.TopRight, true, 2)]
    [InlineData(PageNumberPosition.BottomLeft, false, 0)]
    [InlineData(PageNumberPosition.BottomCenter, false, 1)]
    [InlineData(PageNumberPosition.BottomRight, false, 2)]
    public void A_rotated_page_is_stamped_at_its_displayed_size(PageNumberPosition position, bool top, int column)
    {
        byte[] pdf = PageNumbers.Create(Rotated(), new PageNumbersOptions { Format = "{n}", Position = position, FontSize = 12 });

        PdfValidation.Validate(pdf, $"page-numbers-rotated-{position}.pdf");
        (double width, double height) = Assert.Single(Sizes(pdf));
        Assert.Equal(300, width, 1);
        Assert.Equal(400, height, 1);
        AssertInsideMargins(Assert.Single(Stamps(pdf, 1), word => word.Text == "1"), width, height, top, column);
    }

    private static void AssertInsideMargins(Word word, double width, double height, bool top, int column)
    {
        const double margin = PageNumbers.EdgeMargin - 1;
        UglyToad.PdfPig.Core.PdfRectangle box = word.BoundingBox;
        Assert.True(box.Left >= margin && box.Right <= width - margin, $"{word.Text} spans {box.Left}-{box.Right} of {width}");
        Assert.True(box.Bottom >= margin && box.Top <= height - margin, $"{word.Text} spans {box.Bottom}-{box.Top} of {height}");
        Assert.Equal(top, box.Bottom > height / 2);
        double centre = (box.Left + box.Right) / 2;
        Assert.Equal(column, centre < width / 3 ? 0 : centre > width * 2 / 3 ? 2 : 1);
    }

    [Fact]
    public void The_header_and_footer_are_drawn_on_every_page_and_do_not_overlap_the_number()
    {
        byte[] pdf = PageNumbers.Create(
            Source(3),
            new PageNumbersOptions { Format = "{n}", Position = PageNumberPosition.TopCenter, HeaderText = "Confidential", FooterText = "Acme Ltd" });

        PdfValidation.Validate(pdf, "page-numbers-header-footer.pdf");
        for (int page = 1; page <= 3; page++)
        {
            List<Word> words = Stamps(pdf, page);
            Word header = Assert.Single(words, word => word.Text == "Confidential");
            Word number = Assert.Single(words, word => word.Text == page.ToString(CultureInfo.InvariantCulture));
            Assert.Single(words, word => word.Text == "Acme");
            Assert.True(header.BoundingBox.Bottom >= number.BoundingBox.Top - 0.5, "the number sits below the header");
        }
    }

    [Fact]
    public void The_output_is_deterministic()
    {
        PageNumbersOptions options = new() { HeaderText = "Header", FooterText = "Footer", StartNumber = 3 };

        Assert.Equal(PageNumbers.Create(Source(3), options), PageNumbers.Create(Source(3), options));
    }

    [Theory]
    [InlineData(5.9f, 1)]
    [InlineData(48.1f, 1)]
    [InlineData(float.NaN, 1)]
    [InlineData(10f, -1)]
    [InlineData(10f, 1_000_001)]
    public void Out_of_range_sizes_and_start_numbers_are_refused(float fontSize, int start) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PageNumbers.Create(Source(1), new PageNumbersOptions { FontSize = fontSize, StartNumber = start }));

    [Fact]
    public void A_text_over_the_limit_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PageNumbers.Create(Source(1), new PageNumbersOptions { HeaderText = new string('x', 201) }));

    [Fact]
    public void Bytes_that_are_not_a_pdf_throw_InvalidDataException() =>
        Assert.Throws<InvalidDataException>(() => PageNumbers.Create(Encoding.ASCII.GetBytes("not a pdf"), new PageNumbersOptions()));

    [Fact]
    public void The_source_shown_follows_the_options()
    {
        string code = PageNumbers.Source(new PageNumbersOptions
        {
            Format = "Page {n} of \"{total}\"",
            Position = PageNumberPosition.TopRight,
            StartNumber = 5,
            SkipFirstPage = true,
            FontSize = 9,
            HeaderText = "Draft",
        });

        Assert.Contains("FontSize(9)", code, StringComparison.Ordinal);
        Assert.Contains("AlignTop", code, StringComparison.Ordinal);
        Assert.Contains("AlignRight", code, StringComparison.Ordinal);
        Assert.Contains("pageNumber == 1", code, StringComparison.Ordinal);
        Assert.Contains("$\"Page {pageNumber + 3} of \\\"{sizes.Length + 3}\\\"\"", code, StringComparison.Ordinal);
        Assert.Contains("\"Draft\"", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Footer", code, StringComparison.Ordinal);
    }

    [Fact]
    public void The_sample_is_a_valid_unnumbered_pdf_of_the_announced_length()
    {
        byte[] pdf = PageNumbersSample.Create();

        PdfValidation.Validate(pdf, "page-numbers-sample.pdf");
        Assert.Equal(PageNumbersSample.PageCount, PdfText.Pages(pdf).Count);
        Assert.DoesNotContain("Page ", PdfText.All(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void The_source_shown_stacks_the_number_with_the_header_like_Create_does()
    {
        string code = PageNumbers.Source(new PageNumbersOptions { Format = "{{n}} of {total}", Position = PageNumberPosition.TopCenter, HeaderText = "Draft" });

        Assert.Contains("FontFamily(\"Roboto\")", code, StringComparison.Ordinal);
        Assert.Contains("$\"{{{pageNumber}}} of {sizes.Length}\"", code, StringComparison.Ordinal);
        int header = code.IndexOf("\"Draft\"", StringComparison.Ordinal);
        int number = code.IndexOf("$\"{{", StringComparison.Ordinal);
        Assert.InRange(header, 0, number - 1);
        Assert.Equal(1, code.Split("layers.Layer().AlignTop()").Length - 1);
        Assert.DoesNotContain("AlignBottom", code, StringComparison.Ordinal);
    }

    [Fact]
    public void The_source_shown_stacks_the_number_with_the_footer_at_the_bottom()
    {
        string code = PageNumbers.Source(new PageNumbersOptions { Position = PageNumberPosition.BottomRight, FooterText = "Acme" });

        Assert.Contains("layers.Layer().AlignBottom()", code, StringComparison.Ordinal);
        Assert.DoesNotContain("AlignTop", code, StringComparison.Ordinal);
        Assert.InRange(code.IndexOf("AlignRight", StringComparison.Ordinal), 0, code.IndexOf("\"Acme\"", StringComparison.Ordinal) - 1);
    }
}
