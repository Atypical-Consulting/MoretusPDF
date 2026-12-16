using MoretusPDF.Infrastructure;
using MoretusPDF.Rendering;

namespace MoretusPDF.Fluent;

/// <summary>A document composed inline, without a dedicated <see cref="IDocument"/> class.</summary>
public sealed class Document : IDocument
{
    private readonly Action<IDocumentContainer> compose;
    private DocumentMetadata metadata = new();
    private DocumentSettings settings = new();

    private Document(Action<IDocumentContainer> compose) => this.compose = compose;

    /// <summary>Creates a document from a composition delegate.</summary>
    public static Document Create(Action<IDocumentContainer> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return new Document(handler);
    }

    /// <summary>Sets the document information. Its <see cref="DocumentMetadata.TimeProvider"/> stamps the creation date.</summary>
    public Document WithMetadata(DocumentMetadata value)
    {
        metadata = value ?? throw new ArgumentNullException(nameof(value));
        return this;
    }

    /// <inheritdoc/>
    public void Compose(IDocumentContainer container) => compose(container);

    /// <inheritdoc/>
    public DocumentMetadata GetMetadata() => metadata;

    /// <summary>Sets the generation settings (accepted for QuestPDF source compatibility, see <see cref="DocumentSettings"/>).</summary>
    public Document WithSettings(DocumentSettings value)
    {
        settings = value ?? throw new ArgumentNullException(nameof(value));
        return this;
    }

    /// <inheritdoc/>
    public DocumentSettings GetSettings() => settings;
}

/// <summary>PDF generation entry points.</summary>
public static class GenerateExtensions
{
    /// <summary>Renders the document to PDF bytes, in memory. Same input and same clock give identical bytes.</summary>
    public static byte[] GeneratePdf(this IDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return DocumentRenderer.Generate(document);
    }

    /// <summary>Renders the document to a stream.</summary>
    public static void GeneratePdf(this IDocument document, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        stream.Write(document.GeneratePdf());
    }

    /// <summary>Renders the document and writes it to a file (the bytes are built in memory first).</summary>
    public static void GeneratePdf(this IDocument document, string filePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);
        File.WriteAllBytes(filePath, document.GeneratePdf());
    }
}

/// <summary>Describes one page set: size, margins, colours and the header/content/footer slots.</summary>
public sealed class PageDescriptor
{
    internal PageSet PageSet { get; } = new();

    /// <summary>Page size.</summary>
    public void Size(PageSize pageSize) => PageSet.Size = pageSize;

    /// <summary>Page size.</summary>
    public void Size(float width, float height, Unit unit = Unit.Point) => PageSet.Size = new PageSize(width.ToPoints(unit), height.ToPoints(unit));

    /// <summary>All four margins.</summary>
    public void Margin(float value, Unit unit = Unit.Point)
    {
        MarginHorizontal(value, unit);
        MarginVertical(value, unit);
    }

    /// <summary>Left and right margins.</summary>
    public void MarginHorizontal(float value, Unit unit = Unit.Point)
    {
        MarginLeft(value, unit);
        MarginRight(value, unit);
    }

    /// <summary>Top and bottom margins.</summary>
    public void MarginVertical(float value, Unit unit = Unit.Point)
    {
        MarginTop(value, unit);
        MarginBottom(value, unit);
    }

    /// <summary>Left margin.</summary>
    public void MarginLeft(float value, Unit unit = Unit.Point) => PageSet.MarginLeft = value.ToPoints(unit);

    /// <summary>Right margin.</summary>
    public void MarginRight(float value, Unit unit = Unit.Point) => PageSet.MarginRight = value.ToPoints(unit);

    /// <summary>Top margin.</summary>
    public void MarginTop(float value, Unit unit = Unit.Point) => PageSet.MarginTop = value.ToPoints(unit);

    /// <summary>Bottom margin.</summary>
    public void MarginBottom(float value, Unit unit = Unit.Point) => PageSet.MarginBottom = value.ToPoints(unit);

    /// <summary>Page background colour.</summary>
    public void PageColor(string color) => PageSet.Color = PdfColor.Parse(color);

    /// <summary>Default text style for everything on these pages.</summary>
    public void DefaultTextStyle(TextStyle textStyle) => PageSet.DefaultStyle = textStyle ?? throw new ArgumentNullException(nameof(textStyle));

    /// <summary>Default text style for everything on these pages.</summary>
    public void DefaultTextStyle(Func<TextStyle, TextStyle> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        PageSet.DefaultStyle = handler(TextStyle.Default);
    }

    /// <summary>Layer behind the whole page, margins included (for example a form template via PdfPage).</summary>
    public IContainer Background() => PageSet.Background;

    /// <summary>Repeated at the top of every page.</summary>
    public IContainer Header() => PageSet.Header;

    /// <summary>Main content, flowing over as many pages as needed.</summary>
    public IContainer Content() => PageSet.Content;

    /// <summary>Repeated at the bottom of every page.</summary>
    public IContainer Footer() => PageSet.Footer;

    /// <summary>Layer above the whole page.</summary>
    public IContainer Foreground() => PageSet.Foreground;
}
