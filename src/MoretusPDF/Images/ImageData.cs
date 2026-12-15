using System.Buffers.Binary;
using System.IO.Compression;
using MoretusPDF.Pdf;

namespace MoretusPDF.Images;

/// <summary>A decoded raster image: 8-bit gray or RGB samples, plus an optional 8-bit alpha channel.</summary>
internal sealed class ImageData
{
    private ImageData(int width, int height, int components, byte[] samples, byte[]? alpha)
    {
        Width = width;
        Height = height;
        Components = components;
        Samples = samples;
        Alpha = alpha;
    }

    public int Width { get; }

    public int Height { get; }

    public int Components { get; }

    public byte[] Samples { get; }

    public byte[]? Alpha { get; }

    public int Write(PdfWriter writer)
    {
        string smask = string.Empty;
        if (Alpha is not null)
        {
            int mask = writer.AddStream($" /Type /XObject /Subtype /Image /Width {Width} /Height {Height} /ColorSpace /DeviceGray /BitsPerComponent 8", Alpha);
            smask = $" /SMask {mask} 0 R";
        }

        string colorSpace = Components == 1 ? "/DeviceGray" : "/DeviceRGB";
        return writer.AddStream($" /Type /XObject /Subtype /Image /Width {Width} /Height {Height} /ColorSpace {colorSpace} /BitsPerComponent 8{smask}", Samples);
    }

    /// <summary>Decodes a PNG file (all colour types and bit depths, non-interlaced).</summary>
    public static ImageData FromPng(ReadOnlySpan<byte> png)
    {
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (png.Length < 33 || !png[..8].SequenceEqual(signature))
        {
            throw new NotSupportedException("Only PNG images are supported (the data does not start with a PNG signature).");
        }

        int width = 0, height = 0, depth = 0, colorType = 0;
        byte[] palette = [];
        byte[] transparency = [];
        using MemoryStream compressed = new();
        int position = 8;
        while (position + 8 <= png.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png[position..]);
            string type = System.Text.Encoding.ASCII.GetString(png.Slice(position + 4, 4));
            ReadOnlySpan<byte> chunk = png.Slice(position + 8, length);
            switch (type)
            {
                case "IHDR":
                    width = BinaryPrimitives.ReadInt32BigEndian(chunk);
                    height = BinaryPrimitives.ReadInt32BigEndian(chunk[4..]);
                    depth = chunk[8];
                    colorType = chunk[9];
                    if (chunk[12] != 0)
                    {
                        // ponytail: Adam7 interlacing not decoded; re-encode the PNG non-interlaced.
                        throw new NotSupportedException("Interlaced PNG images are not supported.");
                    }

                    break;
                case "PLTE":
                    palette = chunk.ToArray();
                    break;
                case "tRNS":
                    transparency = chunk.ToArray();
                    break;
                case "IDAT":
                    compressed.Write(chunk);
                    break;
                default:
                    break;
            }

            position += 12 + length;
        }

        int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new NotSupportedException($"Unknown PNG colour type {colorType}.") };
        int bitsPerPixel = channels * depth;
        int stride = ((width * bitsPerPixel) + 7) / 8;
        int bytesPerPixel = Math.Max(1, bitsPerPixel / 8);
        byte[] raw = Inflate(compressed.ToArray(), (stride + 1) * height);
        Unfilter(raw, stride, height, bytesPerPixel);

        bool color = colorType is 2 or 6 || (colorType == 3 && palette.Length > 0);
        int components = color ? 3 : 1;
        byte[] samples = new byte[width * height * components];
        byte[] alpha = new byte[width * height];
        bool hasAlpha = false;
        for (int y = 0; y < height; y++)
        {
            int row = (y * (stride + 1)) + 1;
            for (int x = 0; x < width; x++)
            {
                int pixel = (y * width) + x;
                byte a = 255;
                switch (colorType)
                {
                    case 3:
                        int index = Sample(raw, row, x, depth, 0, 1);
                        samples[pixel * 3] = palette.ElementAtOrDefault(index * 3);
                        samples[(pixel * 3) + 1] = palette.ElementAtOrDefault((index * 3) + 1);
                        samples[(pixel * 3) + 2] = palette.ElementAtOrDefault((index * 3) + 2);
                        a = index < transparency.Length ? transparency[index] : (byte)255;
                        break;
                    case 0 or 4:
                        int gray = Sample(raw, row, x, depth, 0, channels);
                        samples[pixel] = Scale(gray, depth);
                        a = colorType == 4 ? Scale(Sample(raw, row, x, depth, 1, channels), depth) : TransparentGray(transparency, gray) ? (byte)0 : (byte)255;
                        break;
                    default:
                        int r = Sample(raw, row, x, depth, 0, channels);
                        int g = Sample(raw, row, x, depth, 1, channels);
                        int b = Sample(raw, row, x, depth, 2, channels);
                        samples[pixel * 3] = Scale(r, depth);
                        samples[(pixel * 3) + 1] = Scale(g, depth);
                        samples[(pixel * 3) + 2] = Scale(b, depth);
                        a = colorType == 6 ? Scale(Sample(raw, row, x, depth, 3, channels), depth) : TransparentRgb(transparency, r, g, b) ? (byte)0 : (byte)255;
                        break;
                }

                alpha[pixel] = a;
                hasAlpha |= a != 255;
            }
        }

        return new ImageData(width, height, components, samples, hasAlpha ? alpha : null);
    }

    private static byte[] Inflate(byte[] data, int expected)
    {
        using ZLibStream zlib = new(new MemoryStream(data), CompressionMode.Decompress);
        byte[] result = new byte[expected];
        zlib.ReadAtLeast(result, expected, throwOnEndOfStream: true);
        return result;
    }

    private static void Unfilter(byte[] raw, int stride, int height, int bpp)
    {
        for (int y = 0; y < height; y++)
        {
            int row = y * (stride + 1);
            int previous = row - (stride + 1);
            byte filter = raw[row];
            for (int i = 1; i <= stride; i++)
            {
                int left = i > bpp ? raw[row + i - bpp] : 0;
                int up = y > 0 ? raw[previous + i] : 0;
                int upLeft = y > 0 && i > bpp ? raw[previous + i - bpp] : 0;
                raw[row + i] += filter switch
                {
                    0 => 0,
                    1 => (byte)left,
                    2 => (byte)up,
                    3 => (byte)((left + up) / 2),
                    4 => (byte)Paeth(left, up, upLeft),
                    _ => throw new InvalidDataException($"Invalid PNG filter type {filter}."),
                };
            }
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static int Sample(byte[] raw, int row, int x, int depth, int channel, int channels)
    {
        int index = (x * channels) + channel;
        return depth switch
        {
            16 => (raw[row + (index * 2)] << 8) | raw[row + (index * 2) + 1],
            8 => raw[row + index],
            _ => (raw[row + (index * depth / 8)] >> (8 - depth - (index * depth % 8))) & ((1 << depth) - 1),
        };
    }

    private static byte Scale(int value, int depth) => depth switch
    {
        16 => (byte)(value >> 8),
        8 => (byte)value,
        _ => (byte)(value * 255 / ((1 << depth) - 1)),
    };

    private static bool TransparentGray(byte[] trns, int gray) => trns.Length >= 2 && ((trns[0] << 8) | trns[1]) == gray;

    private static bool TransparentRgb(byte[] trns, int r, int g, int b) =>
        trns.Length >= 6 && ((trns[0] << 8) | trns[1]) == r && ((trns[2] << 8) | trns[3]) == g && ((trns[4] << 8) | trns[5]) == b;
}
