using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO.Compression;
using MoretusPDF.Operations;
using UglyToad.PdfPig;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>What the organize tool writes.</summary>
public enum OrganizeOutput
{
    /// <summary>Every page of the plan, as one PDF.</summary>
    AllPages,

    /// <summary>The selected pages, in display order, as one PDF.</summary>
    SelectedPages,

    /// <summary>Every page of the plan, cut into several PDFs in a ZIP.</summary>
    Split,
}

/// <summary>Where <see cref="OrganizeOutput.Split"/> cuts.</summary>
public enum SplitMode
{
    /// <summary>A new file every <see cref="OrganizeExportOptions.Every"/> pages.</summary>
    EveryN,

    /// <summary>One file per range of <see cref="OrganizeExportOptions.Ranges"/>, such as "1-3,4-6".</summary>
    Ranges,

    /// <summary>One file per page.</summary>
    OnePerPage,
}

/// <summary>How <see cref="Organizer.Export"/> writes the plan.</summary>
public sealed record OrganizeExportOptions
{
    /// <summary>The file names start with this, e.g. "report" for "report-organized.pdf".</summary>
    public string Name { get; init; } = "organized";

    public OrganizeOutput Output { get; init; } = OrganizeOutput.AllPages;

    /// <summary>For <see cref="OrganizeOutput.SelectedPages"/>: 0-based positions in the plan; their order does not matter.</summary>
    public IReadOnlyCollection<int> Selected { get; init; } = [];

    public SplitMode Split { get; init; } = SplitMode.EveryN;

    /// <summary>For <see cref="SplitMode.EveryN"/>: the pages per file, at least 1.</summary>
    public int Every { get; init; } = 2;

    /// <summary>For <see cref="SplitMode.Ranges"/>: 1-based page ranges of the result, "1-3,4-6" (see <see cref="Organizer.TryParseRanges"/>).</summary>
    public string Ranges { get; init; } = string.Empty;
}

/// <summary>One PDF the export wrote: the file itself, or an entry of the ZIP.</summary>
public sealed record OrganizePart(string FileName, int PageCount);

/// <summary>The file to download, a PDF or a ZIP of PDFs.</summary>
public sealed record OrganizeExport(string FileName, string MediaType, byte[] Bytes, IReadOnlyList<OrganizePart> Parts);

/// <summary>
/// The organize tool's exporter: opens the files and writes an <see cref="OrganizePlan"/> as one PDF, the selected
/// pages as one PDF, or split into several PDFs packed in a ZIP. Every PDF is made by <see cref="OrganizePlan.Merge"/>,
/// so pages are copied, never redrawn. Deterministic: the same plan and options give the same bytes.
/// </summary>
public static class Organizer
{
    public const string PdfMediaType = "application/pdf";

    public const string ZipMediaType = "application/zip";

    // ZIP stores local times from 1980 on; a fixed one keeps the archive's bytes the same from run to run.
    private static readonly DateTimeOffset ZipTimestamp = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Opens a PDF for organizing. A file that cannot be read gets a reason meant for the visitor and is left out;
    /// it never stops the others.
    /// </summary>
    public static bool TryOpen(string fileName, byte[] data, [NotNullWhen(true)] out OrganizeSource? source, out string reason)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(data);
        source = null;
        if (data.Length == 0)
        {
            reason = "The file is empty.";
            return false;
        }

        if (!PdfMerger.IsReadable(data, out string? problem))
        {
            reason = Friendly(problem);
            return false;
        }

        try
        {
            using PdfDocument document = PdfDocument.Open(data);
            if (document.NumberOfPages == 0)
            {
                reason = "The PDF has no page.";
                return false;
            }

            source = new OrganizeSource(fileName, data, document.NumberOfPages);
            reason = string.Empty;
            return true;
        }
#pragma warning disable CA1031 // A file PdfPig cannot count is reported like any other unreadable file.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            reason = Friendly(exception.Message);
            return false;
        }
    }

    /// <summary>Writes the plan as <paramref name="options"/> asks.</summary>
    /// <exception cref="InvalidOperationException">There is no page to write (no page, or no selection).</exception>
    /// <exception cref="ArgumentException">The ranges cannot be read; the message says why, for the visitor.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="OrganizeExportOptions.Every"/> is below 1.</exception>
    public static OrganizeExport Export(OrganizePlan plan, OrganizeExportOptions options)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(options);
        if (plan.Pages.Count == 0)
        {
            throw new InvalidOperationException("There is no page to put in the PDF.");
        }

        switch (options.Output)
        {
            case OrganizeOutput.SelectedPages:
                if (options.Selected.Count == 0)
                {
                    throw new InvalidOperationException("Select at least one page.");
                }

                return Single(plan.Take(options.Selected), $"{options.Name}-selection.pdf");
            case OrganizeOutput.Split:
                return Split(plan, options);
            default:
                return Single(plan, $"{options.Name}-organized.pdf");
        }
    }

    /// <summary>The 0-based positions of each part of a split, in order.</summary>
    /// <exception cref="ArgumentException">The ranges cannot be read.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="OrganizeExportOptions.Every"/> is below 1.</exception>
    public static IReadOnlyList<IReadOnlyList<int>> SplitParts(int pageCount, OrganizeExportOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        switch (options.Split)
        {
            case SplitMode.Ranges:
                if (!TryParseRanges(options.Ranges, pageCount, out IReadOnlyList<(int First, int Last)> ranges, out string error))
                {
                    throw new ArgumentException(error, nameof(options));
                }

                return [.. ranges.Select(range => (IReadOnlyList<int>)[.. Enumerable.Range(range.First - 1, range.Last - range.First + 1)])];
            default:
                int every = options.Split == SplitMode.OnePerPage ? 1 : options.Every;
                ArgumentOutOfRangeException.ThrowIfLessThan(every, 1, nameof(options));
                return [.. Enumerable.Range(0, pageCount).Chunk(every).Select(chunk => (IReadOnlyList<int>)chunk)];
        }
    }

    /// <summary>
    /// Reads page ranges such as "1-3, 4-6, 8": comma-separated, each a page or a first-last range of 1-based pages.
    /// Ranges may overlap. On failure <paramref name="error"/> says why, for the visitor.
    /// </summary>
    public static bool TryParseRanges(string? text, int pageCount, out IReadOnlyList<(int First, int Last)> ranges, out string error)
    {
        ranges = [];
        error = string.Empty;
        string[] parts = (text ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            error = "Type the page ranges, for example 1-3,4-6.";
            return false;
        }

        List<(int, int)> list = [];
        foreach (string part in parts)
        {
            string[] ends = part.Split('-', StringSplitOptions.TrimEntries);
            if (ends.Length > 2 || !int.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out int first)
                || !int.TryParse(ends[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int last))
            {
                error = $"\"{part}\" is not a page or a range like 4-6.";
                return false;
            }

            if (first < 1 || last < 1)
            {
                error = "Pages are numbered from 1.";
                return false;
            }

            if (last < first)
            {
                error = string.Create(CultureInfo.InvariantCulture, $"The range {first}-{last} goes backwards: write it {last}-{first}.");
                return false;
            }

            if (last > pageCount)
            {
                error = pageCount == 1 ? "There is only 1 page." : string.Create(CultureInfo.InvariantCulture, $"There are only {pageCount} pages.");
                return false;
            }

            list.Add((first, last));
        }

        ranges = list;
        return true;
    }

    /// <summary>A file name without its folder and extension, made safe for a download: "Report 2027.PDF" gives "Report 2027".</summary>
    public static string BaseName(string? fileName)
    {
        string name = fileName ?? string.Empty;
        name = name[(name.LastIndexOfAny(['/', '\\']) + 1)..];
        int dot = name.LastIndexOf('.');
        if (dot >= 0)
        {
            name = name[..dot];
        }

        name = string.Concat(name.Select(c => char.IsControl(c) || "<>:\"|?*".Contains(c, StringComparison.Ordinal) ? '-' : c)).Trim(' ', '.', '-');
        return name.Length == 0 ? "organized" : name;
    }

    private static OrganizeExport Single(OrganizePlan plan, string fileName) =>
        new(fileName, PdfMediaType, plan.Merge(), [new OrganizePart(fileName, plan.Pages.Count)]);

    private static OrganizeExport Split(OrganizePlan plan, OrganizeExportOptions options)
    {
        IReadOnlyList<IReadOnlyList<int>> parts = SplitParts(plan.Pages.Count, options);
        int width = parts.Count.ToString(CultureInfo.InvariantCulture).Length;
        List<OrganizePart> written = [];
        using MemoryStream stream = new();
        using (ZipArchive zip = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            for (int index = 0; index < parts.Count; index++)
            {
                string name = $"{options.Name}-part-{(index + 1).ToString(CultureInfo.InvariantCulture).PadLeft(width, '0')}.pdf";
                byte[] pdf = plan.Take(parts[index]).Merge();
                ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                entry.LastWriteTime = ZipTimestamp;
                using (Stream content = entry.Open())
                {
                    content.Write(pdf);
                }

                written.Add(new OrganizePart(name, parts[index].Count));
            }
        }

        return new OrganizeExport($"{options.Name}-split.zip", ZipMediaType, stream.ToArray(), written);
    }

    // PdfMerger reports "InvalidDataException: The page tree…": the exception's name means nothing to a visitor.
    private static string Friendly(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return "The file is not a PDF that can be read.";
        }

        int colon = reason.IndexOf(": ", StringComparison.Ordinal);
        bool typeName = colon > 0 && reason[..colon].EndsWith("Exception", StringComparison.Ordinal) && !reason[..colon].Contains(' ', StringComparison.Ordinal);
        return typeName ? reason[(colon + 2)..] : reason;
    }
}
