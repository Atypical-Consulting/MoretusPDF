using System.Globalization;
using System.Text;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>
/// The C# that makes the layout the settings describe, for the page's code panel: the same calls as
/// <see cref="PageLayout"/>, with the chosen sizes and numbers written in.
/// </summary>
public static class PageLayoutCode
{
    /// <summary>The code for <paramref name="options"/>; the text changes with the settings, never with the file.</summary>
    public static string For(PageLayoutOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        string paper = options.Paper == PaperFormat.A4 ? "A4" : "Letter";
        return options.Mode switch
        {
            LayoutMode.NUp => NUp(options, paper),
            LayoutMode.Booklet => Booklet(options, paper),
            _ => Fit(paper),
        };
    }

    private static string NUp(PageLayoutOptions options, string paper)
    {
        (int columns, int rows) = Imposition.Grid(options.PagesPerSheet);
        string orientation = Imposition.IsLandscape(options.PagesPerSheet) ? "Landscape" : "Portrait";
        string gap = options.Gap.ToString("0.##", CultureInfo.InvariantCulture);
        string reading = options.Order == ReadingOrder.RowFirst
            ? "(row * columns) + column"
            : "(column * rows) + row";
        StringBuilder code = new();
        code.AppendLine(CultureInfo.InvariantCulture, $"// {options.PagesPerSheet.ToString(CultureInfo.InvariantCulture)} pages per sheet, {paper}, read {(options.Order == ReadingOrder.RowFirst ? "along the rows" : "down the columns")}.");
        code.AppendLine("byte[] source = File.ReadAllBytes(\"input.pdf\");");
        code.AppendLine(CultureInfo.InvariantCulture, $"const int columns = {columns.ToString(CultureInfo.InvariantCulture)}, rows = {rows.ToString(CultureInfo.InvariantCulture)}, margin = 24;");
        code.AppendLine(CultureInfo.InvariantCulture, $"PageSize sheet = PageSizes.{paper}.{orientation}();");
        code.AppendLine(CultureInfo.InvariantCulture, $"float gap = {gap}, cellWidth = (sheet.Width - 2 * margin - gap * (columns - 1)) / columns;");
        code.AppendLine("float cellHeight = (sheet.Height - 2 * margin - gap * (rows - 1)) / rows;");
        code.AppendLine("int pageCount = PageOverlay.Measure(source).Count;");
        code.AppendLine();
        code.AppendLine("byte[] pdf = Document.Create(container =>");
        code.AppendLine("{");
        code.AppendLine(CultureInfo.InvariantCulture, $"    for (int first = 1; first <= pageCount; first += {options.PagesPerSheet.ToString(CultureInfo.InvariantCulture)})");
        code.AppendLine("    {");
        code.AppendLine("        int sheetFirst = first;");
        code.AppendLine("        container.Page(page =>");
        code.AppendLine("        {");
        code.AppendLine("            page.Size(sheet);");
        code.AppendLine("            page.Margin(margin);");
        code.AppendLine("            page.Content().Column(rowsColumn =>");
        code.AppendLine("            {");
        code.AppendLine("                rowsColumn.Spacing(gap);");
        code.AppendLine("                for (int row = 0; row < rows; row++)");
        code.AppendLine("                {");
        code.AppendLine("                    rowsColumn.Item().Height(cellHeight).Row(cells =>");
        code.AppendLine("                    {");
        code.AppendLine("                        cells.Spacing(gap);");
        code.AppendLine("                        for (int column = 0; column < columns; column++)");
        code.AppendLine("                        {");
        code.AppendLine(CultureInfo.InvariantCulture, $"                            int number = sheetFirst + {reading};");
        code.AppendLine("                            IContainer cell = cells.ConstantItem(cellWidth).Height(cellHeight);");
        code.AppendLine("                            if (number <= pageCount)");
        code.AppendLine("                            {");
        code.AppendLine(options.Borders
            ? "                                cell.AlignCenter().AlignMiddle().Border(0.5f, \"#6B7280\").PdfPage(source, number);"
            : "                                cell.AlignCenter().AlignMiddle().PdfPage(source, number);");
        code.AppendLine("                            }");
        code.AppendLine("                        }");
        code.AppendLine("                    });");
        code.AppendLine("                }");
        code.AppendLine("            });");
        code.AppendLine("        });");
        code.AppendLine("    }");
        code.AppendLine("}).GeneratePdf();");
        return code.ToString();
    }

    private static string Booklet(PageLayoutOptions options, string paper)
    {
        string gap = options.Gap.ToString("0.##", CultureInfo.InvariantCulture);
        StringBuilder code = new();
        code.AppendLine(CultureInfo.InvariantCulture, $"// Saddle-stitch booklet on {paper} landscape: print double-sided (flip on the short edge), then fold.");
        code.AppendLine("byte[] source = File.ReadAllBytes(\"input.pdf\");");
        code.AppendLine("int pageCount = PageOverlay.Measure(source).Count;");
        code.AppendLine("int padded = (pageCount + 3) / 4 * 4;   // blanks fill the last sheet");
        code.AppendLine("PageSize sheet = PageSizes." + paper + ".Landscape();");
        code.AppendLine("float margin = 24, gap = " + gap + ", cellWidth = (sheet.Width - 2 * margin - gap) / 2, cellHeight = sheet.Height - 2 * margin;");
        code.AppendLine();
        code.AppendLine("// Sheet s prints P-2s | 1+2s on its front and 2+2s | P-1-2s on its back.");
        code.AppendLine("int[] slots = Enumerable.Range(0, padded / 4)");
        code.AppendLine("    .SelectMany(s => new[] { padded - 2 * s, 2 * s + 1, 2 * s + 2, padded - 1 - 2 * s })");
        code.AppendLine("    .ToArray();");
        code.AppendLine();
        code.AppendLine("byte[] pdf = Document.Create(container =>");
        code.AppendLine("{");
        code.AppendLine("    for (int side = 0; side < slots.Length; side += 2)");
        code.AppendLine("    {");
        code.AppendLine("        int left = slots[side], right = slots[side + 1];");
        code.AppendLine("        container.Page(page =>");
        code.AppendLine("        {");
        code.AppendLine("            page.Size(sheet);");
        code.AppendLine("            page.Margin(margin);");
        code.AppendLine("            page.Content().Row(row =>");
        code.AppendLine("            {");
        code.AppendLine("                row.Spacing(gap);");
        foreach (string side in new[] { "left", "right" })
        {
            code.AppendLine(CultureInfo.InvariantCulture, $"                if ({side} <= pageCount)");
            code.AppendLine("                {");
            code.AppendLine(options.Borders
                ? $"                    row.ConstantItem(cellWidth).Height(cellHeight).AlignCenter().AlignMiddle().Border(0.5f, \"#6B7280\").PdfPage(source, {side});"
                : $"                    row.ConstantItem(cellWidth).Height(cellHeight).AlignCenter().AlignMiddle().PdfPage(source, {side});");
            code.AppendLine("                }");
            code.AppendLine("                else");
            code.AppendLine("                {");
            code.AppendLine("                    row.ConstantItem(cellWidth);   // a blank slot");
            code.AppendLine("                }");
        }

        code.AppendLine("            });");
        code.AppendLine("        });");
        code.AppendLine("    }");
        code.AppendLine("}).GeneratePdf();");
        return code.ToString();
    }

    private static string Fit(string paper)
    {
        StringBuilder code = new();
        code.AppendLine(CultureInfo.InvariantCulture, $"// Every page on {paper}, as large as fits, centred; landscape pages get a landscape sheet.");
        code.AppendLine("byte[] source = File.ReadAllBytes(\"input.pdf\");");
        code.AppendLine("IReadOnlyList<PageDimensions> pages = PageOverlay.Measure(source);   // displayed sizes, rotation included");
        code.AppendLine();
        code.AppendLine("byte[] pdf = Document.Create(container =>");
        code.AppendLine("{");
        code.AppendLine("    for (int number = 1; number <= pages.Count; number++)");
        code.AppendLine("    {");
        code.AppendLine("        int current = number;");
        code.AppendLine("        PageDimensions size = pages[number - 1];");
        code.AppendLine(CultureInfo.InvariantCulture, $"        PageSize sheet = size.Width > size.Height ? PageSizes.{paper}.Landscape() : PageSizes.{paper}.Portrait();");
        code.AppendLine("        container.Page(page =>");
        code.AppendLine("        {");
        code.AppendLine("            page.Size(sheet);");
        code.AppendLine("            page.Margin(0);");
        code.AppendLine("            page.Content().AlignCenter().AlignMiddle().PdfPage(source, current);");
        code.AppendLine("        });");
        code.AppendLine("    }");
        code.AppendLine("}).GeneratePdf();");
        return code.ToString();
    }
}
