using System.Globalization;
using System.Text;
using MoretusPDF.Operations;
using LibraryMergeOptions = MoretusPDF.Operations.MergeOptions;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>The six document information fields a person can edit. An empty or null field is not set.</summary>
public sealed record MetadataFields
{
    /// <summary>The document's title.</summary>
    public string? Title { get; init; }

    /// <summary>Who made it.</summary>
    public string? Author { get; init; }

    /// <summary>What it is about.</summary>
    public string? Subject { get; init; }

    /// <summary>Search keywords.</summary>
    public string? Keywords { get; init; }

    /// <summary>The program that authored the content.</summary>
    public string? Creator { get; init; }

    /// <summary>The program that wrote the PDF.</summary>
    public string? Producer { get; init; }
}

/// <summary>What a PDF's Info dictionary holds: the editable fields, and the two dates, which are shown but never edited.</summary>
/// <param name="Fields">The editable fields, trimmed; an unset field is null.</param>
/// <param name="Created">The creation date as the file writes it, or null.</param>
/// <param name="Modified">The modification date as the file writes it, or null.</param>
/// <param name="PdfAClaim">The PDF/A level the file's XMP metadata claims, e.g. "PDF/A-2b", or null; the rewrite does not carry that packet over.</param>
public sealed record MetadataView(MetadataFields Fields, string? Created, string? Modified, string? PdfAClaim)
{
    /// <summary>True when the file has no Info field at all.</summary>
    public bool IsEmpty => Fields == new MetadataFields() && Created is null && Modified is null;
}

/// <summary>
/// Reads, edits and strips the document information of a PDF by rewriting it through <see cref="PdfMerger"/> with a
/// <see cref="DocumentInfoOverride"/>: the file is the base document of a merge with nothing appended, so pages,
/// links, bookmarks, named destinations and layers stay as they are. The rewrite is deterministic and never stamps the
/// current time, so the dates are those of the original (or gone after <see cref="Strip"/>). The merger does not carry
/// the XMP packet over, so an edit also drops it; a PDF/A file therefore stops claiming PDF/A.
/// </summary>
public static class MetadataEditor
{
    /// <summary>Reads the Info dictionary with the same reader as the Inspect tool; throws <see cref="PdfInspectException"/> when the file cannot be read.</summary>
    public static MetadataView Read(byte[] pdf)
    {
        PdfReport report = PdfInspector.Inspect(pdf);
        string? Value(string key) => report.Info.Where(field => field.Key == key).Select(field => field.Value).FirstOrDefault();
        return new MetadataView(
            new MetadataFields
            {
                Title = Value("Title"),
                Author = Value("Author"),
                Subject = Value("Subject"),
                Keywords = Value("Keywords"),
                Creator = Value("Creator"),
                Producer = Value("Producer"),
            },
            Value("Created"),
            Value("Modified"),
            report.PdfAClaim);
    }

    /// <summary>
    /// Rewrites <paramref name="pdf"/> with <paramref name="edited"/> as its fields. A field equal to what the file
    /// has stays untouched, a cleared field is removed and any other text replaces it. Throws
    /// <see cref="PdfInspectException"/> when the file cannot be read.
    /// </summary>
    public static byte[] Apply(byte[] pdf, MetadataFields edited)
    {
        ArgumentNullException.ThrowIfNull(edited);
        MetadataFields current = Read(pdf).Fields;
        return Rewrite(pdf, new DocumentInfoOverride
        {
            Title = Change(current.Title, edited.Title),
            Author = Change(current.Author, edited.Author),
            Subject = Change(current.Subject, edited.Subject),
            Keywords = Change(current.Keywords, edited.Keywords),
            Creator = Change(current.Creator, edited.Creator),
            Producer = Change(current.Producer, edited.Producer),
        });
    }

    /// <summary>Rewrites <paramref name="pdf"/> without its Info dictionary (dates included) and without XMP metadata.</summary>
    public static byte[] Strip(byte[] pdf) => Rewrite(pdf, new DocumentInfoOverride { ClearAll = true });

    /// <summary>The C# that makes the same rewrite as <see cref="Apply"/> (or <see cref="Strip"/> when <paramref name="strip"/> is true).</summary>
    public static string Code(MetadataFields original, MetadataFields edited, bool strip)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(edited);
        StringBuilder code = new();
        code.AppendLine("using MoretusPDF.Operations;");
        code.AppendLine();
        code.AppendLine("// The file is the base document of a merge with nothing appended: pages, links,");
        code.AppendLine("// bookmarks and layers stay, only the document information changes.");
        code.AppendLine("byte[] pdf = File.ReadAllBytes(\"input.pdf\");");
        code.AppendLine("MergeResult result = PdfMerger.Merge(pdf, [], new MergeOptions");
        code.AppendLine("{");
        code.AppendLine("    Info = new DocumentInfoOverride");
        code.AppendLine("    {");
        if (strip)
        {
            code.AppendLine("        ClearAll = true, // no Info dictionary, no XMP packet");
        }
        else
        {
            (string Name, string? Before, string? After)[] fields =
            [
                ("Title", original.Title, edited.Title), ("Author", original.Author, edited.Author),
                ("Subject", original.Subject, edited.Subject), ("Keywords", original.Keywords, edited.Keywords),
                ("Creator", original.Creator, edited.Creator), ("Producer", original.Producer, edited.Producer),
            ];
            bool any = false;
            foreach ((string name, string? before, string? after) in fields)
            {
                if (Change(Normalize(before), after) is string change)
                {
                    code.AppendLine(change.Length == 0 ? $"        {name} = \"\", // removes the entry," : $"        {name} = {Literal(change)},");
                    any = true;
                }
            }

            if (!any)
            {
                code.AppendLine("        // No field changed: a field left null keeps the file's value.");
            }
        }

        code.AppendLine("    },");
        code.AppendLine("});");
        code.AppendLine("File.WriteAllBytes(\"output.pdf\", result.Pdf);");
        return code.ToString();
    }

    private static byte[] Rewrite(byte[] pdf, DocumentInfoOverride info)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        // Read first: it reports an unreadable or protected file in words, which the merger would only fail on.
        _ = PdfInspector.Inspect(pdf);
        try
        {
            return PdfMerger.Merge(pdf, [], new LibraryMergeOptions { Info = info }).Pdf;
        }
        catch (InvalidDataException exception)
        {
            throw new PdfInspectException(exception.Message, exception);
        }
    }

    /// <summary>Null keeps the file's value (nothing changed), an empty string removes it, other text replaces it.</summary>
    private static string? Change(string? current, string? edited)
    {
        string? before = Normalize(current);
        string? after = Normalize(edited);
        return before == after ? null : after ?? string.Empty;
    }

    private static string? Normalize(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string Literal(string text) =>
        "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal) + "\"";

    /// <summary>A PDF date such as "D:20261218093000+01'00'" as "2026-12-18 09:30"; any other text is returned as it is.</summary>
    public static string FormatDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string text = raw.Trim();
        string digits = text.StartsWith("D:", StringComparison.Ordinal) ? text[2..] : text;
        int length = 0;
        while (length < digits.Length && length < 14 && char.IsAsciiDigit(digits[length]))
        {
            length++;
        }

        if (length < 8 || !DateTime.TryParseExact(digits[..length].PadRight(14, '0'), "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsed))
        {
            return text;
        }

        return length >= 12 ? parsed.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
