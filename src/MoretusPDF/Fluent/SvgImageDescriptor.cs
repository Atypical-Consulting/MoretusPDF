using MoretusPDF.Elements;

namespace MoretusPDF.Fluent;

/// <summary>Configures how an SVG drawing is scaled into its container. The aspect ratio is always kept.</summary>
public sealed class SvgImageDescriptor
{
    private readonly SvgElement svg;

    internal SvgImageDescriptor(SvgElement svg) => this.svg = svg;

    /// <summary>Full container width, height from the aspect ratio (default).</summary>
    public SvgImageDescriptor FitWidth() => Scale(ImageScaling.FitWidth);

    /// <summary>Full container height, width from the aspect ratio.</summary>
    public SvgImageDescriptor FitHeight() => Scale(ImageScaling.FitHeight);

    /// <summary>As large as possible inside the container, aspect ratio kept.</summary>
    public SvgImageDescriptor FitArea() => Scale(ImageScaling.FitArea);

    private SvgImageDescriptor Scale(ImageScaling scaling)
    {
        svg.Scaling = scaling;
        return this;
    }
}
