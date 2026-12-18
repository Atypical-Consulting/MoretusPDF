using System.Text.RegularExpressions;
using System.Xml.Linq;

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
        // Pages with a route parameter (/gallery/{Id}) and the not-found page are not entry points of their own.
        string[] pageRoutes = Directory.GetFiles(Path.Combine(SiteFiles.AppDirectory, "Pages"), "*.razor")
            .SelectMany(file => PageDirective().Matches(File.ReadAllText(file)).Select(match => match.Groups[1].Value))
            .Where(route => !route.Contains('{', StringComparison.Ordinal) && route != "/not-found")
            .Order(StringComparer.Ordinal)
            .ToArray();

        string[] listed = SiteFiles.Routes().Select(route => route.Route).Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(["/", "/gallery", "/invoice", "/merge"], pageRoutes);
        Assert.Equal(pageRoutes, listed);
    }

    [Fact]
    public void Titles_and_descriptions_fit_search_results()
    {
        foreach (SiteRoute route in SiteFiles.Routes())
        {
            Assert.InRange(route.Title.Length, 10, 60);
            Assert.InRange(route.Description.Length, 120, 160);
            Assert.False(string.IsNullOrWhiteSpace(route.Heading), route.Route);
            Assert.False(string.IsNullOrWhiteSpace(route.Lead), route.Route);
        }

        Assert.Equal(4, SiteFiles.Routes().Select(route => route.Title).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(4, SiteFiles.Routes().Select(route => route.Description).Distinct(StringComparer.Ordinal).Count());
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
}

/// <summary>One entry of the SiteRoute list in Site/Site.targets.</summary>
internal sealed record SiteRoute(string Route, string Title, string Description, string Heading, string Lead);

/// <summary>Reads the web app's source files (the test project does not reference the WebAssembly app).</summary>
internal static class SiteFiles
{
    /// <summary>demo/MoretusPDF.Demo, found from the test's output directory.</summary>
    public static string AppDirectory { get; } = FindAppDirectory();

    private static XDocument Targets => XDocument.Load(Path.Combine(AppDirectory, "Site", "Site.targets"));

    public static IReadOnlyList<SiteRoute> Routes() =>
        Targets.Descendants("SiteRoute")
            .Select(item => new SiteRoute(
                (string?)item.Attribute("Include") ?? "",
                (string?)item.Attribute("Title") ?? "",
                (string?)item.Attribute("Description") ?? "",
                (string?)item.Attribute("Heading") ?? "",
                (string?)item.Attribute("Lead") ?? ""))
            .ToArray();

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
}
