using MoretusPDF.Rendering;

namespace MoretusPDF.Elements;

/// <summary>
/// Flows one content through several columns of the same page, like newspaper columns: the content fills the first
/// column, continues in the next, then on the next page. A column is a page-like area, so a page break in the content
/// ends the column. To find where each column starts, the content is advanced on a scratch canvas and its pagination
/// state is rolled back through <see cref="Element.SaveState"/>.
/// </summary>
internal sealed class MultiColumnElement : Element
{
    private const int BalanceSteps = 16;

    public ContainerElement Content { get; } = new();

    public ContainerElement Spacer { get; } = new();

    public int Columns { get; set; } = 2;

    public float Spacing { get; set; }

    public bool Balance { get; set; }

    public override IEnumerable<Element> Children => [Content, Spacer];

    public override SpacePlan Measure(RenderContext context, Size available)
    {
        float width = ColumnWidth(available.Width);
        float height = ColumnHeight(context, width, available.Height);
        List<SpacePlan> columns = Simulate(context, width, height);
        if (columns.Count == 0)
        {
            return SpacePlan.Wrap;
        }

        float tallest = columns.Max(plan => plan.Height);
        return columns[^1].IsFull ? SpacePlan.Full(available.Width, tallest) : SpacePlan.Partial(available.Width, tallest);
    }

    public override void Draw(RenderContext context, Size available)
    {
        float width = ColumnWidth(available.Width);
        float height = ColumnHeight(context, width, available.Height);
        List<SpacePlan> columns = Fill(context, width, height, offset: true);
        if (columns.Count == 0)
        {
            return;
        }

        // Every gap gets the spacer, also next to a column the content did not reach on its last page.
        Size gap = new(Spacing, columns.Max(plan => plan.Height));
        for (int i = 1; i < Columns && !Spacer.Measure(context, gap).IsWrap; i++)
        {
            float x = (i * (width + Spacing)) - Spacing;
            context.Canvas.Translate(x, 0);
            Spacer.Draw(context, gap);
            context.Canvas.Translate(-x, 0);
        }
    }

    private float ColumnWidth(float width) => Math.Max(0, (width - ((Columns - 1) * Spacing)) / Columns);

    /// <summary>
    /// The height of the columns: all the space, or with <see cref="Balance"/> and content that ends in these columns,
    /// the smallest height at which it still does, so the columns end level.
    /// </summary>
    private float ColumnHeight(RenderContext context, float width, float height)
    {
        if (!Balance || !Fits(context, width, height))
        {
            return height;
        }

        float low = 0;
        float high = height;
        for (int step = 0; step < BalanceSteps && high - low > Epsilon; step++)
        {
            float middle = (low + high) / 2;
            if (Fits(context, width, middle))
            {
                high = middle;
            }
            else
            {
                low = middle;
            }
        }

        return high;
    }

    private bool Fits(RenderContext context, float width, float height)
    {
        List<SpacePlan> columns = Simulate(context, width, height);
        return columns.Count > 0 && columns[^1].IsFull;
    }

    /// <summary>
    /// Lays the content out in the columns on a scratch canvas, which is then dropped with its links, and puts the
    /// content's pagination state back: measuring has no side effect.
    /// </summary>
    private List<SpacePlan> Simulate(RenderContext context, float width, float height)
    {
        object? state = Content.SaveState();
        Canvas canvas = context.Canvas;
        SectionRegistry sections = context.Sections;
        context.Canvas = new Canvas(context.Resources, height);
        context.Sections = new SectionRegistry();
        try
        {
            return Fill(context, width, height, offset: false);
        }
        finally
        {
            context.Canvas = canvas;
            context.Sections = sections;
            Content.RestoreState(state);
        }
    }

    /// <summary>
    /// Draws the content column after column, each <paramref name="width"/> wide and at most <paramref name="height"/>
    /// tall, until it is finished or the columns are full; returns the plan of each column drawn.
    /// </summary>
    private List<SpacePlan> Fill(RenderContext context, float width, float height, bool offset)
    {
        List<SpacePlan> columns = [];
        for (int i = 0; i < Columns; i++)
        {
            SpacePlan plan = Content.Measure(context, new Size(width, height));
            if (plan.IsWrap)
            {
                break;
            }

            columns.Add(plan);
            float x = offset ? i * (width + Spacing) : 0;
            context.Canvas.Translate(x, 0);
            Content.Draw(context, new Size(width, plan.Height));
            context.Canvas.Translate(-x, 0);
            if (plan.IsFull)
            {
                break;
            }
        }

        return columns;
    }
}
