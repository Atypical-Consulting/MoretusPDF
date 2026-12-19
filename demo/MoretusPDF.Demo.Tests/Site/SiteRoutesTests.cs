using System.Text.RegularExpressions;
using System.Xml.Linq;
using MoretusPDF.Demo.Services;

namespace MoretusPDF.Demo.Tests.Site;

/// <summary>
/// The site's indexable routes (Site/Site.targets): the publish writes one static entry point per route from this
/// list, and each page reads its title and description from it, so it must match the app's own routes.
/// </summary>
public sealed partial class SiteRoutesTests
{
    [Fact]
    public void Every_routable_page_is_listed_and_nothing_else()
    {
        // Pages with a route parameter (/gallery/{Id}) and the not-found page are not entry points of their own, nor
        // are the French and Dutch routes (checked below).
        string[] pageRoutes = Directory.GetFiles(Path.Combine(SiteFiles.AppDirectory, "Pages"), "*.razor")
            .SelectMany(file => PageDirective().Matches(File.ReadAllText(file)).Select(match => match.Groups[1].Value))
            .Where(route => !route.Contains('{', StringComparison.Ordinal) && route != "/not-found" && Localized(route) is null)
            .Order(StringComparer.Ordinal)
            .ToArray();

        string[] listed = SiteFiles.Routes().Select(route => route.Route).Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(["/", "/csv-to-pdf", "/forms", "/gallery", "/images-to-pdf", "/inspect", "/invoice", "/labels", "/mail-merge", "/markdown-to-pdf", "/merge", "/metadata", "/organize", "/page-layout", "/page-numbers", "/protect", "/sign", "/watermark"], pageRoutes);
        Assert.Equal(pageRoutes, listed);
    }

    [Fact]
    public void Each_page_answers_its_routes_in_every_language_and_nothing_else()
    {
        foreach (string file in Directory.GetFiles(Path.Combine(SiteFiles.AppDirectory, "Pages"), "*.razor"))
        {
            string[] routes = PageDirective().Matches(File.ReadAllText(file)).Select(match => match.Groups[1].Value).ToArray();
            string[] english = routes.Where(route => Localized(route) is null).ToArray();
            if (english.SequenceEqual(["/not-found"]))
            {
                // The not-found page is never routed to by URL: the router shows it for any path it does not know.
                Assert.Equal(english, routes);
                continue;
            }

            // "/merge" is also "/fr/merge" and "/nl/merge"; "/" is "/fr" and "/nl"; "/gallery/{Id}" is "/fr/gallery/{Id}".
            string[] expected = english
                .SelectMany(route => UiLanguages.All.Select(language => language == UiLanguage.En
                    ? route
                    : "/" + UiLanguages.Code(language) + (route == "/" ? "" : route)))
                .Order(StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(expected, routes.Order(StringComparer.Ordinal).ToArray());
        }
    }

    [Fact]
    public void The_site_languages_are_the_interface_languages()
    {
        Assert.Equal(UiLanguages.All.Select(UiLanguages.Code), SiteFiles.Languages().Select(language => language.Code));
        Assert.Equal(["en_GB", "fr_BE", "nl_BE"], SiteFiles.Languages().Select(language => language.Locale));
    }

    [Fact]
    public void Every_route_has_its_text_in_french_and_dutch()
    {
        string[] expected = UiLanguages.All.Where(language => language != UiLanguage.En)
            .SelectMany(language => SiteFiles.Routes().Select(route => UiLanguages.Code(language) + ":" + route.Route))
            .ToArray();

        // Grouped by language, in the order of the English list.
        Assert.Equal(expected, SiteFiles.Translations().Select(text => text.Route));
        foreach (SiteRoute text in SiteFiles.Translations())
        {
            Assert.False(string.IsNullOrWhiteSpace(text.Heading), text.Route);
            Assert.False(string.IsNullOrWhiteSpace(text.Lead), text.Route);
        }
    }

    [Fact]
    public void Every_shell_label_has_its_french_and_dutch_text_and_every_text_a_label()
    {
        string shell = File.ReadAllText(Path.Combine(SiteFiles.AppDirectory, "wwwroot", "index.html"));
        string[] keys = ShellKey().Matches(shell).Select(match => match.Groups[1].Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        string[] expected = UiLanguages.All.Where(language => language != UiLanguage.En)
            .SelectMany(language => keys.Select(key => UiLanguages.Code(language) + ":" + key))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Contains("loading", keys);
        Assert.Equal(expected, SiteFiles.ShellTexts().Keys.Order(StringComparer.Ordinal));
        Assert.All(SiteFiles.ShellTexts(), text => Assert.False(string.IsNullOrWhiteSpace(text.Value), text.Key));
    }

    // The language of a French or Dutch @page route ("/fr", "/fr/merge"), null for an English one.
    private static string? Localized(string route) =>
        UiLanguages.All.Where(language => language != UiLanguage.En).Select(UiLanguages.Code)
            .FirstOrDefault(code => route == "/" + code || route.StartsWith("/" + code + "/", StringComparison.Ordinal));

    [GeneratedRegex("\\sdata-shell(?:-title|-label)?=\"([^\"]+)\"")]
    private static partial Regex ShellKey();

    [Fact]
    public void Titles_and_descriptions_fit_search_results()
    {
        // Every route in every language: each English route, once in French and once in Dutch.
        IReadOnlyList<SiteRoute> english = SiteFiles.Routes();
        SiteRoute[] all = [.. english, .. SiteFiles.Translations()];
        foreach (SiteRoute route in all)
        {
            Assert.InRange(route.Title.Length, 10, 60);
            Assert.InRange(route.Description.Length, 120, 160);
            Assert.False(string.IsNullOrWhiteSpace(route.Heading), route.Route);
            Assert.False(string.IsNullOrWhiteSpace(route.Lead), route.Route);
        }

        Assert.Equal(3 * english.Count, all.Length);
        Assert.Equal(all.Length, all.Select(route => route.Title).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(all.Length, all.Select(route => route.Description).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void The_site_url_is_absolute_and_ends_with_a_slash()
    {
        Assert.True(Uri.TryCreate(SiteFiles.Property("SiteUrl"), UriKind.Absolute, out Uri? url));
        Assert.Equal(Uri.UriSchemeHttps, url.Scheme);
        Assert.EndsWith("/", url.AbsolutePath, StringComparison.Ordinal);
    }

    [GeneratedRegex("""^@page\s+"([^"]*)"\s*$""", RegexOptions.Multiline)]
    private static partial Regex PageDirective();

    [Theory]
    [InlineData("social-card.png", "SiteImageWidth", "SiteImageHeight")]
    [InlineData("apple-touch-icon.png", null, null)]
    public void The_images_are_small_pngs_of_the_declared_size(string file, string? widthProperty, string? heightProperty)
    {
        byte[] png = File.ReadAllBytes(Path.Combine(SiteFiles.AppDirectory, "wwwroot", file));

        // The IHDR chunk follows the 8-byte signature: length, "IHDR", then the width and height, big-endian.
        Assert.Equal("IHDR", System.Text.Encoding.ASCII.GetString(png, 12, 4));
        int width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
        int height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20));
        Assert.InRange(png.Length, 1, 300 * 1024);
        if (widthProperty is null || heightProperty is null)
        {
            Assert.Equal((180, 180), (width, height));
            return;
        }

        Assert.Equal(SiteFiles.Property(widthProperty), width.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(SiteFiles.Property(heightProperty), height.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("social-card.png", SiteFiles.Property("SiteImage"));
    }

    [Fact]
    public void Each_page_shows_its_heading_with_the_classes_the_static_entry_point_uses()
    {
        foreach (XElement route in SiteFiles.RouteItems())
        {
            string page = SiteFiles.PageSource((string)route.Attribute("Include")!);

            Assert.Contains($"<div class=\"{SiteFiles.Metadata(route, "IntroClass")}\">", page, StringComparison.Ordinal);
            Assert.Contains($"<h1 class=\"{SiteFiles.Metadata(route, "HeadingClass")}\">", page, StringComparison.Ordinal);
            Assert.Contains($"<p class=\"{SiteFiles.Metadata(route, "LeadClass")}\">", page, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Each_page_takes_its_head_heading_and_lead_from_the_route_list()
    {
        foreach (SiteRoute route in SiteFiles.Routes())
        {
            string page = SiteFiles.PageSource(route.Route);
            // The SiteRoutes property: "/" is Home, "/page-numbers" is PageNumbers.
            string name = route.Route == "/"
                ? "Home"
                : string.Concat(route.Route.TrimStart('/').Split('-').Select(word => char.ToUpperInvariant(word[0]) + word[1..]));

            // SiteHead takes the English route and renders it in the page's language; the heading and lead are the
            // route's in the page's language too (Locale reads it from the URL).
            Assert.Contains($"<SiteHead Route=\"SiteRoutes.{name}\"", page, StringComparison.Ordinal);
            Assert.Contains("@inject Locale Locale", page, StringComparison.Ordinal);
            Assert.Contains($">@SiteRoutes.{name}.For(Locale.Language).Heading</h1>", page, StringComparison.Ordinal);
            Assert.Contains($">@SiteRoutes.{name}.For(Locale.Language).Lead</p>", page, StringComparison.Ordinal);
            Assert.DoesNotContain("<PageTitle>", page, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_share_card_has_its_alternative_text_in_french_and_dutch()
    {
        string[] codes = [.. UiLanguages.All.Where(language => language != UiLanguage.En).Select(UiLanguages.Code)];
        Assert.Equal(codes, SiteFiles.ImageAlts().Keys.Order(StringComparer.Ordinal));
        Assert.All(SiteFiles.ImageAlts(), alt =>
        {
            Assert.False(string.IsNullOrWhiteSpace(alt.Value), alt.Key);
            Assert.NotEqual(SiteFiles.Property("SiteImageAlt"), alt.Value);
        });
    }

    [Fact]
    public void The_french_and_dutch_route_texts_stay_out_of_the_main_assembly()
    {
        // An English visitor downloads the main assembly: the translations go to the satellites, as resources.
        XDocument targets = XDocument.Load(Path.Combine(SiteFiles.AppDirectory, "Site", "Site.targets"));
        XElement[] metadata = [.. targets.Descendants("AssemblyMetadata")];
        Assert.NotEmpty(metadata);
        Assert.All(metadata, item => Assert.DoesNotContain("SiteRouteText", item.ToString(), StringComparison.Ordinal));
        XElement resources = Assert.Single(targets.Descendants("EmbeddedResource"));
        Assert.Equal("true", (string?)resources.Attribute("WithCulture"));
        Assert.Contains("SiteRouteText", targets.Descendants("WriteSiteRouteResources").Single().ToString(), StringComparison.Ordinal);
    }
}

/// <summary>One entry of the SiteRoute list in Site/Site.targets.</summary>
internal sealed record SiteRoute(string Route, string Title, string Description, string Heading, string Lead);

/// <summary>Reads the web app's source files (the test project does not reference the WebAssembly app).</summary>
internal static class SiteFiles
{
    /// <summary>demo/MoretusPDF.Demo, found from the test's output directory.</summary>
    public static string AppDirectory { get; } = FindAppDirectory();

    private static XDocument Targets => XDocument.Load(Path.Combine(AppDirectory, "Site", "Site.targets"));

    public static IReadOnlyList<SiteRoute> Routes() => RouteItems().Select(ToRoute).ToArray();

    /// <summary>The routes' French and Dutch texts (SiteRouteText in Site/Site.i18n.targets), Route being "fr:/merge".</summary>
    public static IReadOnlyList<SiteRoute> Translations() =>
        Translated.Descendants("SiteRouteText").Where(item => item.Attribute("Include") is not null).Select(ToRoute).ToArray();

    /// <summary>The loading shell's French and Dutch labels (SiteShellText): "fr:home" and its Text.</summary>
    public static IReadOnlyDictionary<string, string> ShellTexts() =>
        Translated.Descendants("SiteShellText").ToDictionary(item => (string)item.Attribute("Include")!, item => (string?)item.Attribute("Text") ?? "", StringComparer.Ordinal);

    /// <summary>The share card's French and Dutch alternative text (SiteLanguage Update="fr" ImageAlt="..."), by language code.</summary>
    public static IReadOnlyDictionary<string, string> ImageAlts() =>
        Translated.Descendants("SiteLanguage").ToDictionary(item => (string)item.Attribute("Update")!, item => (string?)item.Attribute("ImageAlt") ?? "", StringComparer.Ordinal);

    /// <summary>The SiteLanguage items, in order: the language code and its og:locale.</summary>
    public static IReadOnlyList<(string Code, string Locale)> Languages() =>
        Targets.Descendants("SiteLanguage").Select(item => ((string)item.Attribute("Include")!, (string?)item.Attribute("Locale") ?? "")).ToArray();

    private static XDocument Translated => XDocument.Load(Path.Combine(AppDirectory, "Site", "Site.i18n.targets"));

    private static SiteRoute ToRoute(XElement item) => new(
        (string?)item.Attribute("Include") ?? "",
        (string?)item.Attribute("Title") ?? "",
        (string?)item.Attribute("Description") ?? "",
        (string?)item.Attribute("Heading") ?? "",
        (string?)item.Attribute("Lead") ?? "");

    public static string? Property(string name) => Targets.Descendants(name).FirstOrDefault()?.Value;

    private static string FindAppDirectory()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "demo", "MoretusPDF.Demo");
            if (File.Exists(Path.Combine(candidate, "MoretusPDF.Demo.csproj")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("demo/MoretusPDF.Demo was not found above " + AppContext.BaseDirectory);
    }

    public static IReadOnlyList<XElement> RouteItems() => Targets.Descendants("SiteRoute").Where(item => item.Attribute("Include") is not null).ToArray();

    /// <summary>An item's metadata: its own attribute, else the default in the ItemDefinitionGroup.</summary>
    public static string Metadata(XElement item, string name) =>
        (string?)item.Attribute(name)
        ?? Targets.Descendants("ItemDefinitionGroup").Elements("SiteRoute").Elements(name).Select(element => element.Value).Single();

    /// <summary>The source of the page whose @page directive is <paramref name="route"/>.</summary>
    public static string PageSource(string route) =>
        Directory.GetFiles(Path.Combine(AppDirectory, "Pages"), "*.razor")
            .Select(File.ReadAllText)
            .Single(source => source.Contains($"@page \"{route}\"\n", StringComparison.Ordinal)
                || source.Contains($"@page \"{route}\"\r\n", StringComparison.Ordinal));
}
