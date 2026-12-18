using MoretusPDF.Demo.Documents.Tools;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class CsvTableTests
{
    private static string[] Row(CsvTable table, int index) => [.. table.Rows[index]];

    [Fact]
    public void A_quoted_delimiter_stays_in_its_cell()
    {
        CsvTable table = CsvTable.Parse("x;y;z\na;b;\"c;d\"");

        Assert.Equal(';', table.Delimiter);
        Assert.Equal(["a", "b", "c;d"], Row(table, 0));
    }

    [Fact]
    public void Doubled_quotes_and_embedded_newlines_are_kept()
    {
        CsvTable table = CsvTable.Parse("name,note\r\n\"Ann \"\"A\"\" Lee\",\"line one\nline two\"\r\nBob,plain");

        Assert.Equal(2, table.Rows.Count);
        Assert.Equal(["Ann \"A\" Lee", "line one\nline two"], Row(table, 0));
        Assert.Equal(["Bob", "plain"], Row(table, 1));
    }

    [Fact]
    public void A_byte_order_mark_is_dropped()
    {
        CsvTable table = CsvTable.Parse("﻿id,name\n1,Ann");

        Assert.Equal(["id", "name"], table.Headers);
    }

    [Theory]
    [InlineData("a,b\r\n1,2\r\n3,4\r\n")]
    [InlineData("a,b\n1,2\n3,4\n")]
    [InlineData("a,b\r1,2\r3,4\r")]
    [InlineData("a,b\n\n1,2\n\n3,4")]
    public void Every_line_end_gives_the_same_rows(string text)
    {
        CsvTable table = CsvTable.Parse(text);

        Assert.Equal(["a", "b"], table.Headers);
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal(["3", "4"], Row(table, 1));
    }

    [Theory]
    [InlineData("a,b,c\n1,2,3", ',')]
    [InlineData("a;b;c\n1;2;3", ';')]
    [InlineData("a\tb\tc\n1\t2\t3", '\t')]
    [InlineData("a;b\n1,5;2,5\n3,5;4,5", ';')]
    [InlineData("\"a,b;c\"\n\"1,2;3\"", ',')]
    [InlineData("single", ',')]
    [InlineData("id;size\n1;5\" pipe\n2;6\" pipe\n3;7\" pipe", ';')]
    [InlineData("1,5;2,5\n3,5;4,5\n5,5;6,5", ';')]
    [InlineData("1,5,2\n3,5,4\n5,5,6", ',')]
    [InlineData("\uFEFFa\tb\n1\t2", '\t')]
    [InlineData("a;b\r1;2\r3;4", ';')]
    [InlineData("", ',')]
    public void The_delimiter_is_detected(string text, char expected) =>
        Assert.Equal(expected, CsvTable.DetectDelimiter(text));

    [Fact]
    public void The_delimiter_can_be_overridden()
    {
        CsvTable table = CsvTable.Parse("a;b,c\n1;2,3", ',');

        Assert.Equal(["a;b", "c"], table.Headers);
    }

    [Fact]
    public void A_short_row_is_padded_and_the_widest_row_sets_the_width()
    {
        CsvTable table = CsvTable.Parse("a,b\n1\n1,2,3");

        Assert.Equal(3, table.ColumnCount);
        Assert.Equal(["a", "b", string.Empty], table.Headers);
        Assert.Equal(["1", string.Empty, string.Empty], Row(table, 0));
        Assert.Equal(["1", "2", "3"], Row(table, 1));
    }

    [Fact]
    public void Without_a_header_every_record_is_data()
    {
        CsvTable table = CsvTable.Parse("1,2\n3,4", hasHeader: false);

        Assert.False(table.HasHeader);
        Assert.Equal(["Column 1", "Column 2"], table.Headers);
        Assert.Equal(2, table.Rows.Count);
    }

    [Fact]
    public void Empty_cells_and_quoted_empty_records_are_kept()
    {
        CsvTable table = CsvTable.Parse("a,b,c\n,,\n\"\",x,");

        Assert.Equal(2, table.Rows.Count);
        Assert.Equal([string.Empty, string.Empty, string.Empty], Row(table, 0));
        Assert.Equal([string.Empty, "x", string.Empty], Row(table, 1));
    }

    [Fact]
    public void An_unterminated_quote_takes_the_rest_of_the_text()
    {
        CsvTable table = CsvTable.Parse("a,b\n1,\"open\nstill");

        Assert.Equal(["1", "open\nstill"], Row(table, 0));
    }

    [Fact]
    public void A_quote_inside_an_unquoted_field_is_literal()
    {
        CsvTable table = CsvTable.Parse("a,b\n5\" pipe,x");

        Assert.Equal(["5\" pipe", "x"], Row(table, 0));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n\r\n")]
    [InlineData("﻿")]
    public void Text_without_a_record_is_refused(string text) =>
        Assert.Throws<CsvException>(() => CsvTable.Parse(text));

    [Fact]
    public void Too_many_rows_are_refused_with_the_limit_in_the_message()
    {
        string text = "a\n" + string.Join('\n', Enumerable.Repeat("x", CsvTable.MaxRows + 1));

        CsvException exception = Assert.Throws<CsvException>(() => CsvTable.Parse(text));

        Assert.Contains("5,000", exception.Message, StringComparison.Ordinal);
        Assert.Equal(CsvTable.MaxRows, CsvTable.Parse("a\n" + string.Join('\n', Enumerable.Repeat("x", CsvTable.MaxRows))).Rows.Count);
    }

    [Fact]
    public void Too_many_columns_and_too_much_text_are_refused()
    {
        Assert.Throws<CsvException>(() => CsvTable.Parse(string.Join(',', Enumerable.Repeat("c", CsvTable.MaxColumns + 1))));
        Assert.Throws<CsvException>(() => CsvTable.Parse(new string('x', CsvTable.MaxCharacters + 1)));
    }

    [Theory]
    [InlineData("42", true)]
    [InlineData("-3.5", true)]
    [InlineData("1,234.50", true)]
    [InlineData("1.234,50", true)]
    [InlineData("1 234,5", true)]
    [InlineData("12 %", true)]
    [InlineData("€ 4,20", true)]
    [InlineData("$1,000", true)]
    [InlineData("(15)", true)]
    [InlineData("1e5", true)]
    [InlineData("$-5", true)]
    [InlineData("12.05.2024", false)]
    [InlineData("1.2.3", false)]
    [InlineData("555 1234", false)]
    [InlineData("007", false)]
    [InlineData("0", true)]
    [InlineData("0.5", true)]
    [InlineData("abc", false)]
    [InlineData("12 apples", false)]
    [InlineData("2024-01-31", false)]
    [InlineData("", false)]
    [InlineData("-", false)]
    public void Numbers_are_recognised(string cell, bool expected) =>
        Assert.Equal(expected, CsvTable.LooksNumeric(cell));

    [Fact]
    public void A_column_is_numeric_when_nearly_all_its_filled_cells_are()
    {
        CsvTable table = CsvTable.Parse("name,qty,mixed,empty\nann,1,1,\nbob,2,x,\ncy,,3,\ndee,4.5,4,");

        Assert.False(table.IsNumericColumn(0));
        Assert.True(table.IsNumericColumn(1));
        Assert.False(table.IsNumericColumn(2));
        Assert.False(table.IsNumericColumn(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => table.IsNumericColumn(4));
    }

    [Fact]
    public void Too_many_cells_are_refused()
    {
        string row = string.Join(',', Enumerable.Repeat("x", CsvTable.MaxColumns));
        string text = string.Join('\n', Enumerable.Repeat(row, (CsvTable.MaxCells / CsvTable.MaxColumns) + 2));

        CsvException exception = Assert.Throws<CsvException>(() => CsvTable.Parse(text));

        Assert.Contains("cells", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Files_are_decoded_by_their_byte_order_mark_then_as_utf8_then_as_windows_1252()
    {
        const string text = "name;price\nCafé;€5";

        Assert.Equal(text, CsvTable.Decode([.. new byte[] { 0xEF, 0xBB, 0xBF }, .. System.Text.Encoding.UTF8.GetBytes(text)]));
        Assert.Equal(text, CsvTable.Decode(System.Text.Encoding.UTF8.GetBytes(text)));
        Assert.Equal(text, CsvTable.Decode([.. new byte[] { 0xFF, 0xFE }, .. System.Text.Encoding.Unicode.GetBytes(text)]));
        Assert.Equal(text, CsvTable.Decode([.. new byte[] { 0xFE, 0xFF }, .. System.Text.Encoding.BigEndianUnicode.GetBytes(text)]));
        Assert.Equal(text, CsvTable.Decode([.. "name;price\nCaf"u8, 0xE9, .. ";"u8, 0x80, .. "5"u8]));
        Assert.Equal(string.Empty, CsvTable.Decode([]));
    }

    [Fact]
    public void Delimiters_have_a_name_for_the_screen()
    {
        Assert.Equal("comma", CsvTable.DelimiterName(','));
        Assert.Equal("semicolon", CsvTable.DelimiterName(';'));
        Assert.Equal("tab", CsvTable.DelimiterName('\t'));
        Assert.Equal("\"|\"", CsvTable.DelimiterName('|'));
    }
}
