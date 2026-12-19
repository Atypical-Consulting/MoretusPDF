using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using MoretusPDF.Pdf;
using MoretusPDF.Pdf.Security;
using UglyToad.PdfPig.Exceptions;
using static MoretusPDF.Pdf.PdfFormat;

namespace MoretusPDF.Operations;

/// <summary>A group of external PDFs appended after the base document, introduced by a separator page.</summary>
/// <param name="Separator">PDF whose pages are inserted before the group (for example one generated with MoretusPDF); null for none.</param>
/// <param name="Documents">External PDFs, in order. Unreadable ones are skipped and reported.</param>
/// <param name="Name">Optional label echoed in <see cref="SkippedDocument"/>; when set, the merged document gets a bookmark with this title pointing at the group's first page.</param>
public sealed record MergeGroup(byte[]? Separator, IReadOnlyList<byte[]> Documents, string? Name = null)
{
    /// <summary>
    /// External PDFs with their own page selection and rotation, in order. When set, they replace
    /// <see cref="Documents"/>, and <see cref="SkippedDocument.Position"/> indexes this list.
    /// </summary>
    public IReadOnlyList<MergeDocument>? Items { get; init; }

    /// <summary>A group whose documents each carry a page selection and a rotation.</summary>
    /// <param name="separator">PDF whose pages are inserted before the group; null for none.</param>
    /// <param name="items">External PDFs, in order. Unreadable ones, and ones a selected page is missing from, are skipped and reported.</param>
    /// <param name="name">Optional label, as for <see cref="Name"/>.</param>
    public static MergeGroup From(byte[]? separator, IReadOnlyList<MergeDocument> items, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        return new MergeGroup(separator, [], name) { Items = items };
    }
}

/// <summary>An external PDF to append, optionally limited to some of its pages and rotated.</summary>
/// <param name="Pdf">The PDF. An unreadable one is skipped and reported.</param>
/// <param name="Pages">Pages to take, in this order (repeats allowed); null for every page. A page outside the document makes it skipped and reported.</param>
/// <param name="Rotation">Clockwise degrees added to each page's /Rotate (modulo 360): 0, 90, 180 or 270.</param>
public sealed record MergeDocument(byte[] Pdf, PageSelection? Pages = null, int Rotation = 0)
{
    private readonly int rotation = PdfMerger.CheckRotation(Rotation, nameof(Rotation));

    /// <summary>Clockwise degrees added to each page's /Rotate (modulo 360): 0, 90, 180 or 270.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Any other value.</exception>
    public int Rotation
    {
        get => rotation;
        init => rotation = PdfMerger.CheckRotation(value, nameof(Rotation));
    }

    /// <summary>
    /// The password (user or owner) that opens an encrypted PDF; not needed when it has only an owner password. With a
    /// missing or wrong password the document is skipped and reported as encrypted.
    /// </summary>
    public string? Password { get; init; }
}

/// <summary>What <see cref="PdfMerger.Merge(byte[], IEnumerable{MergeGroup}, MergeOptions)"/> changes in the base document.</summary>
public sealed record MergeOptions
{
    private readonly int baseRotation;

    /// <summary>
    /// Pages of the base document to keep, in this order (repeats allowed); null keeps every page.
    /// Bookmarks and named destinations pointing at a page left out are dropped (the children of
    /// such a bookmark take its place), and so are the targets of links that point at one.
    /// </summary>
    public PageSelection? BasePages { get; init; }

    /// <summary>Clockwise degrees added to the /Rotate of every kept base page (modulo 360): 0, 90, 180 or 270.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Any other value.</exception>
    public int BaseRotation
    {
        get => baseRotation;
        init => baseRotation = PdfMerger.CheckRotation(value, nameof(BaseRotation));
    }

    /// <summary>Changes to the document information dictionary; null keeps the base document's as it is.</summary>
    public DocumentInfoOverride? Info { get; init; }

    /// <summary>
    /// The password (user or owner) that opens an encrypted base document; not needed when it has only an owner
    /// password. A missing or wrong password makes <see cref="PdfMerger.Merge(byte[], IEnumerable{MergeGroup}, MergeOptions)"/>
    /// throw <see cref="InvalidDataException"/>.
    /// </summary>
    public string? BasePassword { get; init; }

    /// <summary>
    /// Encrypts the result with AES-256 and the given passwords and permissions; null, the default, writes it in
    /// clear. The settings are read when the merge runs.
    /// </summary>
    public DocumentOperation.Encryption256Bit? Encryption { get; init; }
}

/// <summary>
/// Changes to the document information dictionary of a merge result. For each field, null keeps
/// the base document's value, an empty string removes the entry, and any other text replaces it.
/// The merge result never carries the base document's XMP metadata packet, so the information
/// dictionary is the whole of its document metadata.
/// </summary>
public sealed record DocumentInfoOverride
{
    /// <summary>The /Title entry.</summary>
    public string? Title { get; init; }

    /// <summary>The /Author entry.</summary>
    public string? Author { get; init; }

    /// <summary>The /Subject entry.</summary>
    public string? Subject { get; init; }

    /// <summary>The /Keywords entry.</summary>
    public string? Keywords { get; init; }

    /// <summary>The /Creator entry.</summary>
    public string? Creator { get; init; }

    /// <summary>The /Producer entry.</summary>
    public string? Producer { get; init; }

    /// <summary>
    /// Drops the base document's whole information dictionary (and any metadata packet) first: the
    /// fields set here are then the only entries written, and none at all leaves no dictionary.
    /// </summary>
    public bool ClearAll { get; init; }
}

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
    private const string BaseDocument = "base document";

    /// <summary>Where the password of an encrypted base document comes from, named in the error when it is missing or wrong.</summary>
    private const string PasswordSources = "MergeOptions.BasePassword, or the DocumentOperation password";

    /// <summary>
    /// Appends groups of external PDFs after <paramref name="basePdf"/>. The result keeps the base
    /// document's information dictionary, bookmarks, named destinations and attachments (embedded
    /// files and the catalog /AF array; those of appended documents are not kept), and adds one bookmark
    /// per group that has a <see cref="MergeGroup.Name"/>, pointing at the group's first page (its
    /// separator, or else its first readable document). An external PDF that cannot be read never
    /// fails the merge: it is skipped and reported. Output is deterministic for the same inputs.
    /// </summary>
    /// <exception cref="InvalidDataException">The base document or a separator cannot be read.</exception>
    public static MergeResult Merge(byte[] basePdf, IEnumerable<MergeGroup> groups) => Merge(basePdf, groups, new MergeOptions());

    /// <summary>
    /// Appends groups of external PDFs after <paramref name="basePdf"/>, as
    /// <see cref="Merge(byte[], IEnumerable{MergeGroup})"/> does, with <paramref name="options"/>
    /// choosing the base pages to keep, their rotation, the information dictionary, the base document's password and
    /// the encryption of the result. Pages are copied whole: links, annotations and form fields stay. Output is
    /// deterministic for the same inputs.
    /// </summary>
    /// <exception cref="InvalidDataException">
    /// The base document or a separator cannot be read, or the base document is encrypted and
    /// <see cref="MergeOptions.BasePassword"/> is missing or wrong.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="MergeOptions.BasePages"/> names a page the base document does not have.</exception>
    /// <exception cref="ArgumentException"><see cref="MergeOptions.Encryption"/> has neither a user nor an owner password, or a password SASLprep refuses.</exception>
    public static MergeResult Merge(byte[] basePdf, IEnumerable<MergeGroup> groups, MergeOptions options) => Merge(basePdf, groups, options, []);

    /// <summary>
    /// The merge of <see cref="Merge(byte[], IEnumerable{MergeGroup}, MergeOptions)"/>, adding <paramref name="attachments"/>
    /// after the base document's own. An attachment whose key the base document (or an earlier attachment) already
    /// uses replaces that entry, in the name tree and in /AF, when its <c>Replace</c> is set. Dates an attachment
    /// leaves unset stay out of its /Params: a merge has no document dates of its own.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// An attachment reuses a key without <c>Replace</c>, or <see cref="MergeOptions.Encryption"/> has neither a user nor
    /// an owner password, or a password SASLprep refuses.
    /// </exception>
    internal static MergeResult Merge(byte[] basePdf, IEnumerable<MergeGroup> groups, MergeOptions options, IReadOnlyList<ResolvedAttachment> attachments)
    {
        ArgumentNullException.ThrowIfNull(basePdf);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(attachments);
        List<ResolvedAttachment> added = Added(attachments);
        HashSet<string> addedKeys = new(added.Select(attachment => attachment.Key), StringComparer.Ordinal);
        EncryptionOptions? encryption = options.Encryption?.Snapshot();
        PdfWriter writer = new();
        int catalog = writer.Reserve();
        int pagesId = writer.Reserve();
        List<int> pages = [];
        List<SkippedDocument> skipped = [];
        List<OutlineItem> outline = [];
        NamedDestinations destinations = NamedDestinations.None;
        ImportedEmbeddedFiles embedded = ImportedEmbeddedFiles.None;
        OptionalContent layers = new();
        string? outside = null;

        int? info = Import(basePdf, BaseDocument, options.BasePassword, keepNamedDestinations: true, importer =>
        {
            IReadOnlyList<int>? selected = null;
            if (options.BasePages is PageSelection selection && !selection.TryResolve(importer.PageCount, out selected, out string reason))
            {
                outside = reason;
                return null;
            }

            pages.AddRange(importer.ImportPages(pagesId, selected, options.BaseRotation));
            outline.AddRange(importer.ImportOutline());
            destinations = importer.ImportNamedDestinations();
            layers.Append(importer.ImportOptionalContent());
            embedded = importer.ImportEmbeddedFiles(addedKeys);
            return options.Info is DocumentInfoOverride overrides ? importer.ImportInfo(overrides) : importer.ImportInfo();
        });

        if (outside is not null)
        {
            throw new ArgumentOutOfRangeException(nameof(options), $"The base page selection does not fit the base document: {outside}");
        }

        // Thrown here, not inside Import, which reports any exception as an unreadable document.
        if (added.Find(attachment => !attachment.Replace && embedded.Keys.Contains(attachment.Key)) is ResolvedAttachment clash)
        {
            throw new ArgumentException($"The source PDF already has an attachment with the Key '{clash.Key}': set Replace = true to replace it.", nameof(attachments));
        }

        int groupIndex = 0;
        foreach (MergeGroup group in groups)
        {
            int firstPage = pages.Count;
            if (group.Separator is byte[] separator)
            {
                pages.AddRange(Import(separator, $"separator of group {groupIndex}", password: null, keepNamedDestinations: false, importer =>
                {
                    IReadOnlyList<int> imported = importer.ImportPages(pagesId);
                    layers.Append(importer.ImportOptionalContent());
                    return imported;
                }));
            }

            IReadOnlyList<MergeDocument> items = group.Items ?? [.. group.Documents.Select(pdf => new MergeDocument(pdf))];
            for (int position = 0; position < items.Count; position++)
            {
                int mark = writer.Count;
                if (TryImport(items[position], writer, pagesId, layers, out IReadOnlyList<int> imported, out string reason))
                {
                    pages.AddRange(imported);
                }
                else
                {
                    writer.Rollback(mark);
                    skipped.Add(new SkippedDocument(groupIndex, group.Name, position, reason));
                }
            }

            if (group.Name is string name && pages.Count > firstPage)
            {
                outline.Add(new OutlineItem(writer.Reserve(), $" /Title {TextString(name)} /Dest [{pages[firstPage]} 0 R /Fit]", 1));
            }

            groupIndex++;
        }

        IReadOnlyList<EmbeddedFileEntry> written = EmbeddedFiles.Write(writer, added, new DocumentMetadata());
        writer.Set(pagesId, $"<< /Type /Pages /Kids [{string.Join(' ', pages.Select(id => $"{id} 0 R"))}] /Count {pages.Count} >>");
        string names = CatalogNames.Entry(destinations.NameTree, EmbeddedFiles.NameTree([.. embedded.Entries, .. written]), encryption is null ? null : writer);
        string associated = EmbeddedFiles.AssociatedFiles([.. embedded.AssociatedFiles, .. written.Select(entry => entry.FileSpec)]);
        string extensions = encryption is null ? string.Empty : StandardSecurityHandler.CatalogEntry;
        writer.Set(catalog, $"<< /Type /Catalog /Pages {pagesId} 0 R{Outlines(writer, outline)}{destinations.CatalogDests}{names}{associated}{layers.CatalogEntry()}{extensions} >>");
        return new MergeResult(writer.Finish(catalog, info, encryption), skipped);

        T Import<T>(byte[] pdf, string role, string? password, bool keepNamedDestinations, Func<PdfImporter, T> action)
        {
            try
            {
                using PdfImporter importer = new(pdf, writer, keepNamedDestinations, password);
                return action(importer);
            }
            catch (PdfDocumentEncryptedException exception) when (role == BaseDocument)
            {
                string state = password is null
                    ? $"no password was given ({PasswordSources})"
                    : $"the password given ({PasswordSources}) is wrong";
                throw new InvalidDataException($"The {role} cannot be read: it is encrypted and {state}.", exception);
            }
            catch (Exception exception) when (IsReadFailure(exception))
            {
                throw new InvalidDataException($"The {role} cannot be read: {Reason(exception)}", exception);
            }
        }
    }

    /// <summary>
    /// The attachments to add, in order: one whose key an earlier one already uses takes its place when its
    /// <c>Replace</c> is set (it then comes last), and is refused otherwise.
    /// </summary>
    /// <exception cref="ArgumentException">Two attachments share a key and the later one does not set <c>Replace</c>.</exception>
    private static List<ResolvedAttachment> Added(IReadOnlyList<ResolvedAttachment> attachments)
    {
        List<ResolvedAttachment> added = [];
        foreach (ResolvedAttachment attachment in attachments)
        {
            int earlier = added.FindIndex(other => string.Equals(other.Key, attachment.Key, StringComparison.Ordinal));
            if (earlier >= 0)
            {
                if (!attachment.Replace)
                {
                    throw new ArgumentException($"Two attachments have the Key '{attachment.Key}': set Replace = true on the later one to replace the earlier one.", nameof(attachments));
                }

                added.RemoveAt(earlier);
            }

            added.Add(attachment);
        }

        return added;
    }

    /// <summary>Writes the outline root chaining the given top-level items, and returns the catalog entry (or nothing).</summary>
    private static string Outlines(PdfWriter writer, List<OutlineItem> items)
    {
        if (items.Count == 0)
        {
            return string.Empty;
        }

        int root = writer.Reserve();
        for (int i = 0; i < items.Count; i++)
        {
            string previous = i > 0 ? $" /Prev {items[i - 1].Id} 0 R" : string.Empty;
            string next = i < items.Count - 1 ? $" /Next {items[i + 1].Id} 0 R" : string.Empty;
            writer.Set(items[i].Id, $"<<{items[i].Entries} /Parent {root} 0 R{previous}{next} >>");
        }

        writer.Set(root, $"<< /Type /Outlines /First {items[0].Id} 0 R /Last {items[^1].Id} 0 R /Count {items.Sum(i => i.Visible)} >>");
        return $" /Outlines {root} 0 R";
    }

    /// <summary>True when <see cref="Merge(byte[], IEnumerable{MergeGroup})"/> would include this PDF (same filter).</summary>
    public static bool IsReadable(byte[] pdf) => IsReadable(pdf, out _);

    /// <summary>True when <see cref="Merge(byte[], IEnumerable{MergeGroup})"/> would include this PDF; otherwise gives the reason.</summary>
    public static bool IsReadable(byte[] pdf, out string? reason)
    {
        bool readable = TryImport(new MergeDocument(pdf), new PdfWriter(), 0, null, out _, out string why);
        reason = readable ? null : why;
        return readable;
    }

    private static bool TryImport(MergeDocument? document, PdfWriter writer, int pagesId, OptionalContent? layers, out IReadOnlyList<int> pages, out string reason)
    {
        pages = [];
        reason = string.Empty;
        if (document?.Pdf is not { Length: > 0 } pdf)
        {
            reason = "Empty document.";
            return false;
        }

        try
        {
            using PdfImporter importer = new(pdf, writer, password: document.Password);
            IReadOnlyList<int>? selected = null;
            if (document.Pages is PageSelection selection && !selection.TryResolve(importer.PageCount, out selected, out reason))
            {
                return false;
            }

            pages = importer.ImportPages(pagesId, selected, document.Rotation);
            OptionalContent found = importer.ImportOptionalContent();
            layers?.Append(found);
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

    /// <summary>Returns a rotation that is 0, 90, 180 or 270; throws for any other value.</summary>
    internal static int CheckRotation(int value, string name) => value is 0 or 90 or 180 or 270
        ? value
        : throw new ArgumentOutOfRangeException(name, value, "The rotation must be 0, 90, 180 or 270 degrees.");
}
