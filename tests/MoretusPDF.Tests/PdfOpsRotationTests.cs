using System.Globalization;
using System.Text;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace MoretusPDF.Tests;

/// <summary>PdfPage honours the template's /Rotate and its crop box (non-zero origin), inherited or not.</summary>
public sealed class PdfOpsRotationTests
{
    // MediaBox [0 0 400 300]; visible CropBox [50 20 350 270] (300 x 250, non-zero origin).
    private const double Left = 50;
    private const double Bottom = 20;
    private const double Right = 350;
    private const double Top = 270;

    private static readonly (string Text, double X, double Y)[] Marks = [("A", 60, 240), ("B", 300, 30)];

    public static TheoryData<int, bool> Rotations() => new()
    {
        { 0, false }, { 90, false }, { 180, false }, { 270, false },
        { 90, true }, { 180, true }, { 270, true }, { -90, false }, { 450, true },
    };

    [Theory]
    [MemberData(nameof(Rotations))]
    public void Template_is_placed_as_a_viewer_displays_it(int rotate, bool inherited)
    {
        byte[] template = Template(rotate, inherited);
        int effective = ((rotate % 360) + 360) % 360;
        (double width, double height) = effective % 180 == 0 ? (Right - Left, Top - Bottom) : (Top - Bottom, Right - Left);

        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size((float)width, (float)height);
            page.Background().PdfPage(template);
        })).GeneratePdf();
        Assets.Save($"pdfops-rotate-{rotate}{(inherited ? "-inherited" : string.Empty)}.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        Page placed = document.GetPage(1);
        Assert.Equal(width, placed.Width, 2);
        Assert.Equal(height, placed.Height, 2);
        foreach ((string text, double x, double y) in Marks)
        {
            Letter letter = Assert.Single(placed.Letters, l => l.Value == text);
            (double expectedX, double expectedY, double dx, double dy) = Displayed(effective, x, y);
            Assert.Equal(expectedX, letter.StartBaseLine.X, 2);
            Assert.Equal(expectedY, letter.StartBaseLine.Y, 2);

            // The glyph runs in the rotated direction, so it is turned, not only moved.
            PdfPoint end = letter.EndBaseLine;
            double length = Math.Sqrt(Math.Pow(end.X - letter.StartBaseLine.X, 2) + Math.Pow(end.Y - letter.StartBaseLine.Y, 2));
            Assert.Equal(dx, (end.X - letter.StartBaseLine.X) / length, 3);
            Assert.Equal(dy, (end.Y - letter.StartBaseLine.Y) / length, 3);
        }

        // The form is clipped to the crop box, not the media box.
        Assert.Contains("/BBox [50 20 350 270]", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void Aspect_ratio_is_computed_on_the_rotated_box()
    {
        // Landscape template (300 x 250 visible) turned to portrait (250 x 300) and scaled into A4.
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(0);
            page.Content().PdfPage(Template(90, inherited: false));
        })).GeneratePdf();
        Assets.Save("pdfops-rotate-aspect.pdf", pdf);

        float scale = Math.Min(PageSizes.A4.Width / 250f, PageSizes.A4.Height / 300f);

        using PdfDocument document = PdfDocument.Open(pdf);
        Letter a = Assert.Single(document.GetPage(1).Letters, l => l.Value == "A");
        (double x, double y, _, _) = Displayed(90, 60, 240);
        Assert.Equal(x * scale, a.StartBaseLine.X, 1);
        Assert.Equal(PageSizes.A4.Height - ((300 - y) * scale), a.StartBaseLine.Y, 1);
    }

    [Fact]
    public void Merge_keeps_the_inherited_rotation_and_boxes_on_each_page()
    {
        byte[] merged = Operations.PdfMerger.Merge(Template(90, inherited: true), []).Pdf;
        using PdfDocument document = PdfDocument.Open(merged);
        Page page = document.GetPage(1);
        Assert.Equal(90, page.Rotation.Value);
        Assert.Equal(50, page.CropBox.Bounds.Left, 3);
        Assert.Equal(400, page.MediaBox.Bounds.Width, 3);
    }

    [Fact]
    public void Rotation_that_is_not_a_multiple_of_90_is_ignored_like_pdfjs()
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(300, 250);
            page.Background().PdfPage(Template(45, inherited: false));
        })).GeneratePdf();

        using PdfDocument document = PdfDocument.Open(pdf);
        Letter a = Assert.Single(document.GetPage(1).Letters, l => l.Value == "A");
        Assert.Equal(10, a.StartBaseLine.X, 2);
        Assert.Equal(220, a.StartBaseLine.Y, 2);
    }

    /// <summary>Where a viewer shows the template point, and the turned text direction.</summary>
    private static (double X, double Y, double Dx, double Dy) Displayed(int rotate, double x, double y) => rotate switch
    {
        90 => (y - Bottom, Right - x, 0, -1),
        180 => (Right - x, Top - y, -1, 0),
        270 => (Top - y, x - Left, 0, 1),
        _ => (x - Left, y - Bottom, 1, 0),
    };

    private static byte[] Template(int rotate, bool inherited)
    {
        string content = HandPdf.Stream(HandPdf.Texts(Marks));
        string boxes = string.Create(CultureInfo.InvariantCulture, $"/Rotate {rotate} /CropBox [{Left} {Bottom} {Right} {Top}]");
        return inherited
            ? HandPdf.Build(
                "<< /Type /Catalog /Pages 2 0 R >>",
                "<< /Type /Pages /Kids [5 0 R] /Count 1 /MediaBox [0 0 400 300] >>",
                $"<< /Type /Page /Parent 5 0 R /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
                content,
                $"<< /Type /Pages /Parent 2 0 R /Kids [3 0 R] /Count 1 {boxes} >>")
            : HandPdf.Build(
                "<< /Type /Catalog /Pages 2 0 R >>",
                "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 300] {boxes} /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
                content);
    }
}
