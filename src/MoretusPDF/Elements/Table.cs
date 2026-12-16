using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Elements;

internal sealed class TableCellElement : ContainerElement, ITableCellContainer
{
    public int ColumnSpan { get; set; } = 1;

    public int RowSpan { get; set; } = 1;

    /// <summary>1-based row; 0 = placed automatically.</summary>
    public int Row { get; set; }

    /// <summary>1-based column; 0 = placed automatically.</summary>
    public int Column { get; set; }
}

/// <summary>A cell at its final grid position (0-based).</summary>
internal readonly record struct PlacedCell(TableCellElement Cell, int Row, int Column, int RowSpan, int ColumnSpan)
{
    public int EndRow => Row + RowSpan - 1;
}

/// <summary>
/// Table with a header and a footer repeated on every page and a body that flows over pages.
/// A row taller than the space left continues on the next page with its cells kept side by side;
/// a cell spanning several rows is as tall as those rows together.
/// </summary>
internal sealed class TableElement : Element
{
    public List<(bool Relative, float Size)> Columns { get; } = [];

    public TableGrid Header { get; } = new();

    public TableGrid Body { get; } = new();

    public TableGrid Footer { get; } = new();

    public bool ExtendLastCellsToTableBottom { get; set; }

    public override IEnumerable<Element> Children => Header.Cells.Concat(Body.Cells).Concat(Footer.Cells);

    public override SpacePlan Measure(RenderContext context, Size available)
    {
        if (Columns.Count == 0)
        {
            return SpacePlan.Full(0, 0);
        }

        float[]? widths = RowElement.Widths(Columns, 0, available.Width);
        if (widths is null)
        {
            return SpacePlan.Wrap;
        }

        GridPlan header = Header.Plan(context, widths, available.Height);
        GridPlan footer = Footer.Plan(context, widths, available.Height - header.Height);
        float bodyHeight = available.Height - header.Height - footer.Height;
        if (header.Type != SpacePlanType.FullRender || footer.Type != SpacePlanType.FullRender || bodyHeight < -Epsilon)
        {
            return SpacePlan.Wrap;
        }

        GridPlan body = Body.Plan(context, widths, bodyHeight);
        float height = header.Height + body.Height + footer.Height;
        return body.Type switch
        {
            SpacePlanType.Wrap => SpacePlan.Wrap,
            SpacePlanType.PartialRender => SpacePlan.Partial(available.Width, height),
            _ => SpacePlan.Full(available.Width, height),
        };
    }

    public override void Draw(RenderContext context, Size available)
    {
        float[]? widths = Columns.Count == 0 ? null : RowElement.Widths(Columns, 0, available.Width);
        if (widths is null)
        {
            return;
        }

        float header = Header.Draw(context, widths, available.Height, 0, extend: false);
        float footer = Footer.Plan(context, widths, available.Height - header).Height;
        float bodyHeight = Math.Max(0, available.Height - header - footer);
        float body = Body.Draw(context, widths, bodyHeight, header, ExtendLastCellsToTableBottom);
        Footer.Draw(context, widths, footer, header + (ExtendLastCellsToTableBottom ? bodyHeight : body), extend: false);
    }

    public override void Reset()
    {
        Header.Reset();
        Body.Reset();
        Footer.Reset();
        base.Reset();
    }

    public override object? SaveState() => (Header.SaveState(), Body.SaveState(), Footer.SaveState(), SaveChildren());

    public override void RestoreState(object? state)
    {
        ((bool[], int, int) header, (bool[], int, int) body, (bool[], int, int) footer, object? children) =
            (((bool[], int, int), (bool[], int, int), (bool[], int, int), object?))state!;
        Header.RestoreState(header);
        Body.RestoreState(body);
        Footer.RestoreState(footer);
        RestoreChildren(children);
    }
}

/// <summary>Where one section of a table stops on the current page and which cells it draws.</summary>
internal sealed record GridPlan(
    SpacePlanType Type,
    float Height,
    int StartRow,
    int BreakRow,
    List<float> Bottoms,
    List<(int Index, int Top, float Height)> Drawn)
{
    public static GridPlan Wrap(int startRow) => new(SpacePlanType.Wrap, 0, startRow, startRow, [], []);

    /// <summary>Offset of the top of a row from the top of the section on this page.</summary>
    public float RowTop(int row) => row == StartRow ? 0 : Bottoms[row - 1 - StartRow];
}

/// <summary>
/// The cells of one table section on a grid. Pagination state: the first row not finished and which
/// cells are finished; the grid resets itself once every cell is drawn.
/// </summary>
internal sealed class TableGrid
{
    private PlacedCell[]? placed;
    private bool[] done = [];
    private int startRow;
    private int firstPending;

    public List<TableCellElement> Cells { get; } = [];

    /// <summary>Side-effect free layout of the rows that fit in <paramref name="height"/>.</summary>
    public GridPlan Plan(RenderContext context, float[] widths, float height)
    {
        PlacedCell[] cells = Placed(widths.Length);
        List<float> bottoms = [];
        List<(int Index, int Top, float Height)> drawn = [];
        List<(int Index, int Top, float Height, bool Full)> open = [];
        int next = firstPending;
        for (int row = startRow; next < cells.Length || open.Count > 0; row++)
        {
            float top = RowTop(row);
            int startersFrom = drawn.Count;
            bool wraps = false;
            for (; next < cells.Length && cells[next].Row <= row; next++)
            {
                if (done[next])
                {
                    continue;
                }

                SpacePlan plan = cells[next].Cell.Measure(context, new Size(CellWidth(cells[next], widths), Math.Max(0, height - top)));
                wraps |= plan.IsWrap;
                drawn.Add((next, row, plan.Height));
                open.Add((next, row, plan.Height, plan.IsFull));
            }

            if (wraps)
            {
                // A cell that cannot start in this row moves the whole row to the next page.
                drawn.RemoveRange(startersFrom, drawn.Count - startersFrom);
                return Break(row);
            }

            float bottom = top;
            bool finished = true;
            for (int i = open.Count - 1; i >= 0; i--)
            {
                (int index, int cellTop, float cellHeight, bool full) = open[i];
                if (cells[index].EndRow <= row)
                {
                    bottom = Math.Max(bottom, RowTop(cellTop) + cellHeight);
                    finished &= full;
                    open.RemoveAt(i);
                }
            }

            if (!finished)
            {
                return Break(row);
            }

            bottoms.Add(bottom);
        }

        return new GridPlan(SpacePlanType.FullRender, bottoms.Count == 0 ? 0 : bottoms[^1], startRow, -1, bottoms, drawn);

        float RowTop(int row) => row == startRow ? 0 : bottoms[row - 1 - startRow];

        GridPlan Break(int row)
        {
            if (drawn.Count == 0)
            {
                return GridPlan.Wrap(startRow);
            }

            float used = RowTop(row);
            foreach ((int _, int cellTop, float cellHeight) in drawn)
            {
                used = Math.Max(used, RowTop(cellTop) + cellHeight);
            }

            return new GridPlan(SpacePlanType.PartialRender, used, startRow, row, bottoms, drawn);
        }
    }

    /// <summary>Draws what fits at vertical offset <paramref name="y"/> and returns the height used.</summary>
    public float Draw(RenderContext context, float[] widths, float height, float y, bool extend)
    {
        GridPlan plan = Plan(context, widths, height);
        if (plan.Type == SpacePlanType.Wrap)
        {
            return 0;
        }

        PlacedCell[] cells = placed!;
        float[] cellBottoms = new float[plan.Drawn.Count];
        for (int i = 0; i < plan.Drawn.Count; i++)
        {
            PlacedCell cell = cells[plan.Drawn[i].Index];
            int end = Math.Max(cell.EndRow, plan.StartRow);
            bool closed = plan.BreakRow < 0 || end < plan.BreakRow;
            cellBottoms[i] = closed ? plan.Bottoms[end - plan.StartRow] : plan.Height;
        }

        if (extend)
        {
            ExtendLastCells(plan, cellBottoms, widths.Length, height);
        }

        for (int i = 0; i < plan.Drawn.Count; i++)
        {
            (int index, int top, float _) = plan.Drawn[i];
            PlacedCell cell = cells[index];
            float cellTop = plan.RowTop(top);
            Size size = new(CellWidth(cell, widths), cellBottoms[i] - cellTop);
            bool full = cell.Cell.Measure(context, size).IsFull;
            float x = Sum(widths.AsSpan(0, cell.Column));
            context.Canvas.Translate(x, y + cellTop);
            cell.Cell.Draw(context, size);
            context.Canvas.Translate(-x, -(y + cellTop));
            done[index] = full;
        }

        if (plan.BreakRow < 0)
        {
            Array.Clear(done);
            startRow = 0;
            firstPending = 0;
        }
        else
        {
            startRow = plan.BreakRow;
            while (firstPending < done.Length && done[firstPending])
            {
                firstPending++;
            }
        }

        return plan.Height;
    }

    private static float CellWidth(PlacedCell cell, float[] widths) =>
        Sum(widths.AsSpan(Math.Min(cell.Column, widths.Length), Math.Clamp(widths.Length - cell.Column, 0, cell.ColumnSpan)));

    /// <summary>Sum in order with a double accumulator, exactly as <see cref="Enumerable.Sum(IEnumerable{float})"/>, without an iterator.</summary>
    private static float Sum(ReadOnlySpan<float> values)
    {
        double sum = 0;
        foreach (float value in values)
        {
            sum += value;
        }

        return (float)sum;
    }

    /// <summary>The lowest drawn cell of every column is stretched to the bottom of the section.</summary>
    private void ExtendLastCells(GridPlan plan, float[] cellBottoms, int columns, float height)
    {
        int[] last = new int[columns];
        Array.Fill(last, -1);
        for (int i = 0; i < plan.Drawn.Count; i++)
        {
            PlacedCell cell = placed![plan.Drawn[i].Index];
            for (int column = cell.Column; column < cell.Column + cell.ColumnSpan; column++)
            {
                if (last[column] < 0 || cellBottoms[i] >= cellBottoms[last[column]])
                {
                    last[column] = i;
                }
            }
        }

        foreach (int i in last.Where(i => i >= 0))
        {
            cellBottoms[i] = Math.Max(cellBottoms[i], height);
        }
    }

    private PlacedCell[] Placed(int columns)
    {
        if (placed is null)
        {
            placed = Place(Cells, columns);
            done = new bool[placed.Length];
        }

        return placed;
    }

    /// <summary>
    /// Cells with an explicit row and column keep it; the others flow left to right, top to bottom,
    /// from the position after the previous flowing cell, skipping occupied slots.
    /// </summary>
    private static PlacedCell[] Place(List<TableCellElement> cells, int columns)
    {
        List<bool[]> occupied = [];
        PlacedCell?[] result = new PlacedCell?[cells.Count];
        for (int i = 0; i < cells.Count; i++)
        {
            TableCellElement cell = cells[i];
            if (cell.Row > 0 && cell.Column > 0)
            {
                result[i] = Occupy(new PlacedCell(cell, cell.Row - 1, cell.Column - 1, Math.Max(1, cell.RowSpan), Math.Max(1, cell.ColumnSpan)));
            }
        }

        int cursorRow = 0;
        int cursorColumn = 0;
        for (int i = 0; i < cells.Count; i++)
        {
            TableCellElement cell = cells[i];
            if (result[i] is not null)
            {
                continue;
            }

            int columnSpan = Math.Clamp(cell.ColumnSpan, 1, columns);
            int rowSpan = Math.Max(1, cell.RowSpan);
            if (cell.Column > 0 && cell.Column - 1 + Math.Max(1, cell.ColumnSpan) > columns)
            {
                // No row can hold it: moving down would retry the same column forever.
                throw new DocumentComposeException($"The table cell at column {cell.Column} spans {cell.ColumnSpan} column(s) but the table has {columns}.");
            }

            (int row, int column) = cell.Row > 0 ? (cell.Row - 1, 0) : (cursorRow, cursorColumn);
            while (true)
            {
                if (cell.Column > 0)
                {
                    if (column > cell.Column - 1)
                    {
                        (row, column) = (row + 1, 0);
                    }

                    column = cell.Column - 1;
                }

                if (column + columnSpan > columns)
                {
                    if (cell.Row > 0)
                    {
                        throw new DocumentComposeException($"Table row {cell.Row} has no free position for a cell spanning {columnSpan} column(s).");
                    }

                    (row, column) = (row + 1, 0);
                    continue;
                }

                if (IsFree(row, column, rowSpan, columnSpan))
                {
                    break;
                }

                column++;
            }

            result[i] = Occupy(new PlacedCell(cell, row, column, rowSpan, columnSpan));
            if (cell.Row == 0 && cell.Column == 0)
            {
                (cursorRow, cursorColumn) = (row, column + columnSpan);
            }
        }

        return [.. result.Select(c => c!.Value).OrderBy(c => c.Row).ThenBy(c => c.Column)];

        bool IsFree(int row, int column, int rowSpan, int columnSpan)
        {
            for (int r = row; r < Math.Min(row + rowSpan, occupied.Count); r++)
            {
                for (int c = column; c < column + columnSpan; c++)
                {
                    if (occupied[r][c])
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        PlacedCell Occupy(PlacedCell cell)
        {
            if (cell.Column + cell.ColumnSpan > columns)
            {
                throw new DocumentComposeException($"The table cell at row {cell.Row + 1}, column {cell.Column + 1} spans {cell.ColumnSpan} column(s) but the table has {columns}.");
            }

            while (occupied.Count < cell.Row + cell.RowSpan)
            {
                occupied.Add(new bool[columns]);
            }

            for (int r = cell.Row; r < cell.Row + cell.RowSpan; r++)
            {
                for (int c = cell.Column; c < cell.Column + cell.ColumnSpan; c++)
                {
                    occupied[r][c] = true;
                }
            }

            return cell;
        }
    }

    /// <summary>Back to the first row with no cell drawn, for a new layout pass.</summary>
    public void Reset()
    {
        Array.Clear(done);
        startRow = 0;
        firstPending = 0;
    }

    /// <summary>A snapshot of the cursors, for <see cref="Element.SaveState"/>.</summary>
    public (bool[] Done, int StartRow, int FirstPending) SaveState() => (done.ToArray(), startRow, firstPending);

    /// <summary>Puts back the cursors taken by <see cref="SaveState"/>.</summary>
    public void RestoreState((bool[] Done, int StartRow, int FirstPending) state)
    {
        // The placement is computed once, so a snapshot taken before it has no flags: no cell was drawn yet.
        if (state.Done.Length == done.Length)
        {
            state.Done.CopyTo(done, 0);
        }
        else
        {
            Array.Clear(done);
        }

        startRow = state.StartRow;
        firstPending = state.FirstPending;
    }
}
