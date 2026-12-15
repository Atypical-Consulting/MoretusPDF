using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using MoretusPDF.Fluent;
using MoretusPDF.Fonts;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

/// <summary>Helpers of the typography tests: rendering one block, reading raw PDF objects, kerning oracles.</summary>
internal static partial class Typography
{
    public const float Margin = 20;

    public static readonly DateTimeOffset Now = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);

    /// <summary>Renders <paramref name="content"/> on a single page with a 20 pt margin and a fixed clock.</summary>
    public static byte[] Render(Action<IContainer> content, float width = 500, float height = 400) =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(width, height);
            page.Margin(Margin);
            page.Content().Element(content);
        }))
        .WithMetadata(new DocumentMetadata { TimeProvider = new FixedClock(Now) })
        .GeneratePdf();

    public static OpenTypeFont Font(string file) => OpenTypeFont.Load(Assets.Read($"Fonts/{file}"))[0];

    /// <summary>Letters PdfPig extracts, without the spaces it synthesizes.</summary>
    public static IReadOnlyList<Letter> Glyphs(byte[] pdf) => [.. Pdf.Letters(pdf).Where(l => !string.IsNullOrWhiteSpace(l.Value))];

    /// <summary>HarfBuzz kerning of every pair listed in an oracle file (see Assets/Kerning/README.md).</summary>
    public static Dictionary<(int Left, int Right), int> Oracle(string file)
    {
        Dictionary<(int, int), int> pairs = [];
        foreach (string line in File.ReadLines(Assets.Path($"Kerning/{file}")).Where(l => l.Length > 0))
        {
            string[] parts = line.Split(' ');
            pairs[(int.Parse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture), int.Parse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture))] =
                int.Parse(parts[2], CultureInfo.InvariantCulture);
        }

        return pairs;
    }

    /// <summary>The characters the oracles cover.</summary>
    public static IEnumerable<int> OracleCharacters() => Enumerable.Range(0x21, 0x7E - 0x21 + 1).Concat(Enumerable.Range(0xC0, 0x40));

    /// <summary>Raw dictionary text of every indirect object.</summary>
    public static Dictionary<int, string> Objects(byte[] pdf)
    {
        string text = Encoding.Latin1.GetString(pdf);
        Dictionary<int, string> objects = [];
        foreach (Match match in ObjectHeader().Matches(text))
        {
            int start = match.Index + match.Length;
            int end = text.IndexOf("\nendobj", start, StringComparison.Ordinal);
            int stream = text.IndexOf("\nstream\n", start, StringComparison.Ordinal);
            objects[int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)] = text[start..(stream >= 0 && stream < end ? stream : end)];
        }

        return objects;
    }

    /// <summary>Decoded data of a stream object (FlateDecode or raw).</summary>
    public static byte[] Stream(byte[] pdf, int objectNumber)
    {
        string text = Encoding.Latin1.GetString(pdf);
        int header = text.IndexOf($"\n{objectNumber} 0 obj\n", StringComparison.Ordinal);
        int start = text.IndexOf("\nstream\n", header, StringComparison.Ordinal) + "\nstream\n".Length;
        string dictionary = text[header..start];
        int length = int.Parse(LengthEntry().Match(dictionary).Groups[1].Value, CultureInfo.InvariantCulture);
        byte[] data = pdf.AsSpan(start, length).ToArray();
        if (!dictionary.Contains("/FlateDecode", StringComparison.Ordinal))
        {
            return data;
        }

        using ZLibStream zlib = new(new MemoryStream(data), CompressionMode.Decompress);
        using MemoryStream output = new();
        zlib.CopyTo(output);
        return output.ToArray();
    }

    /// <summary>Concatenated, decoded content streams of every page.</summary>
    public static string Content(byte[] pdf)
    {
        StringBuilder content = new();
        foreach (string dictionary in Objects(pdf).Values.Where(d => d.Contains("/Type /Page ", StringComparison.Ordinal)))
        {
            foreach (Match reference in ContentsEntry().Matches(dictionary))
            {
                content.Append(Encoding.Latin1.GetString(Stream(pdf, int.Parse(reference.Groups[1].Value, CultureInfo.InvariantCulture))));
            }
        }

        return content.ToString();
    }

    /// <summary>Object number referenced by <paramref name="key"/> (e.g. "/FontFile3") in each object that has it.</summary>
    public static IReadOnlyList<int> References(byte[] pdf, string key) =>
        [.. Objects(pdf).Values.Select(d => Regex.Match(d, Regex.Escape(key) + @" (\d+) 0 R")).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))];

    [GeneratedRegex(@"\n(\d+) 0 obj\n")]
    private static partial Regex ObjectHeader();

    [GeneratedRegex(@"/Length (\d+)")]
    private static partial Regex LengthEntry();

    [GeneratedRegex(@"/Contents (\d+) 0 R")]
    private static partial Regex ContentsEntry();
}
