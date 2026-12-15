namespace MoretusPDF.Infrastructure;

#pragma warning disable CA1040 // Marker interfaces, mirroring QuestPDF's IContainer and ITableCellContainer.

/// <summary>A slot in the layout tree that receives exactly one child element.</summary>
public interface IContainer;

/// <summary>A table cell: a container that can span several columns.</summary>
public interface ITableCellContainer : IContainer;
#pragma warning restore CA1040

/// <summary>A document type: composes its pages and supplies its metadata.</summary>
public interface IDocument
{
    /// <summary>Describes the pages of the document.</summary>
    void Compose(IDocumentContainer container);

    /// <summary>Document information written in the PDF.</summary>
    DocumentMetadata GetMetadata() => new();

    /// <summary>Generation settings. Accepted for QuestPDF source compatibility; see <see cref="DocumentSettings"/>.</summary>
    DocumentSettings GetSettings() => DocumentSettings.Default;
}

/// <summary>Receives the page sets of a document.</summary>
public interface IDocumentContainer
{
    /// <summary>Adds a page set: content flows over as many pages as it needs.</summary>
    IDocumentContainer Page(Action<Fluent.PageDescriptor> handler);
}

/// <summary>Length units accepted by sizing methods. PDF points are 1/72 inch.</summary>
public enum Unit
{
    /// <summary>PDF point, 1/72 inch.</summary>
    Point,

    /// <summary>Metre.</summary>
    Meter,

    /// <summary>Centimetre.</summary>
    Centimetre,

    /// <summary>Millimetre.</summary>
    Millimetre,

    /// <summary>Foot.</summary>
    Feet,

    /// <summary>Inch.</summary>
    Inch,

    /// <summary>Thousandth of an inch.</summary>
    Mil,
}

/// <summary>How <c>AspectRatio</c> sizes its box from the available space.</summary>
public enum AspectRatioOption
{
    /// <summary>Full available width; height from the ratio.</summary>
    FitWidth,

    /// <summary>Full available height; width from the ratio.</summary>
    FitHeight,

    /// <summary>The largest box of that ratio inside the available space.</summary>
    FitArea,
}

/// <summary>Document information dictionary entries. The creation date comes from the <see cref="TimeProvider"/>.</summary>
public sealed class DocumentMetadata
{
    /// <summary>Document title.</summary>
    public string? Title { get; set; }

    /// <summary>Document author.</summary>
    public string? Author { get; set; }

    /// <summary>Document subject.</summary>
    public string? Subject { get; set; }

    /// <summary>Document keywords.</summary>
    public string? Keywords { get; set; }

    /// <summary>Application that created the content.</summary>
    public string? Creator { get; set; }

    /// <summary>Application that produced the PDF.</summary>
    public string Producer { get; set; } = "MoretusPDF";

    /// <summary>
    /// Clock used for the creation date. When null, no creation date is written, so the output stays deterministic.
    /// The system clock is never read implicitly.
    /// </summary>
    public TimeProvider? TimeProvider { get; set; }

    /// <summary>A new instance with default values, as in QuestPDF (<c>GetMetadata() =&gt; DocumentMetadata.Default</c>).</summary>
    public static DocumentMetadata Default => new();

    /// <summary>
    /// Explicit creation date. When set, it wins over <see cref="TimeProvider"/>; when null, the creation date comes
    /// from <see cref="TimeProvider"/> or is omitted.
    /// </summary>
    public DateTimeOffset? CreationDate { get; set; }

    /// <summary>
    /// Explicit modification date. When set, it wins over <see cref="TimeProvider"/>; when null, it defaults to the
    /// creation date.
    /// </summary>
    public DateTimeOffset? ModifiedDate { get; set; }
}

/// <summary>A page size in points.</summary>
public readonly record struct PageSize(float Width, float Height)
{
    /// <summary>The same size rotated to landscape orientation.</summary>
    public PageSize Landscape() => new(Math.Max(Width, Height), Math.Min(Width, Height));

    /// <summary>The same size rotated to portrait orientation.</summary>
    public PageSize Portrait() => new(Math.Min(Width, Height), Math.Max(Width, Height));

    /// <summary>Creates a page size from a width and height in the given unit, converted to points.</summary>
    public PageSize(float width, float height, Unit unit)
        : this(width.ToPoints(unit), height.ToPoints(unit))
    {
    }
}

/// <summary>Thrown when content cannot be laid out, for example an element taller than an empty page.</summary>
public sealed class DocumentLayoutException : Exception
{
    /// <summary>Creates the exception.</summary>
    public DocumentLayoutException()
    {
    }

    /// <summary>Creates the exception.</summary>
    public DocumentLayoutException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    public DocumentLayoutException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Thrown when the layout tree is composed incorrectly, for example two children in one container.</summary>
public sealed class DocumentComposeException : Exception
{
    /// <summary>Creates the exception.</summary>
    public DocumentComposeException()
    {
    }

    /// <summary>Creates the exception.</summary>
    public DocumentComposeException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    public DocumentComposeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

internal static class UnitExtensions
{
    public static float ToPoints(this float value, Unit unit) => value * unit switch
    {
        Unit.Point => 1f,
        Unit.Meter => 2834.6457f,
        Unit.Centimetre => 28.346457f,
        Unit.Millimetre => 2.8346457f,
        Unit.Feet => 864f,
        Unit.Inch => 72f,
        Unit.Mil => 0.072f,
        _ => throw new ArgumentOutOfRangeException(nameof(unit)),
    };
}

/// <summary>
/// Image compression quality, as in QuestPDF. Accepted for API compatibility: images are never
/// re-encoded (PNG stays lossless, JPEG is embedded unchanged).
/// </summary>
public enum ImageCompressionQuality
{
    /// <summary>Best quality.</summary>
    Best,

    /// <summary>Very high quality.</summary>
    VeryHigh,

    /// <summary>High quality.</summary>
    High,

    /// <summary>Medium quality.</summary>
    Medium,

    /// <summary>Low quality.</summary>
    Low,

    /// <summary>Very low quality.</summary>
    VeryLow,
}
