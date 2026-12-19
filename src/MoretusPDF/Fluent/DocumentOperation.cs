using System.Security.Cryptography;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;
using MoretusPDF.Pdf;
using MoretusPDF.Pdf.Security;

namespace MoretusPDF.Fluent;

/// <summary>
/// Post-processing of an existing PDF, with QuestPDF 2026.x's names: load a file or bytes, then save. The PDF is
/// re-written through <see cref="PdfMerger"/>, so the output is deterministic and keeps what a merge keeps (pages,
/// outline, named destinations, layers, attachments, information dictionary) but not the XMP metadata packet: it is not
/// PDF/A.
/// </summary>
public sealed class DocumentOperation
{
    private readonly byte[] pdf;
    private readonly string? password;
    private readonly List<DocumentAttachment> attachments = [];
    private Encryption256Bit? encryption;

    private DocumentOperation(byte[] pdf, string? password)
    {
        this.pdf = pdf;
        this.password = password;
    }

    /// <summary>
    /// Loads the PDF at <paramref name="filePath"/> (QuestPDF name). The file is read once, now. The
    /// <paramref name="password"/> (user or owner) opens an encrypted PDF; it is not needed for a PDF that has only an
    /// owner password.
    /// </summary>
    public static DocumentOperation LoadFile(string filePath, string? password = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);
        return new DocumentOperation(File.ReadAllBytes(filePath), password);
    }

    /// <summary>
    /// Starts from the PDF in <paramref name="pdf"/> (MoretusPDF only: the library and the browser demo work on
    /// bytes). A <paramref name="password"/> is handled as in <see cref="LoadFile"/>.
    /// </summary>
    public static DocumentOperation FromBinaryData(byte[] pdf, string? password = null)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        return new DocumentOperation(pdf, password);
    }

    /// <summary>Writes the result to <paramref name="filePath"/> (QuestPDF name).</summary>
    /// <exception cref="InvalidDataException">The source PDF cannot be read, or it is encrypted and the password is missing or wrong.</exception>
    /// <exception cref="ArgumentException">
    /// An added attachment is invalid, or reuses a key without <see cref="DocumentAttachment.Replace"/>, or the
    /// <see cref="Encrypt"/> settings have no password.
    /// </exception>
    public void Save(string filePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);
        File.WriteAllBytes(filePath, Save());
    }

    /// <summary>Returns the result as bytes (MoretusPDF only).</summary>
    /// <exception cref="InvalidDataException">The source PDF cannot be read, or it is encrypted and the password is missing or wrong.</exception>
    /// <exception cref="ArgumentException">
    /// An added attachment is invalid, or reuses a key without <see cref="DocumentAttachment.Replace"/>, or the
    /// <see cref="Encrypt"/> settings have no password.
    /// </exception>
    public byte[] Save() => PdfMerger.Merge(
        pdf,
        [],
        new MergeOptions { BasePassword = password, Encryption = encryption },
        AttachmentValidator.Resolve(attachments, "DocumentOperation.AddAttachment", uniqueKeys: false)).Pdf;

    /// <summary>
    /// Encrypts the result with AES-256 (QuestPDF name): a second call replaces the first. The settings are read when
    /// the result is saved.
    /// </summary>
    /// <returns>This operation.</returns>
    public DocumentOperation Encrypt(Encryption256Bit encryption)
    {
        ArgumentNullException.ThrowIfNull(encryption);
        this.encryption = encryption;
        return this;
    }

    /// <summary>
    /// Embeds a file in the result (QuestPDF name). The source PDF's own attachments are kept. An attachment whose
    /// <see cref="DocumentAttachment.Key"/> the source, or an earlier call, already uses replaces that one when
    /// <see cref="DocumentAttachment.Replace"/> is set; otherwise <see cref="Save()"/> throws
    /// <see cref="ArgumentException"/>. The attachment is checked, and its <see cref="DocumentAttachment.FilePath"/>
    /// read, when the result is saved. Dates it leaves unset are left out: the result has no document dates to fall
    /// back on. The result is not PDF/A; to write PDF/A-3 with attachments, use <see cref="DocumentSettings.Attachments"/>.
    /// </summary>
    /// <returns>This operation.</returns>
    public DocumentOperation AddAttachment(DocumentAttachment attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        attachments.Add(attachment);
        return this;
    }

    /// <summary>
    /// AES-256 encryption (PDF 2.0 standard security handler, revision 6) with permissions (QuestPDF 2026.x name).
    /// Used by <see cref="Encrypt"/>, <see cref="DocumentSettings.Encryption"/> and <see cref="MergeOptions.Encryption"/>.
    /// Every permission is allowed by default, as in QuestPDF. The output is deterministic: unless
    /// <see cref="Randomness"/> is set, the file key, salts and IVs are derived from the passwords, the permissions
    /// and the content.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1034:Nested types should not be visible", Justification = "QuestPDF 2026.x name (DocumentOperation.Encryption256Bit), kept so that ported code compiles.")]
    public sealed class Encryption256Bit
    {
        /// <summary>
        /// The password that opens the document (default empty: anyone can open it, and the restrictions apply).
        /// Passwords are prepared with SASLprep and cut to 127 UTF-8 bytes.
        /// </summary>
        public string UserPassword { get; set; } = string.Empty;

        /// <summary>
        /// The password that opens the document without restrictions (default empty: it then takes
        /// <see cref="UserPassword"/>). Both empty throw <see cref="ArgumentException"/> when the document is written.
        /// </summary>
        public string OwnerPassword { get; set; } = string.Empty;

        /// <summary>Printing, at full quality (default true).</summary>
        public bool AllowPrinting { get; set; } = true;

        /// <summary>Copying or extracting text and graphics (default true).</summary>
        public bool AllowContentExtraction { get; set; } = true;

        /// <summary>Adding or changing annotations, and filling form fields (default true).</summary>
        public bool AllowAnnotation { get; set; } = true;

        /// <summary>Changing the document in ways the other permissions do not cover (default true).</summary>
        public bool AllowModification { get; set; } = true;

        /// <summary>Filling existing form fields, even when <see cref="AllowAnnotation"/> is false (default true).</summary>
        public bool AllowFillingForms { get; set; } = true;

        /// <summary>Inserting, rotating or deleting pages, and changing bookmarks (default true).</summary>
        public bool AllowAssembly { get; set; } = true;

        /// <summary>Whether the XMP metadata stream is encrypted too (default true).</summary>
        public bool EncryptMetadata { get; set; } = true;

        /// <summary>
        /// A source of fresh randomness for the file key, salts and IVs (MoretusPDF only). Null, the default, derives
        /// them from the passwords, the permissions and the content, so the same input gives the same bytes; set it,
        /// for example to <see cref="RandomNumberGenerator.Create()"/>, for different bytes on every save. The values
        /// are drawn in a fixed order (file key, user salts, owner salts, /Perms bytes, then one IV per string and
        /// stream in writing order), so a deterministic source gives deterministic bytes.
        /// </summary>
        public RandomNumberGenerator? Randomness { get; set; }

        /// <summary>An immutable copy, taken when a document is written, with its passwords checked.</summary>
        internal EncryptionOptions Snapshot()
        {
            EncryptionOptions options = new()
            {
                UserPassword = UserPassword ?? string.Empty,
                OwnerPassword = OwnerPassword ?? string.Empty,
                AllowPrinting = AllowPrinting,
                AllowModification = AllowModification,
                AllowContentExtraction = AllowContentExtraction,
                AllowAnnotation = AllowAnnotation,
                AllowFillingForms = AllowFillingForms,
                AllowAssembly = AllowAssembly,
                EncryptMetadata = EncryptMetadata,
                Randomness = Randomness,
            };
            _ = StandardSecurityHandler.PreparePasswords(options);
            return options;
        }
    }

    /// <summary>
    /// A file to embed in a PDF (QuestPDF 2026.x name). Exactly one of <see cref="FilePath"/> and
    /// <see cref="Content"/> must be set. Used by <see cref="DocumentSettings.Attachments"/> and <see cref="AddAttachment"/>.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1034:Nested types should not be visible", Justification = "QuestPDF 2026.x name (DocumentOperation.DocumentAttachment), kept so that ported code compiles.")]
    public sealed class DocumentAttachment
    {
        /// <summary>
        /// The key of the attachment in the document's embedded-files name tree. When null or empty, it defaults to
        /// the file name of <see cref="FilePath"/>, else to <see cref="AttachmentName"/>. Keys must be unique.
        /// </summary>
        public string? Key { get; set; }

        /// <summary>
        /// The file to embed, read into memory once when the document is generated. Unlike QuestPDF, its
        /// file-system dates are not used, so the output stays deterministic.
        /// </summary>
        public string? FilePath { get; set; }

        /// <summary>The bytes to embed (MoretusPDF only), instead of <see cref="FilePath"/>.</summary>
        public byte[]? Content { get; set; }

        /// <summary>The file name shown by PDF readers. When null or empty, it defaults to <see cref="Key"/>.</summary>
        public string? AttachmentName { get; set; }

        /// <summary>The MIME type, in the form <c>type/subtype</c> (default <c>application/octet-stream</c>).</summary>
        public string MimeType { get; set; } = "application/octet-stream";

        /// <summary>An optional description shown by PDF readers.</summary>
        public string? Description { get; set; }

        /// <summary>The file's creation date. When null, the document's creation date is used, if any.</summary>
        public DateTimeOffset? CreationDate { get; set; }

        /// <summary>The file's modification date. When null, the document's modification date is used, if any.</summary>
        public DateTimeOffset? ModificationDate { get; set; }

        /// <summary>How the file relates to the document (default <see cref="DocumentAttachmentRelationship.Unspecified"/>).</summary>
        public DocumentAttachmentRelationship Relationship { get; set; } = DocumentAttachmentRelationship.Unspecified;

        /// <summary>When adding to an existing PDF, replaces an attachment with the same <see cref="Key"/> instead of failing.</summary>
        public bool Replace { get; set; }
    }

    /// <summary>How an attachment relates to the document: its PDF/A-3 <c>/AFRelationship</c> (QuestPDF 2026.x names).</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1034:Nested types should not be visible", Justification = "QuestPDF 2026.x name (DocumentOperation.DocumentAttachmentRelationship), kept so that ported code compiles.")]
    public enum DocumentAttachmentRelationship
    {
        /// <summary>The file holds the data the document's content is drawn from, such as tables or graphs.</summary>
        Data,

        /// <summary>The file is the original source of the document's content.</summary>
        Source,

        /// <summary>The file is an alternative representation of the content, such as a structured invoice.</summary>
        Alternative,

        /// <summary>The file supplements the document's content, for example to make it easier to read.</summary>
        Supplement,

        /// <summary>The relationship is unknown or none of the others (the ISO 32000-2 default).</summary>
        Unspecified,
    }
}
