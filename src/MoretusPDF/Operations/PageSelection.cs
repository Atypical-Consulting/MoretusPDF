using System.Globalization;

namespace MoretusPDF.Operations;

/// <summary>
/// An ordered list of 1-based page numbers to take from a document, in the order given. A page may
/// appear more than once: each occurrence becomes its own page in the output.
/// </summary>
public sealed class PageSelection
{
    private readonly (int First, int? Last)[] ranges;

    private PageSelection((int First, int? Last)[] ranges) => this.ranges = ranges;

    /// <summary>Selects the given pages, in this order (repeats allowed).</summary>
    /// <param name="pages">1-based page numbers.</param>
    /// <exception cref="ArgumentException">No page is given.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A page number is lower than 1.</exception>
    public static PageSelection Of(params int[] pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        if (pages.Length == 0)
        {
            throw new ArgumentException("A page selection needs at least one page.", nameof(pages));
        }

        foreach (int page in pages)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(page, 1, nameof(pages));
        }

        return new PageSelection([.. pages.Select(page => (page, (int?)page))]);
    }

    /// <summary>
    /// Reads a comma-separated list of pages and ranges, such as <c>"1-3,5,8-"</c>: <c>n</c> is one
    /// page, <c>n-m</c> the pages n to m, and <c>n-</c> the pages from n to the last one. Spaces
    /// around items are ignored.
    /// </summary>
    /// <exception cref="FormatException">The text is empty, an item is not a page or range, a page is lower than 1, or a range ends before it starts.</exception>
    public static PageSelection Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string[] items = text.Split(',');
        (int First, int? Last)[] ranges = new (int, int?)[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            string item = items[i].Trim();
            int dash = item.IndexOf('-', StringComparison.Ordinal);
            int first = Page(dash < 0 ? item : item[..dash], text);
            int? last = dash < 0 ? first : item[(dash + 1)..].Trim() is { Length: > 0 } end ? Page(end, text) : null;
            if (last < first)
            {
                throw new FormatException($"The range '{item}' in the page selection '{text}' ends before it starts.");
            }

            ranges[i] = (first, last);
        }

        return new PageSelection(ranges);
    }

    /// <summary>The selection in the <see cref="Parse"/> syntax.</summary>
    public override string ToString() => string.Join(',', ranges.Select(range => range switch
    {
        (int first, null) => $"{first.ToString(CultureInfo.InvariantCulture)}-",
        (int first, int last) when first == last => first.ToString(CultureInfo.InvariantCulture),
        (int first, int last) => $"{first.ToString(CultureInfo.InvariantCulture)}-{last.ToString(CultureInfo.InvariantCulture)}",
    }));

    /// <summary>
    /// The 1-based page numbers this selection stands for in a document of <paramref name="pageCount"/>
    /// pages, or false with the reason when a page is outside the document.
    /// </summary>
    internal bool TryResolve(int pageCount, out IReadOnlyList<int> pages, out string reason)
    {
        List<int> resolved = [];
        foreach ((int first, int? last) in ranges)
        {
            int end = last ?? pageCount;
            if (Math.Max(first, end) > pageCount)
            {
                pages = [];
                reason = $"Page {Math.Max(first, end).ToString(CultureInfo.InvariantCulture)} is outside the document, which has {pageCount.ToString(CultureInfo.InvariantCulture)} page(s).";
                return false;
            }

            for (int page = first; page <= end; page++)
            {
                resolved.Add(page);
            }
        }

        pages = resolved;
        reason = string.Empty;
        return true;
    }

    private static int Page(string text, string selection) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int page) && page >= 1
            ? page
            : throw new FormatException($"'{text.Trim()}' in the page selection '{selection}' is not a page number (1 or more).");
}
