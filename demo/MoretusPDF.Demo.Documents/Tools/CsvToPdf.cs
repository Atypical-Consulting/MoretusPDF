using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>How <see cref="CsvToPdf"/> lays the table out.</summary>
public sealed class CsvToPdfOptions
{
    /// <summary>The longest title, in characters.</summary>
    public const int MaxTitleLength = 200;

    /// <summary>The smallest font size, in points.</summary>
    public const float MinFontSize = 6;

    /// <summary>The largest font size, in points.</summary>
    public const float MaxFontSize = 14;

    /// <summary>A heading above the table; none when empty.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>A4 turned on its side.</summary>
    public bool Landscape { get; set; }

    /// <summary>Every other row is shaded.</summary>
    public bool ZebraRows { get; set; } = true;

    /// <summary>"Page x of y" at the foot of every page.</summary>
    public bool PageNumbers { get; set; } = true;

    /// <summary>The size of the text, in points.</summary>
    public float FontSize { get; set; } = 9;

    internal void Validate()
    {
        if ((Title ?? string.Empty).Length > MaxTitleLength)
        {
            throw new ArgumentOutOfRangeException(nameof(Title), $"The title has at most {MaxTitleLength} characters.");
        }

        if (!(FontSize >= MinFontSize && FontSize <= MaxFontSize))
        {
            throw new ArgumentOutOfRangeException(nameof(FontSize), FontSize, $"The font size is between {MinFontSize} and {MaxFontSize} points.");
        }
    }
}

/// <summary>
/// Turns a <see cref="CsvTable"/> into a PDF table (the library's <c>Table</c>): columns sized from their content, the
/// header repeated on every page, numeric columns right-aligned. Pure: the same table and options give the same bytes.
/// Needs the demo fonts (<see cref="DemoFonts"/>) to be registered.
/// </summary>
public static class CsvToPdf
{
    private const string Accent = "#0F4C5C";
    private const string Rule = "#E5E7EB";
    private const string HeaderFill = "#F3F4F6";
    private const string ZebraFill = "#F9FAFB";
    private const int MinWeight = 4;
    private const int MaxWeight = 40;
    private const int SampledRows = 500;

    /// <summary>Above this many columns (or content weight) a portrait page gets tight and landscape is suggested.</summary>
    private const int PortraitWeightLimit = 90;

    /// <summary>The relative width of every column: its longest sampled cell in characters, between 4 and 40.</summary>
    public static IReadOnlyList<int> ColumnWeights(CsvTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return [.. Enumerable.Range(0, table.ColumnCount).Select(column =>
        {
            int longest = table.Rows.Take(SampledRows).Select(row => LongestLine(row[column])).DefaultIfEmpty(0).Max();
            longest = Math.Max(longest, LongestLine(table.Headers[column]));
            return Math.Clamp(longest, MinWeight, MaxWeight);
        })];
    }

    /// <summary>True when the table is wide enough that landscape reads better than a portrait page.</summary>
    public static bool SuggestLandscape(CsvTable table) => ColumnWeights(table).Sum() > PortraitWeightLimit;

    /// <summary>Whether each column is right-aligned: true for a numeric column.</summary>
    public static IReadOnlyList<bool> NumericColumns(CsvTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return [.. Enumerable.Range(0, table.ColumnCount).Select(table.IsNumericColumn)];
    }

    /// <summary>Builds the PDF.</summary>
    /// <exception cref="CsvException">The table has no column.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is out of range.</exception>
    public static byte[] Create(CsvTable table, CsvToPdfOptions options)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        if (table.ColumnCount == 0)
        {
            throw new CsvException("There is no data: paste or drop some CSV.");
        }

        IReadOnlyList<int> weights = ColumnWeights(table);
        IReadOnlyList<bool> numeric = NumericColumns(table);
        string title = (options.Title ?? string.Empty).Trim();
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(options.Landscape ? PageSizes.A4.Landscape() : PageSizes.A4.Portrait());
                page.Margin(1.5f, Unit.Centimetre);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(style => style.FontSize(options.FontSize).FontFamily(DemoFonts.Roboto).FontColor("#1F2937"));
                page.Content().Column(column =>
                {
                    column.Spacing(10);
                    if (title.Length > 0)
                    {
                        column.Item().Text(title).FontSize(16).Bold().FontColor(Accent);
                    }

                    column.Item().Table(grid =>
                    {
                        grid.ColumnsDefinition(columns =>
                        {
                            foreach (int weight in weights)
                            {
                                columns.RelativeColumn(weight);
                            }
                        });

                        if (table.HasHeader)
                        {
                            grid.Header(header =>
                            {
                                for (int c = 0; c < table.ColumnCount; c++)
                                {
                                    IContainer box = header.Cell().Background(HeaderFill).BorderBottom(1).BorderColor(Accent).PaddingVertical(4).PaddingHorizontal(4);
                                    (numeric[c] ? box.AlignRight() : box.AlignLeft()).Text(table.Headers[c]).SemiBold();
                                }
                            });
                        }

                        for (int r = 0; r < table.Rows.Count; r++)
                        {
                            bool shaded = options.ZebraRows && r % 2 == 1;
                            for (int c = 0; c < table.ColumnCount; c++)
                            {
                                IContainer box = grid.Cell().Background(shaded ? ZebraFill : Colors.White).BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(3).PaddingHorizontal(4);
                                (numeric[c] ? box.AlignRight() : box.AlignLeft()).Text(table.Rows[r][c]);
                            }
                        }
                    });
                });

                if (options.PageNumbers)
                {
                    page.Footer().PaddingTop(6).AlignCenter().Text(text =>
                    {
                        text.DefaultTextStyle(style => style.FontSize(8).FontColor("#6B7280"));
                        text.Span("Page ");
                        text.CurrentPageNumber();
                        text.Span(" of ");
                        text.TotalPages();
                    });
                }
            });
        }).GeneratePdf();
    }

    private static int LongestLine(string cell) => cell.Split('\n').Select(line => line.TrimEnd('\r').Length).Max();
}
