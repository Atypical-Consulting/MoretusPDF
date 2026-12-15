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
    public IContainer RelativeItem(float size = 1) => Add(relative: true, size);

    /// <summary>An item of fixed width.</summary>
    public IContainer ConstantItem(float size, Unit unit = Unit.Point) => Add(relative: false, size.ToPoints(unit));

    private ContainerElement Add(bool relative, float size)
    {
        ContainerElement item = new();
        Row.Items.Add(new RowItem(relative, size, item));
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
        ((TableCellElement)cell).ColumnSpan = (int)Math.Max(1, value);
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
        handler(new TableCellDescriptor(Table.HeaderCells));
    }

    /// <summary>Adds the next cell, left to right then top to bottom.</summary>
    public ITableCellContainer Cell()
    {
        TableCellElement cell = new();
        Table.Cells.Add(cell);
        return cell;
    }
}

/// <summary>Declares table columns.</summary>
public sealed class TableColumnsDefinitionDescriptor
{
    private readonly TableElement table;

    internal TableColumnsDefinitionDescriptor(TableElement table) => this.table = table;

    /// <summary>A column taking a share of the width left by constant columns.</summary>
    public void RelativeColumn(float size = 1) => table.Columns.Add((true, size));

    /// <summary>A column of fixed width.</summary>
    public void ConstantColumn(float size, Unit unit = Unit.Point) => table.Columns.Add((false, size.ToPoints(unit)));
}

/// <summary>Adds header cells.</summary>
public sealed class TableCellDescriptor
{
    private readonly List<TableCellElement> cells;

    internal TableCellDescriptor(List<TableCellElement> cells) => this.cells = cells;

    /// <summary>Adds the next header cell.</summary>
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
