using System.Globalization;
using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;
using UglyToad.PdfPig;

namespace MoretusPDF.Demo.Documents.Merging;

/// <summary>A file to merge.</summary>
/// <param name="FileName">The uploaded file name, used in reports and, without its extension, as the default bookmark.</param>
/// <param name="Title">The bookmark title; blank means the file name without its extension.</param>
/// <param name="Data">The file's bytes.</param>
public sealed record MergeInput(string FileName, string? Title, byte[] Data)
{
    /// <summary>The bookmark (and cover list) name: <see cref="Title"/>, else the file name without extension.</summary>
    public string DisplayName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Title))
            {
                return Title.Trim();
            }

            string name = Path.GetFileNameWithoutExtension(FileName ?? string.Empty);
            return string.IsNullOrWhiteSpace(name) ? FileName ?? string.Empty : name;
        }
    }
}

/// <summary>How to merge.</summary>
public sealed class MergeOptions
{
    /// <summary>The cover title used when <see cref="CoverTitle"/> is blank.</summary>
    public const string DefaultCoverTitle = "Merged documents";

    /// <summary>When true, a generated cover page (title and list of the merged files) comes first.</summary>
    public bool AddCoverPage { get; set; } = true;

    public string CoverTitle { get; set; } = DefaultCoverTitle;
}

/// <summary>A file left out of the merge.</summary>
/// <param name="FileName">The input's file name.</param>
/// <param name="Reason">Why it could not be read, from <see cref="PdfMerger"/>.</param>
public sealed record MergeSkip(string FileName, string Reason);

/// <summary>The merged PDF, the files left out and how many were merged.</summary>
public sealed record MergeOutcome(byte[] Pdf, IReadOnlyList<MergeSkip> Skipped, int IncludedCount);

/// <summary>Nothing could be merged. The message is meant for the end user; <see cref="Skipped"/> says why per file.</summary>
public sealed class MergeException : Exception
{
    public MergeException()
    {
    }

    public MergeException(string message)
        : base(message)
    {
    }

    public MergeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public MergeException(string message, IReadOnlyList<MergeSkip> skipped)
        : base(message) => Skipped = skipped;

    public IReadOnlyList<MergeSkip> Skipped { get; } = [];
}

/// <summary>
/// Merges uploaded PDFs over <see cref="PdfMerger"/>, in the given order, with one bookmark per file.
/// <list type="bullet">
/// <item>Each input is checked with <see cref="PdfMerger.IsReadable(byte[], out string?)"/> first; unreadable ones are
/// reported in <see cref="MergeOutcome.Skipped"/> and never break the merge.</item>
/// <item>With <see cref="MergeOptions.AddCoverPage"/>, a generated cover page is the base document and every included
/// file gets a bookmark.</item>
/// <item>Without a cover, the first readable file is the base document: it keeps its own metadata and bookmarks but gets
/// no bookmark of its own (PdfMerger only bookmarks the groups appended to the base).</item>
/// </list>
/// The output is deterministic for the same inputs and options.
/// </summary>
public static class PdfMergeService
{
    /// <summary>Merges <paramref name="inputs"/>; throws <see cref="MergeException"/> when none of them is readable.</summary>
    public static MergeOutcome Merge(IReadOnlyList<MergeInput> inputs, MergeOptions options) => Merge(inputs, options, PdfMerger.Merge);

    /// <summary>
    /// The merge with its merger injected, so a test can make a file fail late (after <see cref="PdfMerger.IsReadable(byte[], out string?)"/>
    /// accepted it), which real bytes cannot do: both run the same import.
    /// </summary>
    internal static MergeOutcome Merge(IReadOnlyList<MergeInput> inputs, MergeOptions options, Func<byte[], IEnumerable<MergeGroup>, MergeResult> merger)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(options);
        if (inputs.Count == 0)
        {
            throw new MergeException("Add at least one PDF to merge.", []);
        }

        List<MergeInput> readable = [];
        List<MergeSkip> skipped = [];
        foreach (MergeInput input in inputs)
        {
            if (input.Data is not { Length: > 0 })
            {
                skipped.Add(new MergeSkip(input.FileName, "The file is empty."));
            }
            else if (PdfMerger.IsReadable(input.Data, out string? reason))
            {
                readable.Add(input);
            }
            else
            {
                skipped.Add(new MergeSkip(input.FileName, reason ?? "The file is not a readable PDF."));
            }
        }

        // Each pass either succeeds or drops at least one file, so this ends.
        while (true)
        {
            if (readable.Count == 0)
            {
                throw new MergeException("None of the files could be read as a PDF, so there is nothing to merge.", skipped);
            }

            byte[] basePdf;
            List<MergeInput> appended;
            if (options.AddCoverPage)
            {
                string title = string.IsNullOrWhiteSpace(options.CoverTitle) ? MergeOptions.DefaultCoverTitle : options.CoverTitle.Trim();
                basePdf = Cover(title, readable).GeneratePdf();
                appended = readable;
            }
            else
            {
                basePdf = readable[0].Data;
                appended = readable[1..];
            }

            MergeResult result;
            try
            {
                result = merger(basePdf, appended.Select(input => new MergeGroup(null, [input.Data], input.DisplayName)));
            }
            catch (InvalidDataException exception) when (!options.AddCoverPage)
            {
                // The base document is copied with its bookmarks, named destinations and metadata, which IsReadable
                // does not check: a file can pass it and still fail here. The next readable file becomes the base.
                skipped.Add(new MergeSkip(readable[0].FileName, $"The file could not be used as the first document: {exception.InnerException?.Message ?? exception.Message}"));
                readable.RemoveAt(0);
                continue;
            }

            // IsReadable already filtered the inputs, but a file can still fail while its pages are copied.
            HashSet<MergeInput> failed = [];
            foreach (SkippedDocument late in result.Skipped)
            {
                MergeInput input = appended[late.GroupIndex];
                skipped.Add(new MergeSkip(input.FileName, late.Reason));
                failed.Add(input);
            }

            readable.RemoveAll(failed.Contains);
            if (failed.Count == 0 || !options.AddCoverPage)
            {
                return new MergeOutcome(result.Pdf, skipped, readable.Count);
            }

            // The cover lists the files: build it again without the ones that were just skipped.
        }
    }

    private static IDocument Cover(string title, IReadOnlyList<MergeInput> files)
    {
        List<(string Name, int? Pages)> entries = [.. files.Select(file => (file.DisplayName, PageCount(file.Data)))];

        return Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(2.5f, Unit.Centimetre);
            page.DefaultTextStyle(style => style.FontSize(11).FontFamily(DemoFonts.Roboto).FontColor("#1F2937"));
            page.Content().PaddingTop(120).Column(column =>
            {
                column.Spacing(8);
                column.Item().Text(title).FontSize(30).Bold().FontColor("#0F4C5C");
                column.Item().Text("Merged in your browser with MoretusPDF").FontSize(12).FontColor("#6B7280");
                column.Item().PaddingVertical(18).LineHorizontal(1.5f).LineColor("#0F4C5C");
                for (int i = 0; i < entries.Count; i++)
                {
                    (string name, int? pages) = entries[i];
                    column.Item().Row(row =>
                    {
                        row.Spacing(10);
                        row.ConstantItem(24).AlignRight().Text($"{(i + 1).ToString(CultureInfo.InvariantCulture)}.").FontColor("#6B7280");
                        row.RelativeItem().Text(name).Medium();
                        if (pages is int count)
                        {
                            row.AutoItem().Text(Count(count, "page")).FontColor("#6B7280");
                        }
                    });
                }
            });
            page.Footer().AlignCenter().Text($"{Count(entries.Count, "file")}, in this order, follow this cover.")
                .FontSize(9).FontColor("#6B7280");
        }))
        .WithMetadata(new DocumentMetadata { Title = title, Creator = "MoretusPDF Studio" });
    }

    private static string Count(int count, string noun) =>
        $"{count.ToString(CultureInfo.InvariantCulture)} {noun}{(count == 1 ? string.Empty : "s")}";

    /// <summary>The page count for the cover's list, or null when PdfPig cannot tell (PdfMerger reads more leniently).</summary>
    private static int? PageCount(byte[] pdf)
    {
        try
        {
            using PdfDocument document = PdfDocument.Open(pdf);
            return document.NumberOfPages;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
    }
}
