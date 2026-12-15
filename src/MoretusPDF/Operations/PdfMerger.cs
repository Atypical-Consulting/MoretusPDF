using MoretusPDF.Pdf;
using UglyToad.PdfPig.Exceptions;

namespace MoretusPDF.Operations;

/// <summary>A group of external PDFs appended after the base document, introduced by a separator page.</summary>
/// <param name="Separator">PDF whose pages are inserted before the group (for example one generated with MoretusPDF); null for none.</param>
/// <param name="Documents">External PDFs, in order. Unreadable ones are skipped and reported.</param>
/// <param name="Name">Optional label echoed in <see cref="SkippedDocument"/>.</param>
public sealed record MergeGroup(byte[]? Separator, IReadOnlyList<byte[]> Documents, string? Name = null);

/// <summary>An external PDF left out of the merge.</summary>
/// <param name="GroupIndex">Zero-based index of the group.</param>
/// <param name="GroupName">The group's <see cref="MergeGroup.Name"/>.</param>
/// <param name="Position">Zero-based index of the document within its group.</param>
/// <param name="Reason">Why the document could not be read.</param>
public sealed record SkippedDocument(int GroupIndex, string? GroupName, int Position, string Reason);

/// <summary>The merged PDF and the documents that were skipped.</summary>
/// <param name="Pdf">The merged PDF.</param>
/// <param name="Skipped">Unreadable external documents, in input order.</param>
public sealed record MergeResult(byte[] Pdf, IReadOnlyList<SkippedDocument> Skipped);

/// <summary>Operations on existing PDF files.</summary>
public static class PdfMerger
{
    /// <summary>
    /// Appends groups of external PDFs after <paramref name="basePdf"/>. The result keeps the base
    /// document's information dictionary. An external PDF that cannot be read never fails the
    /// merge: it is skipped and reported. Output is deterministic for the same inputs.
    /// </summary>
    /// <exception cref="InvalidDataException">The base document or a separator cannot be read.</exception>
    public static MergeResult Merge(byte[] basePdf, IEnumerable<MergeGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(basePdf);
        ArgumentNullException.ThrowIfNull(groups);
        PdfWriter writer = new();
        int catalog = writer.Reserve();
        int pagesId = writer.Reserve();
        List<int> pages = [];
        List<SkippedDocument> skipped = [];

        int? info = Import(basePdf, "base document", importer =>
        {
            pages.AddRange(importer.ImportPages(pagesId));
            return importer.ImportInfo();
        });

        int groupIndex = 0;
        foreach (MergeGroup group in groups)
        {
            if (group.Separator is byte[] separator)
            {
                pages.AddRange(Import(separator, $"separator of group {groupIndex}", importer => importer.ImportPages(pagesId)));
            }

            for (int position = 0; position < group.Documents.Count; position++)
            {
                int mark = writer.Count;
                if (TryImport(group.Documents[position], writer, pagesId, out IReadOnlyList<int> imported, out string reason))
                {
                    pages.AddRange(imported);
                }
                else
                {
                    writer.Rollback(mark);
                    skipped.Add(new SkippedDocument(groupIndex, group.Name, position, reason));
                }
            }

            groupIndex++;
        }

        writer.Set(pagesId, $"<< /Type /Pages /Kids [{string.Join(' ', pages.Select(id => $"{id} 0 R"))}] /Count {pages.Count} >>");
        writer.Set(catalog, $"<< /Type /Catalog /Pages {pagesId} 0 R >>");
        return new MergeResult(writer.Finish(catalog, info), skipped);

        T Import<T>(byte[] pdf, string role, Func<PdfImporter, T> action)
        {
            try
            {
                using PdfImporter importer = new(pdf, writer);
                return action(importer);
            }
            catch (Exception exception) when (IsReadFailure(exception))
            {
                throw new InvalidDataException($"The {role} cannot be read: {Reason(exception)}", exception);
            }
        }
    }

    /// <summary>True when <see cref="Merge"/> would include this PDF (same filter).</summary>
    public static bool IsReadable(byte[] pdf) => IsReadable(pdf, out _);

    /// <summary>True when <see cref="Merge"/> would include this PDF; otherwise gives the reason.</summary>
    public static bool IsReadable(byte[] pdf, out string? reason)
    {
        bool readable = TryImport(pdf, new PdfWriter(), 0, out _, out string why);
        reason = readable ? null : why;
        return readable;
    }

    private static bool TryImport(byte[]? pdf, PdfWriter writer, int pagesId, out IReadOnlyList<int> pages, out string reason)
    {
        pages = [];
        reason = string.Empty;
        if (pdf is null || pdf.Length == 0)
        {
            reason = "Empty document.";
            return false;
        }

        try
        {
            using PdfImporter importer = new(pdf, writer);
            pages = importer.ImportPages(pagesId);
            return true;
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            reason = Reason(exception);
            return false;
        }
    }

    // A damaged file can surface almost any exception from the parser; only fatal runtime conditions propagate.
    private static bool IsReadFailure(Exception exception) =>
        exception is not (OutOfMemoryException or StackOverflowException or ThreadAbortException or OperationCanceledException);

    private static string Reason(Exception exception) => exception switch
    {
        PdfDocumentEncryptedException => "The document is encrypted and requires a password.",
        _ => $"{exception.GetType().Name}: {exception.Message}",
    };
}
