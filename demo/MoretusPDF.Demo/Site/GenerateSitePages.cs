// An MSBuild task (RoslynCodeTaskFactory, see Site.targets), not part of the app: the project file removes it from
// Compile. It runs after publish and writes the site's static entry points from the published index.html.
using System;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

/// <summary>
/// Writes one HTML entry point per indexable route (index.html, invoice.html...) and 404.html, each from the
/// published index.html with the route's own title, description, canonical URL and share card. GitHub Pages serves
/// invoice.html for /invoice with a 200, where a deep link used to get 404.html and a 404 status.
/// </summary>
public sealed class GenerateSitePages : Task
{
    private const string HeadStart = "<!-- site:head -->";
    private const string HeadEnd = "<!-- /site:head -->";
    private const string IntroStart = "<!-- site:intro -->";
    private const string IntroEnd = "<!-- /site:intro -->";
    private const string ToolsStart = "<!-- site:tools -->";
    private const string ToolsEnd = "<!-- /site:tools -->";

    /// <summary>The published wwwroot folder, holding index.html.</summary>
    [Required]
    public string SiteDirectory { get; set; } = "";

    /// <summary>The site's absolute URL, ending with a slash.</summary>
    [Required]
    public string SiteUrl { get; set; } = "";

    [Required]
    public string SiteName { get; set; } = "";

    /// <summary>The SiteRoute items: the route ("/invoice") with its Title and Description.</summary>
    [Required]
    public ITaskItem[] Routes { get; set; } = Array.Empty<ITaskItem>();

    /// <summary>The share image, relative to the site root.</summary>
    [Required]
    public string Image { get; set; } = "";

    [Required]
    public int ImageWidth { get; set; }

    [Required]
    public int ImageHeight { get; set; }

    [Required]
    public string ImageAlt { get; set; } = "";

    /// <summary>The source repository, for the home page's structured data.</summary>
    [Required]
    public string RepositoryUrl { get; set; } = "";

    public override bool Execute()
    {
        if (!SiteUrl.StartsWith("https://", StringComparison.Ordinal) || !SiteUrl.EndsWith("/", StringComparison.Ordinal))
        {
            Log.LogError($"SiteUrl must be an absolute https URL ending with a slash: '{SiteUrl}'.");
            return false;
        }

        string template = File.ReadAllText(Path.Combine(SiteDirectory, "index.html"));
        foreach ((string start, string end) in new[] { (HeadStart, HeadEnd), (IntroStart, IntroEnd), (ToolsStart, ToolsEnd) })
        {
            if (!template.Contains(start) || !template.Contains(end))
            {
                Log.LogError($"index.html has no {start} ... {end} block to fill.");
                return false;
            }
        }

        // The loading shell's Tools menu: a link to every route but home, by its heading. The app renders its own
        // from ToolCatalog, whose routes a test keeps equal to these.
        template = Replace(template, ToolsStart, ToolsEnd, string.Concat(Routes
            .Where(route => route.ItemSpec.Trim('/').Length > 0)
            .Select(route => $"<li><a href=\"{Html(route.ItemSpec.Trim('/'))}\" class=\"flex rounded-field px-3 py-2 font-medium hover:bg-base-200\">{Html(route.GetMetadata("Heading"))}</a></li>\n")));

        foreach (ITaskItem route in Routes)
        {
            string path = route.ItemSpec.Trim('/');
            string file = path.Length == 0 ? "index.html" : path + ".html";
            string head = RouteHead(route, SiteUrl + path);
            if (path.Length == 0)
            {
                head += "\n" + StructuredData(route);
            }

            string html = Replace(template, HeadStart, HeadEnd, head);
            html = Replace(html, IntroStart, IntroEnd, RouteIntro(route));
            Write(file, html);
        }

        // Every other path: GitHub Pages serves 404.html (with a 404 status), which boots the app on that path.
        Write("404.html", Replace(Replace(template, IntroStart, IntroEnd, ""), HeadStart, HeadEnd, Lines(
            $"<title>{Html(SiteName)}</title>",
            "<meta name=\"robots\" content=\"noindex\" />")));

        // robots.txt and the sitemap: the routes above, by their absolute URL. No lastmod, so the output only changes
        // when the routes do. Crawlers read robots.txt at the host root only, and a GitHub Pages project site lives
        // under /MoretusPDF/: this one is for completeness, the sitemap itself has to be submitted to search engines.
        Write("robots.txt", Lines("User-agent: *", "Allow: /", "", $"Sitemap: {SiteUrl}sitemap.xml") + "\n");
        Write("sitemap.xml", Lines(
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>",
            "<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">",
            string.Concat(Routes.Select(route => $"  <url><loc>{Html(SiteUrl + route.ItemSpec.Trim('/'))}</loc></url>\n")).TrimEnd('\n'),
            "</urlset>") + "\n");
        return !Log.HasLoggedErrors;
    }

    // The home page's JSON-LD: the site, and the app it is. Every value is already on the site or in the README.
    private string StructuredData(ITaskItem home)
    {
        string name = Json(SiteName);
        string url = Json(SiteUrl);
        string description = Json(home.GetMetadata("Description"));
        return Lines(
            "<script type=\"application/ld+json\">",
            "{",
            "  \"@context\": \"https://schema.org\",",
            "  \"@graph\": [",
            $"    {{ \"@type\": \"WebSite\", \"name\": {name}, \"url\": {url}, \"description\": {description} }},",
            "    {",
            "      \"@type\": [\"SoftwareApplication\", \"SoftwareSourceCode\"],",
            $"      \"name\": {name},",
            $"      \"url\": {url},",
            $"      \"description\": {description},",
            "      \"applicationCategory\": \"DeveloperApplication\",",
            "      \"operatingSystem\": \"Any (runs in a web browser)\",",
            $"      \"license\": {Json(RepositoryUrl + "/blob/main/LICENSE")},",
            $"      \"codeRepository\": {Json(RepositoryUrl)},",
            "      \"offers\": { \"@type\": \"Offer\", \"price\": \"0\", \"priceCurrency\": \"EUR\" }",
            "    }",
            "  ]",
            "}",
            "</script>");
    }

    // The per-route tags carry data-site-head: boot.js removes them once the app runs, and each page's SiteHead
    // renders its own (the app's HeadContent appends, it does not replace).
    private string RouteHead(ITaskItem route, string url)
    {
        string title = Html(route.GetMetadata("Title"));
        string description = Html(route.GetMetadata("Description"));
        return Lines(
            $"<title>{title}</title>",
            $"<meta name=\"description\" content=\"{description}\" data-site-head />",
            $"<link rel=\"canonical\" href=\"{Html(url)}\" data-site-head />",
            "<meta property=\"og:type\" content=\"website\" />",
            $"<meta property=\"og:site_name\" content=\"{Html(SiteName)}\" />",
            $"<meta property=\"og:title\" content=\"{title}\" data-site-head />",
            $"<meta property=\"og:description\" content=\"{description}\" data-site-head />",
            $"<meta property=\"og:url\" content=\"{Html(url)}\" data-site-head />",
            $"<meta property=\"og:image\" content=\"{Html(SiteUrl + Image)}\" />",
            $"<meta property=\"og:image:width\" content=\"{ImageWidth}\" />",
            $"<meta property=\"og:image:height\" content=\"{ImageHeight}\" />",
            $"<meta property=\"og:image:alt\" content=\"{Html(ImageAlt)}\" />",
            "<meta name=\"twitter:card\" content=\"summary_large_image\" />");
    }

    // The heading and lead where the page shows them: inside the same container as Layout/MainLayout.razor's <main>,
    // with the page's own classes. Blazor replaces the whole of #app when it starts.
    private static string RouteIntro(ITaskItem route) => Lines(
        "<div class=\"mx-auto w-full max-w-7xl px-4 py-8 sm:px-6 lg:px-8 lg:py-10\">",
        $"    <div class=\"{Html(route.GetMetadata("IntroClass"))}\">",
        $"        <h1 class=\"{Html(route.GetMetadata("HeadingClass"))}\">{Html(route.GetMetadata("Heading"))}</h1>",
        $"        <p class=\"{Html(route.GetMetadata("LeadClass"))}\">{Html(route.GetMetadata("Lead"))}</p>",
        "    </div>",
        "</div>");

    private void Write(string file, string content)
    {
        string path = Path.Combine(SiteDirectory, file);
        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        // A compressed copy written by the publish would no longer match.
        File.Delete(path + ".br");
        File.Delete(path + ".gz");
        Log.LogMessage(MessageImportance.Normal, $"Site page: {path}");
    }

    // Replaces what lies between the two markers (kept, so the output can be generated again), indented like the
    // start marker.
    private static string Replace(string html, string start, string end, string content)
    {
        int from = html.IndexOf(start, StringComparison.Ordinal) + start.Length;
        int to = html.IndexOf(end, from, StringComparison.Ordinal);
        int lineStart = html.LastIndexOf('\n', from - start.Length) + 1;
        string indent = html.Substring(lineStart, from - start.Length - lineStart);
        string body = string.Concat(content.Split('\n').Where(line => line.Length > 0).Select(line => "\n" + indent + line));
        return html.Substring(0, from) + body + "\n" + indent + html.Substring(to);
    }

    private static string Lines(params string[] lines) => string.Join("\n", lines);

    // A JSON string literal, safe inside a <script> element.
    private static string Json(string text)
    {
        var json = new StringBuilder("\"");
        foreach (char c in text)
        {
            json.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '<' => "\\u003c",
                _ when c < ' ' => $"\\u{(int)c:x4}",
                _ => c.ToString(),
            });
        }

        return json.Append('"').ToString();
    }

    // Text in an element or a double-quoted attribute.
    private static string Html(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}
