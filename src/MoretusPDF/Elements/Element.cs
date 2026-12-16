using MoretusPDF.Infrastructure;
using MoretusPDF.Rendering;

namespace MoretusPDF.Elements;

internal readonly record struct Size(float Width, float Height)
{
    /// <summary>Space offered to unconstrained content: 200 inches, the largest page PDF readers accept.</summary>
    public static Size Max { get; } = new(14_400, 14_400);
}

/// <summary>An axis-aligned rectangle in layout coordinates (origin top-left, y down).</summary>
internal readonly record struct Box(float X, float Y, float Width, float Height)
{
    public Box Translated(float x, float y) => this with { X = X + x, Y = Y + y };

    /// <summary>The axis-aligned box around this one mapped by <paramref name="matrix"/>.</summary>
    public Box Mapped(Affine matrix)
    {
        (double X, double Y)[] corners = [matrix.Apply(X, Y), matrix.Apply(X + Width, Y), matrix.Apply(X, Y + Height), matrix.Apply(X + Width, Y + Height)];
        double left = corners.Min(p => p.X);
        double top = corners.Min(p => p.Y);
        return new Box((float)left, (float)top, (float)(corners.Max(p => p.X) - left), (float)(corners.Max(p => p.Y) - top));
    }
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

    /// <summary>True once some content read <see cref="TotalPages"/> through <see cref="ReadTotalPages"/> in this pass.</summary>
    public bool TotalPagesRead { get; private set; }

    /// <summary>
    /// <see cref="TotalPages"/> for content that prints it. A pass in which nothing reads it does not depend
    /// on it, so its output is final without a second pass.
    /// </summary>
    public int ReadTotalPages()
    {
        TotalPagesRead = true;
        return TotalPages;
    }

    /// <summary>Sections drawn in this pass.</summary>
    public SectionRegistry Sections { get; set; } = new();

    /// <summary>Sections drawn in the previous pass (empty in the first), which section page numbers read.</summary>
    public SectionRegistry PreviousSections { get; init; } = new();

    /// <summary>True once some content read a section page range in this pass.</summary>
    public bool SectionsRead => SectionNamesRead.Count > 0;

    /// <summary>Names of the sections whose page range was read in this pass.</summary>
    public HashSet<string> SectionNamesRead { get; } = new(StringComparer.Ordinal);

    /// <summary>First and last page of a section as of the previous pass; null when it was not drawn then.</summary>
    public (int First, int Last)? ReadSection(string name)
    {
        SectionNamesRead.Add(name);
        return PreviousSections.TryGet(name, out (int First, int Last, float Left, float Top) entry) ? (entry.First, entry.Last) : null;
    }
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

    public virtual void ApplyTextStyle(TextStyle style)
    {
        foreach (Element child in Children)
        {
            child.ApplyTextStyle(style);
        }
    }

    /// <summary>
    /// Where <see cref="Draw"/> puts the content of this element, relative to the space offered: its measured box,
    /// moved where the element places it in that space (alignment of a box or of text lines) and carried through
    /// the transforms below it (translated, scaled, flipped, turned, or the axis-aligned box around content
    /// rotated by an angle). Null when the element does not fit. A container link covers this box.
    /// </summary>
    public virtual Box? ContentBox(RenderContext context, Size available)
    {
        SpacePlan plan = Measure(context, available);
        return plan.IsWrap ? null : new Box(0, 0, plan.Width, plan.Height);
    }

    /// <summary>
    /// Clears the pagination state of this element and of its children, so that a new layout pass can run over
    /// the same tree: the document is composed once per generation, as in QuestPDF.
    /// </summary>
    public virtual void Reset()
    {
        foreach (Element child in Children)
        {
            child.Reset();
        }
    }

    /// <summary>
    /// A snapshot of the pagination state of this element and of its children, for <see cref="RestoreState"/>: a
    /// multi-column layout advances its content column after column and then rolls it back. Null when nothing in
    /// the subtree keeps state. Every element that overrides <see cref="Reset"/> overrides this pair too.
    /// </summary>
    public virtual object? SaveState() => SaveChildren();

    /// <summary>Puts back the pagination state taken by <see cref="SaveState"/>; a snapshot can be restored several times.</summary>
    public virtual void RestoreState(object? state) => RestoreChildren(state);

    /// <summary>The states of the children, or null when none of them keeps state.</summary>
    protected object? SaveChildren()
    {
        object?[]? states = null;
        int index = 0;
        foreach (Element child in Children)
        {
            if (child.SaveState() is { } state)
            {
                states ??= new object?[Children.Count()];
                states[index] = state;
            }

            index++;
        }

        return states;
    }

    /// <summary>Restores the children from <see cref="SaveChildren"/>.</summary>
    protected void RestoreChildren(object? state)
    {
        if (state is not object?[] states)
        {
            return;
        }

        int index = 0;
        foreach (Element child in Children)
        {
            if (states[index++] is { } childState)
            {
                child.RestoreState(childState);
            }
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

    public override Box? ContentBox(RenderContext context, Size available) => ChildBox(context, available, available);

    /// <summary>
    /// The box of this element when it draws its child at its own origin in <paramref name="childAvailable"/>: the
    /// child's box, grown by what this element adds to the child's measured size (padding, a minimum size, an extension).
    /// </summary>
    protected Box? ChildBox(RenderContext context, Size available, Size childAvailable)
    {
        SpacePlan own = Measure(context, available);
        if (own.IsWrap)
        {
            return null;
        }

        SpacePlan inner = Child.Measure(context, childAvailable);
        if (inner.IsWrap || Child.ContentBox(context, childAvailable) is not Box box)
        {
            return new Box(0, 0, own.Width, own.Height);
        }

        return box with
        {
            Width = Math.Max(0, box.Width + own.Width - inner.Width),
            Height = Math.Max(0, box.Height + own.Height - inner.Height),
        };
    }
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
    public override Box? ContentBox(RenderContext context, Size available) => ChildBox(context, available, Inner(available));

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

    public override Box? ContentBox(RenderContext context, Size available)
    {
        SpacePlan plan = Child.Measure(context, available);
        if (plan.IsWrap)
        {
            return null;
        }

        (float x, float y, Size size) = Place(available, plan);
        return Child.ContentBox(context, size)?.Translated(x, y);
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

    public override Box? ContentBox(RenderContext context, Size available) => ChildBox(context, available, Inner(available));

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
        // The link covers what the content occupies on this page, not all the space offered to it, where the
        // content is drawn: aligned text or boxes, and translated, scaled, flipped or rotated content.
        if (Child.ContentBox(context, available) is not Box box)
        {
            return;
        }

        context.Canvas.AddLink(box.X, box.Y, box.Width, box.Height, Url);
        Child.Draw(context, available);
    }
}

/// <summary>Marks its content as a named location, possibly spanning pages, that section links and page numbers refer to.</summary>
internal sealed class SectionElement : ContainerElement
{
    public string Name { get; set; } = string.Empty;

    public override void Draw(RenderContext context, Size available)
    {
        if (Child.ContentBox(context, available) is Box box)
        {
            (float x, float y) = context.Canvas.ToPage(box.X, box.Y);
            context.Sections.Record(Name, context.PageNumber, x, y);
        }

        Child.Draw(context, available);
    }
}

/// <summary>Makes the area of its content, on every page it is drawn on, a link to a section.</summary>
internal sealed class SectionLinkElement : ContainerElement
{
    public string Name { get; set; } = string.Empty;

    public override void Draw(RenderContext context, Size available)
    {
        if (Child.ContentBox(context, available) is not Box box)
        {
            return;
        }

        context.Canvas.AddSectionLink(box.X, box.Y, box.Width, box.Height, Name);
        Child.Draw(context, available);
    }
}
