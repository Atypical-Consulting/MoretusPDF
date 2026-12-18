using MoretusPDF.Demo.Documents.Pages;

namespace MoretusPDF.Demo.Tests.Pages;

public sealed class PageListTests
{
    private static int[] Order(PageList list) => [.. list.Pages.Select(page => page.SourcePage)];

    [Fact]
    public void Starts_in_source_order_untouched_and_unselected()
    {
        PageList list = new(4);

        Assert.Equal([1, 2, 3, 4], Order(list));
        Assert.All(list.Pages, page => Assert.Equal(0, page.Rotation));
        Assert.Empty(list.Selection);
    }

    [Fact]
    public void Rejects_a_negative_page_count()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PageList(-1));
    }

    [Fact]
    public void Click_selects_one_page_and_replaces_the_previous_selection()
    {
        PageList list = new(5);
        list.Select(2);
        list.Select(4);

        Assert.Equal([4], list.Selection);
        Assert.False(list.IsSelected(2));
        list.Select(99);
        Assert.Equal([4], list.Selection);
    }

    [Fact]
    public void Toggle_adds_then_removes_a_page()
    {
        PageList list = new(5);
        list.Select(1);
        list.Toggle(3);
        Assert.Equal([1, 3], list.Selection);

        list.Toggle(1);
        list.Toggle(99);
        Assert.Equal([3], list.Selection);
    }

    [Fact]
    public void Shift_click_selects_the_range_from_the_anchor_in_either_direction()
    {
        PageList list = new(6);
        list.Select(2);
        list.SelectRange(4);
        Assert.Equal([2, 3, 4], list.Selection);

        list.SelectRange(1);
        Assert.Equal([1, 2], list.Selection);
    }

    [Fact]
    public void Shift_click_without_an_anchor_selects_just_that_page()
    {
        PageList list = new(4);
        list.SelectRange(3);
        list.SelectRange(99);

        Assert.Equal([3], list.Selection);
    }

    [Fact]
    public void Select_all_and_clear()
    {
        PageList list = new(3);
        list.SelectAll();
        Assert.Equal([1, 2, 3], list.Selection);

        list.ClearSelection();
        Assert.Empty(list.Selection);
    }

    [Fact]
    public void Rotation_accumulates_and_wraps_in_both_directions()
    {
        PageList list = new(3);
        list.Rotate([2], 90);
        list.Rotate([2], 90);
        list.Rotate([2], 180);
        Assert.Equal(0, list.Pages[1].Rotation);

        Assert.True(list.Rotate([1, 3], -90));
        Assert.Equal([270, 0, 270], list.Pages.Select(page => page.Rotation));
        Assert.False(list.Rotate([1], 360));
        Assert.Equal(270, list.Pages[0].Rotation);
    }

    [Fact]
    public void Rotation_follows_the_page_when_it_moves()
    {
        PageList list = new(3);
        list.Rotate([3], 90);
        list.MoveBy([3], -1);

        Assert.Equal([1, 3, 2], Order(list));
        Assert.Equal(90, list.Pages[1].Rotation);
    }

    [Fact]
    public void Rotation_must_be_a_quarter_turn()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PageList(2).Rotate([1], 45));
    }

    [Fact]
    public void Delete_removes_pages_and_drops_them_from_the_selection()
    {
        PageList list = new(5);
        list.Select(2);
        list.Toggle(4);

        Assert.True(list.Delete([2, 5]));
        Assert.Equal([1, 3, 4], Order(list));
        Assert.Equal([4], list.Selection);
        Assert.Equal(-1, list.IndexOf(2));
        Assert.False(list.Delete([2]));
        Assert.Equal(3, list.Count);
    }

    [Fact]
    public void Deleting_the_anchor_means_shift_click_starts_afresh()
    {
        PageList list = new(4);
        list.Select(2);
        list.Delete([2]);
        list.SelectRange(4);

        Assert.Equal([4], list.Selection);
    }

    [Theory]
    [InlineData(new[] { 2 }, -1, new[] { 2, 1, 3, 4 })]
    [InlineData(new[] { 2 }, 1, new[] { 1, 3, 2, 4 })]
    [InlineData(new[] { 1 }, -1, new[] { 1, 2, 3, 4 })]
    [InlineData(new[] { 4 }, 1, new[] { 1, 2, 3, 4 })]
    [InlineData(new[] { 2, 3 }, -1, new[] { 2, 3, 1, 4 })]
    [InlineData(new[] { 2, 3 }, 1, new[] { 1, 4, 2, 3 })]
    [InlineData(new[] { 1, 3 }, -1, new[] { 1, 3, 2, 4 })]
    [InlineData(new[] { 1, 2 }, -1, new[] { 1, 2, 3, 4 })]
    public void MoveBy_moves_a_block_one_place_and_stops_at_the_edges(int[] pages, int offset, int[] expected)
    {
        PageList list = new(4);

        bool changed = list.MoveBy(pages, offset);

        Assert.Equal(expected, Order(list));
        Assert.Equal(!expected.SequenceEqual([1, 2, 3, 4]), changed);
    }

    [Fact]
    public void MoveBy_moves_one_place_only()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PageList(3).MoveBy([1], 2));
    }

    [Theory]
    [InlineData(new[] { 1 }, 3, new[] { 2, 3, 1, 4 })]
    [InlineData(new[] { 4 }, 2, new[] { 1, 4, 2, 3 })]
    [InlineData(new[] { 2 }, 1, new[] { 2, 1, 3, 4 })]
    [InlineData(new[] { 3 }, 4, new[] { 1, 2, 4, 3 })]
    [InlineData(new[] { 1, 2 }, 4, new[] { 3, 4, 1, 2 })]
    [InlineData(new[] { 3, 4 }, 1, new[] { 3, 4, 1, 2 })]
    public void MoveTo_lands_where_the_drag_was_released(int[] pages, int target, int[] expected)
    {
        PageList list = new(4);

        Assert.True(list.MoveTo(pages, target));
        Assert.Equal(expected, Order(list));
    }

    [Fact]
    public void MoveTo_ignores_a_drop_on_a_dragged_page_on_nothing_or_that_changes_nothing()
    {
        PageList list = new(4);

        Assert.False(list.MoveTo([2], 2));
        Assert.False(list.MoveTo([2], 99));
        Assert.False(list.MoveTo([99], 1));
        Assert.Equal([1, 2, 3, 4], Order(list));
    }

    [Fact]
    public void Append_adds_untouched_pages_after_every_source_page_and_keeps_the_arrangement()
    {
        PageList list = new(3);
        list.MoveTo([3], 1);
        list.Rotate([1], 90);
        list.Delete([2]);
        list.Select(3);

        list.Append(2);

        Assert.Equal([3, 1, 4, 5], Order(list));
        Assert.Equal(5, list.SourceCount);
        Assert.Equal(90, list.Pages[1].Rotation);
        Assert.Equal([3], list.Selection);
        Assert.Throws<ArgumentOutOfRangeException>(() => list.Append(-1));
    }
}
