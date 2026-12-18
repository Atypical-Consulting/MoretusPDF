using System.Globalization;
using System.Text;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>The C# that lays out a sheet of labels like <see cref="LabelSheet.Create"/>, for the template chosen.</summary>
public static class LabelsToPdfCode
{
    /// <summary>
    /// A sketch (the QR matrix function and the outlines are left out): the grid of the template in millimetres, one fixed-size cell per label, the text filled from the
    /// data and the QR code drawn as one <c>Svg()</c> path. The tool also fills <c>{fields}</c> and skips slots for you.
    /// </summary>
    public static string Build(LabelOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        LabelTemplate t = options.Template;
        string N(float value) => value.ToString("0.##", CultureInfo.InvariantCulture) + "f";
        string Quote(string text) => "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal) + "\"";
        bool qr = options.QrTemplate.Trim().Length > 0;

        StringBuilder code = new();
        code.AppendLine("using MoretusPDF.Fluent;");
        code.AppendLine("using MoretusPDF.Helpers;");
        code.AppendLine("using MoretusPDF.Infrastructure;");
        code.AppendLine();
        int empty = Math.Max(0, options.StartPosition - 1);
        code.AppendLine(empty == 0
            ? "// One entry per label; null leaves a slot empty (a part-used sheet)."
            : string.Create(CultureInfo.InvariantCulture, $"// One entry per label; the first {empty} slot(s) stay empty (null) because the first label goes to slot {options.StartPosition}."));
        string leading = string.Concat(Enumerable.Repeat("null, ", Math.Min(empty, 3)));
        code.AppendLine(CultureInfo.InvariantCulture, $"string?[] labels = [{leading}\"Ada Lovelace\\nRue de la Loi 16\\n1000 Brussels\"{(empty > 3 ? " /* , ... */" : string.Empty)}];");
        if (qr)
        {
            code.AppendLine();
            code.AppendLine("// The matrix of dark modules comes from a QR encoder (qrModulesFor: the demo has its own, QrCode.cs); each module is a rectangle of one path.");
            code.AppendLine("static string QrSvg(bool[,] modules)");
            code.AppendLine("{");
            code.AppendLine("    int size = modules.GetLength(0), total = size + 8; // four modules of quiet zone on every side");
            code.AppendLine("    var path = new System.Text.StringBuilder();");
            code.AppendLine("    for (int y = 0; y < size; y++)");
            code.AppendLine("        for (int x = 0; x < size; x++)");
            code.AppendLine("            if (modules[y, x]) path.Append($\"M{x + 4} {y + 4}h1v1h-1z\");");
            code.AppendLine("    return $\"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 {total} {total}'><rect width='{total}' height='{total}' fill='#fff'/><path d='{path}'/></svg>\";");
            code.AppendLine("}");
        }

        code.AppendLine();
        code.AppendLine("Document.Create(container =>");
        code.AppendLine("{");
        code.AppendLine(CultureInfo.InvariantCulture, $"    int perSheet = {t.PerSheet}; // {t.Columns} x {t.Rows}");
        code.AppendLine("    for (int first = 0; first < labels.Length; first += perSheet)");
        code.AppendLine("    {");
        code.AppendLine("        container.Page(page =>");
        code.AppendLine("        {");
        code.AppendLine("            page.Size(PageSizes.A4);");
        code.AppendLine("            page.Margin(0);");
        code.AppendLine(CultureInfo.InvariantCulture, $"            page.DefaultTextStyle(style => style.FontFamily({Quote(options.FontFamily)}).FontSize({N(options.FontSize)}));");
        code.AppendLine("            page.Content()");
        code.AppendLine(CultureInfo.InvariantCulture, $"                .PaddingLeft({N(t.MarginLeft)}, Unit.Millimetre).PaddingTop({N(t.MarginTop)}, Unit.Millimetre)");
        code.AppendLine("                .Column(column =>");
        code.AppendLine("                {");
        code.AppendLine(CultureInfo.InvariantCulture, $"                    column.Spacing({N(t.GapY)}, Unit.Millimetre);");
        code.AppendLine(CultureInfo.InvariantCulture, $"                    for (int row = 0; row < {t.Rows}; row++)");
        code.AppendLine("                    {");
        code.AppendLine(CultureInfo.InvariantCulture, $"                        column.Item().Height({N(t.LabelHeight)}, Unit.Millimetre).Row(cells =>");
        code.AppendLine("                        {");
        code.AppendLine(CultureInfo.InvariantCulture, $"                            cells.Spacing({N(t.GapX)}, Unit.Millimetre);");
        code.AppendLine(CultureInfo.InvariantCulture, $"                            for (int col = 0; col < {t.Columns}; col++)");
        code.AppendLine("                            {");
        code.AppendLine(CultureInfo.InvariantCulture, $"                                int index = first + (row * {t.Columns}) + col;");
        code.AppendLine(CultureInfo.InvariantCulture, $"                                IContainer cell = cells.ConstantItem({N(t.LabelWidth)}, Unit.Millimetre).Padding(2, Unit.Millimetre);");
        code.AppendLine("                                if (index < labels.Length && labels[index] is { } label)");
        code.AppendLine("                                {");
        if (qr)
        {
            code.AppendLine("                                    cell.Row(content =>");
            code.AppendLine("                                    {");
            code.AppendLine("                                        content.RelativeItem().AlignMiddle().Text(label);");
            code.AppendLine(CultureInfo.InvariantCulture, $"                                        content.ConstantItem({N(Math.Min(Math.Min(t.LabelHeight, t.LabelWidth) - 4, (t.LabelWidth / 2) - 2))}, Unit.Millimetre).AlignMiddle().Svg(QrSvg(qrModulesFor(label)));");
            code.AppendLine("                                    });");
        }
        else
        {
            code.AppendLine("                                    cell.AlignMiddle().Text(label);");
        }

        code.AppendLine("                                }");
        code.AppendLine("                            }");
        code.AppendLine("                        });");
        code.AppendLine("                    }");
        code.AppendLine("                });");
        code.AppendLine("        });");
        code.AppendLine("    }");
        code.AppendLine("}).GeneratePdf(\"labels.pdf\");");
        return code.ToString();
    }
}
