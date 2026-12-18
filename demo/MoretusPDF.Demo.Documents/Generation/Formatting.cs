using System.Globalization;
using System.Text;

namespace MoretusPDF.Demo.Documents.Generation;

/// <summary>Short, culture-independent labels for sizes, durations and file names shown in the UI. Lives here, next to PdfGenerator, so the tests cover it.</summary>
public static class Formatting
{
    /// <summary>"512 B", "48.2 KB", "3.4 MB".</summary>
    public static string Bytes(long size) => size switch
    {
        < 1024 => string.Create(CultureInfo.InvariantCulture, $"{size} B"),
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{size / 1024d:0.#} KB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{size / (1024d * 1024d):0.#} MB"),
    };

    /// <summary>"&lt; 1 ms", "84 ms", "1,240 ms".</summary>
    public static string Milliseconds(TimeSpan elapsed) => elapsed.TotalMilliseconds < 1
        ? "< 1 ms"
        : string.Create(CultureInfo.InvariantCulture, $"{elapsed.TotalMilliseconds:#,0} ms");

    /// <summary>An integer with thousands separators.</summary>
    public static string Count(int value) => value.ToString("#,0", CultureInfo.InvariantCulture);

    /// <summary>
    /// A file name part made of letters, digits, '-', '_' and '.', so "INV 2026/014" becomes "INV-2026-014".
    /// Returns <paramref name="fallback"/> when nothing usable is left.
    /// </summary>
    public static string FileNamePart(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        StringBuilder builder = new(value.Length);
        foreach (char c in value.Trim())
        {
            bool keep = char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.';
            if (keep)
            {
                builder.Append(c);
            }
            else if (builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        string result = builder.ToString().Trim('-', '.');
        return result.Length == 0 ? fallback : result;
    }
}
