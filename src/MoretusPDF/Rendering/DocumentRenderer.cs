using System.Globalization;
using System.Text;
using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Elements;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using MoretusPDF.Pdf;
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

internal static class DocumentRenderer
{
    private const int MaxPages = 100_000;

    /// <summary>Consecutive pages whose content is unfinished yet empty (page breaks) before the layout is declared stuck.</summary>
    private const int MaxEmptyPages = 1_000;

    /// <summary>
    /// Renders until the page count is stable: pass 1 counts pages, pass 2 prints "page X of Y". A
    /// document that never prints the total page count is final after pass 1.
    /// As in QuestPDF the document is composed once per generation, so a forward-only data source
    /// or state kept by <see cref="IDocument.Compose"/> sees one call; the element tree is reset
    /// between passes, so no layout state leaks from one pass to the next.
    /// </summary>
    public static byte[] Generate(IDocument document)
    {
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
            List<(PageSet Set, byte[] Content, List<LinkAnnotation> Links)> pages = Render(container.Pages, total, previous, resources, out RenderContext context);

            // Nothing printed the page count or a section number: this pass does not depend on them, so it is final.
            bool again = (context.TotalPagesRead && pages.Count != total) || (context.SectionsRead && !context.Sections.SameAs(previous));
            if (!again || attempt == 3)
            {
                CheckSections(pages, context);
                return Write(pages, context.Sections, resources, document.GetMetadata());
            }

            total = pages.Count;
            previous = context.Sections;
        }
    }

    private static List<(PageSet Set, byte[] Content, List<LinkAnnotation> Links)> Render(List<PageSet> sets, int total, SectionRegistry previous, DocumentResources resources, out RenderContext context)
    {
        List<(PageSet Set, byte[] Content, List<LinkAnnotation> Links)> pages = [];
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

                pages.Add((set, canvas.ToBytes(), canvas.Links));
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
    private static void CheckSections(List<(PageSet Set, byte[] Content, List<LinkAnnotation> Links)> pages, RenderContext context)
    {
        IEnumerable<string> referenced = pages.SelectMany(page => page.Links).Select(link => link.Section).OfType<string>().Concat(context.SectionNamesRead);
        string? missing = referenced.Order(StringComparer.Ordinal).FirstOrDefault(name => !context.Sections.TryGet(name, out _));
        if (missing is not null)
        {
            throw new DocumentLayoutException($"Section '{missing}' is referenced but never drawn.");
        }
    }

    private static byte[] Write(List<(PageSet Set, byte[] Content, List<LinkAnnotation> Links)> pages, SectionRegistry sections, DocumentResources resources, DocumentMetadata metadata)
    {
        PdfWriter writer = new();
        int catalog = writer.Reserve();
        int pagesId = writer.Reserve();
        int resourcesId = writer.Reserve();
        List<int> pageIds = [];
        foreach ((PageSet set, byte[] content, List<LinkAnnotation> links) in pages)
        {
            int contentId = writer.AddStream(string.Empty, content);
            StringBuilder annotations = new();
            foreach (LinkAnnotation link in links)
            {
                int id = writer.Add($"<< /Type /Annot /Subtype /Link /Rect [{Num(link.Left)} {Num(link.Bottom)} {Num(link.Right)} {Num(link.Top)}] /Border [0 0 0] /F 4 /A << /Type /Action {Action(link)} >> >>");
                annotations.Append(annotations.Length == 0 ? " /Annots [" : " ").Append(CultureInfo.InvariantCulture, $"{id} 0 R");
            }

            if (annotations.Length > 0)
            {
                annotations.Append(']');
            }

            pageIds.Add(writer.Add($"<< /Type /Page /Parent {pagesId} 0 R /MediaBox [0 0 {Num(set.Size.Width)} {Num(set.Size.Height)}] /Resources {resourcesId} 0 R /Contents {contentId} 0 R{annotations} >>"));
        }

        writer.Set(resourcesId, resources.Write(writer));
        writer.Set(pagesId, $"<< /Type /Pages /Kids [{string.Join(' ', pageIds.Select(id => $"{id} 0 R"))}] /Count {pageIds.Count} >>");
        writer.Set(catalog, $"<< /Type /Catalog /Pages {pagesId} 0 R{Destinations(sections, pageIds)} >>");
        return writer.Finish(catalog, writer.Add(Info(metadata)));
    }

    private static string Action(LinkAnnotation link) => link.Section is string section
        ? $"/S /GoTo /D {TextString(section)}"
        : $"/S /URI /URI {AsciiString(link.Url!)}";

    /// <summary>The catalog's name tree of section destinations, sorted by the encoded names; empty without sections.</summary>
    private static string Destinations(SectionRegistry sections, List<int> pageIds)
    {
        if (!sections.Names.Any())
        {
            return string.Empty;
        }

        StringBuilder names = new();
        foreach (string name in sections.Names.OrderBy(SectionRegistry.Encode, Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b))))
        {
            sections.TryGet(name, out (int First, int Last, float Left, float Top) entry);
            names.Append(CultureInfo.InvariantCulture, $" {TextString(name)} [{pageIds[entry.First - 1]} 0 R /XYZ {Num(entry.Left)} {Num(entry.Top)} null]");
        }

        return $" /Names << /Dests << /Names [{names.ToString().TrimStart()}] >> >>";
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
        DateTimeOffset? created = metadata.CreationDate ?? metadata.TimeProvider?.GetUtcNow();
        DateTimeOffset? modified = metadata.ModifiedDate ?? created;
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
