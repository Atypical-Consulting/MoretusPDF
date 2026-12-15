using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using MoretusPDF.Fluent;
using MoretusPDF.Images;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>Pixel formula of the generated PNG assets (mirror of Assets/Images/generate_images.py).</summary>
internal static class PngAssets
{
    public const int Width = 13;
    public const int Height = 11;

    public static int Value(int x, int y, int c, int depth) =>
        (int)((((long)x * 1031) + ((long)y * 7919) + ((long)c * 104729) + ((long)x * y * 31)) & 0xFFFFFFFF) % (1 << depth);

    public static (byte R, byte G, byte B) PaletteEntry(int i) => ((byte)(i * 67 % 256), (byte)(i * 151 % 256), (byte)(i * 13 % 256));

    public static int PaletteAlpha(int i) => i * 97 % 256;

    /// <summary>Samples and alpha the decoder must emit for asset (colourType, depth): 16-bit kept, lower depths scaled to 8.</summary>
    public static (byte[] Samples, byte[]? Alpha, int Bits) Expected(int colorType, int depth, int width = Width, int height = Height)
    {
        int bits = depth == 16 ? 16 : 8;
        int colorChannels = colorType is 2 or 6 ? 3 : 1;
        List<byte> samples = [];
        List<byte> alpha = [];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (colorType == 3)
                {
                    int index = Value(x, y, 0, depth);
                    (byte r, byte g, byte b) = PaletteEntry(index);
                    samples.AddRange([r, g, b]);
                    alpha.Add((byte)(index < (1 << depth) / 2 ? PaletteAlpha(index) : 255));
                    continue;
                }

                for (int c = 0; c < colorChannels; c++)
                {
                    Put(samples, Value(x, y, c, depth), depth);
                }

                if (colorType is 4 or 6)
                {
                    Put(alpha, Value(x, y, colorChannels, depth), depth);
                }
            }
        }

        return ([.. samples], colorType is 3 or 4 or 6 ? [.. alpha] : null, colorType == 3 ? 8 : bits);
    }

    private static void Put(List<byte> target, int value, int depth)
    {
        if (depth == 16)
        {
            target.Add((byte)(value >> 8));
            target.Add((byte)value);
        }
        else
        {
            target.Add((byte)(value * 255 / ((1 << depth) - 1)));
        }
    }

    public static IEnumerable<(string Name, int ColorType, int Depth)> All()
    {
        (int, int)[] specs = [(0, 1), (0, 2), (0, 4), (0, 8), (0, 16), (2, 8), (2, 16), (4, 8), (4, 16), (6, 8), (6, 16), (3, 1), (3, 2), (3, 4), (3, 8)];
        Dictionary<int, string> names = new() { [0] = "gray", [2] = "rgb", [3] = "palette", [4] = "grayalpha", [6] = "rgba" };
        foreach ((int colorType, int depth) in specs)
        {
            yield return ($"png-{names[colorType]}-{depth}.png", colorType, depth);
            yield return ($"png-{names[colorType]}-{depth}-adam7.png", colorType, depth);
        }
    }
}

/// <summary>Reads the objects of a PDF written by MoretusPDF without PdfPig, to check what was really emitted.</summary>
internal static partial class RawPdf
{
    /// <summary>Every stream of the file: its dictionary text and its data, inflated when FlateDecode.</summary>
    public static IReadOnlyList<(string Dictionary, byte[] Data)> Streams(byte[] pdf)
    {
        string text = Encoding.Latin1.GetString(pdf);
        List<(string, byte[])> streams = [];
        foreach (Match match in StreamHead().Matches(text))
        {
            string dictionary = match.Groups["dict"].Value;
            int length = int.Parse(LengthEntry().Match(dictionary).Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            byte[] data = pdf.AsSpan(match.Index + match.Length, length).ToArray();
            if (dictionary.Contains("/FlateDecode", StringComparison.Ordinal))
            {
                using ZLibStream zlib = new(new MemoryStream(data), CompressionMode.Decompress);
                using MemoryStream output = new();
                zlib.CopyTo(output);
                data = output.ToArray();
            }

            streams.Add((dictionary, data));
        }

        return streams;
    }

    /// <summary>Concatenated page content streams (the streams without /Type, /Subtype or /Length1).</summary>
    public static string Content(byte[] pdf) => string.Concat(Streams(pdf)
        .Where(s => !s.Dictionary.Contains("/Subtype", StringComparison.Ordinal) && !s.Dictionary.Contains("/Length1", StringComparison.Ordinal) && !s.Dictionary.Contains("/Type", StringComparison.Ordinal))
        .Select(s => Encoding.Latin1.GetString(s.Data))
        .Where(s => !s.Contains("begincmap", StringComparison.Ordinal)));

    /// <summary>Image XObjects actually written (soft masks included).</summary>
    public static int ImageObjects(byte[] pdf) => Streams(pdf).Count(s => s.Dictionary.Contains("/Subtype /Image", StringComparison.Ordinal));

    [GeneratedRegex(@"\d+ 0 obj\n(?<dict><<[^\n]*>>)\nstream\n")]
    private static partial Regex StreamHead();

    [GeneratedRegex(@"/Length (\d+)>>$")]
    private static partial Regex LengthEntry();
}

/// <summary>
/// Rasterizes page 1 with the macOS PDF renderer (sips) and decodes the PNG with MoretusPDF's own
/// decoder. Only available on macOS: the tests using it are skipped elsewhere.
/// </summary>
internal static class Raster
{
    public static bool Available => OperatingSystem.IsMacOS() && File.Exists("/usr/bin/sips");

    public static RasterImage Page1(byte[] pdf, string name)
    {
        // A private directory per call: test runs (both TFMs run in parallel) never share a file.
        DirectoryInfo directory = Directory.CreateTempSubdirectory("MoretusPDF.Tests-raster-");
        try
        {
            string input = Path.Combine(directory.FullName, name + ".pdf");
            string output = Path.Combine(directory.FullName, name + ".png");
            File.WriteAllBytes(input, pdf);
            using (Process process = Process.Start(new ProcessStartInfo("/usr/bin/sips", ["-s", "format", "png", input, "--out", output]) { RedirectStandardOutput = true, RedirectStandardError = true })!)
            {
                process.StandardOutput.ReadToEnd();
                process.StandardError.ReadToEnd();
                process.WaitForExit();
                Assert.Equal(0, process.ExitCode);
            }

            ImageData png = ImageData.FromBytes(File.ReadAllBytes(output));
            Assert.Equal(8, png.BitsPerComponent);
            return new RasterImage(png);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}

internal sealed class RasterImage(ImageData png)
{
    public int Width => png.Width;

    public int Height => png.Height;

    /// <summary>RGB of a pixel, composited over white when the rasterizer left it transparent.</summary>
    public (int R, int G, int B) Pixel(int x, int y)
    {
        int index = (y * png.Width) + x;
        int a = png.SoftMask?.Data[index] ?? 255;
        int Over(int value) => ((value * a) + (255 * (255 - a)) + 127) / 255;
        return png.ColorSpace == "/DeviceGray"
            ? (Over(png.Data[index]), Over(png.Data[index]), Over(png.Data[index]))
            : (Over(png.Data[index * 3]), Over(png.Data[(index * 3) + 1]), Over(png.Data[(index * 3) + 2]));
    }
}

internal static class ImageDocuments
{
    /// <summary>One page per image, each image drawn at a fixed size.</summary>
    public static byte[] OnePagePerImage(IEnumerable<Image> images) => Document.Create(container =>
    {
        foreach (Image image in images)
        {
            container.Page(page =>
            {
                page.Size(300, 300);
                page.Margin(10);
                page.Content().Width(130).Image(image);
            });
        }
    }).GeneratePdf();
}
