namespace MoretusPDF.Elements;

/// <summary>How the free width of a line of inlined items is distributed.</summary>
internal enum InlinedAlignment
{
    Left,
    Center,
    Right,
    Justify,
    SpaceAround,
}

/// <summary>Where an item shorter than its line sits in that line.</summary>
internal enum InlinedBaseline
{
    Top,
    Middle,
    Bottom,
}

/// <summary>
/// Places items left to right and wraps them into lines; pages break between lines, never inside an item. Resumes at
/// the first item not drawn on the previous page.
/// </summary>
internal sealed class InlinedElement : Element
{
    private int current;

    public List<ContainerElement> Items { get; } = [];

    public float HorizontalSpacing { get; set; }

    public float VerticalSpacing { get; set; }

    public InlinedAlignment Alignment { get; set; }

    public InlinedBaseline Baseline { get; set; }

    public override IEnumerable<Element> Children => Items;

    public override SpacePlan Measure(RenderContext context, Size available)
    {
        if (current >= Items.Count)
        {
            return SpacePlan.Full(0, 0);
        }

        List<Line> lines = Lines(context, available);
        if (lines.Count == 0)
        {
            return SpacePlan.Wrap;
        }

        float width = lines.Max(line => line.Width);
        float height = lines[^1].Top + lines[^1].Height;
        return lines[^1].End == Items.Count ? SpacePlan.Full(width, height) : SpacePlan.Partial(width, height);
    }

    public override void Draw(RenderContext context, Size available)
    {
        List<Line> lines = Lines(context, available);
        foreach (Line line in lines)
        {
            int count = line.End - line.First;
            float free = Math.Max(0, available.Width - line.Width);
            (float x, float gap) = Alignment switch
            {
                InlinedAlignment.Center => (free / 2, HorizontalSpacing),
                InlinedAlignment.Right => (free, HorizontalSpacing),
                InlinedAlignment.Justify when count > 1 => (0, HorizontalSpacing + (free / (count - 1))),
                InlinedAlignment.SpaceAround => (free / count / 2, HorizontalSpacing + (free / count)),
                _ => (0, HorizontalSpacing),
            };

            for (int i = 0; i < count; i++)
            {
                Size size = line.Sizes[i];
                float y = line.Top + Baseline switch
                {
                    InlinedBaseline.Middle => (line.Height - size.Height) / 2,
                    InlinedBaseline.Bottom => line.Height - size.Height,
                    _ => 0,
                };

                context.Canvas.Translate(x, y);
                Items[line.First + i].Draw(context, size);
                context.Canvas.Translate(-x, -y);
                x += size.Width + gap;
            }

            current = line.End;
        }

        if (current >= Items.Count)
        {
            current = 0;
        }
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

    /// <summary>
    /// The lines that fit in <paramref name="available"/>, from the first item not drawn yet. An item is measured
    /// against the whole space and has to fit entirely; the line holding an item that does not ends the page, while
    /// the lines before it, and the line that item would not have joined anyway, stay on this page.
    /// </summary>
    private List<Line> Lines(RenderContext context, Size available)
    {
        List<Line> lines = [];
        float bottom = 0;
        int next = current;
        while (next < Items.Count)
        {
            int first = next;
            float width = 0;
            float height = 0;
            List<Size> sizes = [];
            while (next < Items.Count)
            {
                SpacePlan plan = Items[next].Measure(context, available);
                float right = next == first ? plan.Width : width + HorizontalSpacing + Width(context, next, plan, available.Width);
                if (next > first && right > available.Width + Epsilon)
                {
                    break;
                }

                if (!plan.IsFull)
                {
                    return lines;
                }

                width = right;
                height = Math.Max(height, plan.Height);
                sizes.Add(new Size(plan.Width, plan.Height));
                next++;
            }

            float top = lines.Count == 0 ? 0 : bottom + VerticalSpacing;
            if (top + height > available.Height + Epsilon)
            {
                return lines;
            }

            lines.Add(new Line(first, next, top, width, height, sizes));
            bottom = top + height;
        }

        return lines;
    }

    /// <summary>
    /// The width of an item: as measured when it fits, otherwise as measured without the height limit of this page,
    /// so that an item too tall for the space left still closes the line it would not have joined.
    /// </summary>
    private float Width(RenderContext context, int index, SpacePlan plan, float width)
    {
        if (plan.IsFull)
        {
            return plan.Width;
        }

        SpacePlan natural = Items[index].Measure(context, new Size(width, Size.Max.Height));
        return natural.IsWrap ? plan.Width : natural.Width;
    }

    private sealed record Line(int First, int End, float Top, float Width, float Height, List<Size> Sizes);
}
