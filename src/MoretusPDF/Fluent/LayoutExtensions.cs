using MoretusPDF.Elements;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Fluent;

/// <summary>Pagination and sizing modifiers (QuestPDF names and semantics).</summary>
public static partial class ElementExtensions
{
    /// <summary>Ends the current page: what follows starts on the next page.</summary>
    public static void PageBreak(this IContainer element) => element.Set(new PageBreakElement());

    /// <summary>Never splits the content across pages: if it does not fit entirely, it moves to the next page.</summary>
    public static IContainer ShowEntire(this IContainer element) => element.Set(new ShowEntireElement());

    /// <summary>Draws the content only on the first page it appears on (for example in a page header).</summary>
    public static IContainer ShowOnce(this IContainer element) => element.Set(new ShowOnceElement());

    /// <summary>Hides the content on the first page it appears on, then draws it (for example "continued" in a header).</summary>
    public static IContainer SkipOnce(this IContainer element) => element.Set(new SkipOnceElement());

    /// <summary>Moves the content to the next page when it would be split with less than <paramref name="minHeight"/> points left.</summary>
    public static IContainer EnsureSpace(this IContainer element, float minHeight = 150)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minHeight);
        return element.Set(new EnsureSpaceElement { MinHeight = minHeight });
    }

    /// <summary>Draws the content only when <paramref name="condition"/> is true.</summary>
    public static IContainer ShowIf(this IContainer element, bool condition) => element.Set(new ShowIfElement { Visible = condition });

    /// <summary>Takes all the available width and height.</summary>
    public static IContainer Extend(this IContainer element) =>
        element.Modify<ExtendElement>(e => e.Horizontal = e.Vertical = true);

    /// <summary>Takes all the available height.</summary>
    public static IContainer ExtendVertical(this IContainer element) => element.Modify<ExtendElement>(e => e.Vertical = true);

    /// <summary>Takes all the available width.</summary>
    public static IContainer ExtendHorizontal(this IContainer element) => element.Modify<ExtendElement>(e => e.Horizontal = true);

    /// <summary>Draws the content at its natural size, ignoring the parent's space; the element itself takes no space.</summary>
    public static IContainer Unconstrained(this IContainer element) => element.Set(new UnconstrainedElement());

    /// <summary>Gives the content a box whose width / height equals <paramref name="ratio"/>.</summary>
    public static IContainer AspectRatio(this IContainer element, float ratio, AspectRatioOption option = AspectRatioOption.FitWidth)
    {
        if (!(ratio > 0) || float.IsInfinity(ratio))
        {
            throw new ArgumentOutOfRangeException(nameof(ratio), ratio, "The aspect ratio must be a positive finite number.");
        }

        return element.Set(new AspectRatioElement { Ratio = ratio, Option = option });
    }
}

/// <summary>Rotation modifiers.</summary>
public static class RotateExtensions
{
    /// <summary>Turns the content a quarter counter-clockwise; width and height are swapped for layout.</summary>
    public static IContainer RotateLeft(this IContainer element) => element.Modify<SimpleRotateElement>(r => r.Turns--);

    /// <summary>Turns the content a quarter clockwise; width and height are swapped for layout.</summary>
    public static IContainer RotateRight(this IContainer element) => element.Modify<SimpleRotateElement>(r => r.Turns++);

    /// <summary>Rotates the content clockwise by <paramref name="angle"/> degrees around its top-left corner; the layout is unchanged.</summary>
    public static IContainer Rotate(this IContainer element, float angle)
    {
        if (!float.IsFinite(angle))
        {
            throw new ArgumentOutOfRangeException(nameof(angle), angle, "The angle must be a finite number of degrees.");
        }

        return element.Modify<RotateElement>(r => r.Angle += angle);
    }

    /// <summary>Same as <see cref="RotateLeft(IContainer)"/>; the name QuestPDF uses since 2026.7.3.</summary>
    public static IContainer RotateLayoutCounterclockwise(this IContainer element) => element.RotateLeft();

    /// <summary>Same as <see cref="RotateRight(IContainer)"/>; the name QuestPDF uses since 2026.7.3.</summary>
    public static IContainer RotateLayoutClockwise(this IContainer element) => element.RotateRight();
}

/// <summary>Scaling and mirroring modifiers.</summary>
public static class ScaleExtensions
{
    /// <summary>Scales the content and the space it takes.</summary>
    public static IContainer Scale(this IContainer element, float factor) => element.ScaleHorizontal(factor).ScaleVertical(factor);

    /// <summary>Scales the content horizontally.</summary>
    public static IContainer ScaleHorizontal(this IContainer element, float factor)
    {
        Check(factor);
        return element.Modify<ScaleElement>(s => s.X *= factor);
    }

    /// <summary>Scales the content vertically.</summary>
    public static IContainer ScaleVertical(this IContainer element, float factor)
    {
        Check(factor);
        return element.Modify<ScaleElement>(s => s.Y *= factor);
    }

    /// <summary>Mirrors the content left to right inside the same box.</summary>
    public static IContainer FlipHorizontal(this IContainer element) => element.ScaleHorizontal(-1);

    /// <summary>Mirrors the content top to bottom inside the same box.</summary>
    public static IContainer FlipVertical(this IContainer element) => element.ScaleVertical(-1);

    private static void Check(float factor)
    {
        if (factor == 0 || !float.IsFinite(factor))
        {
            throw new ArgumentOutOfRangeException(nameof(factor), factor, "The scale factor must be a finite, non-zero number.");
        }
    }
}

/// <summary>Visual offset modifiers; the layout is unchanged.</summary>
public static class TranslateExtensions
{
    /// <summary>Moves the content to the right (negative: to the left).</summary>
    public static IContainer TranslateX(this IContainer element, float value, Unit unit = Unit.Point)
    {
        float points = Finite(value.ToPoints(unit));
        return element.Modify<TranslateElement>(t => t.X += points);
    }

    /// <summary>Moves the content down (negative: up).</summary>
    public static IContainer TranslateY(this IContainer element, float value, Unit unit = Unit.Point)
    {
        float points = Finite(value.ToPoints(unit));
        return element.Modify<TranslateElement>(t => t.Y += points);
    }

    private static float Finite(float value) => float.IsFinite(value)
        ? value
        : throw new ArgumentOutOfRangeException(nameof(value), value, "The offset must be a finite number.");
}

/// <summary>The names QuestPDF 2026.6.0 gave to <see cref="TranslateExtensions"/>; the layout is unchanged.</summary>
public static class OffsetExtensions
{
    /// <summary>Same as <see cref="TranslateExtensions.TranslateX(IContainer, float, Unit)"/>; the name QuestPDF uses since 2026.6.0.</summary>
    public static IContainer OffsetX(this IContainer element, float value, Unit unit = Unit.Point) => element.TranslateX(value, unit);

    /// <summary>Same as <see cref="TranslateExtensions.TranslateY(IContainer, float, Unit)"/>; the name QuestPDF uses since 2026.6.0.</summary>
    public static IContainer OffsetY(this IContainer element, float value, Unit unit = Unit.Point) => element.TranslateY(value, unit);
}
