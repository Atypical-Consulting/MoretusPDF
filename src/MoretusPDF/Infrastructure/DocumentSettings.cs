namespace MoretusPDF.Infrastructure;

/// <summary>
/// Generation settings, returned by <see cref="IDocument.GetSettings"/>. It exists so that QuestPDF documents
/// (<c>GetSettings() =&gt; DocumentSettings.Default</c>) compile unchanged. The settings are
/// <see cref="PDFA_Conformance"/> and, MoretusPDF only, <see cref="Attachments"/> and <see cref="Encryption"/>: streams
/// are always compressed the same way and images keep their original data.
/// </summary>
public sealed class DocumentSettings
{
    /// <summary>A new instance with default values.</summary>
    public static DocumentSettings Default => new();

    /// <summary>
    /// The PDF/A conformance level to generate (QuestPDF 2026.x name): <see cref="Infrastructure.PDFA_Conformance.PDFA_2B"/>,
    /// <see cref="Infrastructure.PDFA_Conformance.PDFA_3B"/> or <see cref="Infrastructure.PDFA_Conformance.PDFA_3U"/>, and
    /// unlike QuestPDF's, the output stays deterministic. PDF/A-3 adds <see cref="Attachments"/> and
    /// <see cref="DocumentMetadata.XmpExtension"/>, enough for a Factur-X or ZUGFeRD invoice in one pass. A document that
    /// cannot conform (a character no registered font has, a CMYK JPEG, an imported <c>PdfPage</c>) throws
    /// <see cref="MoretusPDF.Drawing.Exceptions.DocumentDrawingException"/>. Any other level throws
    /// <see cref="NotSupportedException"/> when the document is generated.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "QuestPDF 2026.x name, kept so that ported code compiles.")]
    public PDFA_Conformance PDFA_Conformance { get; set; }

    /// <summary>
    /// Files to embed in the generated PDF (MoretusPDF only: QuestPDF attaches files after generation, through
    /// <c>DocumentOperation.AddAttachment</c>). Never null, so a collection initializer works:
    /// <c>Attachments = { new() { Key = "data.xml", Content = xml, MimeType = "text/xml" } }</c>. Keys must be unique.
    /// PDF/A allows attachments only at part 3 (<see cref="Infrastructure.PDFA_Conformance.PDFA_3B"/> or
    /// <see cref="Infrastructure.PDFA_Conformance.PDFA_3U"/>): with <see cref="Infrastructure.PDFA_Conformance.PDFA_2B"/>
    /// generation throws <see cref="InvalidOperationException"/>.
    /// An invalid attachment throws <see cref="ArgumentException"/> before the document is composed.
    /// </summary>
    public IList<Fluent.DocumentOperation.DocumentAttachment> Attachments { get; } = new List<Fluent.DocumentOperation.DocumentAttachment>();

    /// <summary>
    /// Encrypts the generated document with AES-256 and the given passwords and permissions (MoretusPDF only:
    /// QuestPDF encrypts an existing file through <see cref="Fluent.DocumentOperation.Encrypt"/>); null, the default,
    /// writes it in clear. The settings are read when the document is generated, before it is composed: both
    /// passwords empty throw <see cref="ArgumentException"/>, and encryption together with
    /// <see cref="PDFA_Conformance"/> throws <see cref="InvalidOperationException"/>, because PDF/A forbids encryption.
    /// </summary>
    public Fluent.DocumentOperation.Encryption256Bit? Encryption { get; set; }
}

/// <summary>
/// PDF/A conformance levels, with QuestPDF 2026.x's names. <see cref="PDFA_2B"/>, <see cref="PDFA_3B"/> and
/// <see cref="PDFA_3U"/> can be generated. The numeric values are stable: new levels are appended.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "QuestPDF 2026.x name, kept so that ported code compiles.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "QuestPDF 2026.x name.")]
public enum PDFA_Conformance
{
    /// <summary>No PDF/A conformance (the default).</summary>
    None = 0,

    /// <summary>PDF/A-2b (ISO 19005-2, level B). Attachments are refused: PDF/A-2 allows only PDF/A files as attachments.</summary>
    PDFA_2B = 1,

    /// <summary>
    /// PDF/A-3b (ISO 19005-3, level B): PDF/A-2b plus embedded files of any type
    /// (<see cref="DocumentSettings.Attachments"/>), each listed in the catalog's associated files, as hybrid e-invoices
    /// such as Factur-X and ZUGFeRD need.
    /// </summary>
    PDFA_3B = 2,

    /// <summary>
    /// PDF/A-3u (ISO 19005-3, level U): PDF/A-3b whose text also maps to Unicode. MoretusPDF writes a ToUnicode map
    /// for every font, so it accepts the same documents as <see cref="PDFA_3B"/>.
    /// </summary>
    PDFA_3U = 3,
}

/// <summary>QuestPDF licence types. MoretusPDF is MIT licensed: the value is accepted and ignored.</summary>
public enum LicenseType
{
    /// <summary>QuestPDF Community licence.</summary>
    Community,

    /// <summary>QuestPDF Professional licence.</summary>
    Professional,

    /// <summary>QuestPDF Enterprise licence.</summary>
    Enterprise,
}
