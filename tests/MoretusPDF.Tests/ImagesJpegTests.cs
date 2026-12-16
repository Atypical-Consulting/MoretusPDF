using MoretusPDF.Fluent;
using MoretusPDF.Images;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

public sealed class ImagesJpegTests
{
    [Theory]
    [InlineData("jpeg-rgb-baseline.jpg", 0xC0, "DeviceRGB", 3)]
    [InlineData("jpeg-rgb-progressive.jpg", 0xC2, "DeviceRGB", 3)]
    [InlineData("jpeg-gray.jpg", 0xC0, "DeviceGray", 1)]
    [InlineData("jpeg-gray-progressive.jpg", 0xC2, "DeviceGray", 1)]
    [InlineData("jpeg-cmyk-adobe.jpg", 0xC0, "DeviceCMYK", 4)]
    public void JPEG_is_embedded_unchanged_with_DCTDecode(string name, int sofMarker, string colorSpace, int components)
    {
        byte[] jpeg = Assets.Read("Images/" + name);
        Assert.True(Find(jpeg, 0xFF, (byte)sofMarker) > 0, $"{name} should be an SOF{sofMarker - 0xC0} file");

        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(200, 200);
            page.Content().Width(96).Image(jpeg);
        })).GeneratePdf();
        Assets.Save($"images-{Path.GetFileNameWithoutExtension(name)}.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        IPdfImage image = Assert.Single(document.GetPage(1).GetImages());
        Assert.Equal(48, image.WidthInSamples);
        Assert.Equal(32, image.HeightInSamples);
        Assert.Equal(8, image.BitsPerComponent);
        Assert.Equal(jpeg, image.RawMemory.ToArray());
        Assert.Equal(96, image.BoundingBox.Width, 0.01);
        Assert.Equal(64, image.BoundingBox.Height, 0.01);

        (string dictionary, byte[] data) = Assert.Single(RawPdf.Streams(pdf), s => s.Dictionary.Contains("/Subtype /Image", StringComparison.Ordinal));
        Assert.Contains($"/ColorSpace /{colorSpace}", dictionary, StringComparison.Ordinal);
        Assert.Contains("/Filter /DCTDecode", dictionary, StringComparison.Ordinal);
        Assert.DoesNotContain("FlateDecode", dictionary, StringComparison.Ordinal);
        Assert.Equal(jpeg, data);
        Assert.Equal(components == 4, dictionary.Contains("/Decode [1 0 1 0 1 0 1 0]", StringComparison.Ordinal));
        double[] expectedDecode = components == 4 ? [1, 0, 1, 0, 1, 0, 1, 0] : [];
        Assert.Equal(expectedDecode, image.Decode?.ToArray() ?? []);
    }

    [Fact]
    public void CMYK_without_an_Adobe_marker_is_not_inverted()
    {
        byte[] adobe = Assets.Read("Images/jpeg-cmyk-adobe.jpg");
        int app14 = Find(adobe, 0xFF, 0xEE);
        int length = (adobe[app14 + 2] << 8) | adobe[app14 + 3];
        byte[] plain = [.. adobe[..app14], .. adobe[(app14 + 2 + length)..]];

        ImageData image = ImageData.FromBytes(plain);
        Assert.Equal("/DeviceCMYK", image.ColorSpace);
        Assert.Null(image.Decode);
        Assert.Equal("1 0 1 0 1 0 1 0", ImageData.FromBytes(adobe).Decode);
    }

    [Fact]
    public void JPEG_colours_render_correctly_including_inverted_Adobe_CMYK()
    {
        Assert.SkipUnless(Raster.Available, "Rasterization uses the macOS PDF renderer (sips).");

        // The source blocks (16 x 16 px, 3 x 2) are painted again below the image as vector fills, so the
        // comparison does not depend on the renderer's colour management.
        string[] rgbBlocks = ["#FF0000", "#00FF00", "#0000FF", "#FFFF00", "#FFFFFF", "#000000"];
        string[] grayBlocks = ["#000000", "#333333", "#666666", "#999999", "#CCCCCC", "#FFFFFF"];
        (string Name, string[]? Reference)[] cases =
        [
            ("jpeg-rgb-baseline.jpg", rgbBlocks),
            ("jpeg-rgb-progressive.jpg", rgbBlocks),
            ("jpeg-gray.jpg", grayBlocks),
            ("jpeg-gray-progressive.jpg", grayBlocks),
            ("jpeg-cmyk-adobe.jpg", null),
        ];
        foreach ((string name, string[]? reference) in cases)
        {
            byte[] pdf = Document.Create(container => container.Page(page =>
            {
                page.Size(48, 64);
                page.Content().Column(column =>
                {
                    column.Item().Height(32).Image(Assets.Read("Images/" + name)).FitUnproportionally();
                    column.Item().Height(32).Row(row =>
                    {
                        for (int x = 0; x < 3; x++)
                        {
                            int index = x;
                            row.ConstantItem(16).Column(blocks =>
                            {
                                blocks.Item().Height(16).Background(reference?[index] ?? "#FFFFFF");
                                blocks.Item().Height(16).Background(reference?[index + 3] ?? "#FFFFFF");
                            });
                        }
                    });
                });
            })).GeneratePdf();
            RasterImage raster = Raster.Page1(pdf, Path.GetFileNameWithoutExtension(name));
            Assert.Equal((48, 64), (raster.Width, raster.Height));
            (int R, int G, int B)[] blocks = [.. Enumerable.Range(0, 6).Select(i => raster.Pixel(((i % 3) * 16) + 8, ((i / 3) * 16) + 8))];
            if (reference is not null)
            {
                for (int i = 0; i < 6; i++)
                {
                    (int R, int G, int B) expected = raster.Pixel(((i % 3) * 16) + 8, ((i / 3) * 16) + 40);
                    Assert.True(Close(blocks[i], expected, 16), $"{name} block {i}: {blocks[i]}, vector fill {reference[i]} renders as {expected}");
                }

                continue;
            }

            // Cyan, magenta, yellow, black, white (no ink), blue (C+M). Inverted data would swap light and dark.
            Assert.True(blocks[0].R < 90 && blocks[0].G > 120 && blocks[0].B > 180, $"cyan rendered as {blocks[0]}");
            Assert.True(blocks[1].R > 180 && blocks[1].G < 90 && blocks[1].B > 90, $"magenta rendered as {blocks[1]}");
            Assert.True(blocks[2].R > 200 && blocks[2].G > 200 && blocks[2].B < 90, $"yellow rendered as {blocks[2]}");
            Assert.True(blocks[3].R < 70 && blocks[3].G < 70 && blocks[3].B < 70, $"black rendered as {blocks[3]}");
            Assert.True(blocks[4].R > 235 && blocks[4].G > 235 && blocks[4].B > 235, $"white rendered as {blocks[4]}");
            Assert.True(blocks[5].B > 100 && blocks[5].R < 100 && blocks[5].G < 100, $"blue rendered as {blocks[5]}");
        }
    }

    [Fact]
    public void Every_Image_overload_detects_the_format_from_the_content()
    {
        string path = Assets.Path("Images/jpeg-rgb-progressive.jpg");
        byte[] jpeg = File.ReadAllBytes(path);
        byte[] png = Assets.Read("Images/png-rgb-8.png");
        using MemoryStream jpegStream = new(jpeg);
        using MemoryStream pngStream = new(png);

        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(400, 400);
            page.Content().Column(column =>
            {
                column.Item().Width(20).Image(jpeg);
                column.Item().Width(20).Image(path);
                column.Item().Width(20).Image(jpegStream);
                column.Item().Width(20).Image(Image.FromBinaryData(jpeg));
                column.Item().Width(20).Image(Image.FromFile(path));
                column.Item().Width(20).Image(png);
                column.Item().Width(20).Image(pngStream);
            });
        })).GeneratePdf();
        Assets.Save("images-every-overload.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        Assert.Equal(7, document.GetPage(1).GetImages().Count());
        Assert.Equal(2, RawPdf.ImageObjects(pdf));

        // A PNG saved with a .jpg name is still read as PNG.
        string misnamed = Path.Combine(Path.GetTempPath(), "MoretusPDF.Tests", "png-named-as.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(misnamed)!);
        File.WriteAllBytes(misnamed, png);
        Assert.False(Image.FromFile(misnamed).Data.IsJpeg);
    }

    public static TheoryData<string, byte[]> UnsupportedFormats() => new()
    {
        { "GIF", "GIF89a\x01\x00\x01\x00\x00\x00\x00;"u8.ToArray() },
        { "WebP", "RIFF\x1a\x00\x00\x00WEBPVP8 \x0e\x00\x00\x00"u8.ToArray() },
        { "BMP", "BM\x1e\x00\x00\x00\x00\x00\x00\x00\x1a\x00\x00\x00"u8.ToArray() },
        { "TIFF", "II*\x00\x08\x00\x00\x00"u8.ToArray() },
        { "AVIF/HEIF", [0x00, 0x00, 0x00, 0x1C, .. "ftypavif"u8, 0x00, 0x00, 0x00, 0x00] },
        { "SVG", "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray() },
        { "PDF", "%PDF-1.7\n"u8.ToArray() },
        { string.Empty, [] },
        { string.Empty, [0x00, 0x01, 0x02, 0x03, 0x04] },
        { string.Empty, [0x89, 0x50, 0x4E, 0x47] },
        { string.Empty, [0xFF, 0xD8] },
    };

    [Theory]
    [MemberData(nameof(UnsupportedFormats))]
    public void Other_formats_throw_a_clear_NotSupportedException_from_every_overload(string format, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(data);
        string path = Path.Combine(Path.GetTempPath(), "MoretusPDF.Tests", $"unsupported-{data.Length}-{format.Replace('/', '-')}.img");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data);

        Action[] attempts =
        [
            () => Image.FromBinaryData(data),
            () => Image.FromFile(path),
            () => Image.FromStream(new MemoryStream(data)),
            () => Document.Create(c => c.Page(p => p.Content().Image(data))).GeneratePdf(),
            () => Document.Create(c => c.Page(p => p.Content().Image(path))).GeneratePdf(),
            () => Document.Create(c => c.Page(p => p.Content().Image(new MemoryStream(data)))).GeneratePdf(),
        ];
        foreach (Action attempt in attempts)
        {
            NotSupportedException error = Assert.Throws<NotSupportedException>(attempt);
            Assert.Contains("only PNG and JPEG", error.Message, StringComparison.Ordinal);
            if (format.Length > 0)
            {
                Assert.Contains($"({format})", error.Message, StringComparison.Ordinal);
            }

            // Only SVG has a vector alternative to point to.
            if (format == "SVG")
            {
                Assert.Contains("Svg(...)", error.Message, StringComparison.Ordinal);
            }
            else
            {
                Assert.DoesNotContain("Svg(", error.Message, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void Unsupported_JPEG_variants_throw_NotSupportedException()
    {
        Assert.Contains("SOF3", Assert.Throws<NotSupportedException>(() => ImageData.FromBytes(Jpeg(0xC3, 8, 16, 16, 1))).Message, StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => ImageData.FromBytes(Jpeg(0xC9, 8, 16, 16, 3)));
        Assert.Throws<NotSupportedException>(() => ImageData.FromBytes(Jpeg(0xC5, 8, 16, 16, 3)));
        Assert.Contains("12", Assert.Throws<NotSupportedException>(() => ImageData.FromBytes(Jpeg(0xC1, 12, 16, 16, 3))).Message, StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => ImageData.FromBytes(Jpeg(0xC0, 8, 16, 16, 2)));
        Assert.Throws<NotSupportedException>(() => ImageData.FromBytes(Jpeg(0xC0, 8, 0, 16, 3)));
    }

    [Fact]
    public void Damaged_JPEG_headers_throw_InvalidDataException()
    {
        byte[] jpeg = Assets.Read("Images/jpeg-rgb-baseline.jpg");
        int sof = Find(jpeg, 0xFF, 0xC0);

        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(jpeg[..(sof + 5)]));
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(jpeg[..3]));
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes([0xFF, 0xD8, 0xFF, 0xDA, 0x00, 0x02]));
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes([0xFF, 0xD8, 0xFF, 0xD9]));
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x01]));
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes([0xFF, 0xD8, 0xFF, 0xC0, 0x00, 0x05, 0x08, 0x00, 0x10]));
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x02, 0x12, 0x34]));
    }

    [Fact]
    public void Seeded_JPEG_header_fuzzing_only_ever_throws_InvalidData_or_NotSupported()
    {
        string[] seeds = ["jpeg-rgb-baseline.jpg", "jpeg-rgb-progressive.jpg", "jpeg-cmyk-adobe.jpg", "jpeg-gray.jpg"];
        byte[][] inputs = [.. seeds.Select(s => Assets.Read("Images/" + s))];
        Random random = new(1215);
        int decoded = 0, rejected = 0;
        for (int iteration = 0; iteration < 400; iteration++)
        {
            byte[] data = ImagesPngTests.Mutate(inputs[iteration % inputs.Length], random);
            try
            {
                ImageData image = ImageData.FromBytes(data);
                Assert.InRange(image.Width, 1, 65535);
                Assert.InRange(image.Height, 1, 65535);
                decoded++;
            }
            catch (Exception error) when (error is InvalidDataException or NotSupportedException)
            {
                rejected++;
            }
        }

        Assert.True(decoded >= 20 && rejected >= 20, $"{decoded} decoded, {rejected} rejected");
    }

    /// <summary>SOI + one frame header + SOS, enough for the header parser.</summary>
    private static byte[] Jpeg(byte sof, byte precision, ushort width, ushort height, byte components)
    {
        List<byte> data = [0xFF, 0xD8, 0xFF, sof, 0x00, (byte)(8 + (3 * components)), precision, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, components];
        for (int c = 0; c < components; c++)
        {
            data.AddRange([(byte)(c + 1), 0x11, 0x00]);
        }

        data.AddRange([0xFF, 0xDA, 0x00, 0x02, 0xFF, 0xD9]);
        return [.. data];
    }

    private static int Find(byte[] data, params byte[] pattern) => data.AsSpan().IndexOf(pattern);

    private static bool Close((int R, int G, int B) actual, (int R, int G, int B) expected, int tolerance) =>
        Math.Abs(actual.R - expected.R) <= tolerance && Math.Abs(actual.G - expected.G) <= tolerance && Math.Abs(actual.B - expected.B) <= tolerance;
}
