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

        Assert.Equal(["/", "/csv-to-pdf", "/gallery", "/images-to-pdf", "/inspect", "/invoice", "/labels", "/mail-merge", "/markdown-to-pdf", "/merge", "/metadata", "/organize", "/page-layout", "/page-numbers", "/protect", "/watermark"], pageRoutes);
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

        Assert.Equal(SiteFiles.Routes().Count, SiteFiles.Routes().Select(route => route.Title).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(SiteFiles.Routes().Count, SiteFiles.Routes().Select(route => route.Description).Distinct(StringComparer.Ordinal).Count());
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

            Assert.Contains($"<SiteHead Route=\"SiteRoutes.{name}\"", page, StringComparison.Ordinal);
            Assert.Contains($">@SiteRoutes.{name}.Heading</h1>", page, StringComparison.Ordinal);
            Assert.Contains($">@SiteRoutes.{name}.Lead</p>", page, StringComparison.Ordinal);
            Assert.DoesNotContain("<PageTitle>", page, StringComparison.Ordinal);
        }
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

    public static IReadOnlyList<SiteRoute> Routes() =>
        RouteItems()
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
