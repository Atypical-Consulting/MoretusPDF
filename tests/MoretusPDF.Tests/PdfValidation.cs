using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

namespace MoretusPDF.Tests;

/// <summary>
/// Strict validator run on every PDF the tests save: PdfPig with lenient parsing off, an
/// independent byte-level check of the file structure, and <c>qpdf --check</c> when qpdf is on
/// PATH (set MORETUS_REQUIRE_QPDF=1 to make a missing qpdf an error, as CI does).
/// </summary>
internal static partial class PdfValidation
{
    /// <summary>A date written while the tests run can only come from the system clock.</summary>
    private static readonly DateTime Started = DateTime.UtcNow;

    /// <summary>Throws <see cref="InvalidDataException"/> listing every problem found.</summary>
    public static void Validate(byte[] pdf, string? path = null)
    {
        List<string> errors = Check(pdf, path);
        if (errors.Count > 0)
        {
            throw new InvalidDataException($"Invalid PDF{(path is null ? string.Empty : $" {path}")}:\n- " + string.Join("\n- ", errors));
        }
    }

    /// <summary>Every problem found; empty when the file is valid.</summary>
    public static List<string> Check(byte[] pdf, string? path = null)
    {
        List<string> errors = [];
        XrefTable? xref = CheckFileStructure(pdf, errors);
        if (xref is not null)
        {
            CheckObjects(pdf, xref, errors);
        }

        CheckWithPdfPig(pdf, errors);
        CheckNoSystemTime(pdf, errors);
        if (path is not null)
        {
            RunQpdf(path, errors);
        }

        return errors;
    }

    /// <summary>
    /// Header, the cross-reference chain from the last startxref back through every /Prev (classic
    /// tables and xref streams), the trailer, and "N G obj" at the offset of every newest entry.
    /// Newer sections win; entry 0 is checked in the oldest section only; /Size never shrinks.
    /// </summary>
    private static XrefTable? CheckFileStructure(byte[] pdf, List<string> errors)
    {
        string text = Encoding.Latin1.GetString(pdf);
        if (!Header().IsMatch(text))
        {
            errors.Add("missing %PDF-1.x header followed by an end of line");
        }

        if (!text.TrimEnd().EndsWith("%%EOF", StringComparison.Ordinal))
        {
            errors.Add("file does not end with %%EOF");
        }

        Match startxref = StartXref().Match(text);
        if (!startxref.Success)
        {
            errors.Add("no startxref");
            return null;
        }

        // Newest first, following /Prev; then reversed so later sections override earlier ones.
        List<XrefPart> sections = [];
        long? next = long.Parse(startxref.Groups[1].Value, CultureInfo.InvariantCulture);
        while (next is long at)
        {
            if (sections.Exists(section => section.Offset == at))
            {
                errors.Add($"/Prev {at} loops back to an xref section already read");
                return null;
            }

            XrefPart? section = ReadXrefPart(pdf, text, at, sections.Count == 0 ? "startxref" : "/Prev", errors);
            if (section is null)
            {
                return null;
            }

            sections.Add(section);
            next = section.Prev;
        }

        sections.Reverse();
        XrefPart oldest = sections[0];
        int zero = oldest.Entries.FindIndex(entry => entry.Id == 0);
        if (zero < 0 || oldest.Entries[zero].Type != 0 || (!oldest.IsStream && oldest.Entries[zero].Field3 != 65535))
        {
            errors.Add("xref entry 0 must be free with generation 65535");
        }

        SortedDictionary<int, (long Offset, int Generation)> used = [];
        SortedDictionary<int, int> compressed = [];
        List<long> boundaries = [pdf.Length];
        int? previousSize = null;
        foreach (XrefPart section in sections)
        {
            boundaries.Add(section.Offset);
            boundaries.Add(section.End);
            foreach (XrefEntry entry in section.Entries.Where(entry => entry.Id != 0))
            {
                used.Remove(entry.Id);
                compressed.Remove(entry.Id);
                if (entry.Type == 1)
                {
                    used[entry.Id] = (entry.Field2, entry.Field3);
                    boundaries.Add(entry.Field2);
                }
                else if (entry.Type == 2)
                {
                    compressed[entry.Id] = (int)entry.Field2;
                }
            }

            int entries = section.Entries.Count == 0 ? 0 : section.Entries.Max(entry => entry.Id) + 1;
            if (section.Size is not int declared)
            {
                errors.Add("trailer has no /Size");
            }
            else if (sections.Count == 1 && !section.IsStream)
            {
                if (declared != entries || declared != (used.Count == 0 ? 1 : used.Keys.Max() + 1))
                {
                    errors.Add($"trailer /Size {declared} but the xref has {entries} entries and the highest object is {(used.Count == 0 ? 0 : used.Keys.Max())}");
                }
            }
            else
            {
                if (declared < entries)
                {
                    errors.Add($"trailer /Size {declared} of the xref section at {section.Offset} but it lists object {entries - 1}");
                }

                if (previousSize is int previous && declared < previous)
                {
                    errors.Add($"trailer /Size {declared} of the xref section at {section.Offset} shrinks from {previous}");
                }

                previousSize = declared;
            }
        }

        foreach ((int id, (long offset, int generation)) in used)
        {
            string expected = $"{id} {generation} obj";
            if (offset >= pdf.Length || !text.AsSpan((int)offset).StartsWith(expected) || !IsWhitespace(text, (int)offset + expected.Length))
            {
                errors.Add($"xref offset {offset} of object {id} does not point at \"{expected}\"");
            }
        }

        foreach ((int id, int container) in compressed)
        {
            if (!used.ContainsKey(container))
            {
                errors.Add($"object {id} is in object stream {container}, which is not in the xref");
            }
        }

        string trailer = sections[^1].Trailer;
        Match root = TrailerRef("Root").Match(trailer);
        if (!root.Success || !Resolves(int.Parse(root.Groups[1].Value, CultureInfo.InvariantCulture)))
        {
            errors.Add("trailer /Root is missing or does not resolve");
        }

        Match info = TrailerRef("Info").Match(trailer);
        if (info.Success && !Resolves(int.Parse(info.Groups[1].Value, CultureInfo.InvariantCulture)))
        {
            errors.Add("trailer /Info does not resolve");
        }

        return new XrefTable(used, [.. compressed.Keys], [.. boundaries.Distinct().Order()]);

        bool Resolves(int id) => used.ContainsKey(id) || compressed.ContainsKey(id);
    }

    /// <summary>One cross-reference section at <paramref name="at"/>: a classic table or an xref stream.</summary>
    private static XrefPart? ReadXrefPart(byte[] pdf, string text, long at, string pointer, List<string> errors)
    {
        if (at < pdf.Length && text.AsSpan((int)at).StartsWith("xref"))
        {
            return ReadXrefTable(text, (int)at, errors);
        }

        Match header = at < pdf.Length ? ObjectHeader().Match(text, (int)at) : Match.Empty;
        string? dictionary = header.Success ? DictionaryAt(text, header.Index + header.Length, out _) : null;
        if (dictionary is null || !XrefStreamType().IsMatch(dictionary))
        {
            errors.Add($"{pointer} {at} does not point at an xref table");
            return null;
        }

        return ReadXrefStream(pdf, text, (int)at, header.Index + header.Length, errors);
    }

    private static XrefPart? ReadXrefTable(string text, int xrefOffset, List<string> errors)
    {
        int trailerAt = text.IndexOf("trailer", xrefOffset, StringComparison.Ordinal);
        string? trailer = trailerAt < 0 ? null : DictionaryAt(text, trailerAt, out _);
        if (trailer is null)
        {
            errors.Add("no trailer after the xref table");
            return null;
        }

        List<XrefEntry> entries = [];
        foreach (Match section in XrefSection().Matches(text[xrefOffset..trailerAt]))
        {
            int start = int.Parse(section.Groups[1].Value, CultureInfo.InvariantCulture);
            string block = section.Groups[3].Value;
            int count = block.Length / 20;
            if (count != int.Parse(section.Groups[2].Value, CultureInfo.InvariantCulture))
            {
                errors.Add($"xref subsection {start} announces {section.Groups[2].Value} entries but has {count}");
            }

            for (int i = 0; i < count; i++)
            {
                string line = block.Substring(i * 20, 20);
                long offset = long.Parse(line[..10], CultureInfo.InvariantCulture);
                int generation = int.Parse(line[11..16], CultureInfo.InvariantCulture);
                entries.Add(new XrefEntry(start + i, line[17] == 'n' ? 1 : 0, offset, generation));
            }
        }

        return new XrefPart(xrefOffset, xrefOffset, false, entries, trailer, Integer(TrailerSize(), trailer), Integer(TrailerPrev(), trailer));
    }

    /// <summary>Decodes an xref stream (/W, /Index, FlateDecode and PNG predictors) into entries.</summary>
    private static XrefPart? ReadXrefStream(byte[] pdf, string text, int offset, int dictionaryStart, List<string> errors)
    {
        string dictionary = DictionaryAt(text, dictionaryStart, out int dictionaryEnd)!;
        Match widths = XrefWidths().Match(dictionary);
        Match length = DirectLength().Match(dictionary);
        Match keyword = StreamStart().Match(text, dictionaryEnd);
        if (!widths.Success || !length.Success || !keyword.Success)
        {
            errors.Add($"xref stream at {offset} has no /W, no direct /Length or no stream keyword");
            return null;
        }

        int[] w = [.. Enumerable.Range(1, 3).Select(group => int.Parse(widths.Groups[group].Value, CultureInfo.InvariantCulture))];
        int dataStart = keyword.Index + keyword.Length;
        int dataLength = int.Parse(length.Groups[1].Value, CultureInfo.InvariantCulture);
        if (dataStart + dataLength > pdf.Length)
        {
            errors.Add($"xref stream at {offset} runs past the end of the file");
            return null;
        }

        byte[] data = pdf.AsSpan(dataStart, dataLength).ToArray();
        try
        {
            if (FlateFilter().IsMatch(dictionary))
            {
                using MemoryStream input = new(data);
                using ZLibStream zlib = new(input, CompressionMode.Decompress);
                using MemoryStream output = new();
                zlib.CopyTo(output);
                data = output.ToArray();
            }
        }
        catch (InvalidDataException exception)
        {
            errors.Add($"xref stream at {offset} does not inflate: {exception.Message}");
            return null;
        }

        int rowLength = w.Sum();
        int predictor = Integer(Predictor(), dictionary) ?? 1;
        if (predictor >= 10)
        {
            data = Unpredict(data, Integer(Columns(), dictionary) ?? 1);
        }
        else if (predictor > 1)
        {
            errors.Add($"xref stream at {offset} uses predictor {predictor}, which the validator does not decode");
            return null;
        }

        int? size = Integer(TrailerSize(), dictionary);
        Match index = XrefIndex().Match(dictionary);
        int[] pairs = index.Success
            ? [.. index.Groups[1].Value.Split((char[])[' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(value => int.Parse(value, CultureInfo.InvariantCulture))]
            : [0, size ?? 0];
        List<XrefEntry> entries = [];
        int row = 0;
        for (int pair = 0; pair + 1 < pairs.Length; pair += 2)
        {
            for (int id = pairs[pair]; id < pairs[pair] + pairs[pair + 1]; id++, row++)
            {
                if ((row + 1) * rowLength > data.Length)
                {
                    errors.Add($"xref stream at {offset} has fewer rows than its /Index announces");
                    return null;
                }

                ReadOnlySpan<byte> fields = data.AsSpan(row * rowLength, rowLength);
                int type = w[0] == 0 ? 1 : (int)Field(fields[..w[0]]);
                entries.Add(new XrefEntry(id, type, Field(fields.Slice(w[0], w[1])), (int)Field(fields.Slice(w[0] + w[1], w[2]))));
            }
        }

        // The xref stream is an object too: its bytes end where the startxref after its data begins.
        int end = text.IndexOf("startxref", dataStart + dataLength, StringComparison.Ordinal);
        return new XrefPart(offset, end < 0 ? pdf.Length : end, true, entries, dictionary, size, Integer(TrailerPrev(), dictionary));
    }

    private static long Field(ReadOnlySpan<byte> bytes)
    {
        long value = 0;
        foreach (byte b in bytes)
        {
            value = (value << 8) | b;
        }

        return value;
    }

    /// <summary>Reverses the PNG predictors (ISO 32000-1 §7.4.4.4), one filter-type byte per row of <paramref name="columns"/> bytes.</summary>
    private static byte[] Unpredict(byte[] data, int columns)
    {
        int rows = data.Length / (columns + 1);
        byte[] output = new byte[rows * columns];
        for (int r = 0; r < rows; r++)
        {
            byte filter = data[r * (columns + 1)];
            for (int x = 0; x < columns; x++)
            {
                int value = data[(r * (columns + 1)) + 1 + x];
                int left = x > 0 ? output[(r * columns) + x - 1] : 0;
                int up = r > 0 ? output[((r - 1) * columns) + x] : 0;
                int upLeft = x > 0 && r > 0 ? output[((r - 1) * columns) + x - 1] : 0;
                int p = left + up - upLeft;
                int paeth = Math.Abs(p - left) <= Math.Abs(p - up) && Math.Abs(p - left) <= Math.Abs(p - upLeft) ? left : Math.Abs(p - up) <= Math.Abs(p - upLeft) ? up : upLeft;
                output[(r * columns) + x] = (byte)(filter switch
                {
                    1 => value + left,
                    2 => value + up,
                    3 => value + ((left + up) / 2),
                    4 => value + paeth,
                    _ => value,
                });
            }
        }

        return output;
    }

    /// <summary>The dictionary that starts at the first "&lt;&lt;" from <paramref name="from"/>, nested dictionaries included.</summary>
    private static string? DictionaryAt(string text, int from, out int end)
    {
        end = -1;
        int start = text.IndexOf("<<", from, StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        int depth = 0;
        for (int i = start; i + 1 < text.Length; i++)
        {
            if (text[i] == '<' && text[i + 1] == '<')
            {
                depth++;
                i++;
            }
            else if (text[i] == '>' && text[i + 1] == '>')
            {
                depth--;
                i++;
                if (depth == 0)
                {
                    end = i + 1;
                    return text[start..end];
                }
            }
        }

        return null;
    }

    private static int? Integer(Regex pattern, string dictionary) =>
        pattern.Match(dictionary) is { Success: true } match ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;

    /// <summary>
    /// Per object: exact stream /Length, complete FlateDecode data, resolvable references, Type0 fonts with ToUnicode.
    /// Objects inside object streams have no bytes of their own: only their references and fonts are checked.
    /// </summary>
    private static void CheckObjects(byte[] pdf, XrefTable xref, List<string> errors)
    {
        using PdfDocument? document = OpenStrict(pdf, errors);
        if (document is not null)
        {
            foreach ((int id, (long offset, int generation)) in xref.Used)
            {
                if (Read(document, id, generation, errors) is IToken token)
                {
                    long end = xref.Boundaries[xref.Boundaries.BinarySearch(offset) + 1];
                    CheckObjectBytes(pdf.AsSpan((int)offset, (int)(end - offset)), id, token, document, errors);
                    CheckObjectReferences(id, token, xref, document, errors);
                }
            }

            foreach (int id in xref.Compressed)
            {
                if (Read(document, id, 0, errors) is IToken token)
                {
                    CheckObjectReferences(id, token, xref, document, errors);
                }
            }
        }
    }

    private static IToken? Read(PdfDocument document, int id, int generation, List<string> errors)
    {
        try
        {
            return document.Structure.GetObject(new IndirectReference(id, generation)).Data;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            errors.Add($"object {id}: PdfPig cannot read it: {exception.Message}");
            return null;
        }
    }

    private static void CheckObjectReferences(int id, IToken token, XrefTable xref, PdfDocument document, List<string> errors)
    {
        foreach (IndirectReference reference in References(token))
        {
            bool found = xref.Used.TryGetValue((int)reference.ObjectNumber, out (long Offset, int Generation) target)
                ? target.Generation == reference.Generation
                : reference.Generation == 0 && xref.Compressed.Contains((int)reference.ObjectNumber);
            if (!found)
            {
                errors.Add($"object {id} references {reference.ObjectNumber} {reference.Generation} R, which is not in the xref table");
            }
        }

        if (token is DictionaryToken font && Is(font, "Type", "Font") && Is(font, "Subtype", "Type0") && Resolve(font.Data.GetValueOrDefault("ToUnicode"), document) is not StreamToken)
        {
            errors.Add($"object {id}: Type0 font without a ToUnicode stream (text would not extract)");
        }
    }

    private static PdfDocument? OpenStrict(byte[] pdf, List<string> errors)
    {
        try
        {
            return PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false });
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            errors.Add($"PdfPig (strict) cannot open the file: {exception.Message}");
            return null;
        }
    }

    private static void CheckObjectBytes(ReadOnlySpan<byte> body, int id, IToken token, PdfDocument document, List<string> errors)
    {
        string text = Encoding.Latin1.GetString(body);
        if (!EndObj().IsMatch(text))
        {
            errors.Add($"object {id} does not end with endobj before the next object");
        }

        Match keyword = StreamKeyword().Match(text);
        if (token is not StreamToken stream)
        {
            if (keyword.Success)
            {
                errors.Add($"object {id} contains a stream keyword but PdfPig does not read it as a stream");
            }

            return;
        }

        if (!keyword.Success)
        {
            errors.Add($"object {id}: stream keyword not followed by CRLF or LF");
            return;
        }

        if (Resolve(stream.StreamDictionary.Data.GetValueOrDefault("Length"), document) is not NumericToken { Int: int length })
        {
            errors.Add($"object {id}: stream without an integer /Length");
            return;
        }

        // Spec rule: the data is exactly /Length bytes, then an optional end of line, then endstream.
        int dataStart = keyword.Index + keyword.Length;
        bool exact = dataStart + length <= text.Length && EndStream().IsMatch(text, dataStart + length);
        if (!exact)
        {
            int endstream = text.LastIndexOf("endstream", StringComparison.Ordinal);
            errors.Add($"object {id}: /Length {length} is not followed by endstream ({endstream - dataStart} bytes up to endstream)");
            return;
        }

        IToken? filter = Resolve(stream.StreamDictionary.Data.GetValueOrDefault("Filter"), document);
        string? first = filter switch
        {
            NameToken name => name.Data,
            ArrayToken { Length: > 0 } array => (Resolve(array.Data[0], document) as NameToken)?.Data,
            _ => null,
        };
        if (first == "FlateDecode")
        {
            string? problem = InflateProblem(body.Slice(dataStart, length));
            if (problem is not null)
            {
                errors.Add($"object {id}: FlateDecode stream {problem}");
            }
        }
    }

    /// <summary>
    /// Inflates the whole stream and checks the zlib Adler-32 trailer, which proves nothing was truncated.
    /// Some third-party writers count the end of line before endstream in /Length: the trailer is then
    /// looked for before those end-of-line bytes.
    /// </summary>
    private static string? InflateProblem(ReadOnlySpan<byte> data)
    {
        if (data.Length < 6)
        {
            return "is too short for zlib data";
        }

        byte[] inflated;
        try
        {
            using MemoryStream input = new(data.ToArray());
            using ZLibStream zlib = new(input, CompressionMode.Decompress);
            using MemoryStream output = new();
            zlib.CopyTo(output);
            inflated = output.ToArray();
        }
        catch (InvalidDataException exception)
        {
            return $"does not inflate: {exception.Message}";
        }

        uint a = 1;
        uint b = 0;
        foreach (byte value in inflated)
        {
            a = (a + value) % 65521;
            b = (b + a) % 65521;
        }

        uint actual = (b << 16) | a;
        for (int trailing = 0; trailing <= 2 && data.Length - trailing >= 6; trailing++)
        {
            ReadOnlySpan<byte> end = data[..^trailing];
            if (trailing > 0 && data[^trailing] is not ((byte)'\r' or (byte)'\n'))
            {
                break;
            }

            if ((uint)((end[^4] << 24) | (end[^3] << 16) | (end[^2] << 8) | end[^1]) == actual)
            {
                return null;
            }
        }

        return "is truncated or corrupt (Adler-32 mismatch)";
    }

    /// <summary>Every page opens with lenient parsing off, and its text, letters, images and annotations are readable.</summary>
    private static void CheckWithPdfPig(byte[] pdf, List<string> errors)
    {
        try
        {
            using PdfDocument document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false });
            if (document.NumberOfPages == 0)
            {
                errors.Add("the document has no page");
            }

            for (int number = 1; number <= document.NumberOfPages; number++)
            {
                UglyToad.PdfPig.Content.Page page = document.GetPage(number);
                _ = page.Text;
                foreach (UglyToad.PdfPig.Content.Letter letter in page.Letters)
                {
                    _ = letter.Value;
                    _ = letter.FontName;
                }

                _ = page.GetImages().Count();
                _ = page.GetAnnotations().Count();
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            errors.Add($"PdfPig (strict) cannot read the pages: {exception.GetType().Name}: {exception.Message}");
        }
    }

    /// <summary>The library must never read the system clock: no date written while the tests run.</summary>
    private static void CheckNoSystemTime(byte[] pdf, List<string> errors)
    {
        DateTime from = Started.AddMinutes(-2);
        DateTime to = DateTime.UtcNow.AddMinutes(2);
        TimeSpan local = TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);
        foreach (Match match in PdfDate().Matches(Encoding.Latin1.GetString(pdf)))
        {
            if (DateTime.TryParseExact(match.Groups[1].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime written)
                && ((written >= from && written <= to) || (written >= from + local && written <= to + local)))
            {
                errors.Add($"date {match.Value} is the current system time: the system clock was read");
            }
        }
    }

    private static void RunQpdf(string path, List<string> errors)
    {
        if (QpdfPath is not string qpdf)
        {
            if (Environment.GetEnvironmentVariable("MORETUS_REQUIRE_QPDF") == "1")
            {
                errors.Add("qpdf is required (MORETUS_REQUIRE_QPDF=1) but is not on PATH");
            }

            return;
        }

        ProcessStartInfo start = new(qpdf) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add("--check");
        start.ArgumentList.Add(path);
        using Process process = Process.Start(start)!;
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(1)))
        {
            process.Kill();
            errors.Add("qpdf --check timed out");
            return;
        }

        string output = stdout.Result + stderr.Result;

        // Exit code 2 = errors, 3 = warnings: both fail, as does any WARNING line.
        if (process.ExitCode != 0 || output.Contains("WARNING", StringComparison.Ordinal))
        {
            errors.Add($"qpdf --check exit code {process.ExitCode}: {output.Trim()}");
        }
    }

    /// <summary>
    /// Failed rules reported by veraPDF for the given PDF/A flavour (for example "2b"); empty when it passes.
    /// Without veraPDF (MORETUS_VERAPDF, else <c>verapdf</c> on PATH) the test is skipped, or fails when
    /// MORETUS_REQUIRE_VERAPDF=1, as CI sets it.
    /// </summary>
    public static List<string> CheckPdfA(byte[] pdf, string flavour)
    {
        string? verapdf = VeraPdfPath;
        if (verapdf is null)
        {
            string message = "veraPDF is not available: set MORETUS_VERAPDF to its executable or put verapdf on PATH";
            if (Environment.GetEnvironmentVariable("MORETUS_REQUIRE_VERAPDF") == "1")
            {
                return [$"{message} (MORETUS_REQUIRE_VERAPDF=1)"];
            }

            Assert.Skip(message);
            return [];
        }

        Directory.CreateDirectory(Assets.OutputDirectory);
        string path = System.IO.Path.Combine(Assets.OutputDirectory, $"pdfa-{Environment.ProcessId}-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, pdf);
        try
        {
            ProcessStartInfo start = new(verapdf) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            start.ArgumentList.Add("--flavour");
            start.ArgumentList.Add(flavour);
            start.ArgumentList.Add("--format");
            start.ArgumentList.Add("text");
            start.ArgumentList.Add("--verbose");
            start.ArgumentList.Add(path);
            using Process process = Process.Start(start)!;
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
            {
                process.Kill();
                return ["verapdf timed out"];
            }

            string[] lines = (stdout.Result + stderr.Result).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            bool passed = process.ExitCode == 0 && lines.Any(line => line.StartsWith("PASS", StringComparison.Ordinal));
            return passed ? [] : [.. lines.Where(line => !line.StartsWith("PASS", StringComparison.Ordinal)).DefaultIfEmpty($"verapdf exit code {process.ExitCode}")];
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>The veraPDF executable named by MORETUS_VERAPDF, else on PATH, or null.</summary>
    public static string? VeraPdfPath { get; } =
        Environment.GetEnvironmentVariable("MORETUS_VERAPDF") is { Length: > 0 } configured
            ? configured
            : FindOnPath(OperatingSystem.IsWindows() ? "verapdf.bat" : "verapdf");

    /// <summary>The qpdf executable on PATH, or null.</summary>
    public static string? QpdfPath { get; } = FindOnPath(OperatingSystem.IsWindows() ? "qpdf.exe" : "qpdf");

    /// <summary>poppler's pdfsig: MORETUS_PDFSIG, else pdfsig on PATH; null when absent.</summary>
    public static string? PdfSigPath => Environment.GetEnvironmentVariable("MORETUS_PDFSIG") is { Length: > 0 } configured
        ? configured
        : FindOnPath(OperatingSystem.IsWindows() ? "pdfsig.exe" : "pdfsig");

    /// <summary>
    /// Runs poppler's <c>pdfsig</c> on the saved file and requires it to find exactly
    /// <paramref name="expected"/> signatures, each reported "Signature is Valid" (the certificate
    /// chain is not checked: test certificates are self-signed). Without pdfsig this one check is
    /// left out and the calling test goes on (it is not skipped, so its other assertions still run
    /// where poppler is absent, as on Windows), or it fails when MORETUS_REQUIRE_PDFSIG=1, as CI sets it on Linux.
    /// </summary>
    public static void PdfSig(string path, int expected)
    {
        if (PdfSigPath is not string pdfsig)
        {
            Assert.False(Environment.GetEnvironmentVariable("MORETUS_REQUIRE_PDFSIG") == "1", "pdfsig is required (MORETUS_REQUIRE_PDFSIG=1) but is not on PATH");
            return;
        }

        ProcessStartInfo start = new(pdfsig) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add("-nocert");
        start.ArgumentList.Add(path);
        using Process process = Process.Start(start)!;
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(TimeSpan.FromMinutes(1)), "pdfsig timed out");
        string output = stdout.Result + stderr.Result;
        // pdfsig also lists an empty signature field, as "The signature form field is not signed".
        int signatures = Regex.Count(output, @"^Signature #\d+:", RegexOptions.Multiline)
            - Regex.Count(output, "The signature form field is not signed", RegexOptions.None);
        int valid = Regex.Count(output, "Signature is Valid", RegexOptions.None);
        Assert.True(signatures == expected && valid == expected, $"pdfsig found {signatures} signature(s), {valid} valid, expected {expected}:\n{output}");
    }

    /// <summary>
    /// The attachment keys <c>qpdf --list-attachments</c> reports for the file at <paramref name="path"/>, in its order.
    /// Without qpdf the test is skipped, or fails when MORETUS_REQUIRE_QPDF=1.
    /// </summary>
    public static IReadOnlyList<string> QpdfAttachmentKeys(string path, string? password = null)
    {
        byte[] stdout = RunQpdfTool(path, password, "--list-attachments");

        // One "key -> obj,gen" line per attachment.
        return [.. Encoding.UTF8.GetString(stdout)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line[..line.LastIndexOf(" -> ", StringComparison.Ordinal)])];
    }

    /// <summary>
    /// The decoded bytes of one attachment, as <c>qpdf --show-attachment=key</c> writes them. Without qpdf the test is
    /// skipped, or fails when MORETUS_REQUIRE_QPDF=1.
    /// </summary>
    public static byte[] QpdfAttachment(string path, string key, string? password = null) => RunQpdfTool(path, password, $"--show-attachment={key}");

    /// <summary>
    /// Runs qpdf with one option (and the <paramref name="password"/> of an encrypted file, if any) on a .pdf file and
    /// returns its raw standard output; a non-zero exit code fails the test.
    /// </summary>
    private static byte[] RunQpdfTool(string path, string? password, string option)
    {
        if (!path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("qpdf is only run on files ending in .pdf.", nameof(path));
        }

        if (QpdfPath is not string qpdf)
        {
            const string message = "qpdf is not on PATH";
            if (Environment.GetEnvironmentVariable("MORETUS_REQUIRE_QPDF") == "1")
            {
                Assert.Fail($"{message} (MORETUS_REQUIRE_QPDF=1)");
            }

            Assert.Skip(message);
            return [];
        }

        ProcessStartInfo start = new(qpdf) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        if (password is not null)
        {
            start.ArgumentList.Add($"--password={password}");
        }

        start.ArgumentList.Add(option);
        start.ArgumentList.Add(path);
        using Process process = Process.Start(start)!;
        Task<byte[]> stdout = ReadAllBytesAsync(process.StandardOutput.BaseStream);
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(1)))
        {
            process.Kill();
            Assert.Fail($"qpdf {option} timed out");
        }

        Assert.True(process.ExitCode == 0, $"qpdf {option} exit code {process.ExitCode}: {stderr.Result.Trim()}");
        return stdout.Result;

        static async Task<byte[]> ReadAllBytesAsync(Stream stream)
        {
            using MemoryStream buffer = new();
            await stream.CopyToAsync(buffer).ConfigureAwait(false);
            return buffer.ToArray();
        }
    }

    /// <summary>
    /// Runs qpdf with <paramref name="arguments"/>: its exit code and its output (stdout, then stderr). Without qpdf
    /// the test is skipped, or fails when MORETUS_REQUIRE_QPDF=1, as CI sets it.
    /// </summary>
    public static (int ExitCode, string Output) Qpdf(params string[] arguments)
    {
        if (QpdfPath is not string qpdf)
        {
            Assert.SkipWhen(Environment.GetEnvironmentVariable("MORETUS_REQUIRE_QPDF") != "1", "qpdf is not on PATH");
            Assert.Fail("qpdf is required (MORETUS_REQUIRE_QPDF=1) but is not on PATH");
            return default;
        }

        ProcessStartInfo start = new(qpdf) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(TimeSpan.FromMinutes(1)), "qpdf timed out");
        return (process.ExitCode, stdout.Result + stderr.Result);
    }

    /// <summary><c>qpdf --check --password=…</c> on an encrypted file: fails on an error or a warning.</summary>
    public static void QpdfCheck(string path, string password)
    {
        (int exitCode, string output) = Qpdf("--check", $"--password={password}", path);
        Assert.True(exitCode == 0 && !output.Contains("WARNING", StringComparison.Ordinal), $"qpdf --check exit code {exitCode}: {output.Trim()}");
    }

    /// <summary>The exit code of <c>qpdf --requires-password</c>: 0 when a password is needed, 2 when not encrypted, 3 when encrypted without one.</summary>
    public static int QpdfRequiresPassword(string path) => Qpdf("--requires-password", path).ExitCode;

    /// <summary>The output of <c>qpdf --show-encryption --password=…</c>.</summary>
    public static string QpdfShowEncryption(string path, string password)
    {
        (int exitCode, string output) = Qpdf("--show-encryption", $"--password={password}", path);
        Assert.True(exitCode == 0, $"qpdf --show-encryption exit code {exitCode}: {output.Trim()}");
        return output;
    }

    /// <summary>The bytes of <c>qpdf --decrypt --password=…</c>, written next to <paramref name="path"/> and then removed.</summary>
    public static byte[] QpdfDecrypt(string path, string password)
    {
        string decrypted = System.IO.Path.ChangeExtension(path, $"{Environment.ProcessId}.{Guid.NewGuid():N}.decrypted.pdf");
        try
        {
            (int exitCode, string output) = Qpdf("--decrypt", $"--password={password}", path, decrypted);
            Assert.True(exitCode == 0, $"qpdf --decrypt exit code {exitCode}: {output.Trim()}");
            return File.ReadAllBytes(decrypted);
        }
        finally
        {
            File.Delete(decrypted);
        }
    }

    private static string? FindOnPath(string executable) =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(directory => System.IO.Path.Combine(directory, executable))
            .FirstOrDefault(File.Exists);

    private static IEnumerable<IndirectReference> References(IToken token)
    {
        Stack<IToken> pending = new([token]);
        while (pending.TryPop(out IToken? current))
        {
            switch (current)
            {
                case IndirectReferenceToken reference:
                    yield return reference.Data;
                    break;
                case ArrayToken array:
                    array.Data.ToList().ForEach(pending.Push);
                    break;
                case DictionaryToken dictionary:
                    dictionary.Data.Values.ToList().ForEach(pending.Push);
                    break;
                case StreamToken stream:
                    pending.Push(stream.StreamDictionary);
                    break;
                default:
                    break;
            }
        }
    }

    private static IToken? Resolve(IToken? token, PdfDocument document) =>
        token is IndirectReferenceToken reference ? document.Structure.GetObject(reference.Data).Data : token;

    private static bool Is(DictionaryToken dictionary, string key, string name) =>
        dictionary.Data.GetValueOrDefault(key) is NameToken token && token.Data == name;

    private static bool IsWhitespace(string text, int index) => index < text.Length && char.IsWhiteSpace(text[index]);

    [GeneratedRegex(@"\A%PDF-[12]\.\d(?:\r\n|\n|\r)")]
    private static partial Regex Header();

    [GeneratedRegex(@"startxref\s+(\d+)\s+%%EOF\s*\z")]
    private static partial Regex StartXref();

    [GeneratedRegex(@"(\d+) (\d+)[ \t]*(?:\r\n|\r|\n)((?:\d{10} \d{5} [nf](?: \r| \n|\r\n))*)")]
    private static partial Regex XrefSection();

    [GeneratedRegex(@"/Size\s+(\d+)")]
    private static partial Regex TrailerSize();

    [GeneratedRegex(@"endobj\s*\z")]
    private static partial Regex EndObj();

    [GeneratedRegex(@"(?<=[\s>])stream(?:\r\n|\n)")]
    private static partial Regex StreamKeyword();

    [GeneratedRegex(@"\G(?:\r\n|\n|\r)?endstream")]
    private static partial Regex EndStream();

    [GeneratedRegex(@"D:(\d{14})")]
    private static partial Regex PdfDate();

    private static Regex TrailerRef(string key) => new($@"/{key}\s+(\d+)\s+(\d+)\s+R", RegexOptions.CultureInvariant);

    /// <summary>The newest entry of every object, after following every /Prev.</summary>
    /// <param name="Used">Objects at a byte offset, with their generation.</param>
    /// <param name="Compressed">Objects inside an object stream.</param>
    /// <param name="Boundaries">Every offset where an object or a cross-reference section starts, sorted: an object's bytes end at the next one.</param>
    private sealed record XrefTable(SortedDictionary<int, (long Offset, int Generation)> Used, SortedSet<int> Compressed, List<long> Boundaries);

    /// <summary>
    /// One cross-reference section: <paramref name="Trailer"/> is the trailer dictionary (or the xref stream's
    /// dictionary). <paramref name="End"/> is where an xref stream object's bytes end (a table's own offset).
    /// </summary>
    private sealed record XrefPart(long Offset, long End, bool IsStream, List<XrefEntry> Entries, string Trailer, int? Size, int? Prev);

    /// <summary>Type 0 free, 1 at offset <paramref name="Field2"/> with generation <paramref name="Field3"/>, 2 in object stream <paramref name="Field2"/>.</summary>
    private readonly record struct XrefEntry(int Id, int Type, long Field2, int Field3);

    [GeneratedRegex(@"\G(\d+)\s+(\d+)\s+obj\b")]
    private static partial Regex ObjectHeader();

    [GeneratedRegex(@"/Type\s*/XRef\b")]
    private static partial Regex XrefStreamType();

    [GeneratedRegex(@"/W\s*\[\s*(\d+)\s+(\d+)\s+(\d+)\s*\]")]
    private static partial Regex XrefWidths();

    [GeneratedRegex(@"/Index\s*\[([\d\s]*)\]")]
    private static partial Regex XrefIndex();

    [GeneratedRegex(@"/Length\s+(\d+)(?!\s+\d+\s+R)")]
    private static partial Regex DirectLength();

    [GeneratedRegex(@"\G\s*stream(?:\r\n|\n)")]
    private static partial Regex StreamStart();

    [GeneratedRegex(@"/Filter\s*(?:\[\s*)?/FlateDecode\b")]
    private static partial Regex FlateFilter();

    [GeneratedRegex(@"/Predictor\s+(\d+)")]
    private static partial Regex Predictor();

    [GeneratedRegex(@"/Columns\s+(\d+)")]
    private static partial Regex Columns();

    [GeneratedRegex(@"/Prev\s+(\d+)")]
    private static partial Regex TrailerPrev();
}
