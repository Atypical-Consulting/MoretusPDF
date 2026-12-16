namespace MoretusPDF.Elements;

internal enum RowItemType
{
    Relative,
    Constant,
    Auto,
}

internal sealed record RowItem(RowItemType Type, float Size, ContainerElement Content);

/// <summary>Places items side by side; every item is drawn with the height of the tallest one.</summary>
internal sealed class RowElement : Element
{
    private bool[] done = [];

    public List<RowItem> Items { get; } = [];

    public float Spacing { get; set; }

    public override IEnumerable<Element> Children => Items.Select(i => i.Content);

    /// <summary>Column widths for relative/constant sizes, shared by rows and tables.</summary>
    public static float[]? Widths(IReadOnlyList<(bool Relative, float Size)> columns, float spacing, float available)
    {
        float constant = columns.Where(c => !c.Relative).Sum(c => c.Size) + (spacing * Math.Max(0, columns.Count - 1));
        float relative = columns.Where(c => c.Relative).Sum(c => c.Size);
        float free = available - constant;
        if (free < -Epsilon)
        {
            return null;
        }

        return [.. columns.Select(c => c.Relative ? (relative > 0 ? Math.Max(0, free) * c.Size / relative : 0) : c.Size)];
    }

    public override SpacePlan Measure(RenderContext context, Size available)
    {
        float[]? widths = ItemWidths(context, available.Width);
        if (widths is null)
        {
            return SpacePlan.Wrap;
        }

        float height = 0;
        bool partial = false;
        for (int i = 0; i < Items.Count; i++)
        {
            if (IsDone(i))
            {
                continue;
            }

            SpacePlan plan = Items[i].Content.Measure(context, new Size(widths[i], available.Height));
            if (plan.IsWrap)
            {
                return SpacePlan.Wrap;
            }

            height = Math.Max(height, plan.Height);
            partial |= !plan.IsFull;
        }

        return partial ? SpacePlan.Partial(available.Width, height) : SpacePlan.Full(available.Width, height);
    }

    public override void Draw(RenderContext context, Size available)
    {
        float[] widths = ItemWidths(context, available.Width) ?? [.. Items.Select(_ => 0f)];
        if (done.Length != Items.Count)
        {
            done = new bool[Items.Count];
        }

        float x = 0;
        for (int i = 0; i < Items.Count; i++)
        {
            if (!done[i])
            {
                Size size = new(widths[i], available.Height);
                bool full = Items[i].Content.Measure(context, size).IsFull;
                context.Canvas.Translate(x, 0);
                Items[i].Content.Draw(context, size);
                context.Canvas.Translate(-x, 0);
                done[i] = full;
            }

            x += widths[i] + Spacing;
        }

        if (done.All(d => d))
        {
            done = [];
        }
    }

    /// <summary>Widths of the items; an auto item is as wide as its content measured without constraint.</summary>
    private float[]? ItemWidths(RenderContext context, float available)
    {
        List<(bool Relative, float Size)> columns = new(Items.Count);
        foreach (RowItem item in Items)
        {
            if (item.Type != RowItemType.Auto)
            {
                columns.Add((item.Type == RowItemType.Relative, item.Size));
                continue;
            }

            SpacePlan natural = item.Content.Measure(context, Size.Max);
            if (natural.IsWrap)
            {
                return null;
            }

            columns.Add((false, natural.Width));
        }

        return Widths(columns, Spacing, available);
    }

    private bool IsDone(int index) => index < done.Length && done[index];

    public override void Reset()
    {
        done = [];
        base.Reset();
    }

    public override object? SaveState() => (done.ToArray(), SaveChildren());

    public override void RestoreState(object? state)
    {
        (bool[] saved, object? children) = ((bool[], object?))state!;
        done = saved.ToArray();
        RestoreChildren(children);
    }
}
