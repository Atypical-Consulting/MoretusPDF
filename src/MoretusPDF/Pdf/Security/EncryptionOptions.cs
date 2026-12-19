using System.Security.Cryptography;

namespace MoretusPDF.Pdf.Security;

/// <summary>
/// What the AES-256 (R6) security handler needs from the public encryption settings: the passwords,
/// the permissions (every one allowed by default, as in QuestPDF), whether metadata is encrypted, and
/// an optional source of fresh randomness (null: values derived from the content, see
/// <see cref="EncryptionRandomness"/>).
/// </summary>
internal sealed record EncryptionOptions
{
    /// <summary>The password that opens the document; may be empty when <see cref="OwnerPassword"/> is set.</summary>
    public string UserPassword { get; init; } = string.Empty;

    /// <summary>The password that lifts the restrictions; empty takes <see cref="UserPassword"/>.</summary>
    public string OwnerPassword { get; init; } = string.Empty;

    /// <summary>Printing, at full quality (/P bits 3 and 12).</summary>
    public bool AllowPrinting { get; init; } = true;

    /// <summary>Changes other than those the other flags cover (/P bit 4).</summary>
    public bool AllowModification { get; init; } = true;

    /// <summary>Copying text and graphics (/P bit 5).</summary>
    public bool AllowContentExtraction { get; init; } = true;

    /// <summary>Adding or changing annotations and filling forms (/P bit 6).</summary>
    public bool AllowAnnotation { get; init; } = true;

    /// <summary>Filling existing form fields (/P bit 9).</summary>
    public bool AllowFillingForms { get; init; } = true;

    /// <summary>Inserting, rotating or deleting pages and changing bookmarks (/P bit 11).</summary>
    public bool AllowAssembly { get; init; } = true;

    /// <summary>When false, /Type /Metadata streams stay in clear (/EncryptMetadata false).</summary>
    public bool EncryptMetadata { get; init; } = true;

    /// <summary>A source of fresh randomness, or null for values derived from the content.</summary>
    public RandomNumberGenerator? Randomness { get; init; }
}
