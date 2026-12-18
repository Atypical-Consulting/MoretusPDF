using System.Globalization;
using System.Text;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>The PDF, and what had to be given up to make it.</summary>
/// <param name="Pdf">The PDF bytes.</param>
/// <param name="Truncated">True when the text was longer than <see cref="MarkdownDocument.MaxCharacters"/> and was cut.</param>
/// <param name="ImageCount">How many images the Markdown refers to: each is drawn as a placeholder, never fetched.</param>
/// <param name="Degraded">True when a construct could not be typeset and the document fell back to plain text for it.</param>
public sealed record MarkdownOutcome(byte[] Pdf, bool Truncated, int ImageCount, bool Degraded);

/// <summary>
/// Typesets Markdown as a PDF: Markdig parses, this maps its syntax tree onto MoretusPDF elements. Headings, paragraphs,
/// emphasis, links, lists, code, quotes, tables and rules are typeset; an image becomes a placeholder with its alt text
/// (nothing is fetched); embedded HTML is shown as text; anything else degrades to a plain paragraph. Whatever the
/// input, <see cref="Create"/> returns a PDF. Pure: the same text and options give the same bytes.
/// </summary>
public static class MarkdownDocument
{
    /// <summary>The longest text that is typeset, in characters; the rest is cut.</summary>
    public const int MaxCharacters = 200_000;

    private const int MaxDepth = 12;

    private static MarkdownPipeline? pipeline;

    /// <summary>
    /// Built on first use, not in a static initializer: if the Markdig assembly could not be downloaded, a failed static
    /// initializer would be cached for the life of the app, while this is tried again on the next call.
    /// </summary>
    private static MarkdownPipeline GetPipeline() => pipeline ??= new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseEmphasisExtras()
        .UseAutoLinks()
        .DisableHtml() // raw HTML stays text, as the page promises
        .Build();

    /// <summary>The last resort: the text as it is, on a page. Never fails on the text itself.</summary>
    private static byte[] PlainTextPdf(MarkdownOptions options, MarkdownTheme theme, string text)
    {
        try
        {
            return Build(options, theme, container => container.Text(text.Length == 0 ? " " : text));
        }
#pragma warning disable CA1031 // Even the plain text may hold what the font cannot draw: a fixed line always works.
        catch (Exception)
#pragma warning restore CA1031
        {
            return Build(options, theme, container => container.Text("This text could not be typeset."));
        }
    }

    /// <summary>Typesets <paramref name="markdown"/> (null counts as empty).</summary>
    public static MarkdownOutcome Create(string? markdown, MarkdownOptions? options = null)
    {
        options ??= new MarkdownOptions();
        MarkdownTheme theme = options.Theme;

        string text = Sanitize(markdown ?? string.Empty, out bool truncated);
        State state = new(theme);
        try
        {
            Markdig.Syntax.MarkdownDocument syntax = Markdig.Markdown.Parse(text, GetPipeline());
            byte[] pdf = Build(options, theme, container => Blocks(container, syntax, state, theme.BlockSpacing, 0));
            return new MarkdownOutcome(pdf, truncated, state.Images, state.Degraded);
        }
#pragma warning disable CA1031 // Hostile input must still give a PDF: the fallback below is the plain text.
        catch (Exception)
#pragma warning restore CA1031
        {
            return new MarkdownOutcome(PlainTextPdf(options, theme, text), truncated, state.Images, Degraded: true);
        }
    }

    /// <summary>The text as it is typeset: control characters dropped, broken surrogates replaced, length capped.</summary>
    internal static string Sanitize(string markdown, out bool truncated)
    {
        truncated = markdown.Length > MaxCharacters;
        ReadOnlySpan<char> source = truncated ? markdown.AsSpan(0, MaxCharacters) : markdown.AsSpan();
        if (truncated && source.LastIndexOf('\n') is var cut and > 0)
        {
            source = source[..cut];
        }

        StringBuilder text = new(source.Length);
        for (int i = 0; i < source.Length; i++)
        {
            char c = source[i];
            if (c == '\r')
            {
                if (i + 1 < source.Length && source[i + 1] == '\n')
                {
                    continue;
                }

                text.Append('\n');
            }
            else if (c is '\n' or '\t')
            {
                text.Append(c);
            }
            else if (char.IsHighSurrogate(c) && i + 1 < source.Length && char.IsLowSurrogate(source[i + 1]))
            {
                text.Append(c).Append(source[++i]);
            }
            else if (char.IsSurrogate(c))
            {
                text.Append('�');
            }
            else if (!char.IsControl(c))
            {
                text.Append(c);
            }
        }

        return text.ToString();
    }

    private static byte[] Build(MarkdownOptions options, MarkdownTheme theme, Action<IContainer> content) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(options.PageSize == MarkdownPageSize.Letter ? PageSizes.Letter : PageSizes.A4);
            page.Margin(theme.MarginMillimetres, Unit.Millimetre);
            page.DefaultTextStyle(style => style.FontFamily(theme.FontFamily).FontSize(theme.BodySize).FontColor(theme.TextColor).LineHeight(1.35f));
            content(page.Content());
        });
    }).GeneratePdf();

    // ---- blocks ----

    private static void Blocks(IContainer container, ContainerBlock blocks, State state, float spacing, int depth)
    {
        if (blocks.Count == 0)
        {
            container.Text(" ");
            return;
        }

        container.Column(column =>
        {
            column.Spacing(spacing);
            foreach (Block block in blocks)
            {
                if (block is LinkReferenceDefinitionGroup or LinkReferenceDefinition)
                {
                    continue;
                }

                IContainer item = column.Item();
                try
                {
                    Block(item, block, state, depth);
                }
#pragma warning disable CA1031 // A block that cannot be mapped is shown as plain text (layout failures later on fall back to the whole text, in Create).
                catch (Exception)
#pragma warning restore CA1031
                {
                    state.Degraded = true;
                    item.Text(PlainText(block));
                }
            }
        });
    }

    private static void Block(IContainer item, Block block, State state, int depth)
    {
        MarkdownTheme theme = state.Theme;
        if (depth >= MaxDepth)
        {
            state.Degraded = true;
            item.Text(PlainText(block));
            return;
        }

        switch (block)
        {
            case HeadingBlock heading:
                float size = theme.HeadingSizes[Math.Clamp(heading.Level, 1, theme.HeadingSizes.Count) - 1];
                item.EnsureSpace(size * 4).Text(t =>
                {
                    t.DefaultTextStyle(style => style.FontSize(size).Bold().FontColor(theme.HeadingColor).LineHeight(1.2f));
                    Inlines(t, heading.Inline, new Style(), state);
                });
                break;
            case ParagraphBlock paragraph:
                Paragraph(item, paragraph, state, null);
                break;
            case ListBlock list:
                List(item, list, state, depth);
                break;
            case CodeBlock code:
                Code(item, code, state);
                break;
            case QuoteBlock quote:
                Blocks(item.BorderLeft(3).BorderColor(theme.RuleColor).PaddingLeft(10), quote, state, theme.BlockSpacing / 2, depth + 1);
                break;
            case ThematicBreakBlock:
                item.PaddingVertical(4).LineHorizontal(0.75f).LineColor(theme.RuleColor);
                break;
            case Table table:
                TableBlock(item, table, state);
                break;
            case HtmlBlock html:
                item.Text(html.Lines.ToString().Replace("\t", "    ", StringComparison.Ordinal));
                break;
            case LeafBlock leaf when leaf.Inline is not null:
                item.Text(t => Inlines(t, leaf.Inline, new Style(), state));
                break;
            case ContainerBlock container:
                Blocks(item, container, state, theme.BlockSpacing, depth + 1);
                break;
            default:
                state.Degraded = true;
                item.Text(PlainText(block));
                break;
        }
    }

    private static void Paragraph(IContainer item, ParagraphBlock paragraph, State state, TableColumnAlign? align) => item.Text(t =>
    {
        switch (align)
        {
            case TableColumnAlign.Center:
                t.AlignCenter();
                break;
            case TableColumnAlign.Right:
                t.AlignRight();
                break;
            default:
                break;
        }

        Inlines(t, paragraph.Inline, new Style(), state);
    });

    private static void List(IContainer item, ListBlock list, State state, int depth)
    {
        MarkdownTheme theme = state.Theme;
        float spacing = list.IsLoose ? theme.BlockSpacing : 3;
        int number = int.TryParse(list.OrderedStart, NumberStyles.None, CultureInfo.InvariantCulture, out int start) ? start : 1;
        int digits = (number + list.Count).ToString(CultureInfo.InvariantCulture).Length; // wide enough for the last number
        float markerWidth = list.IsOrdered ? 14 + (7 * digits) : 16;
        item.Column(column =>
        {
            column.Spacing(spacing);
            foreach (ListItemBlock entry in list.OfType<ListItemBlock>())
            {
                string marker = list.IsOrdered
                    ? string.Create(CultureInfo.InvariantCulture, $"{number++}.")
                    : depth % 2 == 0 ? "•" : "–";
                column.Item().Row(row =>
                {
                    row.ConstantItem(markerWidth).AlignRight().PaddingRight(5).Text(marker).FontColor(theme.MutedColor);
                    Blocks(row.RelativeItem(), entry, state, spacing, depth + 1);
                });
            }
        });
    }

    private static void Code(IContainer item, CodeBlock code, State state)
    {
        MarkdownTheme theme = state.Theme;
        string source = KeepIndentation(code.Lines.ToString().Replace("\t", "    ", StringComparison.Ordinal).TrimEnd('\n'));
        item.Background(theme.CodeBackground).Padding(8).Text(t =>
        {
            t.DefaultTextStyle(style => style.FontSize(theme.BodySize * 0.9f).LineHeight(1.25f));
            t.Span(source.Length == 0 ? " " : source);
        });
    }

    /// <summary>The layout drops the spaces that start a line, so a code line's indentation is made of no-break spaces.</summary>
    private static string KeepIndentation(string code) => string.Join(
        '\n',
        code.Split('\n').Select(line =>
        {
            int indent = line.Length - line.TrimStart(' ').Length;
            return new string('\u00A0', indent) + line[indent..];
        }));

    private static void TableBlock(IContainer item, Table table, State state)
    {
        MarkdownTheme theme = state.Theme;
        List<TableRow> rows = [.. table.OfType<TableRow>()];
        int columns = rows.Count == 0 ? 0 : rows.Max(row => row.OfType<TableCell>().Sum(cell => Math.Max(1, cell.ColumnSpan)));
        if (columns == 0)
        {
            item.Text(" "); // an element with no content cannot be laid out
            return;
        }

        item.Table(grid =>
        {
            grid.ColumnsDefinition(definition =>
            {
                for (int i = 0; i < columns; i++)
                {
                    definition.RelativeColumn();
                }
            });

            foreach (TableRow row in rows.Where(row => row.IsHeader))
            {
                grid.Header(header => Cells(header.Cell, row, columns, table, state, header: true));
            }

            foreach (TableRow row in rows.Where(row => !row.IsHeader))
            {
                Cells(grid.Cell, row, columns, table, state, header: false);
            }
        });

        void Cells(Func<ITableCellContainer> next, TableRow row, int columnCount, Table owner, State context, bool header)
        {
            int used = 0;
            foreach (TableCell cell in row.OfType<TableCell>())
            {
                int span = Math.Clamp(cell.ColumnSpan, 1, Math.Max(1, columnCount - used));
                TableColumnAlign? align = used < owner.ColumnDefinitions.Count ? owner.ColumnDefinitions[used].Alignment : null;
                IContainer box = next().ColumnSpan((uint)span).Border(0.5f).BorderColor(theme.RuleColor);
                if (header)
                {
                    box = box.Background(theme.TableHeaderBackground);
                }

                box = box.Padding(5);
                if (cell.Count == 0)
                {
                    box.Text(" ");
                }
                else
                {
                    box.Column(inner =>
                    {
                        inner.Spacing(2);
                        foreach (Block block in cell)
                        {
                            if (block is ParagraphBlock paragraph)
                            {
                                Paragraph(inner.Item(), paragraph, context, align);
                            }
                            else
                            {
                                Block(inner.Item(), block, context, MaxDepth - 1);
                            }
                        }
                    });
                }

                used += span;
            }

            for (; used < columnCount; used++)
            {
                next().Border(0.5f).BorderColor(theme.RuleColor).Padding(5).Text(" ");
            }
        }
    }

    // ---- inlines ----

    private readonly record struct Style(bool Bold, bool Italic, bool Strike, bool Code, bool Sub, bool Super);

    private static void Inlines(TextDescriptor text, ContainerInline? parent, Style style, State state)
    {
        if (parent is null)
        {
            return;
        }

        for (Inline? inline = parent.FirstChild; inline is not null; inline = inline.NextSibling)
        {
            Inline(text, inline, style, state);
        }
    }

    private static void Inline(TextDescriptor text, Inline inline, Style style, State state)
    {
        switch (inline)
        {
            case LiteralInline literal:
                Span(text, literal.Content.ToString(), style, state);
                break;
            case HtmlEntityInline entity:
                Span(text, entity.Transcoded.ToString(), style, state);
                break;
            case LineBreakInline lineBreak:
                Span(text, lineBreak.IsHard ? "\n" : " ", style, state);
                break;
            case CodeInline code:
                Span(text, code.Content, style with { Code = true }, state);
                break;
            case EmphasisInline emphasis:
                Inlines(text, emphasis, Emphasize(style, emphasis), state);
                break;
            case LinkInline { IsImage: true } image:
                state.Images++;
                string alt = PlainText(image);
                Placeholder(text, alt.Length == 0 ? "[Image]" : $"[Image: {alt}]", state);
                break;
            case LinkInline link:
                Link(text, PlainText(link), link.Url, style, state);
                break;
            case AutolinkInline auto:
                Link(text, auto.Url, auto.IsEmail ? "mailto:" + auto.Url : auto.Url, style, state);
                break;
            case DelimiterInline delimiter:
                Span(text, delimiter.ToLiteral(), style, state);
                Inlines(text, delimiter, style, state);
                break;
            case ContainerInline container:
                Inlines(text, container, style, state);
                break;
            default:
                Span(text, inline.ToString() ?? string.Empty, style, state);
                break;
        }
    }

    private static Style Emphasize(Style style, EmphasisInline emphasis) => emphasis.DelimiterChar switch
    {
        '~' when emphasis.DelimiterCount >= 2 => style with { Strike = true },
        '~' => style with { Sub = true },
        '^' => style with { Super = true },
        '*' or '_' => emphasis.DelimiterCount switch
        {
            1 => style with { Italic = true },
            2 => style with { Bold = true },
            _ => style with { Bold = true, Italic = true },
        },
        _ => style,
    };

    private static void Span(TextDescriptor text, string content, Style style, State state, string? color = null, bool underline = false)
    {
        // Entities such as &#1; are decoded after Sanitize, so control characters are dropped again here.
        content = StripControl(content);
        if (content.Length == 0)
        {
            return;
        }

        TextSpanDescriptor span = text.Span(content);
        Apply(span, style, state, color, underline);
    }

    private static string StripControl(string content) =>
        content.Any(c => char.IsControl(c) && c is not ('\n' or '\t')) ? string.Concat(content.Where(c => !char.IsControl(c) || c is '\n' or '\t')) : content;

    private static void Apply(TextSpanDescriptor span, Style style, State state, string? color, bool underline)
    {
        MarkdownTheme theme = state.Theme;
        if (style.Bold)
        {
            span.Bold();
        }

        if (style.Italic)
        {
            span.Italic();
        }

        if (style.Strike)
        {
            span.Strikethrough();
        }

        if (style.Sub)
        {
            span.Subscript();
        }

        if (style.Super)
        {
            span.Superscript();
        }

        if (style.Code)
        {
            span.BackgroundColor(theme.CodeBackground).FontSize(theme.BodySize * 0.92f);
        }

        if (color is not null)
        {
            span.FontColor(color);
        }

        if (underline)
        {
            span.Underline();
        }
    }

    private static void Placeholder(TextDescriptor text, string label, State state) =>
        text.Span(label).Italic().FontColor(state.Theme.MutedColor).BackgroundColor(state.Theme.CodeBackground);

    private static void Link(TextDescriptor text, string label, string? url, Style style, State state)
    {
        string shown = StripControl(label.Length == 0 ? url ?? string.Empty : label);
        if (shown.Length == 0)
        {
            return;
        }

        if (IsSafeUrl(url))
        {
            TextSpanDescriptor span = text.Hyperlink(shown, url!);
            Apply(span, style, state, state.Theme.LinkColor, underline: true);
        }
        else
        {
            // A link that is not http(s) or mailto (javascript:, a relative path) is shown, not clickable.
            Span(text, shown, style, state);
        }
    }

    private static bool IsSafeUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https" or "mailto";

    /// <summary>The text under a block or inline, without any styling: what a placeholder and a fallback show.</summary>
    private static string PlainText(MarkdownObject node)
    {
        StringBuilder text = new();
        Collect(node, text, 0);
        return text.ToString().Trim();
    }

    private static void Collect(MarkdownObject node, StringBuilder text, int depth)
    {
        if (depth > 64 || text.Length > 20_000)
        {
            return;
        }

        switch (node)
        {
            case LiteralInline literal:
                text.Append(literal.Content.ToString());
                break;
            case CodeInline code:
                text.Append(code.Content);
                break;
            case LineBreakInline:
                text.Append(' ');
                break;
            case ContainerInline container:
                for (Inline? child = container.FirstChild; child is not null; child = child.NextSibling)
                {
                    Collect(child, text, depth + 1);
                }

                break;
            case LeafBlock leaf:
                if (leaf.Inline is not null)
                {
                    Collect(leaf.Inline, text, depth + 1);
                }
                else
                {
                    text.Append(leaf.Lines.ToString());
                }

                text.Append('\n');
                break;
            case ContainerBlock block:
                foreach (Block child in block)
                {
                    Collect(child, text, depth + 1);
                }

                break;
            default:
                break;
        }
    }

    private sealed class State(MarkdownTheme theme)
    {
        public MarkdownTheme Theme { get; } = theme;

        public int Images { get; set; }

        public bool Degraded { get; set; }
    }
}
