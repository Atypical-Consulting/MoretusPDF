using MoretusPDF.Demo.Documents.Overlay;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using PageSize = MoretusPDF.Infrastructure.PageSize;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>How the pages of the source are laid out.</summary>
public enum LayoutMode
{
    /// <summary>Several pages per sheet, in a grid.</summary>
    NUp,

    /// <summary>A saddle-stitch booklet: two pages per side, ordered so that a duplex print folds into a booklet.</summary>
    Booklet,

    /// <summary>Every page resized to the paper, keeping its aspect ratio.</summary>
    Fit,
}

/// <summary>The paper the pages are laid out on.</summary>
public enum PaperFormat
{
    /// <summary>ISO A4, 210 x 297 mm.</summary>
    A4,

    /// <summary>US Letter, 8.5 x 11 in.</summary>
    Letter,
}

/// <summary>The settings of <see cref="PageLayout.Create"/>.</summary>
public sealed record PageLayoutOptions
{
    /// <summary>What to do with the pages.</summary>
    public LayoutMode Mode { get; init; } = LayoutMode.NUp;

    /// <summary>The paper of the output.</summary>
    public PaperFormat Paper { get; init; } = PaperFormat.A4;

    /// <summary>N-up only: 2, 4, 6 or 9 pages per sheet.</summary>
    public int PagesPerSheet { get; init; } = 4;

    /// <summary>N-up only: whether the pages read along the rows or down the columns.</summary>
    public ReadingOrder Order { get; init; } = ReadingOrder.RowFirst;

    /// <summary>N-up and booklet: draws a thin border around each page.</summary>
    public bool Borders { get; init; }

    /// <summary>N-up and booklet: the space between pages, in points (0 to <see cref="PageLayout.MaxGap"/>).</summary>
    public float Gap { get; init; } = PageLayout.DefaultGap;
}

/// <summary>
/// Lays the pages of an existing PDF out for printing: several per sheet, as a folded booklet, or each resized to one
/// paper size. Every page of the source is drawn unchanged as vector graphics with
/// <see cref="ElementExtensions.PdfPage"/> inside a grid of <c>Row</c> and <c>Column</c> cells, so text and images stay
/// sharp.
/// </summary>
/// <remarks>
/// <para>The pages are redrawn, not edited: links, annotations, form fields and bookmarks of the source are not kept.</para>
/// <para>Page sizes are read with PdfPig, which the Studio loads on demand: call this only from a tool whose catalog
/// entry sets <c>NeedsPdfReader</c>. Deterministic: the same PDF and options give the same bytes.</para>
/// </remarks>
public static class PageLayout
{
    /// <summary>The most pages a source may have: the generation holds the browser's only thread.</summary>
    public const int MaxPages = 200;

    /// <summary>The default space between pages, in points.</summary>
    public const float DefaultGap = 8;

    /// <summary>The largest gap, in points.</summary>
    public const float MaxGap = 40;

    private const float Margin = 24;
    private const float BorderWidth = 0.5f;
    private const string BorderColor = "#6B7280";

    /// <summary>Returns the laid-out PDF.</summary>
    /// <exception cref="InvalidDataException">The bytes are not a readable PDF, it has no page or more than <see cref="MaxPages"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The pages per sheet or the gap is out of range.</exception>
    public static byte[] Create(byte[] pdf, PageLayoutOptions options)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(options);
        if (!float.IsFinite(options.Gap))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Gap, "The gap must be a finite number.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(options.Gap);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.Gap, MaxGap);

        IReadOnlyList<PageDimensions> pages = PageOverlay.Measure(pdf);
        if (pages.Count > MaxPages)
        {
            throw new InvalidDataException($"This PDF has {pages.Count} pages: the layout tool takes up to {MaxPages}.");
        }

        PageSize sheet = options.Paper == PaperFormat.A4 ? PageSizes.A4 : PageSizes.Letter;
        Document document = options.Mode switch
        {
            LayoutMode.NUp => Grids(pdf, sheet, options, Imposition.NUp(pages.Count, options.PagesPerSheet, options.Order), Imposition.Grid(options.PagesPerSheet), Imposition.IsLandscape(options.PagesPerSheet)),
            LayoutMode.Booklet => Grids(pdf, sheet, options, [.. Imposition.Booklet(pages.Count).Chunk(2)], (2, 1), true),
            _ => Fit(pdf, sheet, pages),
        };

        return document.WithMetadata(new DocumentMetadata { Title = "Page layout", Creator = "MoretusPDF Studio" }).GeneratePdf();
    }

    /// <summary>One sheet per entry of <paramref name="sheets"/>, its slots laid out in <paramref name="grid"/> cells.</summary>
    private static Document Grids(byte[] pdf, PageSize paper, PageLayoutOptions options, IReadOnlyList<int[]> sheets, (int Columns, int Rows) grid, bool landscape)
    {
        PageSize sheet = landscape ? paper.Landscape() : paper.Portrait();
        float gap = options.Gap;
        float cellWidth = (sheet.Width - (2 * Margin) - (gap * (grid.Columns - 1))) / grid.Columns;
        float cellHeight = (sheet.Height - (2 * Margin) - (gap * (grid.Rows - 1))) / grid.Rows;

        return Document.Create(container =>
        {
            foreach (int[] slots in sheets)
            {
                container.Page(page =>
                {
                    page.Size(sheet);
                    page.Margin(Margin);
                    page.Content().Column(rows =>
                    {
                        rows.Spacing(gap);
                        for (int r = 0; r < grid.Rows; r++)
                        {
                            int rowStart = r * grid.Columns;
                            rows.Item().Height(cellHeight).Row(row =>
                            {
                                row.Spacing(gap);
                                for (int c = 0; c < grid.Columns; c++)
                                {
                                    int source = slots[rowStart + c];
                                    row.ConstantItem(cellWidth).Height(cellHeight).Element(cell => Place(cell, pdf, source, options.Borders));
                                }
                            });
                        }
                    });
                });
            }
        });
    }

    /// <summary>Draws the page in the middle of the cell, as large as fits; nothing for <see cref="Imposition.Blank"/>.</summary>
    private static void Place(IContainer cell, byte[] pdf, int pageNumber, bool border)
    {
        if (pageNumber == Imposition.Blank)
        {
            return;
        }

        IContainer slot = cell.AlignCenter().AlignMiddle();
        if (border)
        {
            slot = slot.Border(BorderWidth, BorderColor);
        }

        slot.PdfPage(pdf, pageNumber);
    }

    /// <summary>One sheet per page, portrait or landscape like the page it holds, which fills it keeping its proportions.</summary>
    private static Document Fit(byte[] pdf, PageSize paper, IReadOnlyList<PageDimensions> pages) => Document.Create(container =>
    {
        for (int index = 0; index < pages.Count; index++)
        {
            int pageNumber = index + 1;
            PageSize sheet = pages[index].Width > pages[index].Height ? paper.Landscape() : paper.Portrait();
            container.Page(page =>
            {
                page.Size(sheet);
                page.Margin(0);
                page.Content().AlignCenter().AlignMiddle().PdfPage(pdf, pageNumber);
            });
        }
    });
}
