using System.Globalization;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>
/// The grid of labels on an A4 sheet: every distance is in millimetres, measured from the top-left corner of the paper.
/// Labels are numbered from 1 along the rows, left to right, top to bottom.
/// </summary>
/// <param name="Id">A short stable name, used in the page and in the C# sketch.</param>
/// <param name="Name">What the user sees.</param>
/// <param name="Columns">Labels across.</param>
/// <param name="Rows">Labels down.</param>
/// <param name="LabelWidth">The width of one label.</param>
/// <param name="LabelHeight">The height of one label.</param>
/// <param name="MarginLeft">From the left edge of the paper to the first label.</param>
/// <param name="MarginTop">From the top edge of the paper to the first label.</param>
/// <param name="GapX">The space between two columns.</param>
/// <param name="GapY">The space between two rows.</param>
public sealed record LabelTemplate(
    string Id,
    string Name,
    int Columns,
    int Rows,
    float LabelWidth,
    float LabelHeight,
    float MarginLeft,
    float MarginTop,
    float GapX,
    float GapY)
{
    /// <summary>The paper is A4: 210 mm wide.</summary>
    public const float PageWidth = 210;

    /// <summary>The paper is A4: 297 mm high.</summary>
    public const float PageHeight = 297;

    /// <summary>The labels on one sheet.</summary>
    public int PerSheet => Columns * Rows;

    /// <summary>Where label <paramref name="slot"/> (0 for the first of a sheet) sits.</summary>
    public LabelSlot Slot(int slot)
    {
        if (slot < 0 || slot >= PerSheet)
        {
            throw new ArgumentOutOfRangeException(nameof(slot), "There is no such label on the sheet.");
        }

        int column = slot % Columns;
        int row = slot / Columns;
        return new LabelSlot(
            MarginLeft + (column * (LabelWidth + GapX)),
            MarginTop + (row * (LabelHeight + GapY)),
            LabelWidth,
            LabelHeight);
    }

    /// <summary>The message to show when the grid cannot be printed, or null when it can.</summary>
    public string? Problem()
    {
        if (Columns < 1 || Rows < 1 || Columns > 12 || Rows > 40)
        {
            return "Use 1 to 12 columns and 1 to 40 rows.";
        }

        if (LabelWidth < 5 || LabelHeight < 5)
        {
            return "A label is at least 5 mm wide and 5 mm high.";
        }

        if (MarginLeft < 0 || MarginTop < 0 || GapX < 0 || GapY < 0)
        {
            return "Margins and gaps cannot be negative.";
        }

        float right = MarginLeft + (Columns * LabelWidth) + ((Columns - 1) * GapX);
        float bottom = MarginTop + (Rows * LabelHeight) + ((Rows - 1) * GapY);
        return right > PageWidth + 0.01f || bottom > PageHeight + 0.01f
            ? string.Create(CultureInfo.InvariantCulture, $"The grid is {right:0.#} mm wide and {bottom:0.#} mm high from the corner: an A4 sheet is {PageWidth:0} by {PageHeight:0} mm.")
            : null;
    }
}

/// <summary>A label's rectangle on the sheet, in millimetres from the top-left corner of the paper.</summary>
/// <param name="X">The left edge.</param>
/// <param name="Y">The top edge.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
public readonly record struct LabelSlot(float X, float Y, float Width, float Height)
{
    /// <summary>The right edge.</summary>
    public float Right => X + Width;

    /// <summary>The bottom edge.</summary>
    public float Bottom => Y + Height;
}

/// <summary>The common A4 label sheets, as data. The geometry follows the usual stock of that size, so check a sheet's own datasheet before a big print run.</summary>
public static class LabelTemplates
{
    /// <summary>The id of the template the page lets the user edit.</summary>
    public const string CustomId = "custom";

    /// <summary>The ready-made templates, in the order they are offered.</summary>
    public static IReadOnlyList<LabelTemplate> All { get; } =
    [
        new("3x7", "3 x 7, 63.5 x 38.1 mm (address)", 3, 7, 63.5f, 38.1f, 7.2f, 15.15f, 2.5f, 0),
        new("3x8", "3 x 8, 63.5 x 33.9 mm", 3, 8, 63.5f, 33.9f, 7.2f, 12.9f, 2.5f, 0),
        new("2x7", "2 x 7, 99.1 x 38.1 mm (large address)", 2, 7, 99.1f, 38.1f, 4.65f, 15.15f, 2.5f, 0),
        new("4x10", "4 x 10, 48.5 x 25.4 mm (small)", 4, 10, 48.5f, 25.4f, 8, 21.5f, 0, 0),
    ];

    /// <summary>The starting point of the custom grid: the first template, which the user then changes.</summary>
    public static LabelTemplate Custom { get; } = All[0] with { Id = CustomId, Name = "Custom grid" };

    /// <summary>The template called <paramref name="id"/>, or null.</summary>
    public static LabelTemplate? Find(string? id) => All.FirstOrDefault(template => string.Equals(template.Id, id, StringComparison.Ordinal));
}
