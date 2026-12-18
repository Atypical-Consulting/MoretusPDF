using MoretusPDF.Operations;
using UglyToad.PdfPig;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>What <see cref="PdfRepairService.Repair"/> did to a file.</summary>
/// <param name="Pdf">The rewritten file, or null when the file could not be read at all.</param>
/// <param name="WasValid">True when PdfPig's strict parser read the original without complaint: nothing needed fixing.</param>
/// <param name="IsValid">True when the rewritten file passes the same strict check; false when there is no rewritten file.</param>
/// <param name="PagesBefore">The pages PdfPig finds in the original with its lenient parser, or null when it finds none.</param>
/// <param name="PagesAfter">The pages of the rewritten file, or null when there is none.</param>
/// <param name="Skipped">What the merger left out, with the reason (empty when everything was kept).</param>
/// <param name="Failure">Why the file cannot be repaired, or null when it was rewritten.</param>
public sealed record RepairReport(
    byte[]? Pdf,
    bool WasValid,
    bool IsValid,
    int? PagesBefore,
    int? PagesAfter,
    IReadOnlyList<string> Skipped,
    string? Failure)
{
    /// <summary>True when a rewritten file exists.</summary>
    public bool Rewritten => Pdf is not null;
}

/// <summary>
/// Repairs a PDF by rewriting it through <see cref="PdfMerger"/>: the file is the base document of a merge with
/// nothing appended, so its pages are read leniently, repaired where the merger knows how (stream lengths, a missing
/// trailer, a corrupt Flate stream) and written again with a fresh, valid cross-reference table.
/// <para>
/// What the result keeps: the pages (content, links and annotations), the Info dictionary, bookmarks, named
/// destinations and optional-content layers. What it does not carry over: the AcroForm dictionary (form fields stay
/// visible but can no longer be filled in), the tagged-PDF structure, the XMP metadata and encryption. A file the
/// merger cannot read is reported with its reason; nothing is invented.
/// </para>
/// </summary>
public static class PdfRepairService
{
    /// <summary>Rewrites <paramref name="pdf"/>; never throws for a bad file, the report says why.</summary>
    public static RepairReport Repair(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        if (pdf.Length == 0)
        {
            return new RepairReport(null, false, false, null, null, [], "The file is empty.");
        }

        if (PdfInspector.IsEncrypted(pdf))
        {
            // The rewrite would drop the protection, which is not this tool's call to make.
            return new RepairReport(null, false, false, null, null, [], "The file is encrypted. Repairing it would remove its protection, so it is left alone.");
        }

        bool wasValid = PdfInspector.IsStrictlyValid(pdf);
        int? before = LenientPageCount(pdf);

        try
        {
            MergeResult result = PdfMerger.Merge(pdf, []);
            return new RepairReport(
                result.Pdf,
                wasValid,
                PdfInspector.IsStrictlyValid(result.Pdf),
                before,
                LenientPageCount(result.Pdf),
                [.. result.Skipped.Select(skip => skip.Reason)],
                null);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // InvalidDataException is the merger's "cannot be read"; anything else is a file it did not expect.
            return new RepairReport(null, wasValid, false, before, null, [], exception is InvalidDataException ? exception.Message : $"The file could not be rewritten: {PdfInspector.Reason(exception)}");
        }
    }

    private static int? LenientPageCount(byte[] pdf)
    {
        try
        {
            using PdfDocument document = PdfDocument.Open(pdf);
            return document.NumberOfPages is > 0 and int count ? count : null;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
    }
}
