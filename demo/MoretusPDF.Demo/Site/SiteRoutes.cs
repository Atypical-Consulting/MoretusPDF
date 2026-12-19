using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Resources;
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
    /// <summary>The same route in <paramref name="language"/>: its texts and its URL in that language, read once.</summary>
    public SiteRoute For(UiLanguage language) => language == Language ? this : SiteRoutes.Localized(Path, language);

    /// <summary>
    /// The route's URL in every language, then x-default (the English one): the page's hreflang links. Only the URLs:
    /// another language's texts are in its own satellite assembly, which this visitor has not loaded.
    /// </summary>
    public IReadOnlyList<SiteAlternate> Alternates =>
    [
        .. UiLanguages.All.Select(language => new SiteAlternate(UiLanguages.Code(language), SiteRoutes.Url(Path, language))),
        new SiteAlternate("x-default", SiteRoutes.Url(Path, UiLanguage.En)),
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
/// Site/Site.i18n.targets (the one place they are written: the build passes the English ones in as assembly metadata and
/// writes the others into their language's satellite assembly). The publish writes each one's static entry point, in
/// every language, from the same lists. The properties below are the English routes; <see cref="SiteRoute.For"/> gives
/// one in another language.
/// </summary>
public static class SiteRoutes
{
    // Declared first: the properties below read it during type initialization.
    private static readonly Dictionary<string, string> RouteValues = typeof(SiteRoutes).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Where(attribute => attribute.Value is not null)
        .ToDictionary(attribute => attribute.Key, attribute => attribute.Value!, StringComparer.Ordinal);

    // The French and Dutch texts: resources the build writes from Site/Site.i18n.targets into the fr and nl satellite
    // assemblies only (AddSiteRouteResources in Site/Site.targets), so the main assembly carries none of them.
    private static readonly ResourceManager TranslatedValues = new("MoretusPDF.Demo.Site.SiteRoutes", typeof(SiteRoutes).Assembly);

    // The French and Dutch routes already read (Localized): the texts and URL never change while the app runs.
    private static readonly ConcurrentDictionary<(string Route, UiLanguage Language), SiteRoute> LocalizedRoutes = new();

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

    public static SiteRoute Protect { get; } = Read("/protect", UiLanguage.En);

    public static SiteRoute Forms { get; } = Read("/forms", UiLanguage.En);

    public static SiteRoute Sign { get; } = Read("/sign", UiLanguage.En);

    public static SiteRoute Gallery { get; } = Read("/gallery", UiLanguage.En);

    /// <summary>A language's og:locale (en_GB, fr_BE, nl_BE), from the SiteLanguage list.</summary>
    public static string OpenGraphLocale(UiLanguage language) => RouteValues["SiteLocale:" + UiLanguages.Code(language)];

    /// <summary>
    /// A route's texts in a language and its URL in that language: .../merge, .../fr/merge, .../fr/ for home. English
    /// comes from the assembly metadata (SiteRoute.Title:/merge), French and Dutch from that language's satellite
    /// assembly (the same keys), which Blazor loads only for the visitor's language.
    /// </summary>
    internal static SiteRoute Read(string route, UiLanguage language)
    {
        CultureInfo culture = CultureInfo.GetCultureInfo(UiLanguages.Code(language));
        string Text(string name)
        {
            string key = "SiteRoute." + name + ":" + route;
            if (language == UiLanguage.En)
            {
                return RouteValues[key];
            }

            // A key missing from the satellite falls back to the main assembly, which has none of these resources: the
            // ResourceManager then throws without naming the key.
            try
            {
                return TranslatedValues.GetString(key, culture) ?? throw new KeyNotFoundException($"{key} has no {culture.Name} text.");
            }
            catch (MissingManifestResourceException exception)
            {
                throw new KeyNotFoundException($"{key} has no {culture.Name} text.", exception);
            }
        }

        return new(route, language, Text("Title"), Text("Description"), Text("Heading"), Text("Lead"), Url(route, language));
    }

    /// <summary>
    /// <see cref="Read"/>, once per route and language: a page asks for its localized route on every render (each
    /// keystroke on the invoice form), and the texts and URL never change while the app runs.
    /// </summary>
    internal static SiteRoute Localized(string route, UiLanguage language) =>
        LocalizedRoutes.GetOrAdd((route, language), static key => Read(key.Route, key.Language));

    /// <summary>A route's URL in a language: .../merge, .../fr/merge, .../fr/ for home.</summary>
    internal static Uri Url(string route, UiLanguage language) => new(SiteUrl, UiLanguages.Href(language, route.TrimStart('/')));
}
