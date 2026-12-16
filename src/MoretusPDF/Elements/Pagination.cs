using MoretusPDF.Infrastructure;

namespace MoretusPDF.Elements;

/// <summary>Ends the current page: the first time it is reached it takes no space but is not finished.</summary>
internal sealed class PageBreakElement : Element
{
    private bool broken;

    public override SpacePlan Measure(RenderContext context, Size available) =>
        broken ? SpacePlan.Full(0, 0) : SpacePlan.Partial(0, 0);

    public override void Draw(RenderContext context, Size available) => broken = !broken;

    public override void Reset() => broken = false;

    public override object? SaveState() => broken;

    public override void RestoreState(object? state) => broken = (bool)state!;
}

/// <summary>Moves the content to the next page instead of splitting it.</summary>
internal sealed class ShowEntireElement : ContainerElement
{
    public override SpacePlan Measure(RenderContext context, Size available)
    {
        SpacePlan plan = Child.Measure(context, available);
        return plan.IsFull ? plan : SpacePlan.Wrap;
    }
}

/// <summary>Moves the content to the next page when it would be split with less than <see cref="MinHeight"/> left.</summary>
internal sealed class EnsureSpaceElement : ContainerElement
{
    // Page on which a split was accepted, and the smallest height accepted there. Parents measure their
    // children again at the size they were measured at (a nested column drawn at its own height), which is
    // below MinHeight: a split accepted on this page is accepted again when measured with at least that much
    // room, so the second answer matches the first. Only a cache of the first decision: QuestPDF semantics.
    private (int Page, float Height)? accepted;

    public float MinHeight { get; set; }

    public override SpacePlan Measure(RenderContext context, Size available)
    {
        SpacePlan plan = Child.Measure(context, available);
        if (plan.Type != SpacePlanType.PartialRender)
        {
            return plan;
        }

        if (available.Height >= MinHeight)
        {
            float height = accepted is { } hit && hit.Page == context.PageNumber ? Math.Min(hit.Height, plan.Height) : plan.Height;
            accepted = (context.PageNumber, height);
            return plan;
        }

        return accepted is { } again && again.Page == context.PageNumber && available.Height + Epsilon >= again.Height
            ? plan
            : SpacePlan.Wrap;
    }

    public override void Reset()
    {
        accepted = null;
        base.Reset();
    }

    public override object? SaveState() => (accepted, SaveChildren());

    public override void RestoreState(object? state)
    {
        (accepted, object? children) = (((int Page, float Height)?, object?))state!;
        RestoreChildren(children);
    }
}

/// <summary>Draws the content on the first page it appears on only (state never resets within a pass).</summary>
internal sealed class ShowOnceElement : ContainerElement
{
    private bool finished;

    public override SpacePlan Measure(RenderContext context, Size available) =>
        finished ? SpacePlan.Full(0, 0) : Child.Measure(context, available);

    public override void Draw(RenderContext context, Size available)
    {
        if (finished)
        {
            return;
        }

        finished = Child.Measure(context, available).IsFull;
        Child.Draw(context, available);
    }

    public override void Reset()
    {
        finished = false;
        base.Reset();
    }

    public override object? SaveState() => (finished, SaveChildren());

    public override void RestoreState(object? state)
    {
        (finished, object? children) = ((bool, object?))state!;
        RestoreChildren(children);
    }
}

/// <summary>Skips the content on the first page it appears on, then draws it normally.</summary>
internal sealed class SkipOnceElement : ContainerElement
{
    private bool skipped;

    public override SpacePlan Measure(RenderContext context, Size available) =>
        skipped ? Child.Measure(context, available) : SpacePlan.Full(0, 0);

    public override void Draw(RenderContext context, Size available)
    {
        if (skipped)
        {
            Child.Draw(context, available);
        }

        skipped = true;
    }

    public override void Reset()
    {
        skipped = false;
        base.Reset();
    }

    public override object? SaveState() => (skipped, SaveChildren());

    public override void RestoreState(object? state)
    {
        (skipped, object? children) = ((bool, object?))state!;
        RestoreChildren(children);
    }
}

/// <summary>Content drawn only when <see cref="Visible"/> is true; otherwise an empty element.</summary>
internal sealed class ShowIfElement : ContainerElement
{
    public bool Visible { get; set; }

    public override SpacePlan Measure(RenderContext context, Size available) =>
        Visible ? Child.Measure(context, available) : SpacePlan.Full(0, 0);

    public override void Draw(RenderContext context, Size available)
    {
        if (Visible)
        {
            Child.Draw(context, available);
        }
    }
}

/// <summary>Takes all the available width and/or height.</summary>
internal sealed class ExtendElement : ContainerElement
{
    public bool Horizontal { get; set; }

    public bool Vertical { get; set; }

    public override SpacePlan Measure(RenderContext context, Size available)
    {
        SpacePlan plan = Child.Measure(context, available);
        return plan.IsWrap
            ? plan
            : plan with
            {
                Width = Horizontal ? available.Width : plan.Width,
                Height = Vertical ? available.Height : plan.Height,
            };
    }
}

/// <summary>Draws the content at its natural size, ignoring the parent's constraints; takes no space itself.</summary>
internal sealed class UnconstrainedElement : ContainerElement
{
    public override SpacePlan Measure(RenderContext context, Size available)
    {
        SpacePlan plan = Child.Measure(context, Size.Max);
        return plan.IsWrap ? plan : plan with { Width = 0, Height = 0 };
    }

    public override void Draw(RenderContext context, Size available)
    {
        SpacePlan plan = Child.Measure(context, Size.Max);
        if (!plan.IsWrap)
        {
            Child.Draw(context, new Size(plan.Width, plan.Height));
        }
    }
}

/// <summary>Gives the content a box of a fixed width/height ratio.</summary>
internal sealed class AspectRatioElement : ContainerElement
{
    public float Ratio { get; set; } = 1;

    public AspectRatioOption Option { get; set; }

    public override SpacePlan Measure(RenderContext context, Size available)
    {
        Size target = Target(available);
        if (target.Width > available.Width + Epsilon || target.Height > available.Height + Epsilon)
        {
            return SpacePlan.Wrap;
        }

        SpacePlan plan = Child.Measure(context, target);
        return plan.IsWrap ? plan : plan with { Width = target.Width, Height = target.Height };
    }

    public override void Draw(RenderContext context, Size available) => Child.Draw(context, Target(available));

    private Size Target(Size available) => Option switch
    {
        AspectRatioOption.FitHeight => new Size(available.Height * Ratio, available.Height),
        AspectRatioOption.FitArea when available.Width / Ratio > available.Height => new Size(available.Height * Ratio, available.Height),
        _ => new Size(available.Width, available.Width / Ratio),
    };
}
