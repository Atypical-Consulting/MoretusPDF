using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace MoretusPDF.Pdf;

/// <summary>
/// Narrow repairs for damage that qpdf and PDFium tolerate but PdfPig does not. Each repair only
/// touches bytes that are certainly wrong, keeps every offset unchanged when it can, and is
/// deterministic.
/// </summary>
internal static partial class PdfRepair
{
    private static readonly byte[] StreamKeyword = "stream"u8.ToArray();
    private static readonly byte[] EndStreamKeyword = "endstream"u8.ToArray();
    private static readonly byte[] LengthKey = "/Length"u8.ToArray();

    /// <summary>
    /// Fixes a stream <c>/Length</c> that PdfPig cannot recover from, although qpdf and PDFium
    /// search for <c>endstream</c>: a direct length running past the end of the file, or an
    /// indirect length whose object is absent from a file without object streams. The entry is
    /// replaced, padded with spaces to the same width (so no offset moves), by the distance to the
    /// next <c>endstream</c>. Returns the input itself when nothing needs repair.
    /// </summary>
    public static byte[] StreamLengths(byte[] pdf)
    {
        byte[]? repaired = null;
        HashSet<long>? objects = null;
        bool scanned = false;
        int search = 0;
        while (search < pdf.Length)
        {
            int keyword = pdf.AsSpan(search).IndexOf(StreamKeyword);
            if (keyword < 0)
            {
                break;
            }

            keyword += search;
            search = keyword + StreamKeyword.Length;
            if (keyword >= 3 && pdf.AsSpan(keyword - 3, 3).SequenceEqual("end"u8))
            {
                continue;
            }

            int start = search;
            start += start < pdf.Length && pdf[start] == '\r' ? 1 : 0;
            start += start < pdf.Length && pdf[start] == '\n' ? 1 : 0;
            if (LengthEntry(pdf, keyword) is not LengthValue entry)
            {
                continue;
            }

            if (entry.Reference is not null && !scanned)
            {
                objects = ObjectNumbers(pdf);
                scanned = true;
            }

            bool broken = entry.Reference is long number
                ? objects is not null && !objects.Contains(number)
                : start + entry.Length > pdf.Length;
            int end = pdf.AsSpan(start).IndexOf(EndStreamKeyword);
            if (!broken)
            {
                // Plausible length: skip the (possibly binary) data, never scan it as PDF syntax. An
                // indirect length is not resolved here, so skip to the next endstream.
                search = entry.Reference is null ? (int)(start + entry.Length) : end < 0 ? pdf.Length : start + end;
                continue;
            }

            if (end < 0)
            {
                break;
            }

            int actual = end;
            actual -= actual > 0 && pdf[start + actual - 1] == '\n' ? 1 : 0;
            actual -= actual > 0 && pdf[start + actual - 1] == '\r' ? 1 : 0;
            string digits = actual.ToString(CultureInfo.InvariantCulture);
            if (digits.Length <= entry.Width)
            {
                repaired ??= (byte[])pdf.Clone();
                Encoding.ASCII.GetBytes(digits.PadRight(entry.Width)).CopyTo(repaired, entry.At);
            }

            search = start + end;
        }

        return repaired ?? pdf;
    }

    /// <summary>
    /// When the file has no trailer at all (no xref, no <c>trailer</c>, no <c>startxref</c>), appends
    /// one pointing at the last catalog found in the body, as qpdf and pdf.js do when they rebuild
    /// the cross-reference table. Returns null when no catalog can be found.
    /// </summary>
    public static byte[]? WithTrailer(byte[] pdf)
    {
        string text = Encoding.Latin1.GetString(pdf);
        Match? last = null;
        foreach (Match match in Catalog().Matches(text))
        {
            last = match;
        }

        if (last is null)
        {
            return null;
        }

        long size = 0;
        foreach (Match match in ObjectHeader().Matches(text))
        {
            size = Math.Max(size, long.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture) + 1);
        }

        byte[] trailer = Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"\ntrailer\n<< /Size {size} /Root {last.Groups[1].Value} {last.Groups[2].Value} R >>\n%%EOF\n"));
        return [.. pdf, .. trailer];
    }

    /// <summary>
    /// True when Flate data decodes without error (a truncated stream counts as decoded, as viewers
    /// show what it holds). Corrupt data is what PdfPig silently passes through undecoded, qpdf
    /// reports as a decode error and PDFium shows as nothing, wherever in the data the damage starts.
    /// </summary>
    public static bool Inflates(ReadOnlySpan<byte> data) => InflatedLength(data) >= 0;

    /// <summary>Number of bytes Flate data decodes to, or -1 when it is corrupt (see <see cref="Inflates"/>).</summary>
    public static long InflatedLength(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0)
        {
            return 0;
        }

        // zlib header (deflate method, valid check bits) is optional in practice: try raw deflate too.
        bool zlib = data.Length >= 2 && (data[0] & 0x0F) == 8 && ((data[0] << 8) | data[1]) % 31 == 0;
        using MemoryStream input = new(data[(zlib ? 2 : 0)..].ToArray());
        using DeflateStream inflater = new(input, CompressionMode.Decompress);
        byte[] buffer = new byte[8192];
        long length = 0;
        try
        {
            for (int read = inflater.Read(buffer); read > 0; read = inflater.Read(buffer))
            {
                length += read;
            }

            return length;
        }
        catch (InvalidDataException)
        {
            return -1;
        }
    }

    /// <summary>
    /// The /Length entry of the stream dictionary ending before <paramref name="keyword"/>: where its
    /// value starts, how wide it is, and either its value or, for "N G R", the referenced object number.
    /// </summary>
    private static LengthValue? LengthEntry(byte[] pdf, int keyword)
    {
        int low = Math.Max(0, keyword - 4096);
        ReadOnlySpan<byte> window = pdf.AsSpan(low, keyword - low);
        int key = window.LastIndexOf("obj"u8);
        window = key < 0 ? window : window[key..];
        int offset = key < 0 ? low : low + key;
        for (int i = window.LastIndexOf(LengthKey); i >= 0; i = window[..i].LastIndexOf(LengthKey))
        {
            int at = i + LengthKey.Length;
            if (at >= window.Length || !IsWhitespace((char)window[at]))
            {
                continue; // /Length1, /Length2...
            }

            at = Skip(window, at, IsWhitespace);
            int digits = Skip(window, at, char.IsAsciiDigit);
            if (digits == at || digits - at > 12)
            {
                return null;
            }

            long value = long.Parse(window[at..digits], CultureInfo.InvariantCulture);
            int generation = Skip(window, digits, IsWhitespace);
            int generationEnd = Skip(window, generation, char.IsAsciiDigit);
            int r = Skip(window, generationEnd, IsWhitespace);
            if (generationEnd > generation && r < window.Length && window[r] == 'R')
            {
                return new LengthValue(offset + at, r + 1 - at, 0, value);
            }

            return new LengthValue(offset + at, digits - at, value, null);
        }

        return null;
    }

    /// <summary>Numbers of the objects defined in the file body, or null when object streams may hold more.</summary>
    private static HashSet<long>? ObjectNumbers(byte[] pdf)
    {
        string text = Encoding.Latin1.GetString(pdf);
        HashSet<long> numbers = [];
        if (text.Contains("/ObjStm", StringComparison.Ordinal))
        {
            // Objects can hide in object streams: never call a reference missing.
            return null;
        }

        foreach (Match match in ObjectHeader().Matches(text))
        {
            numbers.Add(long.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture));
        }

        return numbers;
    }

    private static int Skip(ReadOnlySpan<byte> window, int index, Func<char, bool> predicate)
    {
        while (index < window.Length && predicate((char)window[index]))
        {
            index++;
        }

        return index;
    }

    private static bool IsWhitespace(char value) => value is ' ' or '\n' or '\r' or '\t' or '\f' or '\0';

    private readonly record struct LengthValue(int At, int Width, long Length, long? Reference);

    [GeneratedRegex(@"(\d{1,10})\s+(\d{1,5})\s+obj\s*<<(?:(?!endobj).){0,2048}?/Type\s*/Catalog\b", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Catalog();

    [GeneratedRegex(@"(\d{1,10})\s+\d{1,5}\s+obj\b", RegexOptions.CultureInvariant)]
    private static partial Regex ObjectHeader();
}
