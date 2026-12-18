namespace MoretusPDF.Demo.Documents.Pages;

/// <summary>
/// The pages of a document as the user is arranging them: order, rotation, deletion and selection. It is plain
/// in-memory state, never a PDF: applying it to the bytes is up to whoever listens to the changes.
/// </summary>
public sealed class PageList
{
    private readonly List<PageState> pages;
    private readonly HashSet<int> selected = [];
    private int? anchor;

    /// <summary>Creates a list with <paramref name="pageCount"/> untouched pages, in source order.</summary>
    public PageList(int pageCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pageCount);
        pages = [.. Enumerable.Range(1, pageCount).Select(number => new PageState(number))];
        SourceCount = pageCount;
    }

    /// <summary>The number of source pages the list was made from, deleted ones included.</summary>
    public int SourceCount { get; private set; }

    /// <summary>
    /// Adds <paramref name="pageCount"/> untouched pages at the end, numbered after <see cref="SourceCount"/>: the
    /// source document grew (more files laid end to end) and the arrangement so far stays as it is.
    /// </summary>
    public void Append(int pageCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pageCount);
        pages.AddRange(Enumerable.Range(SourceCount + 1, pageCount).Select(number => new PageState(number)));
        SourceCount += pageCount;
    }

    /// <summary>The pages in their current order.</summary>
    public IReadOnlyList<PageState> Pages => pages;

    /// <summary>The number of pages.</summary>
    public int Count => pages.Count;

    /// <summary>Source page numbers of the selected pages, in the order the pages are shown.</summary>
    public IReadOnlyList<int> Selection => [.. pages.Where(page => selected.Contains(page.SourcePage)).Select(page => page.SourcePage)];

    /// <summary>Whether this page is selected.</summary>
    public bool IsSelected(int sourcePage) => selected.Contains(sourcePage);

    /// <summary>Index of a page in the current order, or -1 when it was deleted.</summary>
    public int IndexOf(int sourcePage) => pages.FindIndex(page => page.SourcePage == sourcePage);

    /// <summary>Selects only this page (a plain click).</summary>
    public void Select(int sourcePage)
    {
        if (IndexOf(sourcePage) < 0)
        {
            return;
        }

        selected.Clear();
        selected.Add(sourcePage);
        anchor = sourcePage;
    }

    /// <summary>Adds the page to the selection, or removes it when it is already in (Ctrl or Cmd click).</summary>
    public void Toggle(int sourcePage)
    {
        if (IndexOf(sourcePage) < 0)
        {
            return;
        }

        if (!selected.Remove(sourcePage))
        {
            selected.Add(sourcePage);
        }

        anchor = sourcePage;
    }

    /// <summary>Selects every page from the last clicked one to this one (Shift click); like <see cref="Select"/> when there is no anchor.</summary>
    public void SelectRange(int sourcePage)
    {
        int to = IndexOf(sourcePage);
        int from = anchor is { } a ? IndexOf(a) : -1;
        if (to < 0)
        {
            return;
        }

        if (from < 0)
        {
            Select(sourcePage);
            return;
        }

        selected.Clear();
        for (int i = Math.Min(from, to); i <= Math.Max(from, to); i++)
        {
            selected.Add(pages[i].SourcePage);
        }
    }

    /// <summary>Selects every page.</summary>
    public void SelectAll()
    {
        selected.Clear();
        selected.UnionWith(pages.Select(page => page.SourcePage));
    }

    /// <summary>Clears the selection.</summary>
    public void ClearSelection()
    {
        selected.Clear();
        anchor = null;
    }

    /// <summary>Adds a quarter turn multiple to the pages; turns accumulate and wrap at 360. Returns whether anything changed.</summary>
    /// <param name="sourcePages">The pages to turn.</param>
    /// <param name="degrees">A multiple of 90, positive for clockwise.</param>
    public bool Rotate(IEnumerable<int> sourcePages, int degrees)
    {
        if (degrees % 90 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(degrees), degrees, "Rotation is a multiple of 90 degrees.");
        }

        HashSet<int> targets = [.. sourcePages];
        bool changed = false;
        for (int i = 0; i < pages.Count; i++)
        {
            if (targets.Contains(pages[i].SourcePage))
            {
                pages[i] = pages[i] with { Rotation = (((pages[i].Rotation + degrees) % 360) + 360) % 360 };
                changed |= degrees % 360 != 0;
            }
        }

        return changed;
    }

    /// <summary>Removes the pages (and drops them from the selection). Returns whether anything was removed.</summary>
    public bool Delete(IEnumerable<int> sourcePages)
    {
        HashSet<int> targets = [.. sourcePages];
        int removed = pages.RemoveAll(page => targets.Contains(page.SourcePage));
        selected.ExceptWith(targets);
        if (anchor is { } a && targets.Contains(a))
        {
            anchor = null;
        }

        return removed > 0;
    }

    /// <summary>
    /// Moves the pages one place towards the start (<paramref name="offset"/> -1) or the end (+1), keeping their relative
    /// order; a block that already touches the edge stays. Returns whether the order changed.
    /// </summary>
    public bool MoveBy(IEnumerable<int> sourcePages, int offset)
    {
        if (offset is not (-1 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(offset), offset, "Pages move one place at a time.");
        }

        HashSet<int> targets = [.. sourcePages];
        bool changed = false;
        if (offset < 0)
        {
            for (int i = 1; i < pages.Count; i++)
            {
                if (targets.Contains(pages[i].SourcePage) && !targets.Contains(pages[i - 1].SourcePage))
                {
                    (pages[i - 1], pages[i]) = (pages[i], pages[i - 1]);
                    changed = true;
                }
            }
        }
        else
        {
            for (int i = pages.Count - 2; i >= 0; i--)
            {
                if (targets.Contains(pages[i].SourcePage) && !targets.Contains(pages[i + 1].SourcePage))
                {
                    (pages[i + 1], pages[i]) = (pages[i], pages[i + 1]);
                    changed = true;
                }
            }
        }

        return changed;
    }

    /// <summary>
    /// Drops the pages next to <paramref name="targetPage"/>: before it when it comes earlier than the first dragged
    /// page, after it otherwise, so a drag always lands where it was released. The dragged pages keep their relative order.
    /// </summary>
    public bool MoveTo(IEnumerable<int> sourcePages, int targetPage)
    {
        HashSet<int> targets = [.. sourcePages];
        int targetIndex = IndexOf(targetPage);
        List<PageState> moving = [.. pages.Where(page => targets.Contains(page.SourcePage))];
        if (targetIndex < 0 || moving.Count == 0 || targets.Contains(targetPage))
        {
            return false;
        }

        bool before = targetIndex < pages.FindIndex(page => targets.Contains(page.SourcePage));
        List<PageState> reordered = [.. pages.Where(page => !targets.Contains(page.SourcePage))];
        int at = reordered.FindIndex(page => page.SourcePage == targetPage) + (before ? 0 : 1);
        reordered.InsertRange(at, moving);
        if (reordered.SequenceEqual(pages))
        {
            return false;
        }

        pages.Clear();
        pages.AddRange(reordered);
        return true;
    }
}
