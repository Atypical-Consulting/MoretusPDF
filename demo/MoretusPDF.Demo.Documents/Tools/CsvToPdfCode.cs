using System.Globalization;
using System.Text;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>The C# that makes a PDF like <see cref="CsvToPdf.Create"/> for the same table and settings.</summary>
public static class CsvToPdfCode
{
    private const int RowsShown = 5;

    /// <summary>
    /// The program: the column widths and alignments of the table, the header repeated by <c>table.Header</c>, and the
    /// first rows of data (the others are marked by a comment, so the listing stays readable).
    /// </summary>
    public static string Build(CsvTable table, CsvToPdfOptions options)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(options);

        IReadOnlyList<int> weights = CsvToPdf.ColumnWeights(table);
        IReadOnlyList<bool> numeric = CsvToPdf.NumericColumns(table);
        StringBuilder code = new();
        code.AppendLine("using MoretusPDF.Fluent;");
        code.AppendLine("using MoretusPDF.Helpers;");
        code.AppendLine("using MoretusPDF.Infrastructure;");
        code.AppendLine();
        code.AppendLine("string[] header = [" + string.Join(", ", table.Headers.Select(Literal)) + "];");
        code.AppendLine("string[][] rows =");
        code.AppendLine("[");
        foreach (IReadOnlyList<string> row in table.Rows.Take(RowsShown))
        {
            code.AppendLine("    [" + string.Join(", ", row.Select(Literal)) + "],");
        }

        if (table.Rows.Count > RowsShown)
        {
            code.AppendLine(CultureInfo.InvariantCulture, $"    // ... {table.Rows.Count - RowsShown} more rows");
        }

        code.AppendLine("];");
        code.AppendLine("bool[] rightAligned = [" + string.Join(", ", numeric.Select(value => value ? "true" : "false")) + "];");
        code.AppendLine();
        code.AppendLine("Document.Create(container =>");
        code.AppendLine("{");
        code.AppendLine("    container.Page(page =>");
        code.AppendLine("    {");
        code.AppendLine(CultureInfo.InvariantCulture, $"        page.Size(PageSizes.A4{(options.Landscape ? ".Landscape()" : string.Empty)});");
        code.AppendLine("        page.Margin(1.5f, Unit.Centimetre);");
        code.AppendLine(CultureInfo.InvariantCulture, $"        page.DefaultTextStyle(style => style.FontSize({options.FontSize.ToString("0.##", CultureInfo.InvariantCulture)}f));");
        code.AppendLine("        page.Content().Column(column =>");
        code.AppendLine("        {");
        code.AppendLine("            column.Spacing(10);");
        string title = (options.Title ?? string.Empty).Trim();
        if (title.Length > 0)
        {
            code.AppendLine(CultureInfo.InvariantCulture, $"            column.Item().Text({Literal(title)}).FontSize(16).Bold();");
        }

        code.AppendLine("            column.Item().Table(grid =>");
        code.AppendLine("            {");
        code.AppendLine("                grid.ColumnsDefinition(columns =>");
        code.AppendLine("                {");
        foreach (int weight in weights)
        {
            code.AppendLine(CultureInfo.InvariantCulture, $"                    columns.RelativeColumn({weight});");
        }

        code.AppendLine("                });");
        if (table.HasHeader)
        {
            code.AppendLine();
            code.AppendLine("                // The header is drawn again at the top of every page.");
            code.AppendLine("                grid.Header(head =>");
            code.AppendLine("                {");
            code.AppendLine("                    for (int c = 0; c < header.Length; c++)");
            code.AppendLine("                    {");
            code.AppendLine("                        IContainer cell = head.Cell().Background(\"#F3F4F6\").BorderBottom(1).Padding(4);");
            code.AppendLine("                        (rightAligned[c] ? cell.AlignRight() : cell.AlignLeft()).Text(header[c]).SemiBold();");
            code.AppendLine("                    }");
            code.AppendLine("                });");
        }

        code.AppendLine();
        code.AppendLine("                for (int r = 0; r < rows.Length; r++)");
        code.AppendLine("                {");
        code.AppendLine("                    for (int c = 0; c < header.Length; c++)");
        code.AppendLine("                    {");
        code.AppendLine(options.ZebraRows
            ? "                        IContainer cell = grid.Cell().Background(r % 2 == 1 ? \"#F9FAFB\" : Colors.White).BorderBottom(0.5f).Padding(3);"
            : "                        IContainer cell = grid.Cell().BorderBottom(0.5f).Padding(3);");
        code.AppendLine("                        (rightAligned[c] ? cell.AlignRight() : cell.AlignLeft()).Text(rows[r][c]);");
        code.AppendLine("                    }");
        code.AppendLine("                }");
        code.AppendLine("            });");
        code.AppendLine("        });");
        if (options.PageNumbers)
        {
            code.AppendLine();
            code.AppendLine("        page.Footer().AlignCenter().Text(text =>");
            code.AppendLine("        {");
            code.AppendLine("            text.Span(\"Page \");");
            code.AppendLine("            text.CurrentPageNumber();");
            code.AppendLine("            text.Span(\" of \");");
            code.AppendLine("            text.TotalPages();");
            code.AppendLine("        });");
        }

        code.AppendLine("    });");
        code.AppendLine("}).GeneratePdf(\"table.pdf\");");
        return code.ToString();
    }

    private static string Literal(string text) =>
        "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal) + "\"";
}
