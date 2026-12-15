using MoretusPDF.Fluent;
using MoretusPDF.Images;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

/// <summary>
/// JPEG EXIF orientation, soft mask sharing, scan validation and the QuestPDF quality methods of
/// <see cref="ImageDescriptor"/>.
/// </summary>
public sealed class ImagesOrientationTests
{
    /// <summary>
    /// The EXIF specification (CIPA DC-008, tag 0x0112) describes each orientation by where the 0th
    /// row and the 0th column of the stored image are shown. The test derives the expected placement
    /// from those words, independently of the transformation matrices of the library.
    /// </summary>
    private static readonly (string Row0, string Column0)[] Spec =
    [
        ("top", "left"),
        ("top", "right"),
        ("bottom", "right"),
        ("bottom", "left"),
        ("left", "top"),
        ("right", "top"),
        ("right", "bottom"),
        ("left", "bottom"),
    ];

    public static TheoryData<int> Orientations => [1, 2, 3, 4, 5, 6, 7, 8];

    [Theory]
    [MemberData(nameof(Orientations))]
    public void Orientation_sets_the_displayed_size_and_keeps_the_JPEG_unchanged(int orientation)
    {
        byte[] jpeg = WithOrientation(orientation, bigEndian: orientation % 2 == 0);
        Image image = Image.FromBinaryData(jpeg);
        bool transposed = orientation >= 5;
        Assert.Equal(transposed ? (32, 48) : (48, 32), (image.Width, image.Height));
        Assert.Equal(orientation, image.Data.Orientation);

        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(200, 200);
            page.Content().Width(64).Image(image);
        })).GeneratePdf();
        Assets.Save($"images-orientation-{orientation}.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        IPdfImage drawn = Assert.Single(document.GetPage(1).GetImages());
        // The XObject is the stored picture, byte for byte; only the placement matrix changes.
        Assert.Equal((48, 32), (drawn.WidthInSamples, drawn.HeightInSamples));
        Assert.Equal(jpeg, drawn.RawMemory.ToArray());
        // Axis-aligned extent of the drawn picture (PdfPig keeps a rotated box for rotated images).
        UglyToad.PdfPig.Core.PdfPoint[] corners = [drawn.BoundingBox.TopLeft, drawn.BoundingBox.TopRight, drawn.BoundingBox.BottomLeft, drawn.BoundingBox.BottomRight];
        Assert.Equal(0, corners.Min(p => p.X), 0.01);
        Assert.Equal(64, corners.Max(p => p.X), 0.01);
        Assert.Equal(200, corners.Max(p => p.Y), 0.01);
        Assert.Equal(200 - (transposed ? 96 : 64 * 32 / 48.0), corners.Min(p => p.Y), 0.01);
    }

    [Fact]
    public void Every_orientation_renders_the_picture_where_the_EXIF_specification_puts_it()
    {
        Assert.SkipUnless(Raster.Available, "Rasterization uses the macOS PDF renderer (sips).");

        // Stored picture: 48 x 32 px, 3 x 2 blocks of 16 px (red, green, blue / yellow, white, black).
        RasterImage reference = Render(1);
        (int R, int G, int B)[] colours = [.. Enumerable.Range(0, 6).Select(i => reference.Pixel(((i % 3) * 16) + 8, ((i / 3) * 16) + 8))];
        Assert.True(colours.Distinct().Count() == 6, "the six blocks must be distinguishable");

        for (int orientation = 1; orientation <= 8; orientation++)
        {
            RasterImage raster = Render(orientation);
            bool transposed = orientation >= 5;
            Assert.Equal(transposed ? (32, 48) : (48, 32), (raster.Width, raster.Height));
            (string row0, string column0) = Spec[orientation - 1];
            for (int i = 0; i < 6; i++)
            {
                // Block centre in the stored picture, as fractions: u along a row, v down the rows.
                double u = ((i % 3) + 0.5) / 3;
                double v = ((i / 3) + 0.5) / 2;
                (double x, double y) = row0 is "top" or "bottom"
                    ? (column0 == "left" ? u : 1 - u, row0 == "top" ? v : 1 - v)
                    : (row0 == "left" ? v : 1 - v, column0 == "top" ? u : 1 - u);
                (int R, int G, int B) actual = raster.Pixel((int)(x * raster.Width), (int)(y * raster.Height));
                Assert.True(Close(actual, colours[i], 24), $"orientation {orientation}, block {i}: {actual} instead of {colours[i]}");
            }
        }

        static RasterImage Render(int orientation)
        {
            Image image = Image.FromBinaryData(WithOrientation(orientation, bigEndian: false));
            byte[] pdf = Document.Create(container => container.Page(page =>
            {
                page.Size(image.Width, image.Height);
                page.Content().Image(image);
            })).GeneratePdf();
            Assets.Save($"images-orientation-raster-{orientation}.pdf", pdf);
            return Raster.Page1(pdf, $"orientation-{orientation}");
        }
    }

    [Fact]
    public void Orientation_output_is_deterministic()
    {
        byte[] jpeg = WithOrientation(6, bigEndian: false);
        byte[] Render() => Document.Create(container => container.Page(page =>
        {
            page.Size(200, 200);
            page.Content().Width(64).Image(jpeg);
        })).GeneratePdf();

        Assert.Equal(Render(), Render());
    }

    [Theory]
    [InlineData("no-exif")]
    [InlineData("not-exif-app1")]
    [InlineData("value-0")]
    [InlineData("value-9")]
    [InlineData("long-type")]
    [InlineData("ifd-out-of-range")]
    [InlineData("entry-truncated")]
    [InlineData("bad-byte-order")]
    [InlineData("tiff-truncated")]
    public void Missing_invalid_or_damaged_EXIF_keeps_the_stored_orientation(string variant)
    {
        byte[] app1 = variant switch
        {
            "no-exif" => [],
            "not-exif-app1" => [.. "http://ns.adobe.com/xap/1.0/\0"u8, .. "<x/>"u8],
            "value-0" => Exif(0, bigEndian: false),
            "value-9" => Exif(9, bigEndian: true),
            "long-type" => Exif(6, bigEndian: false, type: 4),
            "ifd-out-of-range" => [.. "Exif\0\0II*\0"u8, 0xFF, 0x00, 0x00, 0x00],
            "entry-truncated" => Exif(6, bigEndian: false)[..^8],
            "bad-byte-order" => [.. "Exif\0\0IM*\0"u8, 8, 0, 0, 0, 0, 0],
            _ => [.. "Exif\0\0II*"u8],
        };

        byte[] jpeg = Assets.Read("Images/jpeg-rgb-baseline.jpg");
        byte[] tagged = app1.Length == 0 ? jpeg : WithApp1(jpeg, app1);
        Image image = Image.FromBinaryData(tagged);
        Assert.Equal(1, image.Data.Orientation);
        Assert.Equal((48, 32), (image.Width, image.Height));
    }

    [Fact]
    public void Orientation_is_read_from_IFD0_after_other_tags()
    {
        // IFD0 with ImageWidth (0x0100, LONG) before Orientation, as cameras write it.
        byte[] tiff =
        [
            0x4D, 0x4D, 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08,
            0x00, 0x02,
            0x01, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x30,
            0x01, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01, 0x00, 0x08, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
        ];
        Assert.Equal(8, ImageData.ExifOrientation([.. "Exif\0\0"u8, .. tiff]));
    }

    [Theory]
    [InlineData("components-0")]
    [InlineData("components-5")]
    [InlineData("length-mismatch")]
    [InlineData("header-only")]
    public void Malformed_or_empty_scans_are_rejected_as_damaged(string variant)
    {
        byte[] jpeg = Assets.Read("Images/jpeg-rgb-baseline.jpg");
        int sos = jpeg.AsSpan().IndexOf((ReadOnlySpan<byte>)[0xFF, 0xDA]);
        int length = (jpeg[sos + 2] << 8) | jpeg[sos + 3];
        byte[] damaged = [.. jpeg];
        switch (variant)
        {
            case "components-0":
                damaged[sos + 4] = 0;
                break;
            case "components-5":
                damaged[sos + 4] = 5;
                break;
            case "length-mismatch":
                damaged[sos + 3]--;
                break;
            default:
                damaged = jpeg[..(sos + 2 + length)];
                break;
        }

        Assert.Throws<InvalidDataException>(() => Image.FromBinaryData(damaged));
    }

    [Fact]
    public void A_JPEG_cut_inside_its_scan_is_still_accepted_like_a_partial_download_in_a_viewer()
    {
        byte[] jpeg = Assets.Read("Images/jpeg-rgb-baseline.jpg");
        int sos = jpeg.AsSpan().IndexOf((ReadOnlySpan<byte>)[0xFF, 0xDA]);
        int length = (jpeg[sos + 2] << 8) | jpeg[sos + 3];
        Image image = Image.FromBinaryData(jpeg[..(sos + 2 + length + 1)]);
        Assert.Equal((48, 32), (image.Width, image.Height));
    }

    [Fact]
    public void A_shared_soft_mask_is_the_mask_of_both_images()
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(200, 200);
            page.Content().Column(column =>
            {
                column.Item().Width(40).Image(Rgba2x2(255, 0, 0, 200));
                column.Item().Width(40).Image(Rgba2x2(0, 0, 255, 200));
                column.Item().Width(40).Image(Rgba2x2(0, 0, 255, 100));
            });
        })).GeneratePdf();
        Assets.Save("images-orientation-shared-smask.pdf", pdf);

        // Three colour images (blue twice, but with different masks) and two distinct masks.
        Assert.Equal(5, RawPdf.ImageObjects(pdf));
        List<string> masks = [.. RawPdf.Streams(pdf)
            .Select(s => System.Text.RegularExpressions.Regex.Match(s.Dictionary, @"/SMask (\d+) 0 R"))
            .Where(m => m.Success)
            .Select(m => m.Groups[1].Value)];
        Assert.Equal(3, masks.Count);
        Assert.Equal(masks[0], masks[1]);
        Assert.NotEqual(masks[0], masks[2]);

        using PdfDocument document = PdfDocument.Open(pdf);
        IPdfImage[] images = [.. document.GetPage(1).GetImages()];
        Assert.Equal(3, images.Length);
        byte[] Mask(IPdfImage image)
        {
            Assert.NotNull(image.MaskImage);
            Assert.True(image.MaskImage.TryGetBytesAsMemory(out Memory<byte> bytes));
            return bytes.ToArray();
        }

        Assert.Equal([200, 128, 64, 0], Mask(images[0]));
        Assert.Equal([200, 128, 64, 0], Mask(images[1]));
        Assert.Equal([100, 128, 64, 0], Mask(images[2]));
        Assert.True(images[0].TryGetBytesAsMemory(out Memory<byte> red));
        Assert.True(images[1].TryGetBytesAsMemory(out Memory<byte> blue));
        Assert.Equal(255, red.Span[0]);
        Assert.Equal(255, blue.Span[2]);
    }

    [Fact]
    public void Quality_methods_are_accepted_and_change_nothing()
    {
        byte[] jpeg = Assets.Read("Images/jpeg-rgb-baseline.jpg");
        byte[] png = Assets.Read("Images/png-rgba-8.png");
        byte[] Render(Action<ImageDescriptor> configure) => Document.Create(container => container.Page(page =>
        {
            page.Size(200, 200);
            page.Content().Column(column =>
            {
                configure(column.Item().Width(64).Image(jpeg));
                configure(column.Item().Width(64).Image(png));
            });
        })).GeneratePdf();

        byte[] plain = Render(_ => { });
        byte[] tuned = Render(image => image.UseOriginalImage().UseOriginalImage(false).WithRasterDpi(72).WithCompressionQuality(ImageCompressionQuality.VeryLow).FitWidth());
        Assert.Equal(plain, tuned);
    }

    [Fact]
    public void Quality_methods_reject_invalid_arguments()
    {
        Document.Create(container => container.Page(page => page.Content().Image(Assets.Read("Images/png-rgb-8.png"))
            .WithRasterDpi(300)
            .WithCompressionQuality(ImageCompressionQuality.Best))).GeneratePdf();

        ArgumentOutOfRangeException dpi = Assert.Throws<ArgumentOutOfRangeException>(() =>
            Document.Create(container => container.Page(page => page.Content().Image(Assets.Read("Images/png-rgb-8.png")).WithRasterDpi(0))).GeneratePdf());
        Assert.Equal("dpi", dpi.ParamName);
        ArgumentOutOfRangeException quality = Assert.Throws<ArgumentOutOfRangeException>(() =>
            Document.Create(container => container.Page(page => page.Content().Image(Assets.Read("Images/png-rgb-8.png")).WithCompressionQuality((ImageCompressionQuality)42))).GeneratePdf());
        Assert.Equal("quality", quality.ParamName);
    }

    /// <summary>The baseline RGB test JPEG with an APP1 EXIF segment carrying the given orientation.</summary>
    private static byte[] WithOrientation(int orientation, bool bigEndian) =>
        WithApp1(Assets.Read("Images/jpeg-rgb-baseline.jpg"), Exif(orientation, bigEndian));

    private static byte[] WithApp1(byte[] jpeg, byte[] payload) =>
        [0xFF, 0xD8, 0xFF, 0xE1, (byte)((payload.Length + 2) >> 8), (byte)(payload.Length + 2), .. payload, .. jpeg[2..]];

    /// <summary>"Exif\0\0" + a TIFF header + IFD0 holding one Orientation entry.</summary>
    private static byte[] Exif(int orientation, bool bigEndian, int type = 3)
    {
        byte[] tiff = bigEndian
            ? [0x4D, 0x4D, 0x00, 0x2A, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, (byte)type, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0]
            : [0x49, 0x49, 0x2A, 0x00, 8, 0, 0, 0, 1, 0, 0x12, 0x01, (byte)type, 0, 1, 0, 0, 0, (byte)orientation, 0, 0, 0, 0, 0, 0, 0];
        return [.. "Exif\0\0"u8, .. tiff];
    }

    private static byte[] Rgba2x2(byte r, byte g, byte b, byte firstAlpha)
    {
        byte[] raw =
        [
            0, r, g, b, firstAlpha, r, g, b, 128,
            0, r, g, b, 64, r, g, b, 0,
        ];
        return ImagesPngTests.Png(ImagesPngTests.Header(2, 2, 8, 6), ("IDAT", ImagesPngTests.Zlib(raw)), ("IEND", []));
    }

    private static bool Close((int R, int G, int B) actual, (int R, int G, int B) expected, int tolerance) =>
        Math.Abs(actual.R - expected.R) <= tolerance && Math.Abs(actual.G - expected.G) <= tolerance && Math.Abs(actual.B - expected.B) <= tolerance;
}
