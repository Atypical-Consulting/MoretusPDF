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

    /// <summary>Header, startxref, classic xref table, trailer, and "N G obj" at every offset.</summary>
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

        int xrefOffset = int.Parse(startxref.Groups[1].Value, CultureInfo.InvariantCulture);
        if (xrefOffset >= pdf.Length || !text.AsSpan(xrefOffset).StartsWith("xref"))
        {
            errors.Add($"startxref {xrefOffset} does not point at an xref table");
            return null;
        }

        int trailerAt = text.IndexOf("trailer", xrefOffset, StringComparison.Ordinal);
        if (trailerAt < 0)
        {
            errors.Add("no trailer after the xref table");
            return null;
        }

        SortedDictionary<int, (long Offset, int Generation)> used = [];
        int entries = 0;
        bool firstIsFreeHead = false;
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
                int id = start + i;
                entries = Math.Max(entries, id + 1);
                if (id == 0)
                {
                    firstIsFreeHead = line[17] == 'f' && generation == 65535;
                }
                else if (line[17] == 'n')
                {
                    used[id] = (offset, generation);
                }
            }
        }

        if (!firstIsFreeHead)
        {
            errors.Add("xref entry 0 must be free with generation 65535");
        }

        string trailer = text[trailerAt..];
        Match size = TrailerSize().Match(trailer);
        if (!size.Success)
        {
            errors.Add("trailer has no /Size");
        }
        else if (int.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture) is int declared && (declared != entries || declared != (used.Count == 0 ? 1 : used.Keys.Max() + 1)))
        {
            errors.Add($"trailer /Size {declared} but the xref has {entries} entries and the highest object is {(used.Count == 0 ? 0 : used.Keys.Max())}");
        }

        foreach ((int id, (long offset, int generation)) in used)
        {
            string expected = $"{id} {generation} obj";
            if (offset >= pdf.Length || !text.AsSpan((int)offset).StartsWith(expected) || !IsWhitespace(text, (int)offset + expected.Length))
            {
                errors.Add($"xref offset {offset} of object {id} does not point at \"{expected}\"");
            }
        }

        Match root = TrailerRef("Root").Match(trailer);
        if (!root.Success || !used.ContainsKey(int.Parse(root.Groups[1].Value, CultureInfo.InvariantCulture)))
        {
            errors.Add("trailer /Root is missing or does not resolve");
        }

        Match info = TrailerRef("Info").Match(trailer);
        if (info.Success && !used.ContainsKey(int.Parse(info.Groups[1].Value, CultureInfo.InvariantCulture)))
        {
            errors.Add("trailer /Info does not resolve");
        }

        return new XrefTable(used, xrefOffset);
    }

    /// <summary>Per object: exact stream /Length, complete FlateDecode data, resolvable references, Type0 fonts with ToUnicode.</summary>
    private static void CheckObjects(byte[] pdf, XrefTable xref, List<string> errors)
    {
        using PdfDocument? document = OpenStrict(pdf, errors);
        if (document is not null)
        {
            List<long> boundaries = [.. xref.Used.Values.Select(v => v.Offset).Append(xref.XrefOffset).Order()];
            foreach ((int id, (long offset, int generation)) in xref.Used)
            {
                IToken token;
                try
                {
                    token = document.Structure.GetObject(new IndirectReference(id, generation)).Data;
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    errors.Add($"object {id}: PdfPig cannot read it: {exception.Message}");
                    continue;
                }

                long end = boundaries[boundaries.BinarySearch(offset) + 1];
                CheckObjectBytes(pdf.AsSpan((int)offset, (int)(end - offset)), id, token, document, errors);
                foreach (IndirectReference reference in References(token))
                {
                    if (!xref.Used.TryGetValue((int)reference.ObjectNumber, out (long Offset, int Generation) target) || target.Generation != reference.Generation)
                    {
                        errors.Add($"object {id} references {reference.ObjectNumber} {reference.Generation} R, which is not in the xref table");
                    }
                }

                if (token is DictionaryToken font && Is(font, "Type", "Font") && Is(font, "Subtype", "Type0") && Resolve(font.Data.GetValueOrDefault("ToUnicode"), document) is not StreamToken)
                {
                    errors.Add($"object {id}: Type0 font without a ToUnicode stream (text would not extract)");
                }
            }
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

    /// <summary>Inflates the whole stream and checks the zlib Adler-32 trailer, which proves nothing was truncated.</summary>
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

        uint expected = (uint)((data[^4] << 24) | (data[^3] << 16) | (data[^2] << 8) | data[^1]);
        return ((b << 16) | a) == expected ? null : "is truncated or corrupt (Adler-32 mismatch)";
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

    [GeneratedRegex(@"\A%PDF-[12]\.\d\r?\n")]
    private static partial Regex Header();

    [GeneratedRegex(@"startxref\s+(\d+)\s+%%EOF\s*\z")]
    private static partial Regex StartXref();

    [GeneratedRegex(@"(\d+) (\d+)\r?\n((?:\d{10} \d{5} [nf](?: \r| \n|\r\n))*)")]
    private static partial Regex XrefSection();

    [GeneratedRegex(@"/Size (\d+)")]
    private static partial Regex TrailerSize();

    [GeneratedRegex(@"endobj\s*\z")]
    private static partial Regex EndObj();

    [GeneratedRegex(@"(?<=[\s>])stream(?:\r\n|\n)")]
    private static partial Regex StreamKeyword();

    [GeneratedRegex(@"\G(?:\r\n|\n|\r)?endstream")]
    private static partial Regex EndStream();

    [GeneratedRegex(@"D:(\d{14})")]
    private static partial Regex PdfDate();

    private static Regex TrailerRef(string key) => new($@"/{key} (\d+) (\d+) R", RegexOptions.CultureInvariant);

    private sealed record XrefTable(SortedDictionary<int, (long Offset, int Generation)> Used, long XrefOffset);
}
