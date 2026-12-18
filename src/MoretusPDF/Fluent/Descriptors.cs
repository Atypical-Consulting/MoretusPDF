using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Elements;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Fluent;

/// <summary>Builds a column.</summary>
public sealed class ColumnDescriptor
{
    internal ColumnElement Column { get; } = new();

    /// <summary>Vertical space between items.</summary>
    public void Spacing(float value, Unit unit = Unit.Point) => Column.Spacing = DescriptorChecks.Distance(value, unit);

    /// <summary>Adds an item.</summary>
    public IContainer Item()
    {
        ContainerElement item = new();
        Column.Items.Add(item);
        return item;
    }
}

/// <summary>Builds a row.</summary>
public sealed class RowDescriptor
{
    internal RowElement Row { get; } = new();

    /// <summary>Horizontal space between items.</summary>
    public void Spacing(float value, Unit unit = Unit.Point) => Row.Spacing = DescriptorChecks.Distance(value, unit);

    /// <summary>An item taking a share of the width left by constant items.</summary>
    public IContainer RelativeItem(float size = 1) => Add(RowItemType.Relative, size);

    /// <summary>An item of fixed width.</summary>
    public IContainer ConstantItem(float size, Unit unit = Unit.Point) => Add(RowItemType.Constant, size.ToPoints(unit));

    /// <summary>An item as wide as its content (for example a text's longest line), measured without constraint.</summary>
    public IContainer AutoItem() => Add(RowItemType.Auto, 0);

    private ContainerElement Add(RowItemType type, float size)
    {
        ContainerElement item = new();
        Row.Items.Add(new RowItem(type, size, item));
        return item;
    }
}

/// <summary>Table cell options.</summary>
public static class TableCellExtensions
{
    /// <summary>Makes the cell span several columns.</summary>
    public static ITableCellContainer ColumnSpan(this ITableCellContainer cell, uint value)
    {
        ArgumentNullException.ThrowIfNull(cell);
        ((TableCellElement)cell).ColumnSpan = (int)Math.Clamp(value, 1, int.MaxValue);
        return cell;
    }

    /// <summary>Makes the cell span several rows; it is as tall as those rows together.</summary>
    public static ITableCellContainer RowSpan(this ITableCellContainer cell, uint value)
    {
        ArgumentNullException.ThrowIfNull(cell);
        ((TableCellElement)cell).RowSpan = (int)Math.Clamp(value, 1, int.MaxValue);
        return cell;
    }

    /// <summary>Places the cell in this row (1-based). Without <see cref="Column"/>, it takes the first free column of the row.</summary>
    public static ITableCellContainer Row(this ITableCellContainer cell, uint value)
    {
        ArgumentNullException.ThrowIfNull(cell);
        ((TableCellElement)cell).Row = (int)Math.Min(value, int.MaxValue);
        return cell;
    }

    /// <summary>Places the cell in this column (1-based). Without <see cref="Row"/>, it takes the first free row from the current position.</summary>
    public static ITableCellContainer Column(this ITableCellContainer cell, uint value)
    {
        ArgumentNullException.ThrowIfNull(cell);
        ((TableCellElement)cell).Column = (int)Math.Min(value, int.MaxValue);
        return cell;
    }
}

/// <summary>Builds a table.</summary>
public sealed class TableDescriptor
{
    internal TableElement Table { get; } = new();

    /// <summary>Declares the columns.</summary>
    public void ColumnsDefinition(Action<TableColumnsDefinitionDescriptor> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        handler(new TableColumnsDefinitionDescriptor(Table));
    }

    /// <summary>Header cells, repeated at the top of every page the table spans.</summary>
    public void Header(Action<TableCellDescriptor> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        handler(new TableCellDescriptor(Table.Header.Cells));
    }

    /// <summary>Footer cells, repeated under the table's content on every page the table spans.</summary>
    public void Footer(Action<TableCellDescriptor> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        handler(new TableCellDescriptor(Table.Footer.Cells));
    }

    /// <summary>Stretches the last cell of every column down to the bottom of the space given to the table.</summary>
    public void ExtendLastCellsToTableBottom() => Table.ExtendLastCellsToTableBottom = true;

    /// <summary>Adds the next cell, left to right then top to bottom.</summary>
    public ITableCellContainer Cell()
    {
        TableCellElement cell = new();
        Table.Body.Cells.Add(cell);
        return cell;
    }
}

/// <summary>Declares table columns.</summary>
public sealed class TableColumnsDefinitionDescriptor
{
    private readonly TableElement table;

    internal TableColumnsDefinitionDescriptor(TableElement table) => this.table = table;

    /// <summary>A column taking a share of the width left by constant columns.</summary>
    public void RelativeColumn(float width = 1) => table.Columns.Add((true, width));

    /// <summary>A column of fixed width.</summary>
    public void ConstantColumn(float width, Unit unit = Unit.Point) => table.Columns.Add((false, width.ToPoints(unit)));
}

/// <summary>Adds header or footer cells.</summary>
public sealed class TableCellDescriptor
{
    private readonly List<TableCellElement> cells;

    internal TableCellDescriptor(List<TableCellElement> cells) => this.cells = cells;

    /// <summary>Adds the next cell.</summary>
    public ITableCellContainer Cell()
    {
        TableCellElement cell = new();
        cells.Add(cell);
        return cell;
    }
}

/// <summary>Builds layers.</summary>
public sealed class LayersDescriptor
{
    internal LayersElement Layers { get; } = new();

    /// <summary>A secondary layer, painted over the primary layer's area.</summary>
    public IContainer Layer() => Add(primary: false);

    /// <summary>The layer that gives the element its size. Exactly one is required.</summary>
    public IContainer PrimaryLayer() => Add(primary: true);

    private ContainerElement Add(bool primary)
    {
        if (primary && Layers.Layers.Any(l => l.Primary))
        {
            throw new DocumentComposeException("Layers accept a single PrimaryLayer().");
        }

        ContainerElement layer = new();
        Layers.Layers.Add((layer, primary));
        return layer;
    }
}

/// <summary>Builds a grid: items spanning a number of columns, packed into rows.</summary>
public sealed class GridDescriptor
{
    private readonly List<(int Columns, ContainerElement Item)> items = [];
    private int columnCount = 12;
    private float horizontalSpacing;
    private float verticalSpacing;

    // Share of a row's unused columns placed before its items: 0 left, 0.5 center, 1 right.
    private float alignment;

    /// <summary>Number of columns of the grid (12 by default).</summary>
    public void Columns(int value = 12)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
        columnCount = value;
    }

    /// <summary>Space between items, horizontally and vertically.</summary>
    public void Spacing(float value, Unit unit = Unit.Point)
    {
        HorizontalSpacing(value, unit);
        VerticalSpacing(value, unit);
    }

    /// <summary>Space between the items of a row.</summary>
    public void HorizontalSpacing(float value, Unit unit = Unit.Point) => horizontalSpacing = DescriptorChecks.Distance(value, unit);

    /// <summary>Space between rows.</summary>
    public void VerticalSpacing(float value, Unit unit = Unit.Point) => verticalSpacing = DescriptorChecks.Distance(value, unit);

    /// <summary>Rows that do not use every column start at the left (the default).</summary>
    public void AlignLeft() => alignment = 0;

    /// <summary>Rows that do not use every column are centered.</summary>
    public void AlignCenter() => alignment = 0.5f;

    /// <summary>Rows that do not use every column end at the right.</summary>
    public void AlignRight() => alignment = 1;

    /// <summary>Adds an item spanning <paramref name="columns"/> columns; a row closes when the next item does not fit.</summary>
    public IContainer Item(int columns = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        ContainerElement item = new();
        items.Add((columns, item));
        return item;
    }

    /// <summary>The grid as a column of rows whose relative items are sized by their column span.</summary>
    internal ColumnElement Build()
    {
        ColumnElement column = new() { Spacing = verticalSpacing };
        int next = 0;
        while (next < items.Count)
        {
            RowElement row = new() { Spacing = horizontalSpacing };
            int used = 0;
            int start = next;
            while (next < items.Count)
            {
                int span = Math.Min(items[next].Columns, columnCount);
                if (next > start && used + span > columnCount)
                {
                    break;
                }

                row.Items.Add(new RowItem(RowItemType.Relative, span, items[next].Item));
                used += span;
                next++;
            }

            float before = (columnCount - used) * alignment;
            float after = columnCount - used - before;
            if (before > 0)
            {
                row.Items.Insert(0, new RowItem(RowItemType.Relative, before, new ContainerElement()));
            }

            if (after > 0)
            {
                row.Items.Add(new RowItem(RowItemType.Relative, after, new ContainerElement()));
            }

            column.Items.Add(new ContainerElement { Child = row });
        }

        return column;
    }
}

/// <summary>Argument checks shared by the layout descriptors.</summary>
internal static class DescriptorChecks
{
    /// <summary>A spacing in points: finite and not negative.</summary>
    public static float Distance(float value, Unit unit) => float.IsFinite(value) && value >= 0
        ? value.ToPoints(unit)
        : throw new ArgumentOutOfRangeException(nameof(value), value, "Expected a finite, non-negative distance.");
}

/// <summary>Builds a decoration: content with a block repeated above it and a block repeated below it on every page.</summary>
public sealed class DecorationDescriptor
{
    internal DecorationElement Decoration { get; } = new();

    /// <summary>The block drawn above the content on every page the content spans.</summary>
    public IContainer Before() => Decoration.Before;

    /// <summary>The content, which may span several pages.</summary>
    public IContainer Content() => Decoration.Content;

    /// <summary>The block drawn below the content on every page the content spans.</summary>
    public IContainer After() => Decoration.After;
}

/// <summary>Builds inlined content: items placed left to right and wrapped into lines.</summary>
public sealed class InlinedDescriptor
{
    internal InlinedElement Inlined { get; } = new();

    /// <summary>Space between items, horizontally and vertically.</summary>
    public void Spacing(float value, Unit unit = Unit.Point)
    {
        HorizontalSpacing(value, unit);
        VerticalSpacing(value, unit);
    }

    /// <summary>Space between the items of a line.</summary>
    public void HorizontalSpacing(float value, Unit unit = Unit.Point) => Inlined.HorizontalSpacing = DescriptorChecks.Distance(value, unit);

    /// <summary>Space between lines.</summary>
    public void VerticalSpacing(float value, Unit unit = Unit.Point) => Inlined.VerticalSpacing = DescriptorChecks.Distance(value, unit);

    /// <summary>Lines start at the left (the default).</summary>
    public void AlignLeft() => Inlined.Alignment = InlinedAlignment.Left;

    /// <summary>Lines are centered.</summary>
    public void AlignCenter() => Inlined.Alignment = InlinedAlignment.Center;

    /// <summary>Lines end at the right.</summary>
    public void AlignRight() => Inlined.Alignment = InlinedAlignment.Right;

    /// <summary>The free width of a line goes between its items, none at its ends.</summary>
    public void AlignJustify() => Inlined.Alignment = InlinedAlignment.Justify;

    /// <summary>The free width of a line goes around its items: a full share between two items, half a share at each end.</summary>
    public void AlignSpaceAround() => Inlined.Alignment = InlinedAlignment.SpaceAround;

    /// <summary>Items shorter than their line sit at its top (the default).</summary>
    public void BaselineTop() => Inlined.Baseline = InlinedBaseline.Top;

    /// <summary>Items shorter than their line are centered vertically in it.</summary>
    public void BaselineMiddle() => Inlined.Baseline = InlinedBaseline.Middle;

    /// <summary>Items shorter than their line sit at its bottom.</summary>
    public void BaselineBottom() => Inlined.Baseline = InlinedBaseline.Bottom;

    /// <summary>Adds an item; an item is never split over pages.</summary>
    public IContainer Item()
    {
        ContainerElement item = new();
        Inlined.Items.Add(item);
        return item;
    }
}

/// <summary>Builds a multi-column layout: one content flowing through several columns of the page.</summary>
public sealed class MultiColumnDescriptor
{
    internal MultiColumnElement MultiColumn { get; } = new();

    /// <summary>Number of columns (2 by default).</summary>
    public void Columns(int value = 2)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
        MultiColumn.Columns = value;
    }

    /// <summary>Space between columns.</summary>
    public void Spacing(float value, Unit unit = Unit.Point) => MultiColumn.Spacing = DescriptorChecks.Distance(value, unit);

    /// <summary>The content: it fills the first column, continues in the next one, then on the next page.</summary>
    public IContainer Content() => MultiColumn.Content;

    /// <summary>Drawn in every space between two columns, as tall as the tallest column, for example a vertical line.</summary>
    public IContainer Spacer() => MultiColumn.Spacer;

    /// <summary>When the content ends in these columns, makes them as short as possible so that they end level.</summary>
    public void BalanceHeight(bool enable = true) => MultiColumn.Balance = enable;
}
