using MoretusPDF.Infrastructure;
using MoretusPDF.Rendering;

namespace MoretusPDF.Elements;

internal readonly record struct Size(float Width, float Height)
{
    /// <summary>Space offered to unconstrained content: 200 inches, the largest page PDF readers accept.</summary>
    public static Size Max { get; } = new(14_400, 14_400);
}

internal enum SpacePlanType
{
    Wrap,
    PartialRender,
    FullRender,
}

/// <summary>Result of measuring an element against the space left on the current page.</summary>
internal readonly record struct SpacePlan(SpacePlanType Type, float Width, float Height)
{
    public static SpacePlan Wrap { get; } = new(SpacePlanType.Wrap, 0, 0);

    public bool IsWrap => Type == SpacePlanType.Wrap;

    public bool IsFull => Type == SpacePlanType.FullRender;

    public static SpacePlan Full(float width, float height) => new(SpacePlanType.FullRender, width, height);

    public static SpacePlan Partial(float width, float height) => new(SpacePlanType.PartialRender, width, height);
}

internal sealed class RenderContext(DocumentResources resources)
{
    public DocumentResources Resources { get; } = resources;

    public Canvas Canvas { get; set; } = null!;

    public int PageNumber { get; set; }

    public int TotalPages { get; set; }
}

/// <summary>
/// A layout node. Pagination contract (same as QuestPDF): <see cref="Measure"/> has no side effect;
/// <see cref="Draw"/> paints what fits and remembers where to resume; an element that has drawn
/// all of its content resets itself, so headers, footers and table headers repeat naturally.
/// </summary>
internal abstract class Element
{
    public const float Epsilon = 0.01f;

    public virtual IEnumerable<Element> Children => [];

    public abstract SpacePlan Measure(RenderContext context, Size available);

    public abstract void Draw(RenderContext context, Size available);

    /// <summary>
    /// Where <see cref="Draw"/> puts the measured box of this element, relative to the space offered: not the
    /// origin when the element positions its content inside that space (alignment of a box or of text lines).
    /// </summary>
    public virtual (float X, float Y) ContentOffset(RenderContext context, Size available) => (0, 0);

    public virtual void ApplyTextStyle(TextStyle style)
    {
        foreach (Element child in Children)
        {
            child.ApplyTextStyle(style);
        }
    }
}

internal sealed class EmptyElement : Element
{
    public static EmptyElement Instance { get; } = new();

    public override SpacePlan Measure(RenderContext context, Size available) => SpacePlan.Full(0, 0);

    public override void Draw(RenderContext context, Size available)
    {
    }
}

/// <summary>An element with one child slot; also the public <see cref="IContainer"/>.</summary>
internal class ContainerElement : Element, IContainer
{
    public Element Child { get; set; } = EmptyElement.Instance;

    public override IEnumerable<Element> Children => [Child];

    public override SpacePlan Measure(RenderContext context, Size available) => Child.Measure(context, available);

    public override void Draw(RenderContext context, Size available) => Child.Draw(context, available);

    public override (float X, float Y) ContentOffset(RenderContext context, Size available) => Child.ContentOffset(context, available);
}

internal sealed class PaddingElement : ContainerElement
{
    public float Left { get; set; }

    public float Top { get; set; }

    public float Right { get; set; }

    public float Bottom { get; set; }

    public override SpacePlan Measure(RenderContext context, Size available)
    {
        Size inner = new(available.Width - Left - Right, available.Height - Top - Bottom);
        if (inner.Width < -Epsilon || inner.Height < -Epsilon)
        {
            return SpacePlan.Wrap;
        }

        SpacePlan plan = Child.Measure(context, new Size(Math.Max(0, inner.Width), Math.Max(0, inner.Height)));
        return plan.IsWrap ? plan : plan with { Width = plan.Width + Left + Right, Height = plan.Height + Top + Bottom };
    }

    public override void Draw(RenderContext context, Size available)
    {
        context.Canvas.Translate(Left, Top);
        Child.Draw(context, Inner(available));
        context.Canvas.Translate(-Left, -Top);
    }

    /// <summary>The measured box includes the padding, so it moves exactly as the content does.</summary>
    public override (float X, float Y) ContentOffset(RenderContext context, Size available) => Child.ContentOffset(context, Inner(available));

    private Size Inner(Size available) => new(Math.Max(0, available.Width - Left - Right), Math.Max(0, available.Height - Top - Bottom));
}

internal sealed class BorderElement : ContainerElement
{
    public float Left { get; set; }

    public float Top { get; set; }

    public float Right { get; set; }

    public float Bottom { get; set; }

    public PdfColor Color { get; set; } = PdfColor.Black;

    public override void Draw(RenderContext context, Size available)
    {
        Child.Draw(context, available);
        Canvas canvas = context.Canvas;
        float width = available.Width + (Left / 2) + (Right / 2);
        float height = available.Height + (Top / 2) + (Bottom / 2);
        canvas.FillRectangle(-Left / 2, -Top / 2, width, Top, Color);
        canvas.FillRectangle(-Left / 2, available.Height - (Bottom / 2), width, Bottom, Color);
        canvas.FillRectangle(-Left / 2, -Top / 2, Left, height, Color);
        canvas.FillRectangle(available.Width - (Right / 2), -Top / 2, Right, height, Color);
    }
}

internal sealed class BackgroundElement : ContainerElement
{
    public PdfColor Color { get; set; }

    public override void Draw(RenderContext context, Size available)
    {
        context.Canvas.FillRectangle(0, 0, available.Width, available.Height, Color);
        Child.Draw(context, available);
    }
}

internal sealed class AlignmentElement : ContainerElement
{
    /// <summary>0 = left, 0.5 = centre, 1 = right; null = stretch.</summary>
    public float? Horizontal { get; set; }

    /// <summary>0 = top, 0.5 = middle, 1 = bottom; null = stretch.</summary>
    public float? Vertical { get; set; }

    public override void Draw(RenderContext context, Size available)
    {
        SpacePlan plan = Child.Measure(context, available);
        if (plan.IsWrap)
        {
            return;
        }

        (float x, float y, Size size) = Place(available, plan);
        context.Canvas.Translate(x, y);
        Child.Draw(context, size);
        context.Canvas.Translate(-x, -y);
    }

    public override (float X, float Y) ContentOffset(RenderContext context, Size available)
    {
        SpacePlan plan = Child.Measure(context, available);
        if (plan.IsWrap)
        {
            return (0, 0);
        }

        (float x, float y, Size size) = Place(available, plan);
        (float childX, float childY) = Child.ContentOffset(context, size);
        return (x + childX, y + childY);
    }

    private (float X, float Y, Size Size) Place(Size available, SpacePlan plan)
    {
        float width = Horizontal is null ? available.Width : plan.Width;
        float height = Vertical is null ? available.Height : plan.Height;
        return ((available.Width - width) * (Horizontal ?? 0), (available.Height - height) * (Vertical ?? 0), new Size(width, height));
    }
}

internal sealed class ConstrainedElement : ContainerElement
{
    public float? MinWidth { get; set; }

    public float? MaxWidth { get; set; }

    public float? MinHeight { get; set; }

    public float? MaxHeight { get; set; }

    public override SpacePlan Measure(RenderContext context, Size available)
    {
        if (MinWidth > available.Width + Epsilon || MinHeight > available.Height + Epsilon)
        {
            return SpacePlan.Wrap;
        }

        // The minimum wins over the maximum (as in QuestPDF), so the plan never goes below it: a parent
        // that draws this element at its planned size must not see it wrap and silently drop its content.
        Size inner = Inner(available);
        SpacePlan plan = Child.Measure(context, inner);
        return plan.IsWrap
            ? plan
            : plan with
            {
                Width = Math.Max(Math.Min(plan.Width, inner.Width), MinWidth ?? 0),
                Height = Math.Max(Math.Min(plan.Height, inner.Height), MinHeight ?? 0),
            };
    }

    public override void Draw(RenderContext context, Size available) => Child.Draw(context, Inner(available));

    public override (float X, float Y) ContentOffset(RenderContext context, Size available) => Child.ContentOffset(context, Inner(available));

    private Size Inner(Size available) =>
        new(Math.Min(available.Width, MaxWidth ?? float.MaxValue), Math.Min(available.Height, MaxHeight ?? float.MaxValue));
}

internal sealed class DefaultTextStyleElement : ContainerElement
{
    public TextStyle Style { get; set; } = TextStyle.Default;

    public override void ApplyTextStyle(TextStyle style) => Child.ApplyTextStyle(Style.InheritFrom(style));
}

/// <summary>Makes the area of its content, on every page it is drawn on, a link to an external URL.</summary>
internal sealed class HyperlinkElement : ContainerElement
{
    public string Url { get; set; } = string.Empty;

    public override void Draw(RenderContext context, Size available)
    {
        // The link covers what the content occupies on this page, not all the space offered to it.
        SpacePlan plan = Child.Measure(context, available);
        if (plan.IsWrap)
        {
            return;
        }

        // Where the content places itself (aligned text, an alignment container), the link follows it.
        (float x, float y) = Child.ContentOffset(context, available);
        context.Canvas.AddLink(x, y, plan.Width, plan.Height, Url);
        Child.Draw(context, available);
    }
}
