using MoretusPDF.Images;
using MoretusPDF.Pdf;
using MoretusPDF.Rendering;

namespace MoretusPDF.Elements;

internal enum ImageScaling
{
    FitWidth,
    FitHeight,
    FitArea,
    FitUnproportionally,
}

internal sealed class ImageElement(ImageData image) : Element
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
        context.Canvas.DrawImage(image, 0, 0, size.Width, size.Height);
    }

    private Size Target(Size available)
    {
        float ratio = (float)image.DisplayHeight / image.DisplayWidth;
        return Scaling switch
        {
            ImageScaling.FitWidth => new Size(available.Width, available.Width * ratio),
            ImageScaling.FitHeight => new Size(available.Height / ratio, available.Height),
            ImageScaling.FitArea => new Size(Math.Min(available.Width, available.Height / ratio), Math.Min(available.Width, available.Height / ratio) * ratio),
            _ => available,
        };
    }
}

internal sealed class LineElement(bool horizontal, float thickness) : Element
{
    public PdfColor Color { get; set; } = PdfColor.Black;

    public override SpacePlan Measure(RenderContext context, Size available) =>
        horizontal
            ? (thickness <= available.Height + Epsilon ? SpacePlan.Full(0, thickness) : SpacePlan.Wrap)
            : (thickness <= available.Width + Epsilon ? SpacePlan.Full(thickness, 0) : SpacePlan.Wrap);

    public override void Draw(RenderContext context, Size available)
    {
        if (horizontal)
        {
            context.Canvas.FillRectangle(0, 0, available.Width, thickness, Color);
        }
        else
        {
            context.Canvas.FillRectangle(0, 0, thickness, available.Height, Color);
        }
    }
}

/// <summary>Stacked layers; the primary layer drives size and pagination, the others are painted over the same area.</summary>
internal sealed class LayersElement : Element
{
    public List<(ContainerElement Layer, bool Primary)> Layers { get; } = [];

    public override IEnumerable<Element> Children => Layers.Select(l => l.Layer);

    private Element Primary => Layers.FirstOrDefault(l => l.Primary).Layer
        ?? throw new Infrastructure.DocumentComposeException("Layers need exactly one PrimaryLayer().");

    public override SpacePlan Measure(RenderContext context, Size available) => Primary.Measure(context, available);

    public override (float X, float Y) ContentOffset(RenderContext context, Size available) => Primary.ContentOffset(context, available);

    public override void Draw(RenderContext context, Size available)
    {
        foreach ((ContainerElement layer, bool primary) in Layers)
        {
            if (primary || !layer.Measure(context, available).IsWrap)
            {
                layer.Draw(context, available);
            }
        }
    }
}

/// <summary>Scales its content down (never up) until it fits the available space.</summary>
internal sealed class ScaleToFitElement : ContainerElement
{
    public override SpacePlan Measure(RenderContext context, Size available)
    {
        float scale = FindScale(context, available);
        if (scale <= 0)
        {
            return SpacePlan.Wrap;
        }

        SpacePlan plan = Child.Measure(context, Scaled(available, scale));
        return SpacePlan.Full(plan.Width * scale, plan.Height * scale);
    }

    public override void Draw(RenderContext context, Size available)
    {
        float scale = FindScale(context, available);
        if (scale <= 0)
        {
            return;
        }

        context.Canvas.Save();
        context.Canvas.Scale(scale);
        Child.Draw(context, Scaled(available, scale));
        context.Canvas.Restore();
    }

    public override (float X, float Y) ContentOffset(RenderContext context, Size available)
    {
        float scale = FindScale(context, available);
        if (scale <= 0)
        {
            return (0, 0);
        }

        (float x, float y) = Child.ContentOffset(context, Scaled(available, scale));
        return (x * scale, y * scale);
    }

    private static Size Scaled(Size available, float scale) => new(available.Width / scale, available.Height / scale);

    private float FindScale(RenderContext context, Size available)
    {
        if (Child.Measure(context, available).IsFull)
        {
            return 1;
        }

        float low = 0.01f;
        float high = 1;
        if (!Child.Measure(context, Scaled(available, low)).IsFull)
        {
            return 0;
        }

        for (int i = 0; i < 12; i++)
        {
            float middle = (low + high) / 2;
            if (Child.Measure(context, Scaled(available, middle)).IsFull)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }
}

/// <summary>A page of another PDF drawn as a vector Form XObject, scaled to fit (aspect ratio kept).</summary>
internal sealed class PdfPageElement : Element
{
    private readonly byte[] pdf;
    private readonly int pageNumber;
    private readonly float width;
    private readonly float height;

    public PdfPageElement(byte[] pdf, int pageNumber)
    {
        this.pdf = pdf;
        this.pageNumber = pageNumber;
        using PdfImporter importer = new(pdf, new PdfWriter());
        (width, height) = importer.PageSize(pageNumber);
    }

    public override SpacePlan Measure(RenderContext context, Size available)
    {
        float scale = Math.Min(available.Width / width, available.Height / height);
        return SpacePlan.Full(width * scale, height * scale);
    }

    public override void Draw(RenderContext context, Size available)
    {
        float scale = Math.Min(available.Width / width, available.Height / height);
        context.Canvas.DrawPdfPage(pdf, pageNumber, 0, 0, scale, height * scale);
    }
}
