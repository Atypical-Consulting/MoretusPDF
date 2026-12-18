using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>The CSV text cannot be used. The message is meant for the end user.</summary>
public sealed class CsvException : Exception
{
    public CsvException()
    {
    }

    public CsvException(string message)
        : base(message)
    {
    }

    public CsvException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Delimited text read into a table, by an own RFC 4180 parser (no dependency): quoted fields may hold the delimiter,
/// line breaks and doubled quotes; a byte-order mark and CRLF, LF or CR line ends are accepted; a row shorter than the
/// widest one is padded with empty cells. Pure and deterministic. Shared by the CSV, labels and mail-merge tools.
/// </summary>
public sealed partial class CsvTable
{
    /// <summary>The most data rows a table may have.</summary>
    public const int MaxRows = 5000;

    /// <summary>The most columns a table may have.</summary>
    public const int MaxColumns = 40;

    /// <summary>The most cells (rows times columns) a table may have: the PDF is built on one browser thread.</summary>
    public const int MaxCells = 50_000;

    /// <summary>The most characters of text that are read.</summary>
    public const int MaxCharacters = 2_000_000;

    private static readonly char[] Candidates = [',', ';', '\t'];

    private CsvTable(char delimiter, bool hasHeader, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        Delimiter = delimiter;
        HasHeader = hasHeader;
        Headers = headers;
        Rows = rows;
    }

    /// <summary>The delimiter the text was split on.</summary>
    public char Delimiter { get; }

    /// <summary>True when the first record is the header; otherwise <see cref="Headers"/> are generated ("Column 1"...).</summary>
    public bool HasHeader { get; }

    /// <summary>One name per column.</summary>
    public IReadOnlyList<string> Headers { get; }

    /// <summary>The data rows, each as wide as <see cref="Headers"/>.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; }

    /// <summary>The number of columns.</summary>
    public int ColumnCount => Headers.Count;

    /// <summary>The delimiter as a word, for the screen: "comma", "semicolon" or "tab".</summary>
    public static string DelimiterName(char delimiter) => delimiter switch
    {
        ',' => "comma",
        ';' => "semicolon",
        '\t' => "tab",
        _ => $"\"{delimiter}\"",
    };

    /// <summary>
    /// Reads <paramref name="text"/>. The delimiter is detected (comma, semicolon or tab) unless given.
    /// </summary>
    /// <exception cref="CsvException">There is no data, or it is over <see cref="MaxRows"/>, <see cref="MaxColumns"/> or <see cref="MaxCharacters"/>.</exception>
    public static CsvTable Parse(string text, char? delimiter = null, bool hasHeader = true)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaxCharacters)
        {
            throw new CsvException(string.Create(CultureInfo.InvariantCulture, $"This text is too long: {MaxCharacters:N0} characters at most."));
        }

        text = text.TrimStart('﻿');
        char separator = delimiter ?? DetectDelimiter(text);
        List<List<string>> records = Split(text, separator);
        if (records.Count == 0)
        {
            throw new CsvException("There is no data: paste or drop some CSV.");
        }

        int width = records.Max(record => record.Count);
        if (width > MaxColumns)
        {
            throw new CsvException(string.Create(CultureInfo.InvariantCulture, $"There are {width} columns: {MaxColumns} at most."));
        }

        int dataRows = records.Count - (hasHeader ? 1 : 0);
        if (dataRows > MaxRows)
        {
            throw new CsvException(string.Create(CultureInfo.InvariantCulture, $"There are {dataRows:N0} rows: {MaxRows:N0} at most."));
        }

        if ((long)dataRows * width > MaxCells)
        {
            throw new CsvException(string.Create(CultureInfo.InvariantCulture, $"This table has {(long)dataRows * width:N0} cells ({dataRows:N0} rows by {width} columns): {MaxCells:N0} at most."));
        }

        foreach (List<string> record in records.Where(record => record.Count < width))
        {
            record.AddRange(Enumerable.Repeat(string.Empty, width - record.Count));
        }

        string[] headers = hasHeader
            ? [.. records[0]]
            : [.. Enumerable.Range(1, width).Select(number => string.Create(CultureInfo.InvariantCulture, $"Column {number}"))];
        IReadOnlyList<string>[] rows = [.. records.Skip(hasHeader ? 1 : 0).Select(record => (IReadOnlyList<string>)record)];
        return new CsvTable(separator, hasHeader, headers, rows);
    }

    /// <summary>
    /// Reads the text of a file: UTF-8 or UTF-16 as its byte-order mark says, else UTF-8 when the bytes are valid UTF-8,
    /// else Windows-1252 (what a spreadsheet's "CSV" export often is). The byte-order mark is dropped.
    /// </summary>
    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes[3..]);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes[2..]);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        }

        try
        {
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return string.Create(bytes.Length, bytes.ToArray(), (chars, source) =>
            {
                for (int i = 0; i < source.Length; i++)
                {
                    byte b = source[i];
                    chars[i] = b is >= 0x80 and <= 0x9F ? Windows1252[b - 0x80] : (char)b;
                }
            });
        }
    }

    // Windows-1252 differs from Latin-1 only in 0x80-0x9F; the five bytes it leaves undefined map to the control character.
    private const string Windows1252 =
        "\u20AC\u0081\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152\u008D\u017D\u008F"
        + "\u0090\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153\u009D\u017E\u0178";

    /// <summary>
    /// Guesses the delimiter: the candidate (comma, semicolon, tab) found, outside quotes, the same non-zero number of
    /// times on the most lines of the first lines. A tie goes to comma, then semicolon, then tab; no candidate: comma.
    /// </summary>
    public static char DetectDelimiter(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        const int sampleLines = 20;
        List<int[]> lines = [];
        int[] counts = new int[Candidates.Length];
        bool inQuotes = false;
        bool any = false;
        bool atFieldStart = true; // the same rule as Split: a quote only opens a field that is still empty
        int commas = 0;
        int digitCommas = 0;
        for (int i = text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0; i < text.Length && lines.Count < sampleLines; i++)
        {
            char c = text[i];
            any = true;
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }

                continue;
            }

            if (c == '"' && atFieldStart)
            {
                inQuotes = true;
                atFieldStart = false;
            }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                lines.Add(counts);
                counts = new int[Candidates.Length];
                any = false;
                atFieldStart = true;
            }
            else
            {
                int index = Array.IndexOf(Candidates, c);
                if (index >= 0)
                {
                    counts[index]++;
                    atFieldStart = true;
                    if (c == ',')
                    {
                        commas++;
                        if (i > 0 && i + 1 < text.Length && char.IsAsciiDigit(text[i - 1]) && char.IsAsciiDigit(text[i + 1]))
                        {
                            digitCommas++;
                        }
                    }
                }
                else
                {
                    atFieldStart = false;
                }
            }
        }

        if (any && lines.Count < sampleLines)
        {
            lines.Add(counts);
        }

        char best = ',';
        (int Lines, int Count) bestScore = (0, 0);
        for (int index = 0; index < Candidates.Length; index++)
        {
            int[] column = [.. lines.Select(line => line[index]).Where(count => count > 0)];

            // A comma that only ever sits between digits is a decimal comma ("1,5"), not a delimiter, when another
            // candidate is there to be the delimiter.
            bool decimalComma = Candidates[index] == ',' && commas > 0 && digitCommas == commas;
            if (column.Length == 0 || (decimalComma && lines.Any(line => line[1] > 0 || line[2] > 0)))
            {
                continue;
            }

            IGrouping<int, int> mode = column.GroupBy(count => count).OrderByDescending(group => group.Count()).ThenByDescending(group => group.Key).First();
            (int Lines, int Count) score = (mode.Count(), mode.Key);
            if (score.CompareTo(bestScore) > 0)
            {
                bestScore = score;
                best = Candidates[index];
            }
        }

        return best;
    }

    /// <summary>
    /// True when the column holds numbers: at least 90% of its non-empty cells look like one (digits with a sign, a
    /// currency symbol, a percent sign, or thousands and decimal marks of either convention), and there is at least one.
    /// </summary>
    public bool IsNumericColumn(int column)
    {
        if (column < 0 || column >= ColumnCount)
        {
            throw new ArgumentOutOfRangeException(nameof(column));
        }

        int filled = 0;
        int numbers = 0;
        foreach (IReadOnlyList<string> row in Rows)
        {
            string cell = row[column].Trim();
            if (cell.Length == 0)
            {
                continue;
            }

            filled++;
            if (LooksNumeric(cell))
            {
                numbers++;
            }
        }

        return filled > 0 && numbers * 10 >= filled * 9;
    }

    /// <summary>True when <paramref name="cell"/> reads as a number, e.g. "1,234.50", "1.234,50", "-3", "12 %", "€ 4".</summary>
    public static bool LooksNumeric(string cell)
    {
        ArgumentNullException.ThrowIfNull(cell);
        string core = cell.Trim().Trim('(', ')').Trim().TrimStart('+', '-', '−').Trim();
        core = core.Trim('€', '$', '£', '¥', '%', '\u00A0', ' ').TrimStart('+', '-', '\u2212').Trim();

        // "007" and "01234" are codes, not quantities.
        bool code = core.Length > 1 && core[0] == '0' && char.IsAsciiDigit(core[1]);
        return core.Length > 0 && !code && NumberPattern().IsMatch(core);
    }

    // Thousands in groups of three ("1,234.50", "1.234,50", "1 234"), or plain digits with one decimal mark ("1,5"):
    // so "12.05.2024", "1.2.3" and "555 1234" are not numbers.
    [GeneratedRegex(@"^([0-9]{1,3}([.,'\u00A0\u202F ][0-9]{3})+([.,][0-9]+)?|[0-9]+([.,][0-9]+)?|[.,][0-9]+)([eE][+-]?[0-9]+)?$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NumberPattern();

    private static List<List<string>> Split(string text, char delimiter)
    {
        List<List<string>> records = [];
        List<string> record = [];
        StringBuilder field = new();
        bool inQuotes = false;
        bool quoted = false; // the current field was opened with a quote, so an empty record is still a record
        bool touched = false;

        void EndField()
        {
            record.Add(field.ToString());
            field.Clear();
            quoted = false;
        }

        void EndRecord()
        {
            if (touched || record.Count > 0 || field.Length > 0 || quoted)
            {
                EndField();
                records.Add(record);
            }

            record = [];
            touched = false;
        }

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(c);
                }

                continue;
            }

            if (c == '"' && field.Length == 0 && !quoted)
            {
                inQuotes = true;
                quoted = true;
                touched = true;
            }
            else if (c == delimiter)
            {
                touched = true;
                EndField();
            }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                EndRecord();
            }
            else
            {
                touched = true;
                field.Append(c);
            }
        }

        EndRecord();
        return records;
    }
}
