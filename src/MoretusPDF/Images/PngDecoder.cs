using System.Buffers.Binary;
using System.IO.Compression;

namespace MoretusPDF.Images;

/// <summary>
/// PNG decoder: every colour type and bit depth, Adam7 interlacing, palette and colour-key
/// transparency. 16-bit images keep their 16 bits. Damaged files throw
/// <see cref="InvalidDataException"/> and unsupported ones <see cref="NotSupportedException"/>.
/// Chunk CRCs are not checked, like most viewers.
/// </summary>
internal static class PngDecoder
{
    /// <summary>Largest accepted width or height, in pixels.</summary>
    public const int MaxDimension = 30000;

    private static readonly (int X, int Y, int DX, int DY)[] SinglePass = [(0, 0, 1, 1)];

    private static readonly (int X, int Y, int DX, int DY)[] Adam7 =
        [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];

    public static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static ImageData Decode(ReadOnlySpan<byte> png)
    {
        if (!png.StartsWith(Signature))
        {
            throw new NotSupportedException("The data does not start with a PNG signature.");
        }

        Header? header = null;
        byte[] palette = [];
        byte[] transparency = [];
        using MemoryStream compressed = new();
        int position = Signature.Length;
        while (position < png.Length)
        {
            if (png.Length - position < 12)
            {
                throw new InvalidDataException($"Invalid PNG: truncated chunk at offset {position}.");
            }

            uint length = BinaryPrimitives.ReadUInt32BigEndian(png[position..]);
            ReadOnlySpan<byte> type = png.Slice(position + 4, 4);
            if (length > (uint)(png.Length - position - 12))
            {
                throw new InvalidDataException($"Invalid PNG: chunk '{System.Text.Encoding.ASCII.GetString(type)}' at offset {position} is truncated.");
            }

            ReadOnlySpan<byte> chunk = png.Slice(position + 8, (int)length);
            position += 12 + (int)length;
            if (header is null && !type.SequenceEqual("IHDR"u8))
            {
                throw new InvalidDataException("Invalid PNG: the first chunk must be IHDR.");
            }

            if (type.SequenceEqual("IHDR"u8))
            {
                header = header is null ? ReadHeader(chunk) : throw new InvalidDataException("Invalid PNG: duplicate IHDR chunk.");
            }
            else if (type.SequenceEqual("PLTE"u8))
            {
                palette = chunk.Length % 3 == 0 && chunk.Length is > 0 and <= 768 ? chunk.ToArray() : throw new InvalidDataException($"Invalid PNG: palette of {chunk.Length} bytes.");
            }
            else if (type.SequenceEqual("tRNS"u8))
            {
                transparency = chunk.ToArray();
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                compressed.Write(chunk);
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                break;
            }
        }

        if (header is not Header h)
        {
            throw new InvalidDataException("Invalid PNG: no IHDR chunk.");
        }

        if (compressed.Length == 0)
        {
            throw new InvalidDataException("Invalid PNG: no image data (IDAT).");
        }

        if (h.ColorType == 3 && palette.Length == 0)
        {
            throw new InvalidDataException("Invalid PNG: indexed-colour image without a palette (PLTE).");
        }

        return Pixels(h, palette, transparency, compressed.ToArray());
    }

    private static Header ReadHeader(ReadOnlySpan<byte> chunk)
    {
        if (chunk.Length != 13)
        {
            throw new InvalidDataException("Invalid PNG: IHDR chunk must be 13 bytes long.");
        }

        uint width = BinaryPrimitives.ReadUInt32BigEndian(chunk);
        uint height = BinaryPrimitives.ReadUInt32BigEndian(chunk[4..]);
        int depth = chunk[8];
        int colorType = chunk[9];
        if (width == 0 || height == 0)
        {
            throw new InvalidDataException($"Invalid PNG: dimensions {width}x{height}.");
        }

        if (width > MaxDimension || height > MaxDimension)
        {
            throw new NotSupportedException($"PNG image of {width}x{height} pixels exceeds the {MaxDimension}-pixel limit.");
        }

        bool valid = colorType switch
        {
            0 => depth is 1 or 2 or 4 or 8 or 16,
            3 => depth is 1 or 2 or 4 or 8,
            2 or 4 or 6 => depth is 8 or 16,
            _ => false,
        };
        if (!valid)
        {
            throw new InvalidDataException($"Invalid PNG: colour type {colorType} with bit depth {depth}.");
        }

        if (chunk[10] != 0 || chunk[11] != 0 || chunk[12] > 1)
        {
            throw new InvalidDataException($"Invalid PNG: compression {chunk[10]}, filter {chunk[11]} or interlace {chunk[12]} method.");
        }

        return new Header((int)width, (int)height, depth, colorType, chunk[12] == 1);
    }

    private static ImageData Pixels(Header h, byte[] palette, byte[] transparency, byte[] compressed)
    {
        int channels = h.ColorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        int bitsPerPixel = channels * h.Depth;
        int bytesPerPixel = Math.Max(1, bitsPerPixel / 8);
        (int X, int Y, int DX, int DY)[] passes = h.Interlaced ? Adam7 : SinglePass;

        long rawLength = 0;
        foreach ((int x0, int y0, int dx, int dy) in passes)
        {
            (long passWidth, long passHeight) = (((long)h.Width - x0 + dx - 1) / dx, ((long)h.Height - y0 + dy - 1) / dy);
            rawLength += passWidth > 0 && passHeight > 0 ? (((passWidth * bitsPerPixel) + 7) / 8 + 1) * passHeight : 0;
        }

        // Palette images are expanded to 8-bit RGB; other images keep 8 or 16 bits (1, 2 and 4 bits become 8).
        int outDepth = h.Depth == 16 ? 16 : 8;
        int bytesPerSample = outDepth / 8;
        int components = h.ColorType is 2 or 3 or 6 ? 3 : 1;
        long pixels = (long)h.Width * h.Height;
        if (rawLength > Array.MaxLength || pixels * components * bytesPerSample > Array.MaxLength)
        {
            throw new NotSupportedException($"PNG image of {h.Width}x{h.Height} pixels is too large to embed.");
        }

        byte[] raw = Inflate(compressed, (int)rawLength);
        byte[] samples = new byte[pixels * components * bytesPerSample];
        byte[] alpha = new byte[pixels * bytesPerSample];
        int[]? key = ColorKey(h, transparency);
        int colorChannels = h.ColorType is 2 or 6 ? 3 : 1;
        int alphaMax = (1 << h.Depth) - 1;
        bool hasAlpha = false;

        int offset = 0;
        foreach ((int x0, int y0, int dx, int dy) in passes)
        {
            int passWidth = (h.Width - x0 + dx - 1) / dx;
            int passHeight = (h.Height - y0 + dy - 1) / dy;
            if (passWidth <= 0 || passHeight <= 0)
            {
                continue;
            }

            int stride = ((passWidth * bitsPerPixel) + 7) / 8;
            Unfilter(raw, offset, stride, passHeight, bytesPerPixel);
            for (int py = 0; py < passHeight; py++)
            {
                int row = offset + (py * (stride + 1)) + 1;
                for (int px = 0; px < passWidth; px++)
                {
                    int pixel = ((y0 + (py * dy)) * h.Width) + x0 + (px * dx);
                    int a;
                    if (h.ColorType == 3)
                    {
                        int index = Sample(raw, row, px, h.Depth, 0, 1);
                        for (int c = 0; c < 3; c++)
                        {
                            // An index past the palette is an encoder error; libpng also paints it black.
                            int entry = (index * 3) + c;
                            samples[(pixel * 3) + c] = entry < palette.Length ? palette[entry] : (byte)0;
                        }

                        a = index < transparency.Length ? transparency[index] : 255;
                        alpha[pixel] = (byte)a;
                        hasAlpha |= a != 255;
                        continue;
                    }

                    bool keyMatch = key is not null;
                    for (int c = 0; c < colorChannels; c++)
                    {
                        int value = Sample(raw, row, px, h.Depth, c, channels);
                        Put(samples, (pixel * colorChannels) + c, value, h.Depth);
                        keyMatch &= key is not null && key[c] == value;
                    }

                    a = h.ColorType is 4 or 6 ? Sample(raw, row, px, h.Depth, colorChannels, channels) : keyMatch ? 0 : alphaMax;
                    Put(alpha, pixel, a, h.Depth);
                    hasAlpha |= a != alphaMax;
                }
            }

            offset += (stride + 1) * passHeight;
        }

        return ImageData.Raster(h.Width, h.Height, components, outDepth, samples, hasAlpha ? alpha : null);
    }

    /// <summary>tRNS of a gray or RGB image: the one colour (16-bit samples) that is fully transparent.</summary>
    private static int[]? ColorKey(Header h, byte[] transparency)
    {
        int count = h.ColorType switch { 0 => 1, 2 => 3, _ => 0 };
        if (count == 0 || transparency.Length < count * 2)
        {
            return null;
        }

        int[] key = new int[count];
        for (int c = 0; c < count; c++)
        {
            key[c] = (transparency[c * 2] << 8) | transparency[(c * 2) + 1];
        }

        return key;
    }

    private static byte[] Inflate(byte[] data, int expected)
    {
        // Grows with the data actually present, so a small file claiming huge dimensions fails fast
        // instead of allocating the full image first.
        using ZLibStream zlib = new(new MemoryStream(data), CompressionMode.Decompress);
        using MemoryStream output = new((int)Math.Min(expected, Math.Max(data.Length, 1024L) * 4));
        byte[] buffer = new byte[81920];
        while (output.Length < expected)
        {
            int read;
            try
            {
                read = zlib.Read(buffer, 0, (int)Math.Min(buffer.Length, expected - output.Length));
            }
            catch (IOException error)
            {
                // ZLibException (for example a preset dictionary, which PNG forbids) is an IOException.
                throw new InvalidDataException("Invalid PNG: the compressed image data is damaged.", error);
            }

            if (read == 0)
            {
                throw new InvalidDataException($"Invalid PNG: image data is truncated ({output.Length} of {expected} bytes).");
            }

            output.Write(buffer, 0, read);
        }

        return output.ToArray();
    }

    private static void Unfilter(byte[] raw, int offset, int stride, int height, int bpp)
    {
        for (int y = 0; y < height; y++)
        {
            int row = offset + (y * (stride + 1));
            int previous = row - (stride + 1);
            byte filter = raw[row];
            if (filter > 4)
            {
                throw new InvalidDataException($"Invalid PNG: filter type {filter}.");
            }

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
                    _ => (byte)Paeth(left, up, upLeft),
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

    /// <summary>Stores a sample: 16-bit big-endian as is, otherwise scaled exactly to 8 bits.</summary>
    private static void Put(byte[] target, int index, int value, int depth)
    {
        if (depth == 16)
        {
            target[index * 2] = (byte)(value >> 8);
            target[(index * 2) + 1] = (byte)value;
        }
        else
        {
            target[index] = (byte)(value * 255 / ((1 << depth) - 1));
        }
    }

    private readonly record struct Header(int Width, int Height, int Depth, int ColorType, bool Interlaced);
}
