using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;

namespace MoretusPDF.Tests;

/// <summary>Bugs found by the random layout trees of <see cref="LayoutPropertyTests"/>, pinned down.</summary>
public sealed class LayoutRegressionTests
{
    /// <summary>Later lines wider than the first page's: Alignment draws the text at the first page's width.</summary>
    private static readonly string Widening = string.Join('\n', Enumerable.Range(0, 40).Select(i => string.Join(' ', Enumerable.Range(0, 1 + (i % 6)).Select(j => $"w{i}x{j}"))));

    private static void AssertEveryWordOnce(byte[] pdf)
    {
        List<PlacedWord> words = Placed.Words(pdf);
        foreach (string word in Widening.Split(' ', '\n'))
        {
            words.Single(word);
        }

        Assert.Equal(Widening.Split(' ', '\n').Length, words.Count);
    }

    [Fact]
    public void Centred_text_split_over_pages_keeps_every_word_when_its_width_changes()
    {
        byte[] pdf = Placed.Page(content => content.AlignCenter().Text(Widening).FontSize(14));
        Assets.Save("layout-regression-centred-split.pdf", pdf);

        Assert.True(Placed.PageCount(pdf) >= 2);
        AssertEveryWordOnce(pdf);
        Placed.AssertInsideContentArea(pdf);
    }

    [Fact]
    public void Auto_row_item_split_over_pages_keeps_every_word()
    {
        byte[] pdf = Placed.Page(content => content.Row(row =>
        {
            row.AutoItem().Text(Widening).FontSize(10);
            row.RelativeItem();
        }));

        Assert.True(Placed.PageCount(pdf) >= 2);
        AssertEveryWordOnce(pdf);
    }

    [Fact]
    public void EnsureSpace_around_a_page_break_in_a_nested_column_converges()
    {
        byte[] pdf = Placed.Page(content => content.Column(outer =>
        {
            outer.Item().Text("BEFORE");
            outer.Item().Column(inner =>
            {
                inner.Item().EnsureSpace(120).PageBreak();
                inner.Item().Text("AFTER");
            });
        }));

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal(2, Placed.PageCount(pdf));
        Assert.Equal(1, words.Single("BEFORE").Page);
        Assert.Equal(2, words.Single("AFTER").Page);
    }

    [Fact]
    public void Contradictory_min_and_max_height_in_a_table_cell_never_drops_the_cell()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns => columns.RelativeColumn());
                table.Cell().Text("FIRST");
                table.Cell().Height(124).MinHeight(168).Text("KEPT");
            });
            column.Item().Text("NEXT");
        }));

        List<PlacedWord> words = Placed.Words(pdf);
        words.Single("KEPT");
        Assert.True(words.Single("NEXT").Top >= words.Single("KEPT").Top + 168);
    }

    [Fact]
    public void A_glyph_wider_than_its_box_is_a_layout_error_not_an_overflow() =>
        Assert.Throws<DocumentLayoutException>(() => Placed.Page(content => content.Width(4).Text("W")));
}
