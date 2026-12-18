using MoretusPDF.Demo.Documents.Tools;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class ImpositionTests
{
    [Theory]
    [InlineData(4, new[] { 4, 1, 2, 3 })]
    [InlineData(5, new[] { 0, 1, 2, 0, 0, 3, 4, 5 })]
    [InlineData(8, new[] { 8, 1, 2, 7, 6, 3, 4, 5 })]
    [InlineData(12, new[] { 12, 1, 2, 11, 10, 3, 4, 9, 8, 5, 6, 7 })]
    public void Booklet_slots_follow_the_saddle_stitch_order_with_blanks_for_missing_pages(int pages, int[] expected) =>
        Assert.Equal(expected, Imposition.Booklet(pages));

    [Theory]
    [InlineData(1, 4)]
    [InlineData(3, 4)]
    [InlineData(4, 4)]
    [InlineData(5, 8)]
    [InlineData(9, 12)]
    public void Booklet_is_padded_to_a_multiple_of_four(int pages, int slots) => Assert.Equal(slots, Imposition.Booklet(pages).Count);

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(12)]
    public void Booklet_has_every_page_exactly_once_and_consecutive_pages_meet_at_a_fold(int pages)
    {
        IReadOnlyList<int> slots = Imposition.Booklet(pages);

        Assert.Equal(Enumerable.Range(1, pages), slots.Where(slot => slot != Imposition.Blank).Order());
        // Each sheet's front ends with page 2s+1 on its right and its back starts with 2s+2 on its left: the same fold.
        for (int i = 1; i + 1 < slots.Count; i += 4)
        {
            if (slots[i] != Imposition.Blank && slots[i + 1] != Imposition.Blank)
            {
                Assert.Equal(slots[i] + 1, slots[i + 1]);
            }
        }
    }

    [Theory]
    [InlineData(2, 2, 1, true)]
    [InlineData(4, 2, 2, false)]
    [InlineData(6, 3, 2, true)]
    [InlineData(9, 3, 3, false)]
    public void Each_choice_has_its_grid_and_orientation(int perSheet, int columns, int rows, bool landscape)
    {
        Assert.Equal((columns, rows), Imposition.Grid(perSheet));
        Assert.Equal(landscape, Imposition.IsLandscape(perSheet));
        Assert.Equal(perSheet, columns * rows);
    }

    [Fact]
    public void An_unsupported_number_of_pages_per_sheet_is_refused() => Assert.Throws<ArgumentOutOfRangeException>(() => Imposition.Grid(3));

    [Theory]
    [InlineData(1, 4, 1)]
    [InlineData(4, 4, 1)]
    [InlineData(5, 4, 2)]
    [InlineData(10, 6, 2)]
    [InlineData(10, 9, 2)]
    [InlineData(7, 2, 4)]
    public void There_are_ceil_n_over_k_sheets(int pages, int perSheet, int sheets) =>
        Assert.Equal(sheets, Imposition.NUp(pages, perSheet, ReadingOrder.RowFirst).Count);

    [Fact]
    public void Row_first_fills_each_row_before_the_next_and_pads_the_last_sheet_with_blanks()
    {
        IReadOnlyList<int[]> sheets = Imposition.NUp(7, 6, ReadingOrder.RowFirst);

        Assert.Equal([1, 2, 3, 4, 5, 6], sheets[0]);
        Assert.Equal([7, 0, 0, 0, 0, 0], sheets[1]);
    }

    [Fact]
    public void Column_first_fills_each_column_top_to_bottom_before_the_next()
    {
        // 3 columns x 2 rows, read down the columns: the grid shows 1 3 5 / 2 4 6.
        IReadOnlyList<int[]> sheets = Imposition.NUp(8, 6, ReadingOrder.ColumnFirst);

        Assert.Equal([1, 3, 5, 2, 4, 6], sheets[0]);
        Assert.Equal([7, 0, 0, 8, 0, 0], sheets[1]);
    }

    [Fact]
    public void Every_page_is_placed_exactly_once_in_both_orders()
    {
        foreach (ReadingOrder order in Enum.GetValues<ReadingOrder>())
        {
            foreach (int perSheet in Imposition.PagesPerSheetChoices)
            {
                IEnumerable<int> placed = Imposition.NUp(23, perSheet, order).SelectMany(sheet => sheet).Where(page => page != Imposition.Blank);
                Assert.Equal(Enumerable.Range(1, 23), placed.Order());
            }
        }
    }

    [Fact]
    public void An_empty_document_is_refused() => Assert.Throws<ArgumentOutOfRangeException>(() => Imposition.NUp(0, 4, ReadingOrder.RowFirst));
}
