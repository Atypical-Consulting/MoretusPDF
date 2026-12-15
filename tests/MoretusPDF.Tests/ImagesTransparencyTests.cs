using System.Text;
using System.Text.RegularExpressions;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

public sealed partial class ImagesTransparencyTests
{
    [Fact]
    public void Partial_alpha_on_fills_borders_lines_and_text_uses_ExtGState_opacity()
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(300, 300);
            page.Margin(10);
            page.Content().Column(column =>
            {
                column.Item().Height(40).Background("#80FF0000");
                column.Item().Height(40).Border(4).BorderColor("#400000FF").Background("#FFFFFF00");
                column.Item().LineHorizontal(3).LineColor("#C000FF00");
                column.Item().Text("Semi").FontColor("#80008000").Bold();
                column.Item().Text("Opaque").FontColor("#000000");
            });
        })).GeneratePdf();
        Assets.Save("images-transparency.pdf", pdf);
        string content = RawPdf.Content(pdf);
        string file = Encoding.Latin1.GetString(pdf);

        Assert.Contains("q /Ga80 gs 1 0 0 rg ", content, StringComparison.Ordinal);
        Assert.Contains("q /Ga40 gs 0 0 1 rg ", content, StringComparison.Ordinal);
        Assert.Contains("q /GaC0 gs 0 1 0 rg ", content, StringComparison.Ordinal);
        Assert.Matches(@"q /Ga80 gs BT /F\d+ [\d.]+ Tf 0 0.502 0 rg ", content);
        Assert.Matches(@"(?<!gs )BT /F\d+ [\d.]+ Tf 0 0 0 rg ", content);
        Assert.Contains("1 1 0 rg ", content, StringComparison.Ordinal);
        Assert.DoesNotContain("q /GaFF", content, StringComparison.Ordinal);

        // Every q has its Q on the same line: no leaked graphics state.
        foreach (string line in content.Split('\n').Where(l => l.StartsWith("q /Ga", StringComparison.Ordinal)))
        {
            Assert.EndsWith(" Q", line, StringComparison.Ordinal);
        }

        // Sorted by alpha, one entry per alpha value, with fill and stroke opacity.
        Assert.Contains(
            "/ExtGState << /Ga40 << /Type /ExtGState /ca 0.251 /CA 0.251 >> /Ga80 << /Type /ExtGState /ca 0.502 /CA 0.502 >> /GaC0 << /Type /ExtGState /ca 0.7529 /CA 0.7529 >> >>",
            file,
            StringComparison.Ordinal);

        // Translucent text is still real, extractable text in the right colour.
        Letter[] letters = [.. Pdf.Letters(pdf)];
        Assert.Equal("SemiOpaque", string.Concat(letters.Select(l => l.Value)));
    }

    [Fact]
    public void Alpha_zero_paints_nothing_and_opaque_documents_have_no_ExtGState()
    {
        byte[] invisible = Document.Create(container => container.Page(page =>
        {
            page.Content().Column(column =>
            {
                column.Item().Height(40).Background("#00FF0000");
                column.Item().Border(2).BorderColor("#000000FF").Height(20);
                column.Item().LineHorizontal(3).LineColor("#0000FF00");
                column.Item().Text("ghost").FontColor("#00000000");
            });
        })).GeneratePdf();
        string content = RawPdf.Content(invisible);
        Assert.DoesNotContain(" rg", content, StringComparison.Ordinal);
        Assert.DoesNotContain("ExtGState", Encoding.Latin1.GetString(invisible), StringComparison.Ordinal);
        Assert.Empty(Pdf.Letters(invisible));

        byte[] opaque = Document.Create(container => container.Page(page =>
            page.Content().Background(Colors.Blue.Darken2).Border(1).Text("plain"))).GeneratePdf();
        Assert.DoesNotContain("ExtGState", Encoding.Latin1.GetString(opaque), StringComparison.Ordinal);
        Assert.DoesNotContain(" gs ", RawPdf.Content(opaque), StringComparison.Ordinal);
    }

    [Fact]
    public void ExtGState_names_and_order_do_not_depend_on_drawing_order()
    {
        static byte[] Draw(string[] colors) => Document.Create(container => container.Page(page =>
            page.Content().Column(column =>
            {
                foreach (string color in colors)
                {
                    column.Item().Height(10).Background(color);
                }
            }))).GeneratePdf();

        string first = ExtGState().Match(Encoding.Latin1.GetString(Draw(["#20000000", "#E0000000", "#80000000"]))).Value;
        string second = ExtGState().Match(Encoding.Latin1.GetString(Draw(["#80000000", "#20000000", "#E0000000", "#20000000"]))).Value;
        Assert.NotEmpty(first);
        Assert.Equal(first, second);
        Assert.StartsWith("/ExtGState << /Ga20 ", first, StringComparison.Ordinal);
    }

    [Fact]
    public void Rasterized_alpha_blends_with_what_is_underneath()
    {
        Assert.SkipUnless(Raster.Available, "Rasterization uses the macOS PDF renderer (sips).");
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(100, 100);
            page.PageColor("#FFFFFF");
            page.Content().Column(column =>
            {
                column.Item().Height(20).Background("#FF000000");   // opaque black
                column.Item().Height(20).Background("#80000000");   // half black
                column.Item().Height(20).Background("#00000000");   // nothing
                column.Item().Height(20).Background("#FF0000FF").Padding(5).Background("#80FFFF00"); // yellow at 50% over blue
                column.Item().Height(20).Background("#40000000");   // quarter black
            });
        })).GeneratePdf();
        Assets.Save("images-transparency-raster.pdf", pdf);

        RasterImage raster = Raster.Page1(pdf, "transparency");
        Assert.InRange(raster.Pixel(50, 10).R, 0, 8);
        Assert.InRange(raster.Pixel(50, 30).R, 118, 138);
        Assert.Equal(raster.Pixel(50, 30).R, raster.Pixel(50, 30).G);
        Assert.Equal((255, 255, 255), raster.Pixel(50, 50));
        Assert.InRange(raster.Pixel(50, 90).R, 182, 200);

        // 50% yellow over blue: red and green rise to about half; blue ends between opaque yellow (~85) and blue.
        (int r, int g, int b) = raster.Pixel(50, 70);
        (int blueR, int blueG, int blueB) = raster.Pixel(2, 70);
        Assert.True(blueB > 200 && blueR < 60 && blueG < 60, $"blue reference rendered as {(blueR, blueG, blueB)}");
        Assert.InRange(r, 100, 160);
        Assert.InRange(g, 100, 160);
        Assert.InRange(b, 110, blueB - 40);
    }

    [GeneratedRegex(@"/ExtGState << .*? >> >>")]
    private static partial Regex ExtGState();
}
