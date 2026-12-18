using System.Globalization;
using System.Text;
using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Demo.Documents.Overlay;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using PageSize = MoretusPDF.Infrastructure.PageSize;

namespace MoretusPDF.Demo.Tests.Overlay;

public sealed class PageOverlayTests
{
    /// <summary>Three pages of three sizes: A4 portrait, A5 landscape and a square.</summary>
    private static byte[] MixedSizes() => Document.Create(container =>
    {
        (PageSize Size, string Text)[] pages = [(PageSizes.A4, "First page"), (PageSizes.A5.Landscape(), "Second page"), (new PageSize(300, 300), "Third page")];
        foreach ((PageSize size, string text) in pages)
        {
            container.Page(page =>
            {
                page.Size(size);
                page.Margin(30);
                page.DefaultTextStyle(style => style.FontFamily(DemoFonts.Roboto).FontSize(14));
                page.Content().Text(text);
            });
        }
    }).GeneratePdf();

    /// <summary>
    /// A hand-written one-page PDF whose page is turned a quarter: media box 400 x 300, crop box 300 x 250 (non-zero
    /// origin) and /Rotate 90, so a viewer shows it 250 wide and 300 high. MoretusPDF never writes /Rotate.
    /// </summary>
    private static byte[] Rotated() => OnePage("/MediaBox [0 0 400 300] /CropBox [50 20 350 270] /Rotate 90");

    private static byte[] OnePage(string boxes)
    {
        const string content = "BT /F1 18 Tf 60 240 Td (Turned) Tj ET";
        return HandWritten(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R {boxes} /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
            string.Create(CultureInfo.InvariantCulture, $"<< /Length {content.Length} >>\nstream\n{content}\nendstream"),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
    }

    /// <summary>A PDF file made of these objects (1 0 obj, 2 0 obj...), with its cross-reference table.</summary>
    private static byte[] HandWritten(params string[] objects)
    {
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

    private static void PageLabel(IContainer container, int pageNumber, int totalPages) =>
        container.AlignBottom().AlignCenter().PaddingBottom(12)
            .Text($"Page {pageNumber.ToString(CultureInfo.InvariantCulture)} of {totalPages.ToString(CultureInfo.InvariantCulture)}")
            .FontFamily(DemoFonts.Roboto).FontSize(10);

    private static IReadOnlyList<(double Width, double Height)> Sizes(byte[] pdf)
    {
        using PdfDocument document = PdfText.Open(pdf);
        return [.. document.GetPages().Select(page => (page.Width, page.Height))];
    }

    [Fact]
    public void Every_page_keeps_its_size_and_gets_the_overlay_with_its_number_and_the_total()
    {
        byte[] source = MixedSizes();
        List<(int PageNumber, int TotalPages)> calls = [];

        byte[] pdf = PageOverlay.Apply(source, (container, pageNumber, totalPages) =>
        {
            calls.Add((pageNumber, totalPages));
            PageLabel(container, pageNumber, totalPages);
        });

        PdfValidation.Validate(pdf, "page-overlay-mixed.pdf");
        Assert.Equal([(1, 3), (2, 3), (3, 3)], calls);
        IReadOnlyList<(double Width, double Height)> sizes = Sizes(pdf);
        Assert.Equal(Sizes(source).Count, sizes.Count);
        foreach (((double width, double height), (double expectedWidth, double expectedHeight)) in sizes.Zip(Sizes(source)))
        {
            Assert.Equal(expectedWidth, width, 1);
            Assert.Equal(expectedHeight, height, 1);
        }

        IReadOnlyList<string> text = PdfText.Pages(pdf);
        Assert.Contains("First page", text[0], StringComparison.Ordinal);
        Assert.Contains("Page 1 of 3", text[0], StringComparison.Ordinal);
        Assert.Contains("Second page", text[1], StringComparison.Ordinal);
        Assert.Contains("Page 3 of 3", text[2], StringComparison.Ordinal);
    }

    [Fact]
    public void A_rotated_page_comes_out_upright_at_its_displayed_size()
    {
        byte[] source = Rotated();
        Assert.Equal([new PageDimensions(250, 300)], PageOverlay.Measure(source));

        byte[] pdf = PageOverlay.Apply(source, PageLabel);

        PdfValidation.Validate(pdf, "page-overlay-rotated.pdf");
        using PdfDocument document = PdfText.Open(pdf);
        Page page = Assert.Single(document.GetPages());
        Assert.Equal(250, page.Width, 1);
        Assert.Equal(300, page.Height, 1);
        Assert.Equal(0, page.Rotation.Value);
        Assert.Contains("Turned", page.Text, StringComparison.Ordinal);
        Assert.Contains("Page 1 of 1", page.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_crop_box_larger_than_the_media_box_is_clipped_to_it()
    {
        // PdfPage draws the visible part of the page: the crop box within the media box.
        byte[] source = OnePage("/MediaBox [0 0 400 300] /CropBox [-50 -50 600 500]");
        Assert.Equal([new PageDimensions(400, 300)], PageOverlay.Measure(source));

        byte[] pdf = PageOverlay.Apply(source, PageLabel);

        PdfValidation.Validate(pdf, "page-overlay-clipped.pdf");
        Assert.Equal([(400d, 300d)], Sizes(pdf));
    }

    [Fact]
    public void A_pdf_without_pages_throws_InvalidDataException()
    {
        byte[] empty = HandWritten("<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [] /Count 0 >>");

        Assert.Throws<InvalidDataException>(() => PageOverlay.Apply(empty, PageLabel));
    }

    [Fact]
    public void The_output_is_deterministic_and_carries_the_metadata()
    {
        byte[] source = MixedSizes();
        DocumentMetadata metadata = new() { Title = "Numbered", Creator = "MoretusPDF Studio" };

        byte[] first = PageOverlay.Apply(source, PageLabel, metadata);
        byte[] second = PageOverlay.Apply(source, PageLabel, metadata);

        Assert.Equal(first, second);
        using PdfDocument document = PdfText.Open(first);
        Assert.Equal("Numbered", document.Information.Title);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a pdf at all")]
    [InlineData("%PDF-1.7\n1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n3 0 obj\n<< /Type /Page /Conte")]
    public void Bytes_that_are_not_a_readable_pdf_throw_InvalidDataException(string content)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(content);

        Assert.Throws<InvalidDataException>(() => PageOverlay.Apply(bytes, PageLabel));
    }

    [Fact]
    public void An_exception_of_the_overlay_is_not_hidden_behind_an_unreadable_pdf_error() =>
            Assert.Throws<ArgumentOutOfRangeException>(() => PageOverlay.Apply(MixedSizes(), (_, _, _) => throw new ArgumentOutOfRangeException("overlay")));
}
