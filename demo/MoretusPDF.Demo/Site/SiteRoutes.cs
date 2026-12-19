using System.Reflection;
using MoretusPDF.Demo.Services;

namespace MoretusPDF.Demo.Site;

/// <summary>An indexable route of the site, in one language.</summary>
/// <param name="Path">The route as Site.targets lists it, without a language prefix: "/", "/merge".</param>
/// <param name="Language">The language of the texts and the URL.</param>
/// <param name="Title">The browser tab's and the link preview's title.</param>
/// <param name="Description">What search engines and link previews show under the title.</param>
/// <param name="Heading">The page's h1.</param>
/// <param name="Lead">The line under the heading.</param>
/// <param name="Url">The route's absolute URL on the published site in this language (its canonical URL): .../merge, .../fr/merge, .../fr/ for home.</param>
public sealed record SiteRoute(string Path, UiLanguage Language, string Title, string Description, string Heading, string Lead, Uri Url)
{
    /// <summary>The same route in <paramref name="language"/>: its texts and its URL in that language.</summary>
    public SiteRoute For(UiLanguage language) => language == Language ? this : SiteRoutes.Read(Path, language);

    /// <summary>The route's URL in every language, then x-default (the English one): the page's hreflang links.</summary>
    public IReadOnlyList<SiteAlternate> Alternates =>
    [
        .. UiLanguages.All.Select(language => new SiteAlternate(UiLanguages.Code(language), For(language).Url)),
        new SiteAlternate("x-default", For(UiLanguage.En).Url),
    ];

    /// <summary>The page's og:locale: en_GB, fr_BE or nl_BE (SiteLanguage in Site/Site.targets).</summary>
    public string OpenGraphLocale => SiteRoutes.OpenGraphLocale(Language);

    /// <summary>The other languages' og:locale, for og:locale:alternate.</summary>
    public IReadOnlyList<string> AlternateOpenGraphLocales =>
        [.. UiLanguages.All.Where(language => language != Language).Select(SiteRoutes.OpenGraphLocale)];
}

/// <summary>A route's URL in one language, for a <c>&lt;link rel="alternate" hreflang&gt;</c>.</summary>
/// <param name="HrefLang">"en", "fr", "nl" or "x-default".</param>
/// <param name="Url">The absolute URL.</param>
public sealed record SiteAlternate(string HrefLang, Uri Url);

/// <summary>
/// The site's indexable routes, from the SiteRoute list in Site/Site.targets and their French and Dutch texts in
/// Site/Site.i18n.targets (the one place they are written, which the build passes in as assembly metadata). The publish
/// writes each one's static entry point, in every language, from the same lists. The properties below are the English
/// routes; <see cref="SiteRoute.For"/> gives one in another language.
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

    public static SiteRoute Home { get; } = Read("/", UiLanguage.En);

    public static SiteRoute Invoice { get; } = Read("/invoice", UiLanguage.En);

    public static SiteRoute Merge { get; } = Read("/merge", UiLanguage.En);

    public static SiteRoute Organize { get; } = Read("/organize", UiLanguage.En);

    public static SiteRoute ImagesToPdf { get; } = Read("/images-to-pdf", UiLanguage.En);

    public static SiteRoute CsvToPdf { get; } = Read("/csv-to-pdf", UiLanguage.En);

    public static SiteRoute Labels { get; } = Read("/labels", UiLanguage.En);

    public static SiteRoute MailMerge { get; } = Read("/mail-merge", UiLanguage.En);

    public static SiteRoute MarkdownToPdf { get; } = Read("/markdown-to-pdf", UiLanguage.En);

    public static SiteRoute Inspect { get; } = Read("/inspect", UiLanguage.En);

    public static SiteRoute Metadata { get; } = Read("/metadata", UiLanguage.En);

    public static SiteRoute PageLayout { get; } = Read("/page-layout", UiLanguage.En);

    public static SiteRoute PageNumbers { get; } = Read("/page-numbers", UiLanguage.En);

    public static SiteRoute Watermark { get; } = Read("/watermark", UiLanguage.En);

    public static SiteRoute Gallery { get; } = Read("/gallery", UiLanguage.En);

    /// <summary>A language's og:locale (en_GB, fr_BE, nl_BE), from the SiteLanguage list.</summary>
    public static string OpenGraphLocale(UiLanguage language) => RouteValues["SiteLocale:" + UiLanguages.Code(language)];

    /// <summary>
    /// A route's texts in a language (SiteRoute.Title:/merge for English, SiteRoute.Title:fr:/merge for French) and its
    /// URL in that language: .../merge, .../fr/merge, .../fr/ for home.
    /// </summary>
    internal static SiteRoute Read(string route, UiLanguage language)
    {
        string key = (language == UiLanguage.En ? "" : UiLanguages.Code(language) + ":") + route;
        return new(
            route,
            language,
            RouteValues["SiteRoute.Title:" + key],
            RouteValues["SiteRoute.Description:" + key],
            RouteValues["SiteRoute.Heading:" + key],
            RouteValues["SiteRoute.Lead:" + key],
            new Uri(SiteUrl, UiLanguages.Href(language, route.TrimStart('/'))));
    }
}
