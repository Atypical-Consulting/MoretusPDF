using MoretusPDF.Infrastructure;

namespace MoretusPDF.Elements;

internal sealed class TableCellElement : ContainerElement, ITableCellContainer
{
    public int ColumnSpan { get; set; } = 1;
}

/// <summary>
/// Table laid out row by row. The header is drawn again on every page; a row taller than the
/// space left continues on the next page with its cells kept side by side.
/// </summary>
internal sealed class TableElement : Element
{
    private List<List<(TableCellElement Cell, int Column)>>? rows;
    private List<List<(TableCellElement Cell, int Column)>>? headerRows;
    private int currentRow;
    private bool[] done = [];

    public List<(bool Relative, float Size)> Columns { get; } = [];

    public List<TableCellElement> HeaderCells { get; } = [];

    public List<TableCellElement> Cells { get; } = [];

    public override IEnumerable<Element> Children => HeaderCells.Concat(Cells);

    public override SpacePlan Measure(RenderContext context, Size available)
    {
        float[]? widths = RowElement.Widths(Columns, 0, available.Width);
        if (widths is null || Columns.Count == 0)
        {
            return widths is null ? SpacePlan.Wrap : SpacePlan.Full(0, 0);
        }

        EnsureRows();
        float height = 0;
        foreach (List<(TableCellElement Cell, int Column)> header in headerRows!)
        {
            SpacePlan plan = MeasureRow(context, header, widths, available.Height - height, []);
            if (!plan.IsFull)
            {
                return SpacePlan.Wrap;
            }

            height += plan.Height;
        }

        for (int r = currentRow; r < rows!.Count; r++)
        {
            SpacePlan plan = MeasureRow(context, rows[r], widths, available.Height - height, r == currentRow ? done : []);
            if (plan.IsWrap)
            {
                return r == currentRow ? SpacePlan.Wrap : SpacePlan.Partial(available.Width, height);
            }

            height += plan.Height;
            if (!plan.IsFull)
            {
                return SpacePlan.Partial(available.Width, height);
            }
        }

        return SpacePlan.Full(available.Width, height);
    }

    public override void Draw(RenderContext context, Size available)
    {
        float[] widths = RowElement.Widths(Columns, 0, available.Width) ?? [];
        if (widths.Length == 0)
        {
            return;
        }

        EnsureRows();
        float y = 0;
        foreach (List<(TableCellElement Cell, int Column)> header in headerRows!)
        {
            float height = MeasureRow(context, header, widths, available.Height - y, []).Height;
            DrawRow(context, header, widths, y, height, new bool[header.Count]);
            y += height;
        }

        while (currentRow < rows!.Count)
        {
            List<(TableCellElement Cell, int Column)> row = rows[currentRow];
            if (done.Length != row.Count)
            {
                done = new bool[row.Count];
            }

            SpacePlan plan = MeasureRow(context, row, widths, available.Height - y, done);
            if (plan.IsWrap)
            {
                return;
            }

            DrawRow(context, row, widths, y, plan.Height, done);
            y += plan.Height;
            if (!done.All(d => d))
            {
                return;
            }

            done = [];
            currentRow++;
        }

        currentRow = 0;
    }

    private static SpacePlan MeasureRow(RenderContext context, List<(TableCellElement Cell, int Column)> row, float[] widths, float available, bool[] done)
    {
        float height = 0;
        bool partial = false;
        for (int i = 0; i < row.Count; i++)
        {
            if (i < done.Length && done[i])
            {
                continue;
            }

            SpacePlan plan = row[i].Cell.Measure(context, new Size(CellWidth(row[i], widths), Math.Max(0, available)));
            if (plan.IsWrap)
            {
                return SpacePlan.Wrap;
            }

            height = Math.Max(height, plan.Height);
            partial |= !plan.IsFull;
        }

        return partial ? SpacePlan.Partial(0, height) : SpacePlan.Full(0, height);
    }

    private static void DrawRow(RenderContext context, List<(TableCellElement Cell, int Column)> row, float[] widths, float y, float height, bool[] done)
    {
        for (int i = 0; i < row.Count; i++)
        {
            if (done[i])
            {
                continue;
            }

            (TableCellElement cell, int column) = row[i];
            Size size = new(CellWidth(row[i], widths), height);
            bool full = cell.Measure(context, size).IsFull;
            float x = widths.Take(column).Sum();
            context.Canvas.Translate(x, y);
            cell.Draw(context, size);
            context.Canvas.Translate(-x, -y);
            done[i] = full;
        }
    }

    private static float CellWidth((TableCellElement Cell, int Column) placed, float[] widths) =>
        widths.Skip(placed.Column).Take(placed.Cell.ColumnSpan).Sum();

    private void EnsureRows()
    {
        headerRows ??= Place(HeaderCells);
        rows ??= Place(Cells);
    }

    // ponytail: cells flow left to right with ColumnSpan; RowSpan and explicit Row()/Column() are not implemented.
    private List<List<(TableCellElement Cell, int Column)>> Place(List<TableCellElement> cells)
    {
        List<List<(TableCellElement Cell, int Column)>> result = [];
        List<(TableCellElement Cell, int Column)> row = [];
        int column = 0;
        foreach (TableCellElement cell in cells)
        {
            int span = Math.Clamp(cell.ColumnSpan, 1, Columns.Count);
            if (column + span > Columns.Count)
            {
                result.Add(row);
                row = [];
                column = 0;
            }

            cell.ColumnSpan = span;
            row.Add((cell, column));
            column += span;
        }

        if (row.Count > 0)
        {
            result.Add(row);
        }

        return result;
    }
}
