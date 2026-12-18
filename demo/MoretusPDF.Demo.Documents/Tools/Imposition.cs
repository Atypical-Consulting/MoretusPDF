namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>Which way the pages of an N-up sheet read.</summary>
public enum ReadingOrder
{
    /// <summary>Left to right, then the next row down.</summary>
    RowFirst,

    /// <summary>Top to bottom, then the next column to the right.</summary>
    ColumnFirst,
}

/// <summary>
/// The page arithmetic of the layout tool, apart from any drawing: which source page goes in which slot. A slot
/// holds a 1-based page number, or <see cref="Blank"/> for an empty one.
/// </summary>
public static class Imposition
{
    /// <summary>The slot value of a blank cell: no page is drawn there.</summary>
    public const int Blank = 0;

    /// <summary>The numbers of pages per sheet the N-up mode offers.</summary>
    public static IReadOnlyList<int> PagesPerSheetChoices { get; } = [2, 4, 6, 9];

    /// <summary>
    /// The grid of an N-up sheet: 2 is two columns, 4 is 2 x 2, 6 is 3 columns by 2 rows and 9 is 3 x 3.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pagesPerSheet"/> is not one of <see cref="PagesPerSheetChoices"/>.</exception>
    public static (int Columns, int Rows) Grid(int pagesPerSheet) => pagesPerSheet switch
    {
        2 => (2, 1),
        4 => (2, 2),
        6 => (3, 2),
        9 => (3, 3),
        _ => throw new ArgumentOutOfRangeException(nameof(pagesPerSheet), pagesPerSheet, "Pages per sheet must be 2, 4, 6 or 9."),
    };

    /// <summary>
    /// True when the sheet of this grid is turned to landscape, so that its cells stay close to a page's shape: 2-up
    /// and 6-up are wider than high, 4-up and 9-up are square grids on a portrait sheet.
    /// </summary>
    public static bool IsLandscape(int pagesPerSheet) => Grid(pagesPerSheet).Columns > Grid(pagesPerSheet).Rows;

    /// <summary>
    /// The sheets of an N-up layout: one array per sheet holding the page number of each cell, row by row (the cell
    /// at row r and column c is at index <c>r * columns + c</c>). Missing pages on the last sheet are
    /// <see cref="Blank"/>. There are ceil(pageCount / pagesPerSheet) sheets.
    /// </summary>
    public static IReadOnlyList<int[]> NUp(int pageCount, int pagesPerSheet, ReadingOrder order)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageCount);
        (int columns, int rows) = Grid(pagesPerSheet);
        int sheets = (pageCount + pagesPerSheet - 1) / pagesPerSheet;
        List<int[]> result = [];
        for (int sheet = 0; sheet < sheets; sheet++)
        {
            int[] cells = new int[pagesPerSheet];
            for (int position = 0; position < pagesPerSheet; position++)
            {
                int row = position / columns;
                int column = position % columns;
                int reading = order == ReadingOrder.RowFirst ? (row * columns) + column : (column * rows) + row;
                int page = (sheet * pagesPerSheet) + reading + 1;
                cells[position] = page <= pageCount ? page : Blank;
            }

            result.Add(cells);
        }

        return result;
    }

    /// <summary>
    /// The slots of a saddle-stitch booklet, side by side as they print: the pages are padded with blanks to a
    /// multiple of 4 (P), and the sheet s (from 0) prints P-2s, 2s+1 on its front and 2s+2, P-2s-1 on its back,
    /// each side holding its left slot then its right one. Printed double-sided (flip on the short edge) and folded
    /// in the middle, the pages then read in order. Every two slots are one side, so the result has P slots and P/2
    /// sides; a number above <paramref name="pageCount"/> is <see cref="Blank"/>.
    /// </summary>
    public static IReadOnlyList<int> Booklet(int pageCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageCount);
        int padded = (pageCount + 3) / 4 * 4;
        List<int> slots = [];
        for (int sheet = 0; sheet < padded / 4; sheet++)
        {
            foreach (int page in (ReadOnlySpan<int>)[padded - (2 * sheet), (2 * sheet) + 1, (2 * sheet) + 2, padded - (2 * sheet) - 1])
            {
                slots.Add(page <= pageCount ? page : Blank);
            }
        }

        return slots;
    }
}
