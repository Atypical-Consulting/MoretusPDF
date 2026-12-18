using System.IO.Compression;
using System.Text;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>
/// Files for the page's "Try with sample files" button: a landscape PNG, an SVG badge, a portrait PNG and one
/// deliberately damaged PNG, to show that a bad file is named and does not stop the others. Deterministic.
/// </summary>
public static class ImageSamples
{
    /// <summary>sunrise.png, badge.svg, portrait.png and scan-damaged.png.</summary>
    public static IReadOnlyList<ImageInput> Create()
    {
        byte[] portrait = Png(320, 480, (x, y) => (x / 40 + y / 40) % 2 == 0 ? (0x0F, 0x4C, 0x5C) : (0xE3, 0xB5, 0x05));
        byte[] damaged = Png(64, 64, (x, y) => (x * 4, y * 4, 128));
        return
        [
            new ImageInput("sunrise.png", Png(480, 320, (x, y) => (255 - (y * 255 / 320), 90 + (x * 100 / 480), 60 + (y * 150 / 320)))),
            new ImageInput("badge.svg", Encoding.UTF8.GetBytes(Badge)),
            new ImageInput("portrait.png", portrait),
            new ImageInput("scan-damaged.png", damaged[..(damaged.Length / 2)]),
        ];
    }

    private const string Badge =
        "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"400\" height=\"400\" viewBox=\"0 0 400 400\">" +
        "<circle cx=\"200\" cy=\"200\" r=\"180\" fill=\"#0F4C5C\"/>" +
        "<circle cx=\"200\" cy=\"200\" r=\"140\" fill=\"none\" stroke=\"#E3B505\" stroke-width=\"12\"/>" +
        "<path d=\"M120 240 L200 120 L280 240 Z\" fill=\"#E3B505\"/>" +
        "<rect x=\"150\" y=\"260\" width=\"100\" height=\"20\" rx=\"10\" fill=\"#FFFFFF\"/>" +
        "</svg>";

    // A minimal 8-bit RGB PNG: one filter byte per row, deflated.
    private static byte[] Png(int width, int height, Func<int, int, (int R, int G, int B)> pixel)
    {
        using MemoryStream raw = new();
        for (int y = 0; y < height; y++)
        {
            raw.WriteByte(0);
            for (int x = 0; x < width; x++)
            {
                (int r, int g, int b) = pixel(x, y);
                raw.WriteByte((byte)r);
                raw.WriteByte((byte)g);
                raw.WriteByte((byte)b);
            }
        }

        using MemoryStream compressed = new();
        using (ZLibStream zlib = new(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlib.Write(raw.ToArray());
        }

        using MemoryStream png = new();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        byte[] header = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // bit depth
        header[9] = 2; // RGB
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        byte[] length = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        png.Write(length);
        byte[] body = [.. Encoding.ASCII.GetBytes(type), .. data];
        png.Write(body);
        byte[] crc = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(body));
        png.Write(crc);
    }

    private static uint Crc32(byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte value in data)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }
        }

        return ~crc;
    }
}
