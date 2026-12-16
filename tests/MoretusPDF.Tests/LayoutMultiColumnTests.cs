using System.Globalization;
using MoretusPDF.Fluent;
using UglyToad.PdfPig;

namespace MoretusPDF.Tests;

/// <summary>MultiColumn flows one content through the columns of a page before going on to the next page.</summary>
public sealed class LayoutMultiColumnTests
{
    // Default test page: a 260 pt wide content area at x = 20; 2 columns 20 pt apart are 120 pt wide.
    private const double ColumnWidth = 120;
    private const float Gap = 20;

    private static void Numbered(ColumnDescriptor column, int count)
    {
        for (int i = 0; i < count; i++)
        {
            column.Item().Text($"n{i}");
        }
    }

    private static List<PlacedWord> NumberWords(byte[] pdf) =>
        [.. Placed.Words(pdf).Where(w => w.Text.Length > 1 && w.Text[0] == 'n' && char.IsDigit(w.Text[1]))];

    private static int Number(PlacedWord word) => int.Parse(word.Text[1..], CultureInfo.InvariantCulture);

    private static bool InLeftColumn(PlacedWord word) => word.Left < 20 + ColumnWidth;

    [Fact]
    public void Content_fills_the_left_column_then_the_right_one_before_the_next_page()
    {
        byte[] pdf = Placed.Page(content => content.MultiColumn(columns =>
        {
            columns.Spacing(Gap);
            columns.Content().Column(column => Numbered(column, 200));
        }));
        Assets.Save("layout-multicolumn.pdf", pdf);

        List<PlacedWord> words = NumberWords(pdf);
        int pages = Placed.PageCount(pdf);
        Assert.True(pages >= 2);
        List<int> order = [];
        for (int page = 1; page <= pages; page++)
        {
            List<PlacedWord> left = [.. words.Where(w => w.Page == page && InLeftColumn(w))];
            List<PlacedWord> right = [.. words.Where(w => w.Page == page && !InLeftColumn(w))];
            Assert.NotEmpty(left);
            if (page < pages)
            {
                Assert.NotEmpty(right);
                Assert.True(left.Max(Number) < right.Min(Number));
                Assert.Equal(left[0].Baseline, right[0].Baseline, Placed.Tolerance);
            }

            Assert.All(left, w => Assert.Equal(left[0].Left, w.Left, 1));
            Assert.All(right, w => Assert.Equal(left[0].Left + ColumnWidth + Gap, w.Left, 1));
            order.AddRange(left.Select(Number));
            order.AddRange(right.Select(Number));
        }

        Assert.Equal(Enumerable.Range(0, 200), order);
        Placed.AssertInsideContentArea(pdf);
    }

    [Fact]
    public void Spacer_is_drawn_between_the_columns_as_tall_as_the_tallest_one()
    {
        byte[] pdf = Placed.Page(content => content.MultiColumn(columns =>
        {
            columns.Spacing(Gap);
            columns.Spacer().AlignCenter().LineVertical(1).LineColor("#00FF00");
            columns.Content().Column(column => Numbered(column, 120));
        }));
        Assets.Save("layout-multicolumn-spacer.pdf", pdf);

        List<PlacedWord> words = NumberWords(pdf);
        List<PlacedRect> lines = [.. Placed.Rects(pdf).Where(r => r.Color == "#00FF00")];
        Assert.Equal(Enumerable.Range(1, Placed.PageCount(pdf)), lines.Select(r => r.Page));
        PlacedRect first = lines[0];
        Assert.Equal(1, first.Width, Placed.Tolerance);
        Assert.Equal(20 + ColumnWidth + (Gap / 2) - 0.5, first.Left, Placed.Tolerance);
        Assert.Equal(20, first.Top, Placed.Tolerance);
        Assert.True(first.Bottom >= words.Where(w => w.Page == 1).Max(w => w.Baseline));
    }

    [Fact]
    public void BalanceHeight_ends_the_columns_of_the_last_page_level()
    {
        byte[] pdf = Placed.Page(content => content.MultiColumn(columns =>
        {
            columns.Spacing(Gap);
            columns.BalanceHeight();
            columns.Content().Column(column => Numbered(column, 31));
        }));
        Assets.Save("layout-multicolumn-balance.pdf", pdf);

        List<PlacedWord> words = NumberWords(pdf);
        Assert.Equal(1, Placed.PageCount(pdf));
        List<PlacedWord> left = [.. words.Where(InLeftColumn)];
        List<PlacedWord> right = [.. words.Where(w => !InLeftColumn(w))];
        double line = left[1].Baseline - left[0].Baseline;
        Assert.NotEmpty(right);
        Assert.True(Math.Abs(left[^1].Baseline - right[^1].Baseline) <= line + Placed.Tolerance);
        Assert.Equal(Enumerable.Range(0, 31), left.Concat(right).Select(Number));
    }

    [Fact]
    public void A_page_break_in_the_content_ends_the_column()
    {
        byte[] pdf = Placed.Page(content => content.MultiColumn(columns => columns.Content().Column(column =>
        {
            column.Item().Text("first");
            column.Item().PageBreak();
            column.Item().Text("second");
        })));
        Assets.Save("layout-multicolumn-pagebreak.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal(1, Placed.PageCount(pdf));
        Assert.True(words.Single("second").Left > words.Single("first").Left + 100);
        Assert.Equal(words.Single("first").Baseline, words.Single("second").Baseline, Placed.Tolerance);
    }

    [Fact]
    public void MultiColumn_nests_inside_MultiColumn()
    {
        byte[] pdf = Placed.Page(content => content.MultiColumn(outer => outer.Content().Column(column =>
        {
            column.Item().Text("intro");
            column.Item().MultiColumn(inner => inner.Content().Column(lines => Numbered(lines, 150)));
        })));
        Assets.Save("layout-multicolumn-nested.pdf", pdf);

        List<int> numbers = [.. NumberWords(pdf).Select(Number).Order()];
        Assert.Equal(Enumerable.Range(0, 150), numbers);
        Placed.AssertInsideContentArea(pdf);
    }

    [Fact]
    public void A_link_in_the_content_is_annotated_once_where_it_is_drawn()
    {
        byte[] pdf = Placed.Page(content => content.MultiColumn(columns => columns.Content().Column(column =>
        {
            for (int i = 0; i < 80; i++)
            {
                if (i == 40)
                {
                    column.Item().Hyperlink("https://example.com/").Text("link");
                }

                column.Item().Text($"n{i}");
            }
        })));
        Assets.Save("layout-multicolumn-link.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        PlacedWord word = Placed.Words(pdf).Single("link");
        Assert.Equal(1, document.GetPages().Sum(page => page.GetHyperlinks().Count));
        Assert.Single(document.GetPage(word.Page).GetHyperlinks());
    }

    [Fact]
    public void Invalid_columns_and_spacing_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Placed.Page(content => content.MultiColumn(columns => columns.Columns(0))));
        Assert.Throws<ArgumentOutOfRangeException>(() => Placed.Page(content => content.MultiColumn(columns => columns.Spacing(-2))));
    }

    [Fact]
    public void Each_slot_is_the_same_container_when_asked_twice()
    {
        Placed.Page(content => content.MultiColumn(columns =>
        {
            Assert.Same(columns.Content(), columns.Content());
            Assert.Same(columns.Spacer(), columns.Spacer());
        }));
    }

    [Fact]
    public void A_table_in_the_content_draws_every_cell_once()
    {
        byte[] pdf = Placed.Page(content => content.MultiColumn(columns => columns.Content().Table(table =>
        {
            table.ColumnsDefinition(definition =>
            {
                definition.RelativeColumn();
                definition.RelativeColumn();
            });
            table.Header(header => header.Cell().ColumnSpan(2).Text("HEAD"));
            for (int i = 0; i < 120; i++)
            {
                table.Cell().Text($"n{i}");
            }
        })));
        Assets.Save("layout-multicolumn-table.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal(Enumerable.Range(0, 120), NumberWords(pdf).Select(Number).Order());
        Assert.True(words.Count(w => w.Text == "HEAD") >= Placed.PageCount(pdf));
    }

    [Fact]
    public void BalanceHeight_levels_a_long_text_on_its_last_page()
    {
        byte[] pdf = Placed.Page(content => content.MultiColumn(columns =>
        {
            columns.Spacing(Gap);
            columns.BalanceHeight();
            columns.Content().Text(string.Join(" ", Enumerable.Range(0, 700).Select(i => $"n{i}")));
        }));
        Assets.Save("layout-multicolumn-balance-text.pdf", pdf);

        List<PlacedWord> words = NumberWords(pdf);
        int last = Placed.PageCount(pdf);
        Assert.True(last >= 2);
        List<PlacedWord> left = [.. words.Where(w => w.Page == last && InLeftColumn(w))];
        List<PlacedWord> right = [.. words.Where(w => w.Page == last && !InLeftColumn(w))];
        double line = words.Where(w => w.Page == 1).Select(w => w.Baseline).Distinct().Order().Take(2).Aggregate((a, b) => b - a);
        Assert.NotEmpty(right);
        Assert.True(Math.Abs(left.Max(w => w.Baseline) - right.Max(w => w.Baseline)) <= line + Placed.Tolerance);
        Assert.Equal(Enumerable.Range(0, 700), words.Select(Number));
    }
}
