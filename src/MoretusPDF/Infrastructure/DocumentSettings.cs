namespace MoretusPDF.Infrastructure;

/// <summary>
/// Generation settings, returned by <see cref="IDocument.GetSettings"/>. It exists so that QuestPDF documents
/// (<c>GetSettings() =&gt; DocumentSettings.Default</c>) compile unchanged. The settings are
/// <see cref="PDFA_Conformance"/> and the MoretusPDF-only <see cref="Attachments"/>: streams are always compressed the
/// same way and images keep their original data.
/// </summary>
public sealed class DocumentSettings
{
    /// <summary>A new instance with default values.</summary>
    public static DocumentSettings Default => new();

    /// <summary>
    /// The PDF/A conformance level to generate (QuestPDF 2026.x name). Only <see cref="Infrastructure.PDFA_Conformance.PDFA_2B"/> is
    /// supported, and unlike QuestPDF's, the output stays deterministic. A document that cannot conform (a character
    /// no registered font has, a CMYK JPEG, an imported <c>PdfPage</c>) throws <see cref="MoretusPDF.Drawing.Exceptions.DocumentDrawingException"/>.
    /// Any other level throws <see cref="NotSupportedException"/> when the document is generated.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "QuestPDF 2026.x name, kept so that ported code compiles.")]
    public PDFA_Conformance PDFA_Conformance { get; set; }

    /// <summary>
    /// Files to embed in the generated PDF (MoretusPDF only: QuestPDF attaches files after generation, through
    /// <c>DocumentOperation.AddAttachment</c>). Never null, so a collection initializer works:
    /// <c>Attachments = { new() { Key = "data.xml", Content = xml, MimeType = "text/xml" } }</c>. Keys must be unique.
    /// PDF/A allows attachments only at <see cref="Infrastructure.PDFA_Conformance.PDFA_3B"/>: with
    /// <see cref="Infrastructure.PDFA_Conformance.PDFA_2B"/> generation throws <see cref="InvalidOperationException"/>.
    /// An invalid attachment throws <see cref="ArgumentException"/> before the document is composed.
    /// </summary>
    public IList<Fluent.DocumentOperation.DocumentAttachment> Attachments { get; } = new List<Fluent.DocumentOperation.DocumentAttachment>();
}

/// <summary>PDF/A conformance levels, with QuestPDF 2026.x's names. Only <see cref="PDFA_2B"/> can be generated.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "QuestPDF 2026.x name, kept so that ported code compiles.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "QuestPDF 2026.x name.")]
public enum PDFA_Conformance
{
    /// <summary>No PDF/A conformance (the default).</summary>
    None,

    /// <summary>PDF/A-2b (ISO 19005-2, level B).</summary>
    PDFA_2B,

    /// <summary>PDF/A-3b. Accepted by the type so that ported code compiles, but generating it throws <see cref="NotSupportedException"/>.</summary>
    PDFA_3B,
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
