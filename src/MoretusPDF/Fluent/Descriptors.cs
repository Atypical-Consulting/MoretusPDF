using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Elements;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Fluent;

/// <summary>Builds a column.</summary>
public sealed class ColumnDescriptor
{
    internal ColumnElement Column { get; } = new();

    /// <summary>Vertical space between items.</summary>
    public void Spacing(float value, Unit unit = Unit.Point) => Column.Spacing = value.ToPoints(unit);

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
    public void Spacing(float value, Unit unit = Unit.Point) => Row.Spacing = value.ToPoints(unit);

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
