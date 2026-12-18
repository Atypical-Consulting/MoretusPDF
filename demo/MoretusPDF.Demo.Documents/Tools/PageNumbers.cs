using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Demo.Documents.Overlay;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>Where on the page the number goes.</summary>
public enum PageNumberPosition
{
    /// <summary>Top edge, left.</summary>
    TopLeft,

    /// <summary>Top edge, centre.</summary>
    TopCenter,

    /// <summary>Top edge, right.</summary>
    TopRight,

    /// <summary>Bottom edge, left.</summary>
    BottomLeft,

    /// <summary>Bottom edge, centre.</summary>
    BottomCenter,

    /// <summary>Bottom edge, right.</summary>
    BottomRight,
}

/// <summary>What to stamp on every page.</summary>
public sealed record PageNumbersOptions
{
    /// <summary>The longest format, header or footer text, in characters.</summary>
    public const int MaxTextLength = 200;

    /// <summary>The smallest font size, in points.</summary>
    public const float MinFontSize = 6;

    /// <summary>The largest font size, in points.</summary>
    public const float MaxFontSize = 48;

    /// <summary>The largest start number.</summary>
    public const int MaxStartNumber = 1_000_000;

    /// <summary>The format of the number: <c>{n}</c> is the page's number, <c>{total}</c> the number of the last page.</summary>
    public string Format { get; init; } = "Page {n} of {total}";

    /// <summary>Where the number goes.</summary>
    public PageNumberPosition Position { get; init; } = PageNumberPosition.BottomCenter;

    /// <summary>The number the first numbered page shows.</summary>
    public int StartNumber { get; init; } = 1;

    /// <summary>
    /// Leaves the first page bare (no number, no header, no footer); the second page then shows
    /// <see cref="StartNumber"/>.
    /// </summary>
    public bool SkipFirstPage { get; init; }

    /// <summary>The size of the number, the header and the footer, in points.</summary>
    public float FontSize { get; init; } = 10;

    /// <summary>Free text centred at the top of every page; none when empty.</summary>
    public string HeaderText { get; init; } = string.Empty;

    /// <summary>Free text centred at the bottom of every page; none when empty.</summary>
    public string FooterText { get; init; } = string.Empty;
}

/// <summary>
/// Stamps page numbers, a header and a footer onto every page of an existing PDF, as vector text over the page
/// (<see cref="PageOverlay"/>). The pages are redrawn, so the source's links, annotations and form fields are not kept.
/// </summary>
public static partial class PageNumbers
{
    /// <summary>The distance between the text and the edge of the page, in points.</summary>
    internal const float EdgeMargin = 24;

    /// <summary>The format when none is given.</summary>
    private const string DefaultFormat = "{n}";

    /// <summary>Returns a copy of <paramref name="pdf"/> with the numbers, header and footer of <paramref name="options"/>.</summary>
    /// <exception cref="InvalidDataException">The bytes are not a readable PDF, or it has no page.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The font size or the start number is out of range, or a text is too long.</exception>
    public static byte[] Create(byte[] pdf, PageNumbersOptions options)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(options);
        Validate(options);

        int firstNumbered = options.SkipFirstPage ? 2 : 1;
        string format = string.IsNullOrWhiteSpace(options.Format) ? DefaultFormat : options.Format;
        bool atTop = options.Position is PageNumberPosition.TopLeft or PageNumberPosition.TopCenter or PageNumberPosition.TopRight;

        return PageOverlay.Apply(pdf, (container, pageNumber, totalPages) =>
        {
            if (pageNumber < firstNumbered)
            {
                return;
            }

            long number = (long)options.StartNumber + pageNumber - firstNumbered;
            long last = (long)options.StartNumber + totalPages - firstNumbered;
            string label = Label(format, number, last);

            // Header and footer sit on the edge itself; the number takes the line next to them when it shares the edge.
            container.Layers(layers =>
            {
                layers.PrimaryLayer().AlignTop().Padding(EdgeMargin).Column(column =>
                {
                    AddText(column, options.HeaderText, PageNumberPosition.TopCenter, options.FontSize);
                    if (atTop)
                    {
                        AddText(column, label, options.Position, options.FontSize);
                    }
                });
                layers.Layer().AlignBottom().Padding(EdgeMargin).Column(column =>
                {
                    if (!atTop)
                    {
                        AddText(column, label, options.Position, options.FontSize);
                    }

                    AddText(column, options.FooterText, PageNumberPosition.BottomCenter, options.FontSize);
                });
            });
        });
    }

    /// <summary>The text of a number: the format with <c>{n}</c> and <c>{total}</c> replaced.</summary>
    internal static string Label(string format, long number, long last) => format
        .Replace("{n}", number.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("{total}", last.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    /// <summary>
    /// The C# that does what <see cref="Create"/> does with these options, for the page's code panel. It uses the
    /// library directly: <c>PdfPage</c> draws a page of the source, <c>Layers</c> puts the stamp over it.
    /// </summary>
    public static string Source(PageNumbersOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        string format = string.IsNullOrWhiteSpace(options.Format) ? DefaultFormat : options.Format;
        bool atTop = options.Position is PageNumberPosition.TopLeft or PageNumberPosition.TopCenter or PageNumberPosition.TopRight;
        string size = options.FontSize.ToString("0.##", CultureInfo.InvariantCulture);
        string margin = EdgeMargin.ToString(CultureInfo.InvariantCulture);
        int offset = options.StartNumber - (options.SkipFirstPage ? 2 : 1);

        StringBuilder code = new();
        code.AppendLine("using MoretusPDF.Fluent;");
        code.AppendLine("using MoretusPDF.Helpers;");
        code.AppendLine("using MoretusPDF.Infrastructure;");
        code.AppendLine();
        code.AppendLine("// The size of every source page, read with PdfPig (see PageOverlay in the demo).");
        code.AppendLine("PageSize[] sizes = ReadPageSizes(source);");
        code.AppendLine();
        code.AppendLine("byte[] stamped = Document.Create(document =>");
        code.AppendLine("{");
        code.AppendLine("    for (int number = 1; number <= sizes.Length; number++)");
        code.AppendLine("    {");
        code.AppendLine("        int pageNumber = number;");
        code.AppendLine("        document.Page(page =>");
        code.AppendLine("        {");
        code.AppendLine("            page.Size(sizes[pageNumber - 1]);");
        code.AppendLine("            page.Margin(0);");
        code.AppendLine("            page.DefaultTextStyle(style => style.FontFamily(\"" + DemoFonts.Roboto + "\").FontSize(" + size + "));");
        code.AppendLine("            page.Content().Layers(layers =>");
        code.AppendLine("            {");
        code.AppendLine("                layers.PrimaryLayer().PdfPage(source, pageNumber);");
        if (options.SkipFirstPage)
        {
            code.AppendLine("                if (pageNumber == 1)");
            code.AppendLine("                {");
            code.AppendLine("                    return; // the first page stays bare");
            code.AppendLine("                }");
        }

        code.AppendLine();
        AppendEdge(code, "AlignTop", options.HeaderText, atTop ? Literal(format, offset) : null, atTop ? options.Position : null, headerFirst: true, margin);
        AppendEdge(code, "AlignBottom", options.FooterText, atTop ? null : Literal(format, offset), atTop ? null : options.Position, headerFirst: false, margin);
        code.AppendLine("            });");
        code.AppendLine("        });");
        code.AppendLine("    }");
        code.AppendLine("}).GeneratePdf();");
        return code.ToString();
    }

    private static void AppendEdge(StringBuilder code, string edge, string text, string? numberExpression, PageNumberPosition? position, bool headerFirst, string margin)
    {
        bool hasText = !string.IsNullOrWhiteSpace(text);
        if (!hasText && numberExpression is null)
        {
            return;
        }

        string textLine = "                    column.Item().AlignCenter().Text(" + Quote(text) + ");";
        string numberLine = numberExpression is null || position is null
            ? string.Empty
            : "                    column.Item()." + Align(position.Value) + "().Text(" + numberExpression + ");";

        code.AppendLine("                layers.Layer()." + edge + "().Padding(" + margin + ").Column(column =>");
        code.AppendLine("                {");
        foreach (string line in headerFirst ? new[] { hasText ? textLine : string.Empty, numberLine } : [numberLine, hasText ? textLine : string.Empty])
        {
            if (line.Length > 0)
            {
                code.AppendLine(line);
            }
        }

        code.AppendLine("                });");
    }

    private static string Align(PageNumberPosition position) => position switch
    {
        PageNumberPosition.TopLeft or PageNumberPosition.BottomLeft => "AlignLeft",
        PageNumberPosition.TopCenter or PageNumberPosition.BottomCenter => "AlignCenter",
        _ => "AlignRight",
    };

    /// <summary>The format as a C# interpolated string: <c>{n}</c> and <c>{total}</c> become expressions over the page number.</summary>
    private static string Literal(string format, int offset)
    {
        string suffix = offset == 0 ? string.Empty : " + " + offset.ToString(CultureInfo.InvariantCulture);
        StringBuilder literal = new("$\"");
        int start = 0;
        foreach (Match token in Tokens().Matches(format))
        {
            literal.Append(EscapeInterpolated(format[start..token.Index]));
            literal.Append(token.Value == "{n}" ? "{pageNumber" + suffix + "}" : "{sizes.Length" + suffix + "}");
            start = token.Index + token.Length;
        }

        literal.Append(EscapeInterpolated(format[start..])).Append('"');
        return literal.ToString();
    }

    private static string EscapeInterpolated(string text) =>
        Escape(text).Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal);

    [GeneratedRegex(@"\{n\}|\{total\}")]
    private static partial Regex Tokens();

    private static string Quote(string text) => "\"" + Escape(text) + "\"";

    private static string Escape(string text) => text
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal)
        .Replace("\r", "\\r", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal);

    private static void AddText(ColumnDescriptor column, string text, PageNumberPosition position, float fontSize)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        IContainer item = column.Item();
        item = position switch
        {
            PageNumberPosition.TopLeft or PageNumberPosition.BottomLeft => item.AlignLeft(),
            PageNumberPosition.TopCenter or PageNumberPosition.BottomCenter => item.AlignCenter(),
            _ => item.AlignRight(),
        };
        item.Text(text).FontFamily(DemoFonts.Roboto).FontSize(fontSize);
    }

    private static void Validate(PageNumbersOptions options)
    {
        if (!(options.FontSize is >= PageNumbersOptions.MinFontSize and <= PageNumbersOptions.MaxFontSize))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.FontSize, "The font size must be between 6 and 48 points.");
        }

        if (options.StartNumber is < 0 or > PageNumbersOptions.MaxStartNumber)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.StartNumber, "The start number must be between 0 and 1,000,000.");
        }

        foreach (string text in new[] { options.Format ?? string.Empty, options.HeaderText ?? string.Empty, options.FooterText ?? string.Empty })
        {
            if (text.Length > PageNumbersOptions.MaxTextLength)
            {
                throw new ArgumentOutOfRangeException(nameof(options), text.Length, "A text can have at most 200 characters.");
            }
        }
    }
}
