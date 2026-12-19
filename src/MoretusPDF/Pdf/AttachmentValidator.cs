using System.Xml;
using MoretusPDF.Infrastructure;
using static MoretusPDF.Fluent.DocumentOperation;

namespace MoretusPDF.Pdf;

/// <summary>
/// An attachment with its defaults applied and its bytes in memory, ready to be written. <see cref="Name"/> is the
/// file name shown by readers; <see cref="Key"/> is the name-tree key.
/// </summary>
internal sealed record ResolvedAttachment(
    string Key,
    string Name,
    string MimeType,
    string? Description,
    DateTimeOffset? CreationDate,
    DateTimeOffset? ModificationDate,
    DocumentAttachmentRelationship Relationship,
    bool Replace,
    byte[] Content);

/// <summary>
/// Checks attachments and the XMP extension before anything is composed or written, so a mistake fails early with a
/// message naming the setting.
/// </summary>
internal static class AttachmentValidator
{
    /// <summary>The setting named in generation-time messages.</summary>
    public const string SettingsSource = "DocumentSettings.Attachments";

    private const string RdfNamespace = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";

    /// <summary>
    /// Checks the generation settings against the PDF/A part (null without PDF/A), then resolves the attachments.
    /// </summary>
    /// <exception cref="InvalidOperationException">Attachments under PDF/A-2, an XMP extension without PDF/A, or two attachments with the same key.</exception>
    /// <exception cref="ArgumentException">An attachment is incomplete or has an invalid MIME type.</exception>
    /// <exception cref="InvalidDataException">The XMP extension is not a list of <c>rdf:Description</c> elements.</exception>
    public static IReadOnlyList<ResolvedAttachment> Check(DocumentSettings settings, DocumentMetadata metadata, int? pdfaPart)
    {
        if (pdfaPart is null && metadata.XmpExtension is not null)
        {
            throw new InvalidOperationException("DocumentMetadata.XmpExtension needs a PDF/A conformance level: without PDF/A no XMP packet is written. Set DocumentSettings.PDFA_Conformance, or leave XmpExtension null.");
        }

        if (pdfaPart is 2 && settings.Attachments.Count > 0)
        {
            throw new InvalidOperationException($"{SettingsSource} cannot be used with PDFA_Conformance.PDFA_2B: PDF/A-2 allows only PDF/A files as attachments. Use PDFA_Conformance.PDFA_3B.");
        }

        CheckXmpExtension(metadata.XmpExtension);
        return Resolve(settings.Attachments, SettingsSource);
    }

    /// <summary>
    /// Applies the defaults (<c>Key</c> from the file name of <c>FilePath</c>, else <c>AttachmentName</c>;
    /// <c>AttachmentName</c> from <c>Key</c>), checks every attachment, then reads each <c>FilePath</c> once. Nothing
    /// is read when any attachment is invalid. <paramref name="source"/> names the setting or call in messages. With
    /// <paramref name="uniqueKeys"/> false, two attachments may share a key: the caller decides which one wins.
    /// </summary>
    public static IReadOnlyList<ResolvedAttachment> Resolve(IEnumerable<DocumentAttachment> attachments, string source, bool uniqueKeys = true)
    {
        ArgumentNullException.ThrowIfNull(attachments);
        List<(DocumentAttachment Attachment, string Key, string Name)> checkedAttachments = [];
        HashSet<string> keys = new(StringComparer.Ordinal);
        int index = 0;
        foreach (DocumentAttachment? attachment in attachments)
        {
            string at = $"{source}[{index}]";
            if (attachment is null)
            {
                throw new ArgumentException($"{at} is null.");
            }

            bool hasPath = !string.IsNullOrEmpty(attachment.FilePath);
            if (hasPath == (attachment.Content is not null))
            {
                throw new ArgumentException($"{at} must set exactly one of FilePath and Content.");
            }

            string? key = attachment.Key;
            if (string.IsNullOrEmpty(key) && hasPath)
            {
                key = Path.GetFileName(attachment.FilePath);
            }

            if (string.IsNullOrEmpty(key))
            {
                key = attachment.AttachmentName;
            }

            if (string.IsNullOrEmpty(key))
            {
                throw new ArgumentException($"{at} has an empty Key: set Key, or FilePath or AttachmentName to derive it.");
            }

            if (!IsMimeType(attachment.MimeType))
            {
                throw new ArgumentException($"{at} has the MIME type '{attachment.MimeType}': it must have the form type/subtype, without parameters.");
            }

            if (!keys.Add(key) && uniqueKeys)
            {
                throw new InvalidOperationException($"{source} has two attachments with the Key '{key}': keys must be unique.");
            }

            checkedAttachments.Add((attachment, key, string.IsNullOrEmpty(attachment.AttachmentName) ? key : attachment.AttachmentName));
            index++;
        }

        return [.. checkedAttachments.Select(entry => new ResolvedAttachment(
            entry.Key,
            entry.Name,
            entry.Attachment.MimeType,
            entry.Attachment.Description,
            entry.Attachment.CreationDate,
            entry.Attachment.ModificationDate,
            entry.Attachment.Relationship,
            entry.Attachment.Replace,
            entry.Attachment.Content ?? File.ReadAllBytes(entry.Attachment.FilePath!)))];
    }

    /// <summary>
    /// Checks that <paramref name="extension"/> (when not null) is well-formed XML made of one or more top-level
    /// <c>rdf:Description</c> elements, parsed inside an <c>rdf:RDF</c> wrapper with DTDs prohibited. Processing
    /// instructions, comments and CDATA sections are refused anywhere: the fragment is copied verbatim, so none of
    /// them can carry an <c>&lt;?xpacket end?&gt;</c> that would end the XMP packet early.
    /// </summary>
    /// <exception cref="InvalidDataException">
    /// The extension is malformed, holds something else at the top level, or holds a processing instruction, a comment or a CDATA section.
    /// </exception>
    public static void CheckXmpExtension(string? extension)
    {
        if (extension is null)
        {
            return;
        }

        XmlReaderSettings settings = new()
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreWhitespace = true,
        };

        int descriptions = 0;
        try
        {
            using StringReader text = new($"<rdf:RDF xmlns:rdf=\"{RdfNamespace}\">{extension}</rdf:RDF>");
            using XmlReader reader = XmlReader.Create(text, settings);
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.ProcessingInstruction:
                        throw Invalid($"it holds the processing instruction <?{reader.Name}?>.");
                    case XmlNodeType.Comment:
                        throw Invalid("it holds a comment.");
                    case XmlNodeType.CDATA:
                        throw Invalid("it holds a CDATA section; escape the text instead.");
                    default:
                        break;
                }

                if (reader.Depth != 1 || reader.NodeType == XmlNodeType.EndElement)
                {
                    continue;
                }

                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "Description" || reader.NamespaceURI != RdfNamespace)
                {
                    throw Invalid($"its top-level content must be rdf:Description elements, not {Describe(reader)}.");
                }

                descriptions++;
            }
        }
        catch (XmlException exception)
        {
            throw new InvalidDataException($"DocumentMetadata.XmpExtension is not well-formed XML: {exception.Message}", exception);
        }

        if (descriptions == 0)
        {
            throw Invalid("it holds no rdf:Description element.");
        }

        static InvalidDataException Invalid(string reason) => new($"DocumentMetadata.XmpExtension is invalid: {reason}");

        static string Describe(XmlReader reader) => reader.NodeType == XmlNodeType.Element
            ? $"the element {reader.Name} ({reader.NamespaceURI})"
            : $"{reader.NodeType} content";
    }

    /// <summary>A MIME type of the form <c>type/subtype</c>, both RFC 2045 tokens.</summary>
    private static bool IsMimeType(string? value)
    {
        int slash = value?.IndexOf('/', StringComparison.Ordinal) ?? -1;
        return slash > 0 && slash < value!.Length - 1 && IsToken(value.AsSpan(0, slash)) && IsToken(value.AsSpan(slash + 1));

        static bool IsToken(ReadOnlySpan<char> token)
        {
            foreach (char c in token)
            {
                if (c is <= ' ' or >= '\u007F' || "()<>@,;:\\\"/[]?=".Contains(c, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
