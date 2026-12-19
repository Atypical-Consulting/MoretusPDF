// An MSBuild task (RoslynCodeTaskFactory, see Site.targets), not part of the app: the project file removes it from
// Compile. It runs after publish and writes the site's static entry points from the published index.html.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

/// <summary>
/// Writes one HTML entry point per indexable route and language (index.html, invoice.html..., fr/index.html,
/// fr/invoice.html..., nl/...) and 404.html, each from the published index.html with the route's own title,
/// description, canonical URL, language alternates and share card. GitHub Pages serves invoice.html for /invoice and
/// fr/invoice.html for /fr/invoice with a 200, where a deep link used to get 404.html and a 404 status. A French or
/// Dutch page also gets its language on the html element, and the loading shell's labels and links in that language.
/// </summary>
public sealed class GenerateSitePages : Task
{
    private const string HeadStart = "<!-- site:head -->";
    private const string HeadEnd = "<!-- /site:head -->";
    private const string IntroStart = "<!-- site:intro -->";
    private const string IntroEnd = "<!-- /site:intro -->";
    private const string ToolsStart = "<!-- site:tools -->";
    private const string ToolsEnd = "<!-- /site:tools -->";

    // The loading shell's translatable parts in index.html: an element's text (data-shell="home"), its title
    // (data-shell-title="github") or its aria-label (data-shell-label="main-nav"), and the links to a page of the site
    // (data-shell-link), which get the language's prefix.
    private static readonly Regex ShellElement = new Regex("(<(\\w+)\\b[^>]*\\bdata-shell=\"([^\"]+)\"[^>]*>)[^<]*(</\\2>)");
    private static readonly Regex ShellAttribute = new Regex("<[^>]*\\bdata-shell-(title|label)=\"([^\"]+)\"[^>]*>");
    private static readonly Regex ShellLink = new Regex("<a\\b[^>]*\\bdata-shell-link\\b[^>]*>");

    /// <summary>The published wwwroot folder, holding index.html.</summary>
    [Required]
    public string SiteDirectory { get; set; } = "";

    /// <summary>The site's absolute URL, ending with a slash.</summary>
    [Required]
    public string SiteUrl { get; set; } = "";

    [Required]
    public string SiteName { get; set; } = "";

    /// <summary>The SiteRoute items: the route ("/invoice") with its English Title, Description, Heading and Lead.</summary>
    [Required]
    public ITaskItem[] Routes { get; set; } = Array.Empty<ITaskItem>();

    /// <summary>
    /// The SiteLanguage items, the default (index.html's own, no URL prefix) first, each with its Locale (og:locale) and,
    /// but the default, its ImageAlt (the share card's og:image:alt; the default language's is <see cref="ImageAlt"/>).
    /// </summary>
    [Required]
    public ITaskItem[] Languages { get; set; } = Array.Empty<ITaskItem>();

    /// <summary>The SiteRouteText items: "fr:/invoice" with the route's Title, Description, Heading and Lead in that language.</summary>
    [Required]
    public ITaskItem[] Translations { get; set; } = Array.Empty<ITaskItem>();

    /// <summary>The SiteShellText items: "fr:home" with the Text of the shell's data-shell="home" element.</summary>
    [Required]
    public ITaskItem[] ShellTexts { get; set; } = Array.Empty<ITaskItem>();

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

    private string DefaultLanguage => Languages[0].ItemSpec;

    public override bool Execute()
    {
        if (!SiteUrl.StartsWith("https://", StringComparison.Ordinal) || !SiteUrl.EndsWith("/", StringComparison.Ordinal))
        {
            Log.LogError($"SiteUrl must be an absolute https URL ending with a slash: '{SiteUrl}'.");
            return false;
        }

        if (Languages.Length == 0)
        {
            Log.LogError("No SiteLanguage: the default language at least is needed.");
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

        if (!template.Contains(HtmlStart(DefaultLanguage)))
        {
            Log.LogError($"index.html has no {HtmlStart(DefaultLanguage)} for the default language, the first SiteLanguage.");
            return false;
        }

        // Every route's text in every language before anything is written.
        var translations = Translations.ToDictionary(item => item.ItemSpec, StringComparer.Ordinal);
        foreach (ITaskItem language in Languages.Skip(1))
        {
            if (string.IsNullOrWhiteSpace(language.GetMetadata("ImageAlt")))
            {
                Log.LogError($"The SiteLanguage \"{language.ItemSpec}\" has no ImageAlt: the share card needs its text in every language.");
            }

            foreach (ITaskItem route in Routes.Where(route => !translations.ContainsKey(language.ItemSpec + ":" + route.ItemSpec)))
            {
                Log.LogError($"No SiteRouteText \"{language.ItemSpec}:{route.ItemSpec}\": every route needs its text in every language.");
            }
        }

        if (Log.HasLoggedErrors)
        {
            return false;
        }

        foreach (ITaskItem language in Languages)
        {
            string code = language.ItemSpec;
            string page = code == DefaultLanguage ? template : Translate(template, code);
            if (Log.HasLoggedErrors)
            {
                return false;
            }

            page = Replace(page, ToolsStart, ToolsEnd, ToolLinks(code, translations));
            foreach (ITaskItem route in Routes)
            {
                ITaskItem text = Text(route, code, translations);
                string path = route.ItemSpec.Trim('/');
                string head = RouteHead(text, path, code);
                if (path.Length == 0)
                {
                    head += "\n" + StructuredData(text, code);
                }

                string html = Replace(page, HeadStart, HeadEnd, head);
                html = Replace(html, IntroStart, IntroEnd, RouteIntro(route, text));
                Write(Prefix(code) + (path.Length == 0 ? "index.html" : path + ".html"), html);
            }
        }

        // Every other path: GitHub Pages serves 404.html (with a 404 status), which boots the app on that path. It stays
        // in the default language; the app then shows the path's own (Program.cs reads the language from the URL).
        string notFound = Replace(template, ToolsStart, ToolsEnd, ToolLinks(DefaultLanguage, translations));
        Write("404.html", Replace(Replace(notFound, IntroStart, IntroEnd, ""), HeadStart, HeadEnd, Lines(
            $"<title>{Html(SiteName)}</title>",
            "<meta name=\"robots\" content=\"noindex\" />")));

        // robots.txt and the sitemap: the routes above, by their absolute URL, the default language's first (the service
        // worker takes the first <loc> as the site's root), then each other language's. Each URL lists its versions in
        // every language and x-default, itself included, as Google asks. No lastmod, so the output only changes when the
        // routes do. Crawlers read robots.txt at the host root only, and a GitHub Pages project site lives under
        // /MoretusPDF/: this one is for completeness, the sitemap itself has to be submitted to search engines.
        Write("robots.txt", Lines("User-agent: *", "Allow: /", "", $"Sitemap: {SiteUrl}sitemap.xml") + "\n");
        Write("sitemap.xml", Lines(
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>",
            "<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\" xmlns:xhtml=\"http://www.w3.org/1999/xhtml\">",
            string.Concat(Languages.SelectMany(language => Routes.Select(route =>
            {
                string path = route.ItemSpec.Trim('/');
                return Lines(
                    "  <url>",
                    $"    <loc>{Html(Url(language.ItemSpec, path))}</loc>",
                    string.Join("\n", Alternates(path).Select(alternate =>
                        $"    <xhtml:link rel=\"alternate\" hreflang=\"{alternate.HrefLang}\" href=\"{Html(alternate.Url)}\" />")),
                    "  </url>\n");
            }))).TrimEnd('\n'),
            "</urlset>") + "\n");
        return !Log.HasLoggedErrors;
    }

    // "" for the default language, "fr/" for French: the folder of its pages and the prefix of its URLs.
    private string Prefix(string language) => language == DefaultLanguage ? "" : language + "/";

    // A route's absolute URL in a language: https://.../MoretusPDF/fr/merge, https://.../MoretusPDF/fr/ for home.
    private string Url(string language, string path) => SiteUrl + Prefix(language) + path;

    // Every language's URL of a route, then x-default: the default language's.
    private IEnumerable<(string HrefLang, string Url)> Alternates(string path) =>
        Languages.Select(language => (language.ItemSpec, Url(language.ItemSpec, path)))
            .Append(("x-default", Url(DefaultLanguage, path)));

    // The share card's alternative text in a language.
    private string ImageAltIn(string language) =>
        language == DefaultLanguage ? ImageAlt : Languages.Single(other => other.ItemSpec == language).GetMetadata("ImageAlt");

    private static string HtmlStart(string language) => $"<html lang=\"{language}\">";

    // The route's texts in a language: the SiteRoute itself in the default language, else its SiteRouteText.
    private ITaskItem Text(ITaskItem route, string language, Dictionary<string, ITaskItem> translations) =>
        language == DefaultLanguage ? route : translations[language + ":" + route.ItemSpec];

    // The loading shell's Tools menu: a link to every route but home, by its heading. The app renders its own from
    // ToolCatalog, whose routes a test keeps equal to these.
    private string ToolLinks(string language, Dictionary<string, ITaskItem> translations) => string.Concat(Routes
        .Where(route => route.ItemSpec.Trim('/').Length > 0)
        .Select(route => $"<li><a href=\"{Html(Prefix(language) + route.ItemSpec.Trim('/'))}\" class=\"flex rounded-field px-3 py-2 font-medium hover:bg-base-200\">{Html(Text(route, language, translations).GetMetadata("Heading"))}</a></li>\n"));

    // index.html in another language: its lang attribute, the shell's labels (English in index.html, the SiteShellText
    // items here) and its links to the site's pages. Logs an error for a label with no text in that language.
    private string Translate(string html, string language)
    {
        var texts = ShellTexts.ToDictionary(item => item.ItemSpec, item => item.GetMetadata("Text"), StringComparer.Ordinal);
        string Shell(string key)
        {
            if (texts.TryGetValue(language + ":" + key, out string text))
            {
                return Html(text);
            }

            Log.LogError($"No SiteShellText \"{language}:{key}\" for the element of index.html marked with \"{key}\".");
            return "";
        }

        html = html.Replace(HtmlStart(DefaultLanguage), HtmlStart(language));
        html = ShellElement.Replace(html, match => match.Groups[1].Value + Shell(match.Groups[3].Value) + match.Groups[4].Value);
        html = ShellAttribute.Replace(html, match =>
        {
            string attribute = match.Groups[1].Value == "title" ? "title" : "aria-label";
            string replaced = Regex.Replace(match.Value, $"(?<=\\s){attribute}=\"[^\"]*\"", _ => $"{attribute}=\"{Shell(match.Groups[2].Value)}\"");
            if (replaced == match.Value)
            {
                Log.LogError($"index.html: {match.Value} has no {attribute} to translate.");
            }

            return replaced;
        });
        return ShellLink.Replace(html, match => Regex.Replace(match.Value, "(?<=\\s)href=\"([^\"]*)\"", href =>
            $"href=\"{Prefix(language)}{(href.Groups[1].Value == "." ? "" : href.Groups[1].Value)}\""));
    }

    // The home page's JSON-LD: the site, and the app it is. Every value is already on the site or in the README.
    private string StructuredData(ITaskItem home, string language)
    {
        string name = Json(SiteName);
        string url = Json(Url(language, ""));
        string description = Json(home.GetMetadata("Description"));
        return Lines(
            "<script type=\"application/ld+json\">",
            "{",
            "  \"@context\": \"https://schema.org\",",
            "  \"@graph\": [",
            $"    {{ \"@type\": \"WebSite\", \"name\": {name}, \"url\": {url}, \"description\": {description}, \"inLanguage\": {Json(language)} }},",
            "    {",
            "      \"@type\": [\"SoftwareApplication\", \"SoftwareSourceCode\"],",
            $"      \"name\": {name},",
            $"      \"url\": {url},",
            $"      \"description\": {description},",
            $"      \"inLanguage\": {Json(language)},",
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
    // renders its own (the app's HeadContent appends, it does not replace). The same tags, in the same order, as
    // Components/SiteHead.razor.
    private string RouteHead(ITaskItem text, string path, string language)
    {
        string title = Html(text.GetMetadata("Title"));
        string description = Html(text.GetMetadata("Description"));
        string url = Html(Url(language, path));
        return Lines(
            $"<title>{title}</title>",
            $"<meta name=\"description\" content=\"{description}\" data-site-head />",
            $"<link rel=\"canonical\" href=\"{url}\" data-site-head />",
            string.Join("\n", Alternates(path).Select(alternate =>
                $"<link rel=\"alternate\" hreflang=\"{alternate.HrefLang}\" href=\"{Html(alternate.Url)}\" data-site-head />")),
            "<meta property=\"og:type\" content=\"website\" />",
            $"<meta property=\"og:site_name\" content=\"{Html(SiteName)}\" />",
            $"<meta property=\"og:locale\" content=\"{Html(Languages.Single(other => other.ItemSpec == language).GetMetadata("Locale"))}\" data-site-head />",
            string.Join("\n", Languages.Where(other => other.ItemSpec != language).Select(other =>
                $"<meta property=\"og:locale:alternate\" content=\"{Html(other.GetMetadata("Locale"))}\" data-site-head />")),
            $"<meta property=\"og:title\" content=\"{title}\" data-site-head />",
            $"<meta property=\"og:description\" content=\"{description}\" data-site-head />",
            $"<meta property=\"og:url\" content=\"{url}\" data-site-head />",
            $"<meta property=\"og:image\" content=\"{Html(SiteUrl + Image)}\" />",
            $"<meta property=\"og:image:width\" content=\"{ImageWidth}\" />",
            $"<meta property=\"og:image:height\" content=\"{ImageHeight}\" />",
            $"<meta property=\"og:image:alt\" content=\"{Html(ImageAltIn(language))}\" />",
            "<meta name=\"twitter:card\" content=\"summary_large_image\" />");
    }

    // The heading and lead where the page shows them: inside the same container as Layout/MainLayout.razor's <main>,
    // with the page's own classes (the route's, the same in every language). Blazor replaces the whole of #app when it
    // starts.
    private static string RouteIntro(ITaskItem route, ITaskItem text) => Lines(
        "<div class=\"mx-auto w-full max-w-7xl px-4 py-8 sm:px-6 lg:px-8 lg:py-10\">",
        $"    <div class=\"{Html(route.GetMetadata("IntroClass"))}\">",
        $"        <h1 class=\"{Html(route.GetMetadata("HeadingClass"))}\">{Html(text.GetMetadata("Heading"))}</h1>",
        $"        <p class=\"{Html(route.GetMetadata("LeadClass"))}\">{Html(text.GetMetadata("Lead"))}</p>",
        "    </div>",
        "</div>");

    private void Write(string file, string content)
    {
        string path = Path.Combine(SiteDirectory, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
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
