using MoretusPDF.Svg;

namespace MoretusPDF.Elements;

/// <summary>An SVG drawing scaled into its container like an image, always keeping its aspect ratio.</summary>
internal sealed class SvgElement(SvgDrawing drawing) : Element
{
    public ImageScaling Scaling { get; set; } = ImageScaling.FitWidth;

    public override SpacePlan Measure(RenderContext context, Size available)
    {
        Size size = Target(available);
        return size.Width > available.Width + Epsilon || size.Height > available.Height + Epsilon
            ? SpacePlan.Wrap
            : SpacePlan.Full(size.Width, size.Height);
    }

    public override void Draw(RenderContext context, Size available)
    {
        Size size = Target(available);
        context.Canvas.DrawSvg(drawing, 0, 0, size.Width, size.Height);
    }

    private Size Target(Size available)
    {
        float ratio = drawing.Height / drawing.Width;
        return Scaling switch
        {
            ImageScaling.FitHeight => new Size(available.Height / ratio, available.Height),
            ImageScaling.FitArea => new Size(Math.Min(available.Width, available.Height / ratio), Math.Min(available.Width, available.Height / ratio) * ratio),
            _ => new Size(available.Width, available.Width * ratio),
        };
    }
}
