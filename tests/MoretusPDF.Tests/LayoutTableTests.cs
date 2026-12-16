using System.Globalization;
using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;

namespace MoretusPDF.Tests;

/// <summary>Table RowSpan, explicit placement, repeated footer, rows over pages and ExtendLastCellsToTableBottom.</summary>
public sealed class LayoutTableTests
{
    private const double ColumnWidth = 260d / 3;

    private static void ThreeColumns(TableDescriptor table) => table.ColumnsDefinition(columns =>
    {
        columns.RelativeColumn();
        columns.RelativeColumn();
        columns.RelativeColumn();
    });

    private static string Shade(int i) => $"#{(i * 7) % 256:X2}{(i * 13) % 256:X2}{40 + i:X2}";

    [Fact]
    public void RowSpan_cell_is_exactly_as_tall_as_the_rows_it_spans()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Table(table =>
            {
                ThreeColumns(table);
                table.Cell().RowSpan(3).Background("#FF0000").AlignBottom().Text("SPAN");
                table.Cell().Background("#00FF01").Text("R1");
                table.Cell().Text("X1");
                table.Cell().Background("#00FF02").Text("R2a\nR2b\nR2c");
                table.Cell().Text("X2");
                table.Cell().Background("#00FF03").Text("R3");
                table.Cell().Text("X3");
            });
            column.Item().Text("AFTER");
        }));
        Assets.Save("layout-table-rowspan.pdf", pdf);

        List<PlacedRect> rects = Placed.Rects(pdf);
        PlacedRect span = Assert.Single(rects, r => r.Color == "#FF0000");
        PlacedRect[] rows = [.. new[] { "#00FF01", "#00FF02", "#00FF03" }.Select(c => Assert.Single(rects, r => r.Color == c))];
        Assert.Equal(rows.Sum(r => r.Height), span.Height, Placed.Tolerance);
        Assert.Equal(rows[0].Top, span.Top, Placed.Tolerance);
        Assert.Equal(rows[2].Bottom, span.Bottom, Placed.Tolerance);
        Assert.Equal(rows[0].Bottom, rows[1].Top, Placed.Tolerance);
        Assert.Equal(3 * rows[0].Height, rows[1].Height, 0.01);

        // Auto placement skips the column taken by the span; AlignBottom lands on the last spanned row.
        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal(20 + ColumnWidth, words.Single("R1").Left, Placed.Tolerance);
        Assert.Equal(20 + ColumnWidth, words.Single("R3").Left, Placed.Tolerance);
        Assert.Equal(words.Single("R3").Baseline, words.Single("SPAN").Baseline, Placed.Tolerance);
        Assert.Equal(words.Single("R1").Baseline + (span.Bottom - span.Top), words.Single("AFTER").Baseline, Placed.Tolerance);
    }

    [Fact]
    public void RowSpan_cell_taller_than_its_rows_stretches_the_last_spanned_row()
    {
        byte[] pdf = Placed.Page(content => content.Table(table =>
        {
            ThreeColumns(table);
            table.Cell().RowSpan(2).Background("#FF0000").Text("1\n2\n3\n4\n5");
            table.Cell().Background("#00FF01").Text("A");
            table.Cell().Text("B");
            table.Cell().Background("#00FF02").Text("C");
            table.Cell().Text("D");
            table.Cell().Background("#00FF03").Text("E");
        }));

        List<PlacedRect> rects = Placed.Rects(pdf);
        PlacedRect span = Assert.Single(rects, r => r.Color == "#FF0000");
        PlacedRect first = Assert.Single(rects, r => r.Color == "#00FF01");
        PlacedRect second = Assert.Single(rects, r => r.Color == "#00FF02");
        PlacedRect next = Assert.Single(rects, r => r.Color == "#00FF03");
        Assert.Equal(first.Height + second.Height, span.Height, Placed.Tolerance);
        Assert.Equal(5 * first.Height, span.Height, 0.01);
        Assert.Equal(span.Bottom, next.Top, Placed.Tolerance);
        Assert.Equal(20, next.Left, Placed.Tolerance);
    }

    [Fact]
    public void Explicit_Row_and_Column_are_1_based_and_auto_cells_fill_free_slots()
    {
        byte[] pdf = Placed.Page(content => content.Table(table =>
        {
            ThreeColumns(table);
            table.Cell().Row(2).Column(3).Text("B");
            table.Cell().Row(1).Column(1).Text("A");
            foreach (string name in new[] { "C", "D", "E", "F", "G" })
            {
                table.Cell().Text(name);
            }

            table.Cell().Column(2).Text("H");
        }));
        Assets.Save("layout-table-placement.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        double line = words.Single("E").Baseline - words.Single("A").Baseline;
        (int Row, int Column) Position(string name)
        {
            PlacedWord word = words.Single(name);
            return ((int)Math.Round((word.Baseline - words.Single("A").Baseline) / line) + 1, (int)Math.Round((word.Left - 20) / ColumnWidth) + 1);
        }

        Assert.Equal((1, 1), Position("A"));
        Assert.Equal((2, 3), Position("B"));
        Assert.Equal((1, 2), Position("C"));
        Assert.Equal((1, 3), Position("D"));
        Assert.Equal((2, 1), Position("E"));
        Assert.Equal((2, 2), Position("F"));
        Assert.Equal((3, 1), Position("G"));
        Assert.Equal((3, 2), Position("H"));
    }

    [Fact]
    public void Invalid_explicit_positions_are_compose_errors()
    {
        Assert.Throws<DocumentComposeException>(() => Placed.Page(content => content.Table(table =>
        {
            ThreeColumns(table);
            table.Cell().Row(1).Column(3).ColumnSpan(2).Text("too wide");
        })));
        Assert.Throws<DocumentComposeException>(() => Placed.Page(content => content.Table(table =>
        {
            ThreeColumns(table);
            table.Cell().Row(1).Column(1).ColumnSpan(3);
            table.Cell().Row(1).Text("no room in row 1");
        })));
    }

    [Fact]
    public void Header_and_footer_repeat_on_every_page_around_each_row_exactly_once()
    {
        const int Rows = 80;
        byte[] pdf = Placed.Page(content => content.Table(table =>
        {
            ThreeColumns(table);
            table.Header(header => header.Cell().ColumnSpan(3).Text("HEAD"));
            table.Footer(footer =>
            {
                footer.Cell().ColumnSpan(2).Text("FOOT");
                footer.Cell().Text("END");
            });
            for (int i = 0; i < Rows; i++)
            {
                table.Cell().Text($"N{i}");
                table.Cell().Text("·");
                table.Cell().Text("·");
            }
        }));
        Assets.Save("layout-table-footer.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        int pages = Placed.PageCount(pdf);
        Assert.True(pages >= 3);
        Assert.Equal(Enumerable.Range(1, pages), words.Where(w => w.Text == "HEAD").Select(w => w.Page));
        Assert.Equal(Enumerable.Range(1, pages), words.Where(w => w.Text == "FOOT").Select(w => w.Page));
        double line = words.Single("N1").Baseline - words.Single("N0").Baseline;
        for (int page = 1; page <= pages; page++)
        {
            List<PlacedWord> body = [.. words.Where(w => w.Page == page && w.Text[0] == 'N')];
            PlacedWord head = words.Single(w => w.Page == page && w.Text == "HEAD");
            PlacedWord foot = words.Single(w => w.Page == page && w.Text == "FOOT");
            Assert.Equal(head.Baseline + line, body[0].Baseline, Placed.Tolerance);
            Assert.Equal(body[^1].Baseline + line, foot.Baseline, Placed.Tolerance);
            Assert.True(foot.Bottom <= 380.5);
        }

        int[] order = [.. words.Where(w => w.Text[0] == 'N').Select(w => int.Parse(w.Text[1..], CultureInfo.InvariantCulture))];
        Assert.Equal(Enumerable.Range(0, Rows), order);
        Placed.AssertInsideContentArea(pdf);
    }

    [Fact]
    public void Row_spanned_groups_split_over_pages_stay_consistent()
    {
        const int Groups = 30;
        byte[] pdf = Placed.Page(content => content.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(60);
                columns.RelativeColumn();
            });
            for (int i = 0; i < Groups; i++)
            {
                table.Cell().RowSpan(3).Background(Shade(i)).Text($"G{i}");
                for (int j = 0; j < 3; j++)
                {
                    table.Cell().Text($"G{i}R{j}");
                }
            }
        }));
        Assets.Save("layout-table-rowspan-pages.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        List<PlacedRect> rects = Placed.Rects(pdf);
        double line = words.Single("G0R1").Baseline - words.Single("G0R0").Baseline;
        double ascent = words.Single("G0R0").Baseline - 20;
        Assert.True(Placed.PageCount(pdf) >= 3);
        int splitGroups = 0;
        for (int i = 0; i < Groups; i++)
        {
            PlacedWord label = words.Single($"G{i}");
            PlacedWord[] rows = [.. Enumerable.Range(0, 3).Select(j => words.Single($"G{i}R{j}"))];
            Assert.Equal(rows[0].Page, label.Page);
            Assert.Equal(rows[0].Baseline, label.Baseline, Placed.Tolerance);

            // The span is painted on the page where it starts, exactly over its rows on that page.
            PlacedRect span = Assert.Single(rects, r => r.Color == Shade(i));
            PlacedWord[] here = [.. rows.Where(r => r.Page == span.Page)];
            Assert.Equal(here[0].Baseline - ascent, span.Top, Placed.Tolerance);
            Assert.Equal(here[^1].Baseline - ascent + line, span.Bottom, Placed.Tolerance);
            Assert.True(span.Bottom <= 380 + Placed.Tolerance);
            splitGroups += here.Length < 3 ? 1 : 0;
        }

        Assert.True(splitGroups > 0, "the test must cover groups split by a page break");
        Placed.AssertInsideContentArea(pdf);
    }

    [Fact]
    public void Row_spanned_cell_taller_than_a_page_continues_on_the_next_page()
    {
        byte[] pdf = Placed.Page(content => content.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.RelativeColumn();
                columns.RelativeColumn();
            });
            table.Cell().RowSpan(2).Column(column =>
            {
                for (int i = 0; i < 40; i++)
                {
                    column.Item().Text($"L{i}");
                }
            });
            table.Cell().Text("RA");
            table.Cell().Text("RB");
            table.Cell().ColumnSpan(2).Text("AFTER");
        }));
        Assets.Save("layout-table-rowspan-tall.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal(2, Placed.PageCount(pdf));
        for (int i = 0; i < 40; i++)
        {
            words.Single($"L{i}");
        }

        PlacedWord firstOnPage2 = words.First(w => w.Page == 2);
        Assert.InRange(firstOnPage2.Top, 20, 24);
        PlacedWord after = words.Single("AFTER");
        Assert.Equal(2, after.Page);
        Assert.True(after.Top > words.Single("L39").Baseline);
        Assert.Equal(1, words.Single("RA").Page);
        Placed.AssertInsideContentArea(pdf);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExtendLastCellsToTableBottom_stretches_the_last_cell_of_every_column(bool withFooter)
    {
        const int Rows = 40;
        byte[] pdf = Placed.Page(content => content.Table(table =>
        {
            ThreeColumns(table);
            table.ExtendLastCellsToTableBottom();
            if (withFooter)
            {
                table.Footer(footer => footer.Cell().ColumnSpan(3).Background("#000001").Text("FOOT"));
            }

            for (int i = 0; i < Rows; i++)
            {
                table.Cell().Background(Shade(i)).Text($"A{i}");
                if (i == Rows - 1)
                {
                    table.Cell().ColumnSpan(2).Background("#FEFEFE").Text("LAST");
                }
                else
                {
                    table.Cell().Background(Shade(i)).Text($"B{i}");
                    table.Cell().Background(Shade(i)).Text($"C{i}");
                }
            }
        }));
        Assets.Save($"layout-table-extend-{withFooter}.pdf", pdf);

        List<PlacedRect> rects = Placed.Rects(pdf);
        int pages = Placed.PageCount(pdf);
        Assert.Equal(2, pages);
        double footer = withFooter ? Assert.Single(rects, r => r.Color == "#000001" && r.Page == 1).Height : 0;
        for (int page = 1; page <= pages; page++)
        {
            double bodyBottom = 380 - footer;
            List<PlacedRect> cells = [.. rects.Where(r => r.Page == page && r.Color != "#000001")];
            foreach (double column in new[] { 20, 20 + ColumnWidth, 20 + (2 * ColumnWidth) })
            {
                PlacedRect lowest = cells.Where(r => r.Left <= column + 0.01 && r.Right >= column + 1).MaxBy(r => r.Bottom)!;
                Assert.Equal(bodyBottom, lowest.Bottom, Placed.Tolerance);
            }

            if (withFooter)
            {
                PlacedRect foot = Assert.Single(rects, r => r.Color == "#000001" && r.Page == page);
                Assert.Equal(380, foot.Bottom, Placed.Tolerance);
            }
        }

        // Cells that are not last keep their natural height.
        PlacedRect firstRow = Assert.Single(rects, r => r.Color == Shade(0) && r.Left < 21);
        PlacedRect secondRow = Assert.Single(rects, r => r.Color == Shade(1) && r.Left < 21);
        Assert.Equal(firstRow.Height, secondRow.Height, Placed.Tolerance);
        Assert.True(firstRow.Height < 30);
    }

    [Fact]
    public void ShowOnce_header_cell_only_on_the_first_page()
    {
        byte[] pdf = Placed.Page(content => content.Table(table =>
        {
            ThreeColumns(table);
            table.Header(header =>
            {
                header.Cell().ColumnSpan(3).ShowOnce().Text("TITLE");
                header.Cell().ColumnSpan(3).Text("COLUMNS");
            });
            for (int i = 0; i < 90; i++)
            {
                table.Cell().Text($"N{i}");
            }
        }));

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal(1, words.Single("TITLE").Page);
        Assert.Equal(Placed.PageCount(pdf), words.Count(w => w.Text == "COLUMNS"));
        Assert.Equal(words.Single("TITLE").Baseline, words.Single(w => w.Text == "COLUMNS" && w.Page == 2).Baseline, Placed.Tolerance);
    }
}
