using System.Globalization;
using MoretusPDF.Demo.Documents.Pages;
using MoretusPDF.Operations;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>A readable PDF the organize tool takes pages from.</summary>
/// <param name="FileName">The file name, as the visitor added it.</param>
/// <param name="Pdf">The file's bytes, never changed.</param>
/// <param name="PageCount">Its number of pages.</param>
public sealed record OrganizeSource(string FileName, byte[] Pdf, int PageCount);

/// <summary>One page of the result: which file, which of its pages, and the turn the visitor added.</summary>
/// <param name="Source">Index of the file in <see cref="OrganizePlan.Sources"/>.</param>
/// <param name="Page">1-based page number in that file.</param>
/// <param name="Rotation">Clockwise degrees added to the page's own rotation: 0, 90, 180 or 270.</param>
public sealed record OrganizePage(int Source, int Page, int Rotation = 0);

/// <summary>Pages of one file appended in one piece, with one rotation: one <see cref="MergeDocument"/>.</summary>
/// <param name="Source">Index of the file in <see cref="OrganizePlan.Sources"/>.</param>
/// <param name="Pages">Its pages, in order.</param>
/// <param name="Rotation">Clockwise degrees added to each of them.</param>
public sealed record OrganizeRun(int Source, PageSelection Pages, int Rotation);

/// <summary>
/// The <see cref="PdfMerger"/> calls that make a plan's PDF. The first pass merges the base file (its kept pages,
/// one rotation, with its bookmarks, named destinations, layers and information) and appends the other runs, each
/// file once; when that order is not the plan's, a second pass merges the result alone with <see cref="Order"/> as its
/// page selection.
/// Pages are copied, never redrawn, in both passes.
/// </summary>
/// <param name="BaseSource">Index of the base file: the file with the most pages in the plan.</param>
/// <param name="BasePages">The base file's pages taken in the first pass, in plan order.</param>
/// <param name="BaseRotation">Clockwise degrees added to every one of them.</param>
/// <param name="Appended">
/// Each other file's pages as one run, files in order of first appearance; then the pages turned unlike the rest of
/// their file, one run per stretch of the same file and rotation.
/// </param>
/// <param name="Order">The second pass's page selection, or null when the first pass is already in plan order.</param>
public sealed record OrganizeMerge(int BaseSource, PageSelection BasePages, int BaseRotation, IReadOnlyList<OrganizeRun> Appended, PageSelection? Order);

/// <summary>
/// The pages of the organize tool's result, in order: each one a page of one of the files, with the turn the visitor
/// added. It is a plain model; <see cref="Compile"/> maps it onto <see cref="PdfMerger"/>, so links, annotations,
/// form fields and the main file's bookmarks survive.
/// </summary>
public sealed class OrganizePlan
{
    /// <summary>Creates a plan, checking that every page exists.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A page names a file or a page that is not there, or a rotation that is not a quarter turn.</exception>
    public OrganizePlan(IReadOnlyList<OrganizeSource> sources, IReadOnlyList<OrganizePage> pages)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(pages);
        foreach (OrganizePage page in pages)
        {
            if (page.Source < 0 || page.Source >= sources.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(pages), page, $"There is no file {page.Source}.");
            }

            if (page.Page < 1 || page.Page > sources[page.Source].PageCount)
            {
                throw new ArgumentOutOfRangeException(nameof(pages), page, $"{sources[page.Source].FileName} has no page {page.Page}.");
            }

            if (page.Rotation is not (0 or 90 or 180 or 270))
            {
                throw new ArgumentOutOfRangeException(nameof(pages), page, "A rotation is 0, 90, 180 or 270 degrees.");
            }
        }

        Sources = sources;
        Pages = pages;
    }

    /// <summary>The files, in the order they were added.</summary>
    public IReadOnlyList<OrganizeSource> Sources { get; }

    /// <summary>The pages of the result, in order.</summary>
    public IReadOnlyList<OrganizePage> Pages { get; }

    /// <summary>Every page of every file, files in order, none turned.</summary>
    public static OrganizePlan Everything(IReadOnlyList<OrganizeSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        return new OrganizePlan(sources, [.. sources.SelectMany((source, index) => Enumerable.Range(1, source.PageCount).Select(page => new OrganizePage(index, page)))]);
    }

    /// <summary>
    /// The plan for a page grid showing <see cref="Everything"/> as one document: page n of that document is page n
    /// of the files laid end to end.
    /// </summary>
    public static OrganizePlan FromPreview(IReadOnlyList<OrganizeSource> sources, IEnumerable<PageState> pages)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(pages);
        return new OrganizePlan(sources, [.. pages.Select(page => Locate(sources, page.SourcePage) with { Rotation = page.Rotation })]);
    }

    /// <summary>The file and page behind page <paramref name="previewPage"/> of the files laid end to end.</summary>
    public static OrganizePage Locate(IReadOnlyList<OrganizeSource> sources, int previewPage)
    {
        ArgumentNullException.ThrowIfNull(sources);
        int page = previewPage;
        for (int index = 0; index < sources.Count; index++)
        {
            if (page >= 1 && page <= sources[index].PageCount)
            {
                return new OrganizePage(index, page);
            }

            page -= sources[index].PageCount;
        }

        throw new ArgumentOutOfRangeException(nameof(previewPage), previewPage, "The files do not have that many pages.");
    }

    /// <summary>The pages at these 0-based positions, in display order whatever the order given.</summary>
    public OrganizePlan Take(IEnumerable<int> positions)
    {
        ArgumentNullException.ThrowIfNull(positions);
        return new OrganizePlan(Sources, [.. positions.Distinct().Order().Select(position => Pages[position])]);
    }

    /// <summary>
    /// Maps the plan onto <see cref="PdfMerger"/>. Each file is imported once with the rotation most of its pages
    /// have (the first one's on a tie), so links between its pages keep their targets however the pages are
    /// interleaved; the second pass then sets the order. The base is the file with the most pages in the plan (the
    /// first to appear on a tie): its bookmarks, named destinations and information are the ones the result keeps,
    /// since <see cref="PdfMerger"/> carries only the base document's. A page turned unlike the rest of its file is
    /// imported on its own, because a <see cref="MergeDocument"/> has one rotation: links to or from it lose their
    /// target, and a bookmark to it is dropped.
    /// </summary>
    /// <exception cref="InvalidOperationException">The plan has no page.</exception>
    public OrganizeMerge Compile()
    {
        if (Pages.Count == 0)
        {
            throw new InvalidOperationException("There is no page to put in the PDF.");
        }

        int[] sources = [.. Pages.Select(page => page.Source).Distinct()];
        int baseSource = Majority(Pages.Select(page => page.Source));
        Dictionary<int, int> rotation = sources.ToDictionary(source => source, source => Majority(Pages.Where(page => page.Source == source).Select(page => page.Rotation)));
        bool InMain(int position) => Pages[position].Rotation == rotation[Pages[position].Source];
        IEnumerable<int> MainOf(int source) => Enumerable.Range(0, Pages.Count).Where(position => Pages[position].Source == source && InMain(position));

        // The first pass, as plan positions: the base file's pages, each other file's pages (files in order of first
        // appearance), then the pages turned unlike the rest of their file, in plan order.
        List<int> pool = [.. MainOf(baseSource)];
        List<OrganizeRun> runs = [];
        foreach (int source in sources.Where(source => source != baseSource))
        {
            int[] main = [.. MainOf(source)];
            runs.Add(new OrganizeRun(source, Selection(main.Select(position => Pages[position].Page)), rotation[source]));
            pool.AddRange(main);
        }

        int[] others = [.. Enumerable.Range(0, Pages.Count).Where(position => !InMain(position))];
        for (int start = 0; start < others.Length;)
        {
            OrganizePage first = Pages[others[start]];
            int end = start;
            while (end + 1 < others.Length && Pages[others[end + 1]].Source == first.Source && Pages[others[end + 1]].Rotation == first.Rotation)
            {
                end++;
            }

            runs.Add(new OrganizeRun(first.Source, Selection(others[start..(end + 1)].Select(position => Pages[position].Page)), first.Rotation));
            start = end + 1;
        }

        pool.AddRange(others);

        // Where each page of the plan lands after the first pass.
        int[] order = new int[Pages.Count];
        for (int index = 0; index < pool.Count; index++)
        {
            order[pool[index]] = index + 1;
        }

        bool inOrder = order.Select((value, index) => value == index + 1).All(same => same);
        return new OrganizeMerge(baseSource, Selection(MainOf(baseSource).Select(position => Pages[position].Page)), rotation[baseSource], runs, inOrder ? null : Selection(order));
    }

    /// <summary>The value that occurs most, the first to occur on a tie.</summary>
    private static int Majority(IEnumerable<int> values) =>
        values.Select((value, position) => (value, position))
            .GroupBy(item => item.value)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Min(item => item.position))
            .First().Key;

    /// <summary>The PDF: <see cref="Compile"/> run through <see cref="PdfMerger"/>.</summary>
    /// <exception cref="InvalidOperationException">The plan has no page.</exception>
    /// <exception cref="InvalidDataException">A file cannot be read after all.</exception>
    public byte[] Merge()
    {
        OrganizeMerge merge = Compile();
        IReadOnlyList<MergeDocument> appended = [.. merge.Appended.Select(run => new MergeDocument(Sources[run.Source].Pdf, run.Pages, run.Rotation))];
        MergeResult first = PdfMerger.Merge(
            Sources[merge.BaseSource].Pdf,
            appended.Count == 0 ? [] : [MergeGroup.From(null, appended)],
            new MergeOptions { BasePages = merge.BasePages, BaseRotation = merge.BaseRotation });
        if (first.Skipped.Count > 0)
        {
            SkippedDocument skipped = first.Skipped[0];
            throw new InvalidDataException($"{Sources[merge.Appended[skipped.Position].Source].FileName} cannot be read: {skipped.Reason}");
        }

        return merge.Order is PageSelection order
            ? PdfMerger.Merge(first.Pdf, [], new MergeOptions { BasePages = order }).Pdf
            : first.Pdf;
    }

    /// <summary>The pages as a selection, consecutive ascending pages written as a range ("1-3,7").</summary>
    private static PageSelection Selection(IEnumerable<int> pages)
    {
        List<string> parts = [];
        int[] list = [.. pages];
        for (int start = 0; start < list.Length;)
        {
            int end = start;
            while (end + 1 < list.Length && list[end + 1] == list[end] + 1)
            {
                end++;
            }

            parts.Add(end == start
                ? list[start].ToString(CultureInfo.InvariantCulture)
                : string.Create(CultureInfo.InvariantCulture, $"{list[start]}-{list[end]}"));
            start = end + 1;
        }

        return PageSelection.Parse(string.Join(',', parts));
    }
}
