namespace MoretusPDF.Demo.Services;

/// <summary>
/// A tool of MoretusPDF Studio, as the Home grid, the navbar's Tools menu and the search palette show it. Its title,
/// description, link text and keywords are in the interface language: <see cref="ToolTexts"/>.
/// </summary>
/// <param name="Id">Stable identifier, e.g. "merge": what <see cref="Workspace"/> addresses files to.</param>
/// <param name="Category">
/// The id of the group the tool is listed under, the same in every language ("Create"); groups appear in the order of
/// their first tool. <see cref="ToolTexts.Category"/> gives its name.
/// </param>
/// <param name="Route">The page's route as written in Site/Site.targets, e.g. "/merge".</param>
/// <param name="Icon">A <c>UiIcon</c> name.</param>
public sealed record ToolInfo(string Id, string Category, string Route, string Icon)
{
    /// <summary>
    /// The start of the tool's keys in Resources/Services/ToolCatalog.resx: its id in PascalCase, "ImagesToPdf" for
    /// images-to-pdf, whose texts are ImagesToPdf.Title, .Description, .Action and .Keywords (<see cref="ToolTexts"/>).
    /// </summary>
    public string Key => string.Concat(Id.Split('-').Select(word => char.ToUpperInvariant(word[0]) + word[1..]));

    /// <summary>
    /// Media types the tool takes as input from another tool's result ("Continue with..."), e.g. "application/pdf".
    /// Empty: the tool takes no file.
    /// </summary>
    public IReadOnlyList<string> Accepts { get; init; } = [];

    /// <summary>
    /// The page reads PDFs with PdfPig: the router loads PdfPig (lazily, see App.razor) before showing it, so no
    /// other page pays for the download.
    /// </summary>
    public bool NeedsPdfReader { get; init; }

    /// <summary>The route relative to the base href, for a link in English: "merge" (<c>Locale.Href</c> gives it in the page's language).</summary>
    public string Href => Route.TrimStart('/');

    /// <summary>True when the tool takes a file of this media type.</summary>
    public bool AcceptsMediaType(string mediaType) => Accepts.Contains(mediaType, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The page parses Markdown with Markdig: the router loads Markdig (lazily, see App.razor) before showing it, so no
    /// other page pays for the download.
    /// </summary>
    public bool NeedsMarkdown { get; init; }
}

/// <summary>
/// Every tool of the Studio, in one place: the Home tools grid, the navbar's Tools menu, the Ctrl+K palette, the
/// "Continue with..." menu and the router's lazy loading all read this list.
/// </summary>
/// <remarks>
/// Adding a tool, in English, French and Dutch (the demo section of the repository's README.md says the same):
/// <list type="number">
/// <item>An entry here, and its texts under its <see cref="ToolInfo.Key"/> in Resources/Services/ToolCatalog.resx,
/// ToolCatalog.fr.resx and ToolCatalog.nl.resx: Key.Title, Key.Description, Key.Action and Key.Keywords
/// (<see cref="ToolTexts"/>).</item>
/// <item>Its page in Pages/, answering <c>@page "/x"</c>, <c>@page "/fr/x"</c> and <c>@page "/nl/x"</c>, with
/// <c>@inject IStringLocalizer&lt;Page&gt; L</c> and its texts in Resources/Pages/Page.resx, Page.fr.resx and
/// Page.nl.resx (a value meant to stay English in a translation carries the comment <c>keep</c>).</item>
/// <item>Its route in Site/Site.targets (SiteRoute: title, description, heading, lead), its French and Dutch texts in
/// Site/Site.i18n.targets (SiteRouteText fr:/x and nl:/x), and a static property in Site/SiteRoutes.cs, which the page
/// passes to SiteHead.</item>
/// <item>Its icon, a case of Components/UiIcon.razor.</item>
/// <item>The demo tests: ToolCatalogTests, SiteRoutesTests and ResourceCompletenessTests fail on anything missing.</item>
/// </list>
/// </remarks>
public static class ToolCatalog
{
    /// <summary>The media type of a PDF file.</summary>
    public const string Pdf = "application/pdf";

    /// <summary>Every tool, in display order.</summary>
    public static IReadOnlyList<ToolInfo> All { get; } =
    [
        new("invoice", "Create", "/invoice", "invoice"),
        new("images-to-pdf", "Create", "/images-to-pdf", "image"),
        new("csv-to-pdf", "Create", "/csv-to-pdf", "table"),
        new("labels", "Create", "/labels", "qr"),
        new("mail-merge", "Create", "/mail-merge", "files"),
        new("markdown-to-pdf", "Create", "/markdown-to-pdf", "file") { NeedsMarkdown = true },
        new("merge", "Organize", "/merge", "merge") { Accepts = [Pdf], NeedsPdfReader = true },
        new("organize", "Organize", "/organize", "files") { Accepts = [Pdf], NeedsPdfReader = true },
        new("inspect", "Organize", "/inspect", "search") { Accepts = [Pdf], NeedsPdfReader = true },
        new("page-layout", "Organize", "/page-layout", "layout") { Accepts = [Pdf], NeedsPdfReader = true },
        new("metadata", "Organize", "/metadata", "info") { Accepts = [Pdf], NeedsPdfReader = true },
        new("page-numbers", "Edit", "/page-numbers", "hash") { Accepts = [Pdf], NeedsPdfReader = true },
        new("watermark", "Edit", "/watermark", "stamp") { Accepts = [Pdf], NeedsPdfReader = true },
        new("protect", "Edit", "/protect", "lock") { Accepts = [Pdf], NeedsPdfReader = true },
        new("forms", "Edit", "/forms", "form") { Accepts = [Pdf], NeedsPdfReader = true },
        new("sign", "Edit", "/sign", "lock") { Accepts = [Pdf], NeedsPdfReader = true },
        new("gallery", "Learn", "/gallery", "gallery"),
    ];

    /// <summary>The tools grouped by category, the groups in the order of their first tool.</summary>
    public static IEnumerable<IGrouping<string, ToolInfo>> ByCategory() => All.GroupBy(tool => tool.Category, StringComparer.Ordinal);

    /// <summary>The tool with this id, or null.</summary>
    public static ToolInfo? Find(string id) => All.FirstOrDefault(tool => string.Equals(tool.Id, id, StringComparison.Ordinal));

    /// <summary>
    /// The tool whose page is at <paramref name="path"/>, a path relative to the base href ("merge", "/merge/",
    /// "merge?x=1", "fr/merge" in another language), or null.
    /// </summary>
    public static ToolInfo? FindByPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string route = UiLanguages.PagePath(path).Trim('/');
        return All.FirstOrDefault(tool => string.Equals(tool.Href, route, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The tools that take a file of this media type, in display order.</summary>
    public static IReadOnlyList<ToolInfo> Accepting(string mediaType) => [.. All.Where(tool => tool.AcceptsMediaType(mediaType))];
}
