using System.Globalization;
using System.Text;
using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Elements;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using MoretusPDF.Pdf;
using MoretusPDF.Pdf.Security;
using static MoretusPDF.Pdf.PdfFormat;

namespace MoretusPDF.Rendering;

/// <summary>One page set: page geometry and the containers composed by the user.</summary>
internal sealed class PageSet
{
    public PageSize Size { get; set; } = Helpers.PageSizes.A4;

    public float MarginLeft { get; set; }

    public float MarginTop { get; set; }

    public float MarginRight { get; set; }

    public float MarginBottom { get; set; }

    public PdfColor Color { get; set; } = new(255, 255, 255, 0);

    public TextStyle DefaultStyle { get; set; } = TextStyle.Default;

    public ContainerElement Background { get; } = new();

    public ContainerElement Header { get; } = new();

    public ContainerElement Content { get; } = new();

    public ContainerElement Footer { get; } = new();

    public ContainerElement Foreground { get; } = new();

    public IEnumerable<ContainerElement> Slots => [Background, Header, Content, Footer, Foreground];
}

internal sealed class DocumentContainer : IDocumentContainer
{
    public List<PageSet> Pages { get; } = [];

    public IDocumentContainer Page(Action<PageDescriptor> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        PageDescriptor descriptor = new();
        handler(descriptor);
        Pages.Add(descriptor.PageSet);
        return this;
    }
}

/// <summary>The PDF/A level being generated.</summary>
internal sealed record PdfAConformance(int Part, string Level);

internal static class DocumentRenderer
{
    private const int MaxPages = 100_000;

    /// <summary>Consecutive pages whose content is unfinished yet empty (page breaks) before the layout is declared stuck.</summary>
    private const int MaxEmptyPages = 1_000;

    /// <summary>Lays the document out (see <see cref="Layout"/>) and writes it.</summary>
    public static byte[] Generate(IDocument document)
    {
        return Write(Layout(document));
    }

    /// <summary>
    /// Renders until the page count is stable: pass 1 counts pages, pass 2 prints "page X of Y". A
    /// document that never prints the total page count is final after pass 1. As in QuestPDF the
    /// document is composed once per generation, so a forward-only data source or state kept by
    /// <see cref="IDocument.Compose"/> sees one call; the element tree is reset between passes, so no
    /// layout state leaks from one pass to the next. Links, sections and form fields come from the
    /// final pass only, which is checked here.
    /// With <see cref="DocumentSettings.Encryption"/> set, every string and stream is encrypted (AES-256, revision 6):
    /// the catalog gains the /Extensions entry and the trailer /Encrypt. The settings are checked before the document
    /// is composed.
    /// </summary>
    internal static DocumentLayout Layout(IDocument document)
    {
        DocumentSettings settings = document.GetSettings() ?? DocumentSettings.Default;
        PdfAConformance? conformance = Conformance(settings);
        if (conformance is not null && settings.Encryption is not null)
        {
            throw new InvalidOperationException("PDF/A (ISO 19005) forbids encryption: set DocumentSettings.PDFA_Conformance to None or remove DocumentSettings.Encryption.");
        }

        EncryptionOptions? encryption = settings.Encryption?.Snapshot();
        DocumentMetadata metadata = document.GetMetadata();

        // Checked before Compose, so a settings mistake fails before any layout work; every FilePath is read here, once.
        IReadOnlyList<ResolvedAttachment> attachments = AttachmentValidator.Check(settings, metadata, conformance?.Part);
        DocumentContainer container = new();
        document.Compose(container);
        foreach (PageSet set in container.Pages)
        {
            foreach (ContainerElement slot in set.Slots)
            {
                slot.ApplyTextStyle(set.DefaultStyle);
            }
        }

        int total = 0;
        SectionRegistry previous = new();
        for (int attempt = 0; ; attempt++)
        {
            if (attempt > 0)
            {
                foreach (ContainerElement slot in container.Pages.SelectMany(set => set.Slots))
                {
                    slot.Reset();
                }
            }

            DocumentResources resources = new();
            List<RenderedPage> pages = Render(container.Pages, total, previous, resources, out RenderContext context);

            // Nothing printed the page count or a section number: this pass does not depend on them, so it is final.
            bool again = (context.TotalPagesRead && pages.Count != total) || (context.SectionsRead && !context.Sections.SameAs(previous));
            if (!again || attempt == 3)
            {
                CheckSections(pages, context);
                return new DocumentLayout(pages, context.Sections, resources, conformance, FormRegistry.Build(pages), metadata, attachments, encryption);
            }

            total = pages.Count;
            previous = context.Sections;
        }
    }

    private static PdfAConformance? Conformance(DocumentSettings settings) => settings.PDFA_Conformance switch
    {
        PDFA_Conformance.None => null,
        PDFA_Conformance.PDFA_2B => new PdfAConformance(2, "B"),
        PDFA_Conformance.PDFA_3B => new PdfAConformance(3, "B"),
        PDFA_Conformance.PDFA_3U => new PdfAConformance(3, "U"),
        PDFA_Conformance value => throw new NotSupportedException($"DocumentSettings.PDFA_Conformance = {value} is not supported: MoretusPDF generates PDF/A-2b, PDF/A-3b and PDF/A-3u only (PDFA_Conformance.PDFA_2B, PDFA_3B or PDFA_3U)."),
    };

    private static List<RenderedPage> Render(List<PageSet> sets, int total, SectionRegistry previous, DocumentResources resources, out RenderContext context)
    {
        List<RenderedPage> pages = [];
        context = new(resources) { TotalPages = total, PreviousSections = previous };
        int emptyPages = 0;
        foreach (PageSet set in sets)
        {
            Size page = new(set.Size.Width, set.Size.Height);
            Size area = new(page.Width - set.MarginLeft - set.MarginRight, page.Height - set.MarginTop - set.MarginBottom);
            while (true)
            {
                context.PageNumber = pages.Count + 1;
                if (context.PageNumber > MaxPages)
                {
                    throw new DocumentLayoutException($"The document exceeds {MaxPages} pages: the layout does not converge.");
                }

                Canvas canvas = new(resources, page.Height);
                context.Canvas = canvas;
                canvas.FillRectangle(0, 0, page.Width, page.Height, set.Color);
                DrawLayer(context, set.Background, page);

                SpacePlan header = Fixed(context, set.Header, area, "header");
                SpacePlan footer = Fixed(context, set.Footer, area, "footer");
                Size content = new(area.Width, area.Height - header.Height - footer.Height);
                SpacePlan plan = set.Content.Measure(context, content);
                if (plan.IsWrap || content.Height < 0)
                {
                    throw new DocumentLayoutException($"Content does not fit on page {context.PageNumber}: an element is larger than the space between header and footer ({PdfFormat.Num(content.Width)} x {PdfFormat.Num(content.Height)} pt).");
                }

                // A page break legitimately yields an unfinished empty page; an endless run of them means no progress.
                emptyPages = !plan.IsFull && plan.Height <= Element.Epsilon ? emptyPages + 1 : 0;
                if (emptyPages > MaxEmptyPages)
                {
                    throw new DocumentLayoutException($"The layout does not converge: {MaxEmptyPages} consecutive empty pages ending on page {context.PageNumber}.");
                }

                canvas.Translate(set.MarginLeft, set.MarginTop);
                set.Header.Draw(context, new Size(area.Width, header.Height));
                canvas.Translate(0, header.Height);
                set.Content.Draw(context, content);
                canvas.Translate(0, content.Height);
                set.Footer.Draw(context, new Size(area.Width, footer.Height));
                canvas.Translate(-set.MarginLeft, -(set.MarginTop + header.Height + content.Height));
                DrawLayer(context, set.Foreground, page);

                pages.Add(new RenderedPage(set, canvas.ToBytes(), canvas.Links, canvas.Widgets, canvas.UsesTransparency));
                if (plan.IsFull)
                {
                    break;
                }
            }
        }

        return pages;
    }

    private static SpacePlan Fixed(RenderContext context, ContainerElement slot, Size area, string name)
    {
        SpacePlan plan = slot.Measure(context, area);
        return plan.IsFull
            ? plan
            : throw new DocumentLayoutException($"The page {name} does not fit on page {context.PageNumber}: it must fit entirely on every page.");
    }

    private static void DrawLayer(RenderContext context, ContainerElement layer, Size page)
    {
        if (!layer.Measure(context, page).IsWrap)
        {
            layer.Draw(context, page);
        }
    }

    /// <summary>A link to, or a page number of, a section that was never drawn fails the document, in the final pass only.</summary>
    private static void CheckSections(List<RenderedPage> pages, RenderContext context)
    {
        IEnumerable<string> referenced = pages.SelectMany(page => page.Links).Select(link => link.Section).OfType<string>().Concat(context.SectionNamesRead);
        string? missing = referenced.Order(StringComparer.Ordinal).FirstOrDefault(name => !context.Sections.TryGet(name, out _));
        if (missing is not null)
        {
            throw new DocumentLayoutException($"Section '{missing}' is referenced but never drawn: no Section with that name was laid out, for example because it does not exist or its content is hidden (ShowIf(false)). An empty Section is still a valid target, so a link to a Section with no content resolves to where it sits.");
        }
    }

    /// <summary>
    /// Writes the file. Object order: catalog (reserved), pages, resources, page contents, link and widget annotations,
    /// resource objects, the form fields and /AcroForm (only when the document has fields, so a document without them is
    /// unchanged), then the attachments (stream and file specification each, in the given order), the catalog's /Names
    /// dictionary when the file is encrypted (see <see cref="CatalogNames.Entry"/>), the PDF/A metadata and output
    /// profile, and the information dictionary. Without attachments no object is added for them.
    /// </summary>
    private static byte[] Write(DocumentLayout layout)
    {
        (List<RenderedPage> pages, SectionRegistry sections, DocumentResources resources, PdfAConformance? conformance, FormRegistry forms, DocumentMetadata metadata, IReadOnlyList<ResolvedAttachment> attachments, EncryptionOptions? encryption) = layout;
        // Appearances are drawn first: their glyphs must be in the resources before the conformance check and before the fonts are written.
        AcroFormWriter? form = forms.IsEmpty ? null : new AcroFormWriter(forms, resources);
        if (conformance is not null)
        {
            RefuseNonConforming(resources);
        }

        PdfWriter writer = new();
        int catalog = writer.Reserve();
        int pagesId = writer.Reserve();
        int resourcesId = writer.Reserve();
        List<int> pageIds = [];
        foreach ((PageSet set, byte[] content, List<LinkAnnotation> links, List<FieldWidget> widgets, bool transparent) in pages)
        {
            int contentId = writer.AddStream(string.Empty, content);
            StringBuilder annotations = new();
            foreach (LinkAnnotation link in links)
            {
                int id = writer.Add($"<< /Type /Annot /Subtype /Link /Rect [{Num(link.Left)} {Num(link.Bottom)} {Num(link.Right)} {Num(link.Top)}] /Border [0 0 0] /F 4 /A << /Type /Action {Action(link)} >> >>");
                annotations.Append(annotations.Length == 0 ? " /Annots [" : " ").Append(CultureInfo.InvariantCulture, $"{id} 0 R");
            }

            if (form is not null)
            {
                foreach (int id in form.Annotations(writer, pageIds.Count, widgets))
                {
                    annotations.Append(annotations.Length == 0 ? " /Annots [" : " ").Append(CultureInfo.InvariantCulture, $"{id} 0 R");
                }
            }

            if (annotations.Length > 0)
            {
                annotations.Append(']');
            }

            pageIds.Add(writer.Add($"<< /Type /Page /Parent {pagesId} 0 R /MediaBox [0 0 {Num(set.Size.Width)} {Num(set.Size.Height)}] /Resources {resourcesId} 0 R /Contents {contentId} 0 R{annotations}{(conformance is not null && transparent ? " /Group << /Type /Group /S /Transparency /CS /DeviceRGB >>" : string.Empty)} >>"));
        }

        writer.Set(resourcesId, resources.Write(writer));
        string acroForm = form?.Write(writer, pageIds, resourcesId) ?? string.Empty;
        writer.Set(pagesId, $"<< /Type /Pages /Kids [{string.Join(' ', pageIds.Select(id => $"{id} 0 R"))}] /Count {pageIds.Count} >>");
        IReadOnlyList<EmbeddedFileEntry> embedded = EmbeddedFiles.Write(writer, attachments, metadata);
        string names = CatalogNames.Entry(Destinations(sections, pageIds), EmbeddedFiles.NameTree(embedded), encryption is null ? null : writer);
        string extensions = encryption is null ? string.Empty : StandardSecurityHandler.CatalogEntry;
        writer.Set(catalog, $"<< /Type /Catalog /Pages {pagesId} 0 R{names}{acroForm}{EmbeddedFiles.AssociatedFiles(embedded.Select(entry => entry.FileSpec))}{PdfAEntries(writer, metadata, conformance)}{extensions} >>");
        return writer.Finish(catalog, writer.Add(Info(metadata)), encryption);
    }

    private static string Action(LinkAnnotation link) => link.Section is string section
        ? $"/S /GoTo /D {TextString(section)}"
        : $"/S /URI /URI {AsciiString(link.Url!)}";

    /// <summary>
    /// The <c>/Dests</c> name tree of section destinations (one leaf, sorted by the encoded names) for the catalog's
    /// <c>/Names</c> dictionary; null without sections.
    /// </summary>
    private static string? Destinations(SectionRegistry sections, List<int> pageIds)
    {
        if (!sections.Names.Any())
        {
            return null;
        }

        StringBuilder names = new();
        foreach (string name in sections.Names.OrderBy(SectionRegistry.Encode, Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b))))
        {
            sections.TryGet(name, out (int First, int Last, float Left, float Top) entry);
            names.Append(CultureInfo.InvariantCulture, $" {TextString(name)} [{pageIds[entry.First - 1]} 0 R /XYZ {Num(entry.Left)} {Num(entry.Top)} null]");
        }

        return $"<< /Names [{names.ToString().TrimStart()}] >>";
    }

    /// <summary>Throws for what PDF/A (2b, 3b and 3u alike) cannot hold, before any byte is returned.</summary>
    private static void RefuseNonConforming(DocumentResources resources)
    {
        if (resources.UsesNotdef)
        {
            throw new DocumentDrawingException("PDF/A forbids the .notdef glyph: the document contains a character that no registered font has. Register a font that has it.");
        }

        if (resources.HasCmykImages)
        {
            throw new DocumentDrawingException("PDF/A output cannot contain a CMYK JPEG (DeviceCMYK under an sRGB output intent). Convert the image to RGB.");
        }

        if (resources.HasImportedPages)
        {
            throw new DocumentDrawingException("PDF/A output cannot contain PdfPage(...): imported PDF content is not verified for conformance.");
        }
    }

    /// <summary>The catalog entries of a PDF/A file: uncompressed XMP metadata and an sRGB output intent.</summary>
    private static string PdfAEntries(PdfWriter writer, DocumentMetadata metadata, PdfAConformance? conformance)
    {
        if (conformance is null)
        {
            return string.Empty;
        }

        int xmp = writer.AddStream(" /Type /Metadata /Subtype /XML", XmpMetadata.Build(metadata, conformance.Part, conformance.Level), compress: false);
        int icc = writer.AddStream(" /N 3", ColorProfiles.SRgb);
        return $" /Metadata {xmp} 0 R /OutputIntents [<< /Type /OutputIntent /S /GTS_PDFA1 /OutputConditionIdentifier (sRGB IEC61966-2.1) /Info (sRGB IEC61966-2.1) /DestOutputProfile {icc} 0 R >>]";
    }

    private static string Info(DocumentMetadata metadata)
    {
        StringBuilder info = new("<<");
        void Entry(string key, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                info.Append(CultureInfo.InvariantCulture, $" /{key} {TextString(value)}");
            }
        }

        Entry("Title", metadata.Title);
        Entry("Author", metadata.Author);
        Entry("Subject", metadata.Subject);
        Entry("Keywords", metadata.Keywords);
        Entry("Creator", metadata.Creator);
        Entry("Producer", metadata.Producer);
        (DateTimeOffset? created, DateTimeOffset? modified) = XmpMetadata.Dates(metadata);
        if (created is DateTimeOffset creation)
        {
            info.Append(CultureInfo.InvariantCulture, $" /CreationDate {Date(creation)}");
        }

        if (modified is DateTimeOffset modification)
        {
            info.Append(CultureInfo.InvariantCulture, $" /ModDate {Date(modification)}");
        }

        return info.Append(" >>").ToString();
    }
}
