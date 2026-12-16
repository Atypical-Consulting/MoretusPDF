namespace MoretusPDF.Elements;

/// <summary>Stacks items vertically; resumes at the first item not fully drawn on the previous page.</summary>
internal sealed class ColumnElement : Element
{
    private int current;

    public List<ContainerElement> Items { get; } = [];

    public float Spacing { get; set; }

    public override IEnumerable<Element> Children => Items;

    public override SpacePlan Measure(RenderContext context, Size available)
    {
        float width = 0;
        float height = 0;
        for (int i = current; i < Items.Count; i++)
        {
            float top = i == current ? 0 : height + Spacing;
            SpacePlan plan = Items[i].Measure(context, new Size(available.Width, Math.Max(0, available.Height - top)));
            if (plan.IsWrap || top > available.Height + Epsilon)
            {
                return i == current ? SpacePlan.Wrap : SpacePlan.Partial(width, height);
            }

            width = Math.Max(width, plan.Width);
            height = top + plan.Height;
            if (!plan.IsFull)
            {
                return SpacePlan.Partial(width, height);
            }
        }

        return SpacePlan.Full(width, height);
    }

    public override void Draw(RenderContext context, Size available)
    {
        float top = 0;
        int start = current;
        for (int i = start; i < Items.Count; i++)
        {
            float y = i == start ? 0 : top + Spacing;
            SpacePlan plan = Items[i].Measure(context, new Size(available.Width, Math.Max(0, available.Height - y)));
            if (plan.IsWrap || y > available.Height + Epsilon)
            {
                return;
            }

            context.Canvas.Translate(0, y);
            Items[i].Draw(context, new Size(available.Width, plan.Height));
            context.Canvas.Translate(0, -y);
            top = y + plan.Height;
            if (!plan.IsFull)
            {
                current = i;
                return;
            }

            current = i + 1;
        }

        current = 0;
    }

    public override void Reset()
    {
        current = 0;
        base.Reset();
    }

    public override object? SaveState() => (current, SaveChildren());

    public override void RestoreState(object? state)
    {
        (current, object? children) = ((int, object?))state!;
        RestoreChildren(children);
    }
}
