using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Elements;
using MoretusPDF.Infrastructure;
using MoretusPDF.Rendering;

namespace MoretusPDF.Fluent;

/// <summary>Layout modifiers and content elements for <see cref="IContainer"/>.</summary>
public static partial class ElementExtensions
{
    /// <summary>Applies a reusable style function, for example <c>.Element(CellStyle)</c>.</summary>
    public static IContainer Element(this IContainer element, Func<IContainer, IContainer> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return handler(element);
    }

    /// <summary>Composes content with a delegate.</summary>
    public static void Element(this IContainer element, Action<IContainer> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        handler(element);
    }

    /// <summary>Padding on all sides.</summary>
    public static IContainer Padding(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.PaddingHorizontal(value, unit).PaddingVertical(value, unit);

    /// <summary>Left and right padding.</summary>
    public static IContainer PaddingHorizontal(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.PaddingLeft(value, unit).PaddingRight(value, unit);

    /// <summary>Top and bottom padding.</summary>
    public static IContainer PaddingVertical(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.PaddingTop(value, unit).PaddingBottom(value, unit);

    /// <summary>Left padding.</summary>
    public static IContainer PaddingLeft(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.Modify<PaddingElement>(p => p.Left += value.ToPoints(unit));

    /// <summary>Right padding.</summary>
    public static IContainer PaddingRight(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.Modify<PaddingElement>(p => p.Right += value.ToPoints(unit));

    /// <summary>Top padding.</summary>
    public static IContainer PaddingTop(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.Modify<PaddingElement>(p => p.Top += value.ToPoints(unit));

    /// <summary>Bottom padding.</summary>
    public static IContainer PaddingBottom(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.Modify<PaddingElement>(p => p.Bottom += value.ToPoints(unit));

    /// <summary>Border on all sides, centred on the edges (it takes no layout space).</summary>
    public static IContainer Border(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.BorderHorizontal(value, unit).BorderVertical(value, unit);

    /// <summary>Left and right borders.</summary>
    public static IContainer BorderVertical(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.BorderLeft(value, unit).BorderRight(value, unit);

    /// <summary>Top and bottom borders.</summary>
    public static IContainer BorderHorizontal(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.BorderTop(value, unit).BorderBottom(value, unit);

    /// <summary>Left border.</summary>
    public static IContainer BorderLeft(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.Modify<BorderElement>(b => b.Left = value.ToPoints(unit));

    /// <summary>Right border.</summary>
    public static IContainer BorderRight(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.Modify<BorderElement>(b => b.Right = value.ToPoints(unit));

    /// <summary>Top border.</summary>
    public static IContainer BorderTop(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.Modify<BorderElement>(b => b.Top = value.ToPoints(unit));

    /// <summary>Bottom border.</summary>
    public static IContainer BorderBottom(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.Modify<BorderElement>(b => b.Bottom = value.ToPoints(unit));

    /// <summary>Border colour (applies to the border defined just before).</summary>
    public static IContainer BorderColor(this IContainer element, string color) =>
        element.Modify<BorderElement>(b => b.Color = PdfColor.Parse(color));

    /// <summary>Fills the element area with a colour.</summary>
    public static IContainer Background(this IContainer element, string color) =>
        element.Modify<BackgroundElement>(b => b.Color = PdfColor.Parse(color));

    /// <summary>
    /// Marks the content as the named section <paramref name="sectionName"/>. A section may span several pages
    /// (a name drawn more than once covers all of them; the first occurrence is the link destination).
    /// A section with empty content (no text, a zero-height box) is still a destination, placed where its content would
    /// start; only a section that is never laid out, such as one hidden by <c>ShowIf(false)</c>, is missing.
    /// </summary>
    public static IContainer Section(this IContainer element, string sectionName)
    {
        ArgumentException.ThrowIfNullOrEmpty(sectionName);
        return element.Modify<SectionElement>(s => s.Name = sectionName);
    }

    /// <summary>
    /// Makes the content a clickable link to the section <paramref name="sectionName"/>. The section must be
    /// drawn somewhere in the document (a section with empty content counts), or generation fails with a <see cref="Drawing.Exceptions.DocumentLayoutException"/>.
    /// </summary>
    public static IContainer SectionLink(this IContainer element, string sectionName)
    {
        ArgumentException.ThrowIfNullOrEmpty(sectionName);
        return element.Modify<SectionLinkElement>(s => s.Name = sectionName);
    }

    /// <summary>
    /// Makes the content a clickable link to an external <paramref name="url"/>: a /Link annotation
    /// with a /URI action covers the space the content occupies, on every page it spans.
    /// </summary>
#pragma warning disable CA1054 // QuestPDF API parity: the URL is a string.
    public static IContainer Hyperlink(this IContainer element, string url)
#pragma warning restore CA1054
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        return element.Modify<HyperlinkElement>(h => h.Url = url);
    }

    /// <summary>Aligns content to the left.</summary>
    public static IContainer AlignLeft(this IContainer element) => element.Modify<AlignmentElement>(a => a.Horizontal = 0);

    /// <summary>Centres content horizontally.</summary>
    public static IContainer AlignCenter(this IContainer element) => element.Modify<AlignmentElement>(a => a.Horizontal = 0.5f);

    /// <summary>Aligns content to the right.</summary>
    public static IContainer AlignRight(this IContainer element) => element.Modify<AlignmentElement>(a => a.Horizontal = 1);

    /// <summary>Aligns content to the top.</summary>
    public static IContainer AlignTop(this IContainer element) => element.Modify<AlignmentElement>(a => a.Vertical = 0);

    /// <summary>Centres content vertically.</summary>
    public static IContainer AlignMiddle(this IContainer element) => element.Modify<AlignmentElement>(a => a.Vertical = 0.5f);

    /// <summary>Aligns content to the bottom.</summary>
    public static IContainer AlignBottom(this IContainer element) => element.Modify<AlignmentElement>(a => a.Vertical = 1);

    /// <summary>Fixed width.</summary>
    public static IContainer Width(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.Modify<ConstrainedElement>(c => c.MinWidth = c.MaxWidth = value.ToPoints(unit));

    /// <summary>Minimum width.</summary>
    public static IContainer MinWidth(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.Modify<ConstrainedElement>(c => c.MinWidth = value.ToPoints(unit));

    /// <summary>Maximum width.</summary>
    public static IContainer MaxWidth(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.Modify<ConstrainedElement>(c => c.MaxWidth = value.ToPoints(unit));

    /// <summary>Fixed height.</summary>
    public static IContainer Height(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.Modify<ConstrainedElement>(c => c.MinHeight = c.MaxHeight = value.ToPoints(unit));

    /// <summary>Minimum height.</summary>
    public static IContainer MinHeight(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.Modify<ConstrainedElement>(c => c.MinHeight = value.ToPoints(unit));

    /// <summary>Maximum height.</summary>
    public static IContainer MaxHeight(this IContainer element, float value, Unit unit = Unit.Point) =>
        element.Modify<ConstrainedElement>(c => c.MaxHeight = value.ToPoints(unit));

    /// <summary>Default text style for the content of this element.</summary>
    public static IContainer DefaultTextStyle(this IContainer element, TextStyle textStyle) =>
        element.Set(new DefaultTextStyleElement { Style = textStyle ?? throw new ArgumentNullException(nameof(textStyle)) });

    /// <summary>Default text style for the content of this element.</summary>
    public static IContainer DefaultTextStyle(this IContainer element, Func<TextStyle, TextStyle> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return element.DefaultTextStyle(handler(TextStyle.Default));
    }

    /// <summary>Scales the content down until it fits.</summary>
    public static IContainer ScaleToFit(this IContainer element) => element.Set(new ScaleToFitElement());

    /// <summary>A horizontal line of the given thickness, as wide as the container.</summary>
    public static LineDescriptor LineHorizontal(this IContainer element, float thickness, Unit unit = Unit.Point) =>
        new(element.Set(new LineElement(horizontal: true, thickness.ToPoints(unit))));

    /// <summary>A vertical line of the given thickness, as tall as the container.</summary>
    public static LineDescriptor LineVertical(this IContainer element, float thickness, Unit unit = Unit.Point) =>
        new(element.Set(new LineElement(horizontal: false, thickness.ToPoints(unit))));

    /// <summary>
    /// A PNG or JPEG image, detected from its content. Scaling defaults to <see cref="ImageDescriptor.FitWidth"/>.
    /// To draw the same image several times, load it once with <see cref="Infrastructure.Image.FromBinaryData"/>.
    /// </summary>
    /// <exception cref="NotSupportedException">The data is not a PNG or JPEG image, or uses an unsupported variant.</exception>
    /// <exception cref="InvalidDataException">The image is damaged.</exception>
    public static ImageDescriptor Image(this IContainer element, byte[] imageData) => element.Image(Infrastructure.Image.FromBinaryData(imageData));

    /// <summary>
    /// A PNG or JPEG image read from a stream (not disposed), from its current position to the end.
    /// The document is composed once per generation, so any readable stream works, forward-only ones
    /// included. A seekable stream is rewound to where it started after reading.
    /// </summary>
    public static ImageDescriptor Image(this IContainer element, Stream fileStream)
    {
        ArgumentNullException.ThrowIfNull(fileStream);
        if (!fileStream.CanSeek)
        {
            return element.Image(Infrastructure.Image.FromStream(fileStream));
        }

        long start = fileStream.Position;
        Infrastructure.Image image = Infrastructure.Image.FromStream(fileStream);
        fileStream.Position = start;
        return element.Image(image);
    }

    /// <summary>A PNG or JPEG image read from a file.</summary>
    public static ImageDescriptor Image(this IContainer element, string filePath) => element.Image(Infrastructure.Image.FromFile(filePath));

    /// <summary>A shared image, decoded once: see <see cref="Infrastructure.Image"/>.</summary>
    public static ImageDescriptor Image(this IContainer element, Infrastructure.Image image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return new ImageDescriptor(element.Set(new ImageElement(image.Data)));
    }

    /// <summary>
    /// An SVG document drawn as vectors: <paramref name="svg"/> is SVG markup when it starts with
    /// '&lt;' (after leading whitespace), otherwise the path of an SVG file. Scaling defaults to
    /// <see cref="SvgImageDescriptor.FitWidth"/>. To draw the same SVG several times, parse it once
    /// with <see cref="SvgImage.FromText"/> or <see cref="SvgImage.FromFile"/>.
    /// </summary>
    /// <exception cref="InvalidDataException">The document is not a usable SVG document.</exception>
    /// <exception cref="NotSupportedException">The document uses an SVG feature MoretusPDF does not draw; the message names it.</exception>
    public static SvgImageDescriptor Svg(this IContainer element, string svg)
    {
        ArgumentNullException.ThrowIfNull(svg);
        return element.Svg(svg.AsSpan().TrimStart().StartsWith('<') ? SvgImage.FromText(svg) : SvgImage.FromFile(svg));
    }

    /// <summary>A shared SVG drawing, parsed once: see <see cref="SvgImage"/>.</summary>
    public static SvgImageDescriptor Svg(this IContainer element, SvgImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return new SvgImageDescriptor(element.Set(new SvgElement(image.Drawing)));
    }

    /// <summary>
    /// A page of an existing PDF, drawn unchanged as vector graphics and scaled to fit, for example
    /// <c>page.Background().PdfPage(formTemplate)</c> to print values over an official form.
    /// </summary>
    public static void PdfPage(this IContainer element, byte[] pdf, int pageNumber = 1)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        element.Set(new PdfPageElement(pdf, pageNumber));
    }

    /// <summary>Vertical stack of items.</summary>
    public static void Column(this IContainer element, Action<ColumnDescriptor> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ColumnDescriptor descriptor = new();
        handler(descriptor);
        element.Set(descriptor.Column);
    }

    /// <summary>Horizontal sequence of items.</summary>
    public static void Row(this IContainer element, Action<RowDescriptor> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        RowDescriptor descriptor = new();
        handler(descriptor);
        element.Set(descriptor.Row);
    }

    /// <summary>Table with column definitions, an optional repeated header and cells.</summary>
    public static void Table(this IContainer element, Action<TableDescriptor> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        TableDescriptor descriptor = new();
        handler(descriptor);
        element.Set(descriptor.Table);
    }

    /// <summary>Stacked layers: one primary layer plus layers painted over the same area.</summary>
    public static void Layers(this IContainer element, Action<LayersDescriptor> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        LayersDescriptor descriptor = new();
        handler(descriptor);
        element.Set(descriptor.Layers);
    }

    /// <summary>A text block made of a single span.</summary>
    public static TextBlockDescriptor Text(this IContainer element, string? text)
    {
        TextElement paragraph = new();
        TextSpan span = new() { Text = text ?? string.Empty };
        paragraph.Spans.Add(span);
        element.Set(paragraph);
        return new TextBlockDescriptor(span, paragraph);
    }

    /// <summary>A text block made of several spans, page numbers included.</summary>
    public static void Text(this IContainer element, Action<TextDescriptor> content)
    {
        ArgumentNullException.ThrowIfNull(content);
        TextElement paragraph = new();
        content(new TextDescriptor(paragraph));
        element.Set(paragraph);
    }

    internal static T Set<T>(this IContainer element, T child)
        where T : Element
    {
        ArgumentNullException.ThrowIfNull(element);
        ContainerElement container = (ContainerElement)element;
        if (container.Child is not EmptyElement)
        {
            throw new DocumentComposeException("This container already has content: each container holds a single child. Use Column, Row or Layers to combine elements.");
        }

        container.Child = child;
        return child;
    }

    /// <summary>Changes the element if it is already a <typeparamref name="T"/>, else wraps the content in a new one.</summary>
    internal static T Modify<T>(this IContainer element, Action<T> change)
        where T : ContainerElement, new()
    {
        if (element is T existing)
        {
            change(existing);
            return existing;
        }

        T created = new();
        change(created);
        return element.Set(created);
    }

    /// <summary>Sets a uniform border of <paramref name="value"/> points in <paramref name="color"/>; same as <c>Border(value).BorderColor(color)</c>.</summary>
    public static IContainer Border(this IContainer element, float value, string color) => element.Border(value).BorderColor(color);

    /// <summary>Composes a reusable <see cref="IComponent"/> into this container.</summary>
    public static void Component<T>(this IContainer element, T component)
        where T : IComponent
    {
        ArgumentNullException.ThrowIfNull(component);
        component.Compose(element);
    }

    /// <summary>Creates a <typeparamref name="T"/> with its parameterless constructor and composes it into this container.</summary>
    public static void Component<T>(this IContainer element)
        where T : IComponent, new() => element.Component(new T());

    /// <summary>Items spanning a number of columns of a grid, packed into rows.</summary>
    public static void Grid(this IContainer element, Action<GridDescriptor> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        GridDescriptor descriptor = new();
        handler(descriptor);
        element.Set(descriptor.Build());
    }

    /// <summary>Content with a block repeated above it (<c>Before</c>) and below it (<c>After</c>) on every page it spans.</summary>
    public static void Decoration(this IContainer element, Action<DecorationDescriptor> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        DecorationDescriptor descriptor = new();
        handler(descriptor);
        element.Set(descriptor.Decoration);
    }

    /// <summary>Items placed left to right and wrapped into lines, for example tags or cards; pages break between lines.</summary>
    public static void Inlined(this IContainer element, Action<InlinedDescriptor> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        InlinedDescriptor descriptor = new();
        handler(descriptor);
        element.Set(descriptor.Inlined);
    }

    /// <summary>One content flowing through several columns of the page, then on to the next page.</summary>
    public static void MultiColumn(this IContainer element, Action<MultiColumnDescriptor> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        MultiColumnDescriptor descriptor = new();
        handler(descriptor);
        element.Set(descriptor.MultiColumn);
    }
}

/// <summary>Configures a line.</summary>
public sealed class LineDescriptor
{
    private readonly LineElement line;

    internal LineDescriptor(LineElement line) => this.line = line;

    /// <summary>Line colour.</summary>
    public LineDescriptor LineColor(string color)
    {
        line.Color = PdfColor.Parse(color);
        return this;
    }
}

/// <summary>Configures how an image is scaled into its container.</summary>
public sealed class ImageDescriptor
{
    private readonly ImageElement image;

    internal ImageDescriptor(ImageElement image) => this.image = image;

    /// <summary>Full container width, height from the aspect ratio (default).</summary>
    public ImageDescriptor FitWidth() => Scale(ImageScaling.FitWidth);

    /// <summary>Full container height, width from the aspect ratio.</summary>
    public ImageDescriptor FitHeight() => Scale(ImageScaling.FitHeight);

    /// <summary>As large as possible inside the container, aspect ratio kept.</summary>
    public ImageDescriptor FitArea() => Scale(ImageScaling.FitArea);

    /// <summary>Stretched to the container.</summary>
    public ImageDescriptor FitUnproportionally() => Scale(ImageScaling.FitUnproportionally);

    /// <summary>
    /// Embeds the original image data. Always the case here: PNG samples are kept losslessly and
    /// JPEG files are embedded unchanged, so this call only exists for QuestPDF compatibility.
    /// </summary>
    /// <param name="value">Ignored: the original data is always used.</param>
    public ImageDescriptor UseOriginalImage(bool value = true) => this;

    /// <summary>
    /// Target resolution when QuestPDF resamples images. Images are never resampled here (they are
    /// embedded at their native resolution), so the value is only validated.
    /// </summary>
    /// <param name="dpi">Resolution in dots per inch; must be positive.</param>
    public ImageDescriptor WithRasterDpi(int dpi)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dpi);
        return this;
    }

    /// <summary>
    /// Compression quality when QuestPDF re-encodes images. Images are never re-encoded here (PNG is
    /// kept lossless, JPEG unchanged), so the value is only validated.
    /// </summary>
    /// <param name="quality">Requested quality.</param>
    public ImageDescriptor WithCompressionQuality(ImageCompressionQuality quality)
    {
        if (!Enum.IsDefined(quality))
        {
            throw new ArgumentOutOfRangeException(nameof(quality), quality, "Unknown image compression quality.");
        }

        return this;
    }

    private ImageDescriptor Scale(ImageScaling scaling)
    {
        image.Scaling = scaling;
        return this;
    }
}
