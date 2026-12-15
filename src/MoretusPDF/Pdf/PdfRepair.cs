using System.Collections.Frozen;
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

    /// <summary>Content operators that put marks on the page.</summary>
    private static readonly FrozenSet<string> PaintOperators = FrozenSet.Create(StringComparer.Ordinal, "Tj", "TJ", "'", "\"", "Do", "f", "F", "f*", "S", "s", "B", "B*", "b", "b*", "sh", "EI");

    /// <summary>
    /// Fixes a stream <c>/Length</c> that PdfPig cannot recover from, although qpdf and PDFium
    /// search for <c>endstream</c>: a direct length running past the end of the file, or an
    /// indirect length whose object is absent from a file without object streams. The entry is
    /// replaced, padded with spaces to the same width (so no offset moves), by the distance to the
    /// next <c>endstream</c>. Stream data is never read as PDF syntax: a valid length (direct, or
    /// indirect and resolved to its integer object) is skipped only when <c>endstream</c> follows
    /// it, and the scan stops at the first stream whose end is uncertain. Returns the input itself
    /// when nothing needs repair.
    /// </summary>
    public static byte[] StreamLengths(byte[] pdf)
    {
        byte[]? repaired = null;
        Dictionary<long, long?>? objects = null;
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
            if (!AfterDictionary(pdf, keyword))
            {
                continue; // "endstream", or "stream" inside a word or a string.
            }

            int start = search;
            start += start < pdf.Length && pdf[start] == '\r' ? 1 : 0;
            start += start < pdf.Length && pdf[start] == '\n' ? 1 : 0;
            if (LengthEntry(pdf, keyword) is not LengthValue entry)
            {
                break; // Where this stream's data ends is unknown: never scan it as syntax.
            }

            if (entry.Reference is not null && !scanned)
            {
                objects = Objects(pdf);
                scanned = true;
            }

            bool broken;
            long length = entry.Length;
            if (entry.Reference is long number)
            {
                if (objects is null)
                {
                    break; // The length may sit in an object stream: unknown.
                }

                broken = !objects.TryGetValue(number, out long? value);
                if (!broken)
                {
                    if (value is not long resolved)
                    {
                        break; // Not a plain integer object: unknown.
                    }

                    length = resolved;
                }
            }
            else
            {
                broken = start + entry.Length > pdf.Length;
            }

            if (!broken)
            {
                if (!EndsAt(pdf, start + length))
                {
                    break; // A plausible but wrong length: the end of the data is uncertain.
                }

                search = (int)(start + length);
                continue;
            }

            int end = pdf.AsSpan(start).IndexOf(EndStreamKeyword);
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

    /// <summary>True when the <c>stream</c> keyword at <paramref name="keyword"/> directly follows a dictionary's <c>&gt;&gt;</c>.</summary>
    private static bool AfterDictionary(byte[] pdf, int keyword)
    {
        int i = keyword - 1;
        while (i >= 0 && IsWhitespace((char)pdf[i]))
        {
            i--;
        }

        return i >= 1 && pdf[i] == '>' && pdf[i - 1] == '>';
    }

    /// <summary>True when the stream data ending at <paramref name="end"/> is followed by <c>endstream</c> (after optional whitespace).</summary>
    private static bool EndsAt(byte[] pdf, long end)
    {
        if (end < 0 || end > pdf.Length)
        {
            return false;
        }

        int at = Skip(pdf, (int)end, IsWhitespace);
        return pdf.AsSpan(at).StartsWith(EndStreamKeyword);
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
        byte[] inflated = Inflate(data, out bool damaged);
        return damaged ? -1 : inflated.Length;
    }

    /// <summary>
    /// Decodes Flate data as viewers do: everything up to the end of the data, or up to the first
    /// corrupt byte, where <paramref name="damaged"/> is set. A truncated stream is not damaged.
    /// </summary>
    public static byte[] Inflate(ReadOnlySpan<byte> data, out bool damaged)
    {
        damaged = false;
        if (data.Length == 0)
        {
            return [];
        }

        // zlib header (deflate method, valid check bits) is optional in practice: try raw deflate too.
        bool zlib = data.Length >= 2 && (data[0] & 0x0F) == 8 && ((data[0] << 8) | data[1]) % 31 == 0;
        byte[] input = data[(zlib ? 2 : 0)..].ToArray();
        using MemoryStream output = new();
        try
        {
            Copy(input, output, long.MaxValue);
            return output.ToArray();
        }
        catch (InvalidDataException)
        {
            damaged = true;
        }

        // A failing read loses the bytes it decoded: decode again, one byte at a time near the
        // damage, to keep what decodes before it.
        long safe = output.Length;
        output.SetLength(0);
        try
        {
            Copy(input, output, safe);
        }
        catch (InvalidDataException)
        {
            // Reached the damage: output holds what decoded before it (but at most one byte).
        }

        return output.ToArray();

        static void Copy(byte[] input, MemoryStream output, long chunked)
        {
            using MemoryStream source = new(input);
            using DeflateStream inflater = new(source, CompressionMode.Decompress);
            byte[] buffer = new byte[8192];
            while (true)
            {
                int size = output.Length < chunked ? (int)Math.Min(buffer.Length, chunked - output.Length) : 1;
                int read = inflater.Read(buffer, 0, size);
                if (read == 0)
                {
                    return;
                }

                output.Write(buffer, 0, read);
            }
        }
    }

    /// <summary>
    /// Decoded content with the string or hex string it ends inside closed. What decodes before
    /// the damage of a Flate stream usually stops in the middle of a token (an unclosed string),
    /// which strict parsers such as qpdf reject as "EOF while reading token". Closing it keeps
    /// every decoded byte, so the copy reads as the source did: the dangling string is an operand
    /// without its operator, which paints nothing either way.
    /// </summary>
    public static byte[] CloseOpenTokens(ReadOnlySpan<byte> content)
    {
        int depth = 0;
        bool hex = false;
        bool comment = false;
        bool escape = false;
        for (int index = 0; index < content.Length; index++)
        {
            byte c = content[index];
            if (depth > 0)
            {
                if (escape)
                {
                    escape = false;
                }
                else if (c == '\\')
                {
                    escape = true;
                }
                else if (c == '(')
                {
                    depth++;
                }
                else if (c == ')')
                {
                    depth--;
                }
            }
            else if (hex)
            {
                hex = c != '>';
            }
            else if (comment)
            {
                comment = c is not ((byte)'\r' or (byte)'\n');
            }
            else if (c == '(')
            {
                depth = 1;
            }
            else if (c == '<')
            {
                hex = index + 1 < content.Length && content[index + 1] != '<';
                index += hex || index + 1 == content.Length ? 0 : 1;
            }
            else if (c == '%')
            {
                comment = true;
            }
        }

        // A trailing backslash would escape the closing parenthesis: drop it.
        int length = escape ? content.Length - 1 : content.Length;
        string closing = (comment ? "\n" : string.Empty) + new string(')', depth) + (hex ? ">" : string.Empty);
        byte[] result = new byte[length + closing.Length];
        content[..length].CopyTo(result);
        Encoding.Latin1.GetBytes(closing, result.AsSpan(length));
        return result;
    }

    /// <summary>
    /// True when decoded content contains an operator that paints (text, path fill or stroke,
    /// XObject, shading, inline image): what a viewer draws from the part of a damaged stream
    /// that decodes. Garbage that decodes to a byte or two before the damage paints nothing.
    /// Strings and comments are skipped, so their words are never taken for operators.
    /// </summary>
    public static bool Paints(ReadOnlySpan<byte> content)
    {
        int index = 0;
        while (index < content.Length)
        {
            switch ((char)content[index])
            {
                case '(':
                    // Literal string: balanced parentheses, backslash escapes.
                    int depth = 0;
                    for (; index < content.Length; index++)
                    {
                        byte c = content[index];
                        if (c == '\\')
                        {
                            index++;
                        }
                        else if (c == '(')
                        {
                            depth++;
                        }
                        else if (c == ')' && --depth == 0)
                        {
                            break;
                        }
                    }

                    index++;
                    continue;
                case '<' when index + 1 < content.Length && content[index + 1] != '<':
                    int close = content[index..].IndexOf((byte)'>');
                    index = close < 0 ? content.Length : index + close + 1;
                    continue;
                case '%':
                    int line = content[index..].IndexOfAny((byte)'\r', (byte)'\n');
                    index = line < 0 ? content.Length : index + line;
                    continue;
                default:
                    break;
            }

            int end = Skip(content, index, c => !IsWhitespace(c) && !IsDelimiter(c));
            if (end == index)
            {
                index++;
                continue;
            }

            if (PaintOperators.Contains(Encoding.Latin1.GetString(content[index..end])))
            {
                return true;
            }

            index = end;
        }

        return false;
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

    /// <summary>
    /// Objects defined in the file body, each with its value when it is a plain integer (the last
    /// definition wins, as in an incremental update), or null when object streams may hold more.
    /// Headers found inside stream data are counted too: that only makes a reference look present,
    /// and a wrong value is caught by the <c>endstream</c> check.
    /// </summary>
    private static Dictionary<long, long?>? Objects(byte[] pdf)
    {
        string text = Encoding.Latin1.GetString(pdf);
        if (text.Contains("/ObjStm", StringComparison.Ordinal))
        {
            // Objects can hide in object streams: never call a reference missing.
            return null;
        }

        Dictionary<long, long?> objects = [];
        foreach (Match match in ObjectHeader().Matches(text))
        {
            objects[long.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture)] =
                match.Groups[2].Success ? long.Parse(match.Groups[2].ValueSpan, CultureInfo.InvariantCulture) : null;
        }

        return objects;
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

    private static bool IsDelimiter(char value) => value is '(' or ')' or '<' or '>' or '[' or ']' or '{' or '}' or '/' or '%';

    private readonly record struct LengthValue(int At, int Width, long Length, long? Reference);

    [GeneratedRegex(@"(\d{1,10})\s+(\d{1,5})\s+obj\s*<<(?:(?!endobj).){0,2048}?/Type\s*/Catalog\b", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Catalog();

    [GeneratedRegex(@"(\d{1,10})\s+\d{1,5}\s+obj\b(?:\s*(\d{1,12})\s*endobj)?", RegexOptions.CultureInvariant)]
    private static partial Regex ObjectHeader();
}
