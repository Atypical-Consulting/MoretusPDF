using System.Globalization;
using System.Text;
using MoretusPDF.Infrastructure;
using MoretusPDF.Rendering;
using static MoretusPDF.Fluent.DocumentOperation;
using static MoretusPDF.Pdf.PdfFormat;

namespace MoretusPDF.Pdf;

/// <summary>An attachment written to the file: its name-tree key and the object id of its file specification.</summary>
internal readonly record struct EmbeddedFileEntry(string Key, int FileSpec);

/// <summary>
/// The attachments copied from an existing document: its <c>/EmbeddedFiles</c> entries (decoded keys, copied file
/// specifications), the copied file specifications of its catalog <c>/AF</c> array in their order, and every key its
/// name tree holds, the ones left out included.
/// </summary>
internal sealed record ImportedEmbeddedFiles(IReadOnlyList<EmbeddedFileEntry> Entries, IReadOnlyList<int> AssociatedFiles, IReadOnlySet<string> Keys)
{
    /// <summary>No attachment at all.</summary>
    public static ImportedEmbeddedFiles None { get; } = new([], [], new HashSet<string>(StringComparer.Ordinal));
}

/// <summary>
/// Writes attachments as embedded file streams with their file specifications (ISO 32000-2, 7.11.3 and 7.11.4), and
/// builds the catalog's <c>/EmbeddedFiles</c> name tree and <c>/AF</c> array (PDF/A-3 associated files) from them.
/// </summary>
internal static class EmbeddedFiles
{
    private static readonly Comparer<byte[]> EncodedOrder = Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b));

    /// <summary>
    /// Writes, for each attachment in the given order, its <c>/EmbeddedFile</c> stream then its <c>/Filespec</c>
    /// dictionary, and returns the entries in the same order. A date the attachment leaves unset comes from the
    /// document (<see cref="XmpMetadata.Dates"/>); with neither it is left out of <c>/Params</c>. Nothing is written
    /// without attachments.
    /// </summary>
    public static IReadOnlyList<EmbeddedFileEntry> Write(PdfWriter writer, IReadOnlyList<ResolvedAttachment> attachments, DocumentMetadata metadata)
    {
        if (attachments.Count == 0)
        {
            return [];
        }

        (DateTimeOffset? created, DateTimeOffset? modified) = XmpMetadata.Dates(metadata);
        List<EmbeddedFileEntry> entries = new(attachments.Count);
        foreach (ResolvedAttachment attachment in attachments)
        {
            StringBuilder parameters = new(string.Create(CultureInfo.InvariantCulture, $" /Size {attachment.Content.Length}"));
            if ((attachment.CreationDate ?? created) is DateTimeOffset creation)
            {
                parameters.Append(" /CreationDate ").Append(Date(creation));
            }

            if ((attachment.ModificationDate ?? modified) is DateTimeOffset modification)
            {
                parameters.Append(" /ModDate ").Append(Date(modification));
            }

            int stream = writer.AddStream($" /Type /EmbeddedFile /Subtype {Name(attachment.MimeType)} /Params <<{parameters} >>", attachment.Content);
            string description = string.IsNullOrEmpty(attachment.Description) ? string.Empty : $" /Desc {TextString(attachment.Description)}";
            int fileSpec = writer.Add($"<< /Type /Filespec /F {FileName(attachment.Name)} /UF {TextString(attachment.Name)}{description} /AFRelationship /{Relationship(attachment.Relationship)} /EF << /F {stream} 0 R /UF {stream} 0 R >> >>");
            entries.Add(new EmbeddedFileEntry(attachment.Key, fileSpec));
        }

        return entries;
    }

    /// <summary>
    /// The <c>/EmbeddedFiles</c> name tree, one leaf sorted by encoded key, or null without entries. When every key
    /// is printable ASCII the keys are literal strings; otherwise every key is written as UTF-16BE, so that the byte
    /// order of the keys (pdf.js) and the order of their text (qpdf) agree: a mix of ASCII and UTF-16BE keys can sort
    /// differently under the two.
    /// </summary>
    public static string? NameTree(IEnumerable<EmbeddedFileEntry> entries)
    {
        List<EmbeddedFileEntry> list = [.. entries];
        if (list.Count == 0)
        {
            return null;
        }

        bool ascii = list.All(entry => entry.Key.All(c => c is >= ' ' and < (char)0x7F));
        IEnumerable<string> pairs = ascii
            ? list
                .OrderBy(entry => SectionRegistry.Encode(entry.Key), EncodedOrder)
                .Select(entry => string.Create(CultureInfo.InvariantCulture, $"{TextString(entry.Key)} {entry.FileSpec} 0 R"))
            : list
                .Select(entry => (Encoded: (byte[])[0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes(entry.Key)], entry.FileSpec))
                .OrderBy(entry => entry.Encoded, EncodedOrder)
                .Select(entry => string.Create(CultureInfo.InvariantCulture, $"<{Convert.ToHexString(entry.Encoded)}> {entry.FileSpec} 0 R"));
        return $"<< /Names [{string.Join(' ', pairs)}] >>";
    }

    /// <summary>The catalog's <c> /AF [ … ]</c> entry, file specifications in the given order; empty without any.</summary>
    public static string AssociatedFiles(IEnumerable<int> fileSpecs)
    {
        string references = string.Join(' ', fileSpecs.Select(fileSpec => string.Create(CultureInfo.InvariantCulture, $"{fileSpec} 0 R")));
        return references.Length == 0 ? string.Empty : $" /AF [{references}]";
    }

    /// <summary>
    /// The <c>/F</c> file name: a literal string of printable ASCII, every other character (one per Unicode scalar)
    /// replaced by an underscore. The exact name is in <c>/UF</c>.
    /// </summary>
    private static string FileName(string name)
    {
        StringBuilder ascii = new(name.Length);
        foreach (Rune rune in name.EnumerateRunes())
        {
            ascii.Append(rune.Value is >= ' ' and < 0x7F ? (char)rune.Value : '_');
        }

        return TextString(ascii.ToString());
    }

    private static string Relationship(DocumentAttachmentRelationship relationship) => relationship switch
    {
        DocumentAttachmentRelationship.Data => "Data",
        DocumentAttachmentRelationship.Source => "Source",
        DocumentAttachmentRelationship.Alternative => "Alternative",
        DocumentAttachmentRelationship.Supplement => "Supplement",
        _ => "Unspecified",
    };
}
