using MoretusPDF.Operations;

namespace MoretusPDF.Tests;

/// <summary>PageSelection parsing and the validation of the merge records.</summary>
public sealed class PdfOpsPageSelectionTests
{
    [Theory]
    [InlineData("2-4,7", 10, new[] { 2, 3, 4, 7 })]
    [InlineData(" 5- , 1 ", 7, new[] { 5, 6, 7, 1 })]
    [InlineData("3,1,1", 3, new[] { 3, 1, 1 })]
    [InlineData("2-2", 2, new[] { 2 })]
    [InlineData("4-", 4, new[] { 4 })]
    public void Parse_reads_pages_ranges_and_open_ranges(string text, int pageCount, int[] expected)
    {
        Assert.True(PageSelection.Parse(text).TryResolve(pageCount, out IReadOnlyList<int> pages, out string reason));
        Assert.Equal(expected, pages);
        Assert.Empty(reason);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("1,,2")]
    [InlineData("0")]
    [InlineData("-3")]
    [InlineData("a")]
    [InlineData("1-2-3")]
    [InlineData("+1")]
    [InlineData("5-3")]
    [InlineData("99999999999")]
    public void Parse_rejects_malformed_text(string text) =>
        Assert.Throws<FormatException>(() => PageSelection.Parse(text));

    [Fact]
    public void Parse_rejects_null() => Assert.Throws<ArgumentNullException>(() => PageSelection.Parse(null!));

    [Theory]
    [InlineData("1-4", 3, "Page 4 is outside the document, which has 3 page(s).")]
    [InlineData("5-", 3, "Page 5 is outside the document, which has 3 page(s).")]
    [InlineData("1", 0, "Page 1 is outside the document, which has 0 page(s).")]
    public void A_page_outside_the_document_does_not_resolve(string text, int pageCount, string expected)
    {
        Assert.False(PageSelection.Parse(text).TryResolve(pageCount, out IReadOnlyList<int> pages, out string reason));
        Assert.Empty(pages);
        Assert.Equal(expected, reason);
    }

    [Fact]
    public void Of_keeps_order_and_repeats()
    {
        Assert.True(PageSelection.Of(3, 1, 1).TryResolve(3, out IReadOnlyList<int> pages, out _));
        Assert.Equal([3, 1, 1], pages);
    }

    [Fact]
    public void Of_rejects_no_page_and_pages_below_one()
    {
        Assert.Throws<ArgumentNullException>(() => PageSelection.Of(null!));
        Assert.Throws<ArgumentException>(() => PageSelection.Of());
        Assert.Throws<ArgumentOutOfRangeException>(() => PageSelection.Of(1, 0));
    }

    [Theory]
    [InlineData("1-3,5,8-", "1-3,5,8-")]
    [InlineData(" 2 - 2 , 4 ", "2,4")]
    public void ToString_writes_the_parse_syntax(string text, string expected) =>
        Assert.Equal(expected, PageSelection.Parse(text).ToString());

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void Quarter_turn_rotations_are_accepted(int rotation)
    {
        Assert.Equal(rotation, new MergeDocument([], null, rotation).Rotation);
        Assert.Equal(rotation, (new MergeDocument([]) with { Rotation = rotation }).Rotation);
        Assert.Equal(rotation, new MergeOptions { BaseRotation = rotation }.BaseRotation);
    }

    [Theory]
    [InlineData(-90)]
    [InlineData(45)]
    [InlineData(360)]
    public void Other_rotations_throw(int rotation)
    {
        Assert.Equal("Rotation", Assert.Throws<ArgumentOutOfRangeException>(() => new MergeDocument([], null, rotation)).ParamName);
        Assert.Equal("Rotation", Assert.Throws<ArgumentOutOfRangeException>(() => new MergeDocument([]) with { Rotation = rotation }).ParamName);
        Assert.Equal("BaseRotation", Assert.Throws<ArgumentOutOfRangeException>(() => new MergeOptions { BaseRotation = rotation }).ParamName);
    }

    [Fact]
    public void From_builds_a_group_of_items()
    {
        MergeDocument item = new([1], PageSelection.Of(1));
        MergeGroup group = MergeGroup.From(null, [item], "Name");
        Assert.Equal([item], group.Items);
        Assert.Empty(group.Documents);
        Assert.Equal("Name", group.Name);
        Assert.Throws<ArgumentNullException>(() => MergeGroup.From(null, null!));
    }
}
