using System.Globalization;
using System.Text;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>The C# that shows how a template and a row become a page, for the layout and output chosen.</summary>
public static class MailMergeCode
{
    private const int RowsShown = 3;

    /// <summary>
    /// A short program: the first rows as data, <c>{column}</c> fields filled by a small helper, one page per row, and
    /// either one PDF or a ZIP of one PDF per row. It follows the layout, the paper and the output chosen.
    /// </summary>
    public static string Build(CsvTable table, MailMergeOptions options, bool zip)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(options);

        bool certificate = options.Layout == MailLayout.Certificate;
        string paper = options.PageSize == MailPageSize.Letter ? "PageSizes.Letter" : "PageSizes.A4";
        StringBuilder code = new();
        code.AppendLine("using System.IO.Compression;");
        code.AppendLine("using System.Text.RegularExpressions;");
        code.AppendLine("using MoretusPDF.Fluent;");
        code.AppendLine("using MoretusPDF.Helpers;");
        code.AppendLine("using MoretusPDF.Infrastructure;");
        code.AppendLine();
        code.AppendLine("string[] columns = [" + string.Join(", ", table.Headers.Select(Literal)) + "];");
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
        code.AppendLine();
        code.AppendLine("string title = " + Literal(options.Title) + ";");
        code.AppendLine("string body = " + Literal(options.Body) + ";");
        code.AppendLine("string signature = " + Literal(options.Signature) + ";");
        code.AppendLine();
        code.AppendLine("// {column} becomes the row's cell; {{ and }} are literal braces.");
        code.AppendLine("string Fill(string template, string[] row) =>");
        code.AppendLine("    Regex.Replace(template, @\"\\{\\{|\\}\\}|\\{([^{}\\n]+)\\}\", match =>");
        code.AppendLine("        match.Value == \"{{\" ? \"{\" : match.Value == \"}}\" ? \"}\"");
        code.AppendLine("        : row[Array.FindIndex(columns, name => name.Equals(match.Groups[1].Value.Trim(), StringComparison.OrdinalIgnoreCase))]);");
        code.AppendLine();
        code.AppendLine("void PageFor(IDocumentContainer container, string[] row) => container.Page(page =>");
        code.AppendLine("{");
        code.AppendLine(CultureInfo.InvariantCulture, $"    page.Size({paper}{(certificate ? ".Landscape()" : ".Portrait()")});");
        code.AppendLine(CultureInfo.InvariantCulture, $"    page.Margin({(certificate ? "14" : "25")}, Unit.Millimetre);");
        code.AppendLine(CultureInfo.InvariantCulture, $"    page.DefaultTextStyle(style => style.FontFamily(\"{options.FontFamily}\").FontSize({(certificate ? "15" : "11")}));");
        code.AppendLine("    page.Content().Column(column =>");
        code.AppendLine("    {");
        code.AppendLine("        column.Spacing(10);");
        if (options.Logo is { Problem: null } logo)
        {
            code.AppendLine(CultureInfo.InvariantCulture, $"        column.Item().Height(54).{(certificate ? "AlignCenter" : "AlignLeft")}().{(logo.IsSvg ? "Svg(File.ReadAllText(\"logo.svg\"))" : "Image(\"logo.png\")")}.FitArea();");
        }

        code.AppendLine(CultureInfo.InvariantCulture, $"        column.Item().{(certificate ? "AlignCenter()." : string.Empty)}Text(Fill(title, row)).FontSize({(certificate ? "34" : "20")}).Bold();");
        code.AppendLine(CultureInfo.InvariantCulture, $"        foreach (string line in Fill(body, row).Split('\\n'))");
        code.AppendLine("        {");
        code.AppendLine(CultureInfo.InvariantCulture, $"            column.Item().{(certificate ? "AlignCenter()." : string.Empty)}Text(line);");
        code.AppendLine("        }");
        code.AppendLine();
        code.AppendLine("        column.Item().PaddingTop(28).Width(200).Column(sign =>");
        code.AppendLine("        {");
        code.AppendLine("            sign.Item().PaddingBottom(4).LineHorizontal(0.75f);");
        code.AppendLine("            sign.Item().Text(Fill(signature, row)).FontSize(10);");
        code.AppendLine("        });");
        code.AppendLine("    });");
        code.AppendLine("});");
        code.AppendLine();
        if (zip)
        {
            string column = string.IsNullOrWhiteSpace(options.FileNameColumn) ? "name" : options.FileNameColumn.Trim();
            code.AppendLine("// One PDF per row, in a ZIP; the file name comes from a column (made safe and unique by the tool).");
            code.AppendLine("using FileStream file = File.Create(\"letters.zip\");");
            code.AppendLine("using ZipArchive archive = new(file, ZipArchiveMode.Create);");
            code.AppendLine("foreach (string[] row in rows)");
            code.AppendLine("{");
            code.AppendLine(CultureInfo.InvariantCulture, $"    string fileName = row[Array.FindIndex(columns, name => name.Equals({Literal(column)}, StringComparison.OrdinalIgnoreCase))] + \".pdf\";");
            code.AppendLine("    byte[] pdf = Document.Create(container => PageFor(container, row)).GeneratePdf();");
            code.AppendLine("    using Stream entry = archive.CreateEntry(fileName).Open();");
            code.AppendLine("    entry.Write(pdf);");
            code.AppendLine("}");
        }
        else
        {
            code.AppendLine("// One PDF, one page per row.");
            code.AppendLine("Document.Create(container =>");
            code.AppendLine("{");
            code.AppendLine("    foreach (string[] row in rows)");
            code.AppendLine("    {");
            code.AppendLine("        PageFor(container, row);");
            code.AppendLine("    }");
            code.AppendLine("}).GeneratePdf(\"letters.pdf\");");
        }

        return code.ToString();
    }

    private static string Literal(string value) => "\"" + (value ?? string.Empty)
        .Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
        .Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal) + "\"";
}
