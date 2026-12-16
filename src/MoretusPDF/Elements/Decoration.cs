namespace MoretusPDF.Elements;

/// <summary>
/// Content with a block drawn above it and a block drawn below it on every page the content spans: the repetition a
/// table gives its header and footer, for any content.
/// </summary>
internal sealed class DecorationElement : Element
{
    public ContainerElement Before { get; } = new();

    public ContainerElement Content { get; } = new();

    public ContainerElement After { get; } = new();

    public override IEnumerable<Element> Children => [Before, Content, After];

    public override SpacePlan Measure(RenderContext context, Size available) => Plan(context, available).Total;

    public override void Draw(RenderContext context, Size available)
    {
        (SpacePlan total, SpacePlan before, SpacePlan content, SpacePlan after) = Plan(context, available);
        if (total.IsWrap)
        {
            return;
        }

        Before.Draw(context, new Size(available.Width, before.Height));
        context.Canvas.Translate(0, before.Height);
        Content.Draw(context, new Size(available.Width, content.Height));
        context.Canvas.Translate(0, content.Height);
        After.Draw(context, new Size(available.Width, after.Height));
        context.Canvas.Translate(0, -before.Height - content.Height);
    }

    /// <summary>
    /// The decorations measured against the whole space, the content against what is left between them. The
    /// decorations repeat whole on every page, so one that does not fit entirely wraps the element, and so does content
    /// that draws nothing here.
    /// </summary>
    private (SpacePlan Total, SpacePlan Before, SpacePlan Content, SpacePlan After) Plan(RenderContext context, Size available)
    {
        SpacePlan before = Before.Measure(context, available);
        SpacePlan after = After.Measure(context, available);
        float room = available.Height - before.Height - after.Height;
        if (!before.IsFull || !after.IsFull || room < -Epsilon)
        {
            return (SpacePlan.Wrap, before, SpacePlan.Wrap, after);
        }

        SpacePlan content = Content.Measure(context, new Size(available.Width, Math.Max(0, room)));
        if (content.IsWrap)
        {
            return (SpacePlan.Wrap, before, content, after);
        }

        float width = Math.Max(content.Width, Math.Max(before.Width, after.Width));
        float height = before.Height + content.Height + after.Height;
        SpacePlan total = content.IsFull ? SpacePlan.Full(width, height) : SpacePlan.Partial(width, height);
        return (total, before, content, after);
    }
}
