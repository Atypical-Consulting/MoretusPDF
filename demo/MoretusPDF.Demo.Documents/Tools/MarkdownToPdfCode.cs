using System.Globalization;
using System.Text;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>The C# that shows how Markdown becomes MoretusPDF elements, for the page size and theme chosen.</summary>
public static class MarkdownToPdfCode
{
    /// <summary>
    /// A short program: Markdig parses, each block is mapped onto <c>Column</c>, <c>Text</c>, <c>Row</c> and <c>Table</c>.
    /// It covers the main constructs; the tool itself also handles quotes, rules, code blocks and tables the same way.
    /// </summary>
    public static string Build(MarkdownOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        MarkdownTheme theme = options.Theme;
        string page = options.PageSize == MarkdownPageSize.Letter ? "PageSizes.Letter" : "PageSizes.A4";
        string family = theme.FontFamily.Replace("\"", "\\\"", StringComparison.Ordinal);
        string Number(float value) => value.ToString("0.##", CultureInfo.InvariantCulture) + "f";

        StringBuilder code = new();
        code.AppendLine("// A simplified sketch of the mapping: the tool also handles lists, quotes, tables and nested emphasis.");
        code.AppendLine("using Markdig;");
        code.AppendLine("using Markdig.Syntax;");
        code.AppendLine("using Markdig.Syntax.Inlines;");
        code.AppendLine("using MoretusPDF.Fluent;");
        code.AppendLine("using MoretusPDF.Helpers;");
        code.AppendLine("using MoretusPDF.Infrastructure;");
        code.AppendLine();
        code.AppendLine("string markdown = File.ReadAllText(\"notes.md\");");
        code.AppendLine("MarkdownDocument tree = Markdown.Parse(markdown, new MarkdownPipelineBuilder().UsePipeTables().Build());");
        code.AppendLine("static string Literal(Inline? inline) => (inline as LiteralInline)?.Content.ToString() ?? string.Empty;");
        code.AppendLine();
        code.AppendLine("Document.Create(container =>");
        code.AppendLine("{");
        code.AppendLine("    container.Page(page =>");
        code.AppendLine("    {");
        code.AppendLine(CultureInfo.InvariantCulture, $"        page.Size({page});");
        code.AppendLine(CultureInfo.InvariantCulture, $"        page.Margin({Number(theme.MarginMillimetres)}, Unit.Millimetre);");
        code.AppendLine(CultureInfo.InvariantCulture, $"        page.DefaultTextStyle(style => style.FontFamily(\"{family}\").FontSize({Number(theme.BodySize)}));");
        code.AppendLine("        page.Content().Column(column =>");
        code.AppendLine("        {");
        code.AppendLine(CultureInfo.InvariantCulture, $"            column.Spacing({Number(theme.BlockSpacing)});");
        code.AppendLine("            foreach (Block block in tree)");
        code.AppendLine("            {");
        code.AppendLine("                switch (block)");
        code.AppendLine("                {");
        code.AppendLine("                    case HeadingBlock heading:");
        code.AppendLine(CultureInfo.InvariantCulture, $"                        float[] sizes = [{string.Join(", ", theme.HeadingSizes.Select(Number))}];");
        code.AppendLine("                        column.Item().Text(Literal(heading.Inline?.FirstChild)).FontSize(sizes[heading.Level - 1]).Bold();");
        code.AppendLine("                        break;");
        code.AppendLine("                    case ParagraphBlock paragraph:");
        code.AppendLine("                        column.Item().Text(text =>");
        code.AppendLine("                        {");
        code.AppendLine("                            foreach (Inline inline in paragraph.Inline!)");
        code.AppendLine("                            {");
        code.AppendLine("                                if (inline is LinkInline link)");
        code.AppendLine("                                {");
        code.AppendLine(CultureInfo.InvariantCulture, $"                                    text.Hyperlink(Literal(link.FirstChild), link.Url!).FontColor(\"{theme.LinkColor}\").Underline();");
        code.AppendLine("                                }");
        code.AppendLine("                                else if (inline is EmphasisInline emphasis)");
        code.AppendLine("                                {");
        code.AppendLine("                                    TextSpanDescriptor span = text.Span(Literal(emphasis.FirstChild));");
        code.AppendLine("                                    _ = emphasis.DelimiterCount == 2 ? span.Bold() : span.Italic();");
        code.AppendLine("                                }");
        code.AppendLine("                                else");
        code.AppendLine("                                {");
        code.AppendLine("                                    text.Span(Literal(inline));");
        code.AppendLine("                                }");
        code.AppendLine("                            }");
        code.AppendLine("                        });");
        code.AppendLine("                        break;");
        code.AppendLine("                    case FencedCodeBlock fence:");
        code.AppendLine(CultureInfo.InvariantCulture, $"                        column.Item().Background(\"{theme.CodeBackground}\").Padding(8).Text(fence.Lines.ToString());");
        code.AppendLine("                        break;");
        code.AppendLine("                    case ThematicBreakBlock:");
        code.AppendLine(CultureInfo.InvariantCulture, $"                        column.Item().LineHorizontal(0.75f).LineColor(\"{theme.RuleColor}\");");
        code.AppendLine("                        break;");
        code.AppendLine("                }");
        code.AppendLine("            }");
        code.AppendLine("        });");
        code.AppendLine("    });");
        code.AppendLine("}).GeneratePdf(\"notes.pdf\");");
        return code.ToString();
    }
}
