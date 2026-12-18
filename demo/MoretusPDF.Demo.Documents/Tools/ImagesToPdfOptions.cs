namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>The size of the pages.</summary>
public enum ImagesPageSize
{
    /// <summary>210 by 297 mm.</summary>
    A4,

    /// <summary>8.5 by 11 inches.</summary>
    Letter,

    /// <summary>Each page is as big as its image (at 96 dpi) plus the margins.</summary>
    FitToImage,
}

/// <summary>How a page is turned when its size is A4 or Letter.</summary>
public enum ImagesOrientation
{
    /// <summary>Landscape for a wide image, portrait for the others.</summary>
    Auto,
    Portrait,
    Landscape,
}

/// <summary>How an image uses the area inside the margins.</summary>
public enum ImagesFit
{
    /// <summary>As large as possible, whole, aspect ratio kept, centered.</summary>
    Fit,

    /// <summary>
    /// Stretched to the whole area, so no part of it stays blank. A PNG or JPEG may be distorted; an SVG keeps its
    /// proportions (the library draws an SVG at its own aspect ratio).
    /// </summary>
    Fill,
}

/// <summary>How <see cref="ImagesToPdf"/> lays the images out.</summary>
public sealed class ImagesToPdfOptions
{
    /// <summary>The most a margin may be, in millimetres.</summary>
    public const float MaxMarginMillimetres = 50;

    /// <summary>The most a page may measure, in points: the limit PDF viewers agree on.</summary>
    public const float MaxPagePoints = 14400;

    /// <summary>The smallest a "fit to image" page side is made, in points.</summary>
    public const float MinPagePoints = 36;

    public ImagesPageSize PageSize { get; set; } = ImagesPageSize.A4;

    /// <summary>Ignored when the pages fit their images.</summary>
    public ImagesOrientation Orientation { get; set; } = ImagesOrientation.Auto;

    /// <summary>Between 0 and <see cref="MaxMarginMillimetres"/>.</summary>
    public float MarginMillimetres { get; set; } = 10;

    public ImagesFit Fit { get; set; } = ImagesFit.Fit;

    internal void Validate()
    {
        if (!(MarginMillimetres >= 0 && MarginMillimetres <= MaxMarginMillimetres))
        {
            throw new ArgumentOutOfRangeException(nameof(MarginMillimetres), MarginMillimetres, $"The margin is between 0 and {MaxMarginMillimetres} mm.");
        }
    }
}
