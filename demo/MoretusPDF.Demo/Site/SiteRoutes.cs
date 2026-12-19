using System.Reflection;

namespace MoretusPDF.Demo.Site;

/// <summary>An indexable route of the site.</summary>
/// <param name="Title">The browser tab's and the link preview's title.</param>
/// <param name="Description">What search engines and link previews show under the title.</param>
/// <param name="Heading">The page's h1.</param>
/// <param name="Lead">The line under the heading.</param>
/// <param name="Url">The route's absolute URL on the published site (its canonical URL).</param>
public sealed record SiteRoute(string Title, string Description, string Heading, string Lead, Uri Url);

/// <summary>
/// The site's indexable routes, from the SiteRoute list in Site/Site.targets (the one place they are written, which
/// the build passes in as assembly metadata). The publish writes each one's static entry point from the same list.
/// </summary>
public static class SiteRoutes
{
    // Declared first: the properties below read it during type initialization.
    private static readonly Dictionary<string, string> RouteValues = typeof(SiteRoutes).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Where(attribute => attribute.Value is not null)
        .ToDictionary(attribute => attribute.Key, attribute => attribute.Value!, StringComparer.Ordinal);

    /// <summary>The published site's absolute URL, ending with a slash.</summary>
    public static Uri SiteUrl { get; } = new(RouteValues["SiteUrl"]);

    public static SiteRoute Home { get; } = Read("/");

    public static SiteRoute Invoice { get; } = Read("/invoice");

    public static SiteRoute Merge { get; } = Read("/merge");

    public static SiteRoute Inspect { get; } = Read("/inspect");
    public static SiteRoute PageLayout { get; } = Read("/page-layout");
    public static SiteRoute PageNumbers { get; } = Read("/page-numbers");

    public static SiteRoute Metadata { get; } = Read("/metadata");

    public static SiteRoute Watermark { get; } = Read("/watermark");

    public static SiteRoute Protect { get; } = Read("/protect");

    public static SiteRoute Gallery { get; } = Read("/gallery");

    public static SiteRoute ImagesToPdf { get; } = Read("/images-to-pdf");

    public static SiteRoute CsvToPdf { get; } = Read("/csv-to-pdf");

    public static SiteRoute MailMerge { get; } = Read("/mail-merge");

    public static SiteRoute Organize { get; } = Read("/organize");

    public static SiteRoute Labels { get; } = Read("/labels");

    private static SiteRoute Read(string route) => new(
        RouteValues["SiteRoute.Title:" + route],
        RouteValues["SiteRoute.Description:" + route],
        RouteValues["SiteRoute.Heading:" + route],
        RouteValues["SiteRoute.Lead:" + route],
        new Uri(SiteUrl, route.TrimStart('/')));

    public static SiteRoute MarkdownToPdf { get; } = Read("/markdown-to-pdf");
}
