using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>A file left out of the PDF.</summary>
/// <param name="FileName">The input's file name.</param>
/// <param name="Reason">Why it could not be used.</param>
public sealed record ImageSkip(string FileName, string Reason);

/// <summary>The PDF, the files left out and how many pages it has.</summary>
public sealed record ImagesToPdfOutcome(byte[] Pdf, IReadOnlyList<ImageSkip> Skipped, int IncludedCount);

/// <summary>No file could be used. The message is meant for the end user; <see cref="Skipped"/> says why per file.</summary>
public sealed class ImagesToPdfException : Exception
{
    public ImagesToPdfException()
    {
    }

    public ImagesToPdfException(string message)
        : base(message)
    {
    }

    public ImagesToPdfException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ImagesToPdfException(string message, IReadOnlyList<ImageSkip> skipped)
        : base(message) => Skipped = skipped;

    public IReadOnlyList<ImageSkip> Skipped { get; } = [];
}

/// <summary>The page of one image: its size in points and the image it holds.</summary>
/// <param name="Image">The input.</param>
/// <param name="Width">Page width in points (two decimals).</param>
/// <param name="Height">Page height in points (two decimals).</param>
/// <param name="Named">The page size as a name (A4, Letter) with its orientation, or null when it is a measured size.</param>
/// <param name="Landscape">True when the page is wider than tall.</param>
internal sealed record ImagePage(ImageInput Image, float Width, float Height, string? Named, bool Landscape);

/// <summary>
/// Puts images and SVG files on pages, one per page, in the order given. PNG and JPEG are embedded as images and an SVG
/// is drawn as vectors, so an SVG-only PDF holds no raster. Pure: the same inputs and options give the same bytes.
/// </summary>
public static class ImagesToPdf
{
    private const float PointsPerMillimetre = 72f / 25.4f;

    /// <summary>
    /// Builds the PDF. A file that cannot be used is left out and reported in <see cref="ImagesToPdfOutcome.Skipped"/>
    /// by name, with the reason; the others still convert.
    /// </summary>
    /// <exception cref="ImagesToPdfException">No file could be used.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The margin is out of range.</exception>
    public static ImagesToPdfOutcome Create(IReadOnlyList<ImageInput> images, ImagesToPdfOptions options)
    {
        ArgumentNullException.ThrowIfNull(images);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        List<ImageSkip> skipped = [.. images.Where(image => image.Problem is not null).Select(image => new ImageSkip(image.FileName, image.Problem!))];
        IReadOnlyList<ImagePage> pages = Plan(images, options);
        if (pages.Count == 0)
        {
            throw new ImagesToPdfException(
                images.Count == 0 ? "Add at least one PNG, JPEG or SVG file." : "None of these files could be read as an image.",
                skipped);
        }

        float margin = options.MarginMillimetres;
        bool fill = options.Fit == ImagesFit.Fill;
        byte[] pdf = Document.Create(container =>
        {
            foreach (ImagePage item in pages)
            {
                container.Page(page =>
                {
                    page.Size(item.Width, item.Height);
                    page.Margin(margin, Unit.Millimetre);
                    IContainer content = page.Content();
                    if (item.Image.Svg is { } svg)
                    {
                        content.AlignCenter().AlignMiddle().Svg(svg).FitArea();
                    }
                    else if (fill)
                    {
                        content.Image(item.Image.Raster!).FitUnproportionally();
                    }
                    else
                    {
                        content.AlignCenter().AlignMiddle().Image(item.Image.Raster!).FitArea();
                    }
                });
            }
        }).GeneratePdf();
        return new ImagesToPdfOutcome(pdf, skipped, pages.Count);
    }

    /// <summary>The pages, in order, for the inputs that can be used.</summary>
    internal static IReadOnlyList<ImagePage> Plan(IReadOnlyList<ImageInput> images, ImagesToPdfOptions options)
    {
        float margin = options.MarginMillimetres * PointsPerMillimetre;
        List<ImagePage> pages = [];
        foreach (ImageInput image in images.Where(image => image.Problem is null))
        {
            float width = image.WidthPoints;
            float height = image.HeightPoints;
            if (options.PageSize == ImagesPageSize.FitToImage)
            {
                float longest = Math.Max(Math.Max(width, height), 1f);
                float scale = Math.Min(1f, (ImagesToPdfOptions.MaxPagePoints - (2 * margin)) / longest);
                scale = Math.Max(scale, ImagesToPdfOptions.MinPagePoints / longest);
                pages.Add(new ImagePage(image, Round((width * scale) + (2 * margin)), Round((height * scale) + (2 * margin)), null, width > height));
                continue;
            }

            bool landscape = options.Orientation switch
            {
                ImagesOrientation.Landscape => true,
                ImagesOrientation.Portrait => false,
                _ => width > height,
            };
            PageSize size = options.PageSize == ImagesPageSize.Letter ? PageSizes.Letter : PageSizes.A4;
            size = landscape ? size.Landscape() : size.Portrait();
            pages.Add(new ImagePage(image, size.Width, size.Height, options.PageSize.ToString(), landscape));
        }

        return pages;
    }

    private static float Round(float value) => MathF.Round(value, 2);
}
