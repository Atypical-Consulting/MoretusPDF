using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using MoretusPDF.Images;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

public sealed class ImagesPngTests
{
    public static TheoryData<string, int, int> PngAssetsData()
    {
        TheoryData<string, int, int> data = [];
        foreach ((string name, int colorType, int depth) in PngAssets.All())
        {
            data.Add(name, colorType, depth);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(PngAssetsData))]
    public void Every_colour_type_and_depth_decodes_to_the_exact_pixels(string name, int colorType, int depth)
    {
        ImageData image = ImageData.FromBytes(Assets.Read("Images/" + name));
        (byte[] samples, byte[]? alpha, int bits) = PngAssets.Expected(colorType, depth);

        Assert.Equal((PngAssets.Width, PngAssets.Height), (image.Width, image.Height));
        Assert.Equal(bits, image.BitsPerComponent);
        Assert.Equal(colorType is 2 or 3 or 6 ? "/DeviceRGB" : "/DeviceGray", image.ColorSpace);
        Assert.Equal(samples, image.Data);
        Assert.Equal(alpha, image.SoftMask?.Data);
        Assert.Equal(alpha is null ? null : bits, image.SoftMask?.BitsPerComponent);
    }

    [Fact]
    public void Adam7_interlaced_files_decode_exactly_like_their_non_interlaced_twins()
    {
        foreach ((string name, _, _) in PngAssets.All().Where(a => a.Name.EndsWith("-adam7.png", StringComparison.Ordinal)))
        {
            ImageData interlaced = ImageData.FromBytes(Assets.Read("Images/" + name));
            ImageData progressive = ImageData.FromBytes(Assets.Read("Images/" + name.Replace("-adam7", string.Empty, StringComparison.Ordinal)));
            Assert.Equal(progressive.ContentHash, interlaced.ContentHash);
        }
    }

    [Fact]
    public void Pixels_written_in_the_PDF_are_the_exact_PNG_pixels_including_16_bits()
    {
        (string Name, int ColorType, int Depth)[] assets = [.. PngAssets.All()];
        byte[] pdf = ImageDocuments.OnePagePerImage(assets.Select(a => Image.FromFile(Assets.Path("Images/" + a.Name))));
        Assets.Save("images-png-all-types.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        Assert.Equal(assets.Length, document.NumberOfPages);
        for (int i = 0; i < assets.Length; i++)
        {
            (string name, int colorType, int depth) = assets[i];
            IPdfImage image = Assert.Single(document.GetPage(i + 1).GetImages());
            (byte[] samples, byte[]? alpha, int bits) = PngAssets.Expected(colorType, depth);

            Assert.Equal(PngAssets.Width, image.WidthInSamples);
            Assert.Equal(PngAssets.Height, image.HeightInSamples);
            Assert.Equal(bits, image.BitsPerComponent);
            Assert.True(image.TryGetBytesAsMemory(out Memory<byte> decoded), name);
            Assert.Equal(samples, decoded.ToArray());

            string dictionary = image.ImageDictionary.ToString();
            Assert.Contains(colorType is 2 or 3 or 6 ? "DeviceRGB" : "DeviceGray", dictionary, StringComparison.Ordinal);
            if (alpha is null)
            {
                Assert.Null(image.MaskImage);
                Assert.DoesNotContain("SMask", dictionary, StringComparison.Ordinal);
            }
            else
            {
                IPdfImage? mask = image.MaskImage;
                Assert.NotNull(mask);
                Assert.Equal(bits, mask.BitsPerComponent);
                Assert.True(mask.TryGetBytesAsMemory(out Memory<byte> maskBytes), name);
                Assert.Equal(alpha, maskBytes.ToArray());
            }
        }

        // Identical content is written once: each interlaced/non-interlaced pair shares one XObject, and a
        // soft mask is shared with any other image XObject of identical content (another mask with the
        // same alpha, or a plain gray image with the same samples: palette-1's mask is gray-1's pixels).
        HashSet<string> distinct = new(StringComparer.Ordinal);
        foreach ((_, int colorType, int depth) in assets)
        {
            (byte[] samples, byte[]? alpha, int bits) = PngAssets.Expected(colorType, depth);
            string mask = alpha is null ? "-" : $"Gray:{bits}:{Convert.ToHexString(alpha)}:-";
            string space = colorType is 2 or 3 or 6 ? "RGB" : "Gray";
            distinct.Add($"{space}:{bits}:{Convert.ToHexString(samples)}:{mask}");
            if (alpha is not null)
            {
                distinct.Add(mask);
            }
        }

        Assert.Equal(distinct.Count, RawPdf.ImageObjects(pdf));
    }

    [Fact]
    public void Colour_key_transparency_masks_exactly_the_key_colour()
    {
        ImageData gray = ImageData.FromBytes(Assets.Read("Images/png-gray-16-trns-adam7.png"));
        ImageData rgb = ImageData.FromBytes(Assets.Read("Images/png-rgb-8-trns.png"));

        Assert.Equal(PngAssets.Expected(0, 16).Samples, gray.Data);
        Assert.Equal(PngAssets.Expected(2, 8).Samples, rgb.Data);
        Assert.Equal(16, gray.SoftMask!.BitsPerComponent);
        Assert.Equal(8, rgb.SoftMask!.BitsPerComponent);
        for (int y = 0; y < PngAssets.Height; y++)
        {
            for (int x = 0; x < PngAssets.Width; x++)
            {
                int pixel = (y * PngAssets.Width) + x;
                bool grayKey = PngAssets.Value(x, y, 0, 16) == PngAssets.Value(0, 0, 0, 16);
                bool rgbKey = Enumerable.Range(0, 3).All(c => PngAssets.Value(x, y, c, 8) == PngAssets.Value(0, 0, c, 8));
                Assert.Equal(grayKey ? 0 : 0xFFFF, BinaryPrimitives.ReadUInt16BigEndian(gray.SoftMask.Data.AsSpan(pixel * 2)));
                Assert.Equal(rgbKey ? 0 : 255, rgb.SoftMask.Data[pixel]);
            }
        }

        Assert.Equal(0, rgb.SoftMask.Data[0]);
    }

    [Fact]
    public void A_1x1_interlaced_image_only_fills_the_first_pass()
    {
        ImageData image = ImageData.FromBytes(Assets.Read("Images/png-rgb-8-1x1-adam7.png"));
        Assert.Equal((1, 1), (image.Width, image.Height));
        Assert.Equal(PngAssets.Expected(2, 8, 1, 1).Samples, image.Data);
    }

    [Fact]
    public void A_bad_CRC_is_tolerated()
    {
        byte[] png = Assets.Read("Images/png-rgba-8-adam7.png");
        byte[] damaged = (byte[])png.Clone();
        for (int position = 8; position < damaged.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(damaged.AsSpan(position));
            BinaryPrimitives.WriteUInt32BigEndian(damaged.AsSpan(position + 8 + length), 0xDEADBEEF);
            position += 12 + length;
        }

        Assert.NotEqual(png, damaged);
        Assert.Equal(ImageData.FromBytes(png).ContentHash, ImageData.FromBytes(damaged).ContentHash);
    }

    [Fact]
    public void Truncated_image_data_throws_InvalidDataException()
    {
        byte[] png = Assets.Read("Images/png-rgb-8.png");
        int idat = IndexOf(png, "IDAT"u8) - 4;

        // File cut in the middle of the IDAT chunk.
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(png[..(idat + 20)]));

        // Complete chunks, but a zlib stream that ends too early.
        byte[] raw = new byte[(13 * 3 + 1) * 11];
        byte[] zlib = Zlib(raw);
        byte[] cut = Png(Header(13, 11, 8, 2), ("IDAT", zlib[..(zlib.Length / 2)]), ("IEND", []));
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(cut));
        Assert.Contains("truncated", error.Message, StringComparison.Ordinal);

        // Complete stream, but fewer rows than the header announces.
        byte[] shortRows = Png(Header(13, 11, 8, 2), ("IDAT", Zlib(raw[..^41])), ("IEND", []));
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(shortRows));
    }

    [Fact]
    public void Corrupt_zlib_data_throws_InvalidDataException()
    {
        byte[] garbage = [.. Enumerable.Range(0, 64).Select(i => (byte)(i * 37))];
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(Png(Header(13, 11, 8, 2), ("IDAT", garbage), ("IEND", []))));
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(Png(Header(13, 11, 8, 2), ("IDAT", [0x78, 0x9C, 0xFF, 0xFF, 0xFF]), ("IEND", []))));

        // Found by fuzzing: a zlib header asking for a preset dictionary made ZLibStream throw ZLibException.
        byte[] presetDictionary = [0x78, 0xBB, 0x63, 0x50, 0x4B, 0x63, 0x90, 0x9C, 0xC9, 0x80, 0x41, 0x02, 0x00, 0x39, 0x54, 0x04, 0x51];
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(Png(Header(8, 8, 2, 3), ("PLTE", [255, 255, 255, 0, 0, 0]), ("IDAT", presetDictionary), ("IEND", []))));
        Assert.IsAssignableFrom<IOException>(error.InnerException);
    }

    [Theory]
    [InlineData(0u, 11u)]
    [InlineData(13u, 0u)]
    public void Zero_dimensions_throw_InvalidDataException(uint width, uint height) =>
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(Png(Header(width, height, 8, 2), ("IDAT", Zlib([0])), ("IEND", []))));

    [Theory]
    [InlineData(30001u, 1u)]
    [InlineData(1u, 30001u)]
    [InlineData(0x7FFFFFFFu, 0x7FFFFFFFu)]
    [InlineData(0xFFFFFFFFu, 0xFFFFFFFFu)]
    public void Dimensions_over_30000_pixels_throw_NotSupportedException(uint width, uint height)
    {
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => ImageData.FromBytes(Png(Header(width, height, 8, 6), ("IDAT", Zlib([0])), ("IEND", []))));
        Assert.Contains("30000", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Huge_but_legal_dimensions_with_little_data_fail_fast_without_allocating_the_image()
    {
        // 30000 x 30000 RGBA 16-bit cannot fit in one array: refused before decompression.
        Assert.Throws<NotSupportedException>(() => ImageData.FromBytes(Png(Header(30000, 30000, 16, 6), ("IDAT", Zlib([0])), ("IEND", []))));

        // 30000 x 30000 gray would be 900 MB: the tiny stream is found truncated without allocating it.
        long before = GC.GetAllocatedBytesForCurrentThread();
        Stopwatch watch = Stopwatch.StartNew();
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(Png(Header(30000, 30000, 8, 0), ("IDAT", Zlib(new byte[1000])), ("IEND", []))));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 10_000_000, "the decoder allocated the full image for a truncated stream");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData(2, 4)]
    [InlineData(3, 16)]
    [InlineData(4, 1)]
    [InlineData(6, 2)]
    [InlineData(0, 3)]
    [InlineData(5, 8)]
    [InlineData(7, 8)]
    public void Invalid_colour_type_and_depth_combinations_throw_InvalidDataException(int colorType, int depth) =>
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(Png(Header(13, 11, (byte)depth, (byte)colorType), ("IDAT", Zlib([0])), ("IEND", []))));

    [Fact]
    public void Structural_errors_throw_InvalidDataException()
    {
        byte[] row = new byte[(13 * 3) + 1];
        byte[] badFilter = [.. row];
        badFilter[0] = 7;
        (string, byte[]) header = Header(13, 1, 8, 2);

        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(Png(header, ("IDAT", Zlib(badFilter)), ("IEND", []))));
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(Png(("IDAT", Zlib(row)), header, ("IEND", []))));
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(Png(header, ("IEND", []))));
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(Png(Header(13, 1, 8, 3), ("IDAT", Zlib(new byte[14])), ("IEND", []))));
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(Png(Header(13, 1, 8, 3), ("PLTE", [1, 2]), ("IDAT", Zlib(new byte[14])), ("IEND", []))));
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(Png(("IHDR", new byte[12]), ("IEND", []))));
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(Png(header, header, ("IDAT", Zlib(row)), ("IEND", []))));
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes([.. PngDecoder.Signature]));
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes([.. PngDecoder.Signature, 0, 0, 0]));

        // Length field pointing far past the end of the file.
        byte[] png = Png(header, ("IDAT", Zlib(row)), ("IEND", []));
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(IndexOf(png, "IDAT"u8) - 4), 0xFFFFFFF0);
        Assert.Throws<InvalidDataException>(() => ImageData.FromBytes(png));
    }

    [Fact]
    public void A_palette_index_past_the_palette_is_painted_black_not_an_index_error()
    {
        byte[] indices = [0, 0, 1, 5];
        ImageData image = ImageData.FromBytes(Png(Header(3, 1, 8, 3), ("PLTE", [10, 20, 30, 40, 50, 60]), ("IDAT", Zlib(indices)), ("IEND", [])));
        Assert.Equal(new byte[] { 10, 20, 30, 40, 50, 60, 0, 0, 0 }, image.Data);
    }

    [Fact]
    public void Seeded_fuzzing_only_ever_throws_InvalidData_or_NotSupported()
    {
        string[] seeds = ["png-rgb-8.png", "png-rgba-16-adam7.png", "png-palette-2-adam7.png", "png-gray-1.png", "png-grayalpha-8-adam7.png", "png-gray-16-trns-adam7.png", "logo-rgba.png", "palette-2bit.png"];
        byte[][] inputs = [.. seeds.Select(s => Assets.Read("Images/" + s))];
        Random random = new(20261215);
        int decoded = 0, rejected = 0;
        List<Image> survivors = [];
        for (int iteration = 0; iteration < 1000; iteration++)
        {
            byte[] data = Mutate(inputs[iteration % inputs.Length], random);
            try
            {
                Image image = Image.FromBinaryData(data);
                Assert.InRange(image.Width, 1, PngDecoder.MaxDimension);
                Assert.InRange(image.Height, 1, PngDecoder.MaxDimension);
                decoded++;
                if (survivors.Count < 40)
                {
                    survivors.Add(image);
                }
            }
            catch (Exception error) when (error is InvalidDataException or NotSupportedException)
            {
                rejected++;
            }
            catch (Exception error)
            {
                throw new InvalidOperationException($"Iteration {iteration} ({seeds[iteration % seeds.Length]}) threw {error.GetType().Name}: {error.Message}", error);
            }
        }

        Assert.Equal(1000, decoded + rejected);
        Assert.True(decoded >= 15 && rejected >= 100, $"fuzzing not exercising both paths: {decoded} decoded, {rejected} rejected");

        // Whatever survived decoding must still produce a valid PDF.
        byte[] pdf = ImageDocuments.OnePagePerImage(survivors);
        Assets.Save("images-png-fuzz-survivors.pdf", pdf);
        using PdfDocument document = PdfDocument.Open(pdf);
        Assert.Equal(survivors.Count, document.GetPages().Sum(p => p.GetImages().Count()));
    }

    /// <summary>One to four random edits, biased towards the header and chunk lengths where parsers break.</summary>
    internal static byte[] Mutate(byte[] input, Random random)
    {
        List<byte> data = [.. input];
        int edits = random.Next(1, 5);
        for (int i = 0; i < edits && data.Count > 0; i++)
        {
            switch (random.Next(6))
            {
                case 0:
                    data[random.Next(Math.Min(data.Count, 40))] = (byte)random.Next(256);
                    break;
                case 1:
                    data[random.Next(data.Count)] = (byte)random.Next(256);
                    break;
                case 2:
                    data = data[..random.Next(data.Count)];
                    break;
                case 3:
                    data.InsertRange(random.Next(data.Count), Enumerable.Range(0, random.Next(1, 16)).Select(_ => (byte)random.Next(256)));
                    break;
                case 4:
                    int at = random.Next(data.Count);
                    data[at] ^= (byte)(1 << random.Next(8));
                    break;
                default:
                    int start = random.Next(data.Count);
                    data.RemoveRange(start, Math.Min(random.Next(1, 32), data.Count - start));
                    break;
            }
        }

        return [.. data];
    }

    private static int IndexOf(byte[] data, ReadOnlySpan<byte> value) => data.AsSpan().IndexOf(value);

    internal static (string, byte[]) Header(uint width, uint height, byte depth, byte colorType, byte interlace = 0)
    {
        byte[] header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header, width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), height);
        header[8] = depth;
        header[9] = colorType;
        header[12] = interlace;
        return ("IHDR", header);
    }

    /// <summary>A PNG from chunks; CRCs are left at zero (the decoder does not check them).</summary>
    internal static byte[] Png(params (string Type, byte[] Data)[] chunks)
    {
        using MemoryStream png = new();
        png.Write(PngDecoder.Signature);
        foreach ((string type, byte[] data) in chunks)
        {
            byte[] length = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
            png.Write(length);
            png.Write(System.Text.Encoding.ASCII.GetBytes(type));
            png.Write(data);
            png.Write(new byte[4]);
        }

        return png.ToArray();
    }

    internal static byte[] Zlib(byte[] data)
    {
        using MemoryStream output = new();
        using (ZLibStream zlib = new(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(data);
        }

        return output.ToArray();
    }
}
