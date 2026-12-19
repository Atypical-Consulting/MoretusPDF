using MoretusPDF.Infrastructure;
using MoretusPDF.Pdf;
using MoretusPDF.Pdf.Security;

namespace MoretusPDF.Rendering;

/// <summary>
/// One page of a rendering pass: its content stream, its link areas and form widgets (both in
/// drawing order) and whether it draws with transparency.
/// </summary>
internal sealed record RenderedPage(PageSet Set, byte[] Content, List<LinkAnnotation> Links, List<FieldWidget> Widgets, bool Transparent);

/// <summary>
/// The final rendering pass of a document, ready to be written: its pages, the sections they define,
/// the shared resources, the PDF/A conformance (if any), the form fields drawn on the pages, and the
/// metadata, attachments and encryption settings the writer needs.
/// </summary>
internal sealed record DocumentLayout(List<RenderedPage> Pages, SectionRegistry Sections, DocumentResources Resources, PdfAConformance? Conformance, FormRegistry Forms, DocumentMetadata Metadata, IReadOnlyList<ResolvedAttachment> Attachments, EncryptionOptions? Encryption);
