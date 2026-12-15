using System.Reflection;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>Defects found by the adversarial review of the images and transparency track (round 2).</summary>
public sealed class ImagesAdversarialRound2Tests
{
    /// <summary>
    /// The JPEG reader stops at the SOS marker without looking at the scan. A file cut right after the
    /// SOS marker (a typical interrupted download: every header present, no compressed data, no EOI) or
    /// one that ends at EOI without any scan is accepted and embedded, giving a PDF whose picture no
    /// viewer can decode. The track claims "damaged segments throw InvalidDataException", and QuestPDF
    /// (which decodes the JPEG) rejects such files when the image is created.
    /// </summary>
    [Theory]
    [InlineData("sos-marker-only")]
    [InlineData("sos-header-truncated")]
    [InlineData("eoi-without-scan")]
    public void JPEG_without_scan_data_is_rejected_as_damaged(string damage)
    {
        byte[] jpeg = Assets.Read("Images/jpeg-rgb-baseline.jpg");
        int sos = jpeg.AsSpan().IndexOf((ReadOnlySpan<byte>)[0xFF, 0xDA]);
        Assert.True(sos > 0);
        byte[] damaged = damage switch
        {
            "sos-marker-only" => jpeg[..(sos + 2)],
            "sos-header-truncated" => jpeg[..(sos + 5)],
            _ => [.. jpeg[..sos], 0xFF, 0xD9],
        };

        Assert.Throws<InvalidDataException>(() => Image.FromBinaryData(damaged));
    }

    /// <summary>
    /// JPEG-LS (SOF55, marker 0xF7) shares the FF D8 FF signature but cannot be embedded with DCTDecode.
    /// It is an unsupported format, so it must give the "clear NotSupportedException" of the track,
    /// not an InvalidDataException claiming the file is damaged ("no frame header").
    /// </summary>
    [Fact]
    public void JPEG_LS_is_reported_as_not_supported_rather_than_damaged()
    {
        byte[] jpeg = Assets.Read("Images/jpeg-rgb-baseline.jpg");
        int sof = jpeg.AsSpan().IndexOf((ReadOnlySpan<byte>)[0xFF, 0xC0]);
        Assert.True(sof > 0);
        jpeg[sof + 1] = 0xF7;

        Assert.Throws<NotSupportedException>(() => Image.FromBinaryData(jpeg));
    }

    /// <summary>
    /// Dedup hashes the image together with its mask, but the /SMask itself is written once per
    /// image. Icons of the same shape in different colours (status icons, coloured markers) have
    /// byte-identical alpha channels: the identical soft mask is written as two image XObjects.
    /// </summary>
    [Fact]
    public void Identical_soft_masks_of_different_images_are_written_once()
    {
        byte[] red = Rgba2x2(255, 0, 0);
        byte[] green = Rgba2x2(0, 255, 0);

        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(200, 200);
            page.Content().Column(column =>
            {
                column.Item().Width(40).Image(red);
                column.Item().Width(40).Image(green);
            });
        })).GeneratePdf();
        Assets.Save("images-adversarial-shared-smask.pdf", pdf);

        // Two colour images and one shared mask.
        Assert.Equal(3, RawPdf.ImageObjects(pdf));
    }

    /// <summary>
    /// QuestPDF 2024 ImageDescriptor also has UseOriginalImage(bool), WithRasterDpi(int) and
    /// WithCompressionQuality(ImageCompressionQuality) (checked by reflection on QuestPDF 2024.12.3).
    /// Code such as <c>container.Image(logo).UseOriginalImage()</c> does not compile after replacing
    /// "QuestPDF." by "MoretusPDF.". Pass-through embedding makes them harmless no-ops here.
    /// </summary>
    [Theory]
    [InlineData("UseOriginalImage", typeof(bool))]
    [InlineData("WithRasterDpi", typeof(int))]
    [InlineData("WithCompressionQuality", null)]
    public void ImageDescriptor_has_the_QuestPDF_2024_quality_methods(string name, Type? parameter)
    {
        MethodInfo? method = typeof(ImageDescriptor).GetMethod(name, BindingFlags.Public | BindingFlags.Instance);
        Assert.True(method is not null, $"ImageDescriptor.{name} is missing");
        ParameterInfo single = Assert.Single(method.GetParameters());
        if (parameter is not null)
        {
            Assert.Equal(parameter, single.ParameterType);
        }

        Assert.Equal(typeof(ImageDescriptor), method.ReturnType);
    }

    /// <summary>
    /// Phone and camera photos are stored sideways with an EXIF Orientation tag. QuestPDF 2024 (Skia)
    /// applies it: run as a comparison tool on a 40 x 20 JPEG with Orientation 6, QuestPDF 2024.12.3
    /// embeds a 20 x 40 image and lays it out portrait. DCT passthrough ignores the tag, so the
    /// same photo comes out rotated by 90 degrees with the wrong aspect ratio. Here a 48 x 32 JPEG
    /// tagged Orientation 6 must be laid out 32 x 48: at width 96 pt it is 144 pt high, not 64.
    /// </summary>
    [Fact]
    public void JPEG_EXIF_orientation_is_applied_like_QuestPDF()
    {
        byte[] jpeg = Assets.Read("Images/jpeg-rgb-baseline.jpg");
        byte[] tiff = [0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, 0x01, 0x00, 0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];
        byte[] payload = [.. "Exif\0\0"u8, .. tiff];
        byte[] rotated = [0xFF, 0xD8, 0xFF, 0xE1, 0x00, (byte)(payload.Length + 2), .. payload, .. jpeg[2..]];

        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(300, 300);
            page.Content().Column(column =>
            {
                column.Item().Width(96).Image(rotated);
                column.Item().Text("after");
            });
        })).GeneratePdf();
        Assets.Save("images-adversarial-exif-orientation.pdf", pdf);

        // PdfPig y grows upwards: text placed under a 144 pt image starts at or below y = 300 - 144.
        double top = Pdf.Letters(pdf).Max(l => l.BoundingBox.Top);
        Assert.True(top <= 156.5, $"text starts at y = {top}: the photo was laid out without its EXIF rotation");
    }

    /// <summary>A 2 x 2 RGBA PNG of one colour with a fixed alpha pattern (opaque, half, quarter, transparent).</summary>
    private static byte[] Rgba2x2(byte r, byte g, byte b)
    {
        byte[] raw =
        [
            0, r, g, b, 255, r, g, b, 128,
            0, r, g, b, 64, r, g, b, 0,
        ];
        return ImagesPngTests.Png(ImagesPngTests.Header(2, 2, 8, 6), ("IDAT", ImagesPngTests.Zlib(raw)), ("IEND", []));
    }
}
