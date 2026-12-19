using System.Xml.Linq;
using MoretusPDF.Demo.Services;
using MoretusPDF.Demo.Tests.Site;

namespace MoretusPDF.Demo.Tests.Shell;

public sealed class ToolCatalogTests
{
    private static readonly ToolTexts English = Texts("en");

    private static string[] Ids(IEnumerable<ToolInfo> tools) => [.. tools.Select(tool => tool.Id)];

    /// <summary>Resources/Services/ToolCatalog.resx ("en") or its .fr or .nl file: each key and its value.</summary>
    private static Dictionary<string, string> Resx(string culture) =>
        XDocument.Load(Path.Combine(SiteFiles.AppDirectory, "Resources", "Services", culture == "en" ? "ToolCatalog.resx" : $"ToolCatalog.{culture}.resx"))
            .Root!.Elements("data")
            .ToDictionary(data => (string)data.Attribute("name")!, data => (string?)data.Element("value") ?? "", StringComparer.Ordinal);

    /// <summary>The tools' texts in a language as the app reads them: that language's file, then the English one.</summary>
    private static ToolTexts Texts(string culture)
    {
        Dictionary<string, string> english = Resx("en");
        Dictionary<string, string> own = Resx(culture);
        return new ToolTexts(key => own.TryGetValue(key, out string? value) ? value : english[key], key => english[key]);
    }

    [Fact]
    public void Every_tool_has_a_site_route_and_every_site_route_but_home_is_a_tool()
    {
        string[] toolRoutes = [.. ToolCatalog.All.Select(tool => tool.Route).Order(StringComparer.Ordinal)];
        string[] siteRoutes = [.. SiteFiles.Routes().Select(route => route.Route).Where(route => route != "/").Order(StringComparer.Ordinal)];

        Assert.Equal(siteRoutes, toolRoutes);
    }

    [Fact]
    public void Ids_and_routes_are_unique_and_every_icon_exists()
    {
        Assert.Equal(ToolCatalog.All.Count, ToolCatalog.All.Select(tool => tool.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(ToolCatalog.All.Count, ToolCatalog.All.Select(tool => tool.Route).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(ToolCatalog.All.Count, ToolCatalog.All.Select(tool => tool.Key).Distinct(StringComparer.Ordinal).Count());

        string icons = File.ReadAllText(Path.Combine(SiteFiles.AppDirectory, "Components", "UiIcon.razor"));
        foreach (ToolInfo tool in ToolCatalog.All)
        {
            Assert.Contains($"case \"{tool.Icon}\":", icons, StringComparison.Ordinal);
            Assert.StartsWith("/", tool.Route, StringComparison.Ordinal);
        }

        Assert.Equal("ImagesToPdf", ToolCatalog.Find("images-to-pdf")?.Key);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    [InlineData("nl")]
    public void Every_tool_and_category_has_its_texts_in_every_language(string culture)
    {
        Dictionary<string, string> own = Resx(culture);
        foreach (ToolInfo tool in ToolCatalog.All)
        {
            foreach (string part in (string[])["Title", "Description", "Action", "Keywords"])
            {
                Assert.True(own.TryGetValue($"{tool.Key}.{part}", out string? value) && !string.IsNullOrWhiteSpace(value), $"{culture}: {tool.Key}.{part}");
            }

            ToolText text = Texts(culture).Of(tool);
            Assert.NotEmpty(text.Keywords);
            Assert.All(text.Keywords, keyword => Assert.Equal(keyword.ToLowerInvariant(), keyword));
        }

        foreach (string category in ToolCatalog.ByCategory().Select(group => group.Key))
        {
            Assert.True(own.TryGetValue($"Category.{category}", out string? name) && !string.IsNullOrWhiteSpace(name), $"{culture}: Category.{category}");
        }
    }

    [Theory]
    [InlineData("fr", "fusionner", "merge")]
    [InlineData("fr", "facture", "invoice")]
    [InlineData("fr", "étiquettes", "labels")]
    [InlineData("fr", "filigrane", "watermark")]
    [InlineData("fr", "signature numérique", "sign")]
    [InlineData("fr", "certificat", "sign")]
    [InlineData("nl", "samenvoegen", "merge")]
    [InlineData("nl", "factuur", "invoice")]
    [InlineData("nl", "watermerk", "watermark")]
    [InlineData("nl", "digitale handtekening", "sign")]
    [InlineData("nl", "certificaat", "sign")]
    [InlineData("fr", "merge", "merge")]
    [InlineData("fr", "combine", "merge")]
    [InlineData("nl", "booklet", "page-layout")]
    [InlineData("nl", "pades", "sign")]
    public void Search_matches_the_localized_words_and_the_english_ones(string culture, string query, string expected)
    {
        Assert.Contains(expected, Ids(Texts(culture).Search(query)));
    }

    [Fact]
    public void A_localized_title_match_comes_first()
    {
        Assert.Equal("merge", Texts("fr").Search("fusionner")[0].Id);
        Assert.Equal("Fusionner des PDF", Texts("fr").Of(ToolCatalog.Find("merge")!).Title);
        Assert.Equal("PDF's samenvoegen", Texts("nl").Of(ToolCatalog.Find("merge")!).Title);
        Assert.Equal("Merge PDFs", English.Of(ToolCatalog.Find("merge")!).Title);
        Assert.Equal("Organiser", Texts("fr").Category("Organize"));
    }

    [Fact]
    public void Categories_keep_the_order_of_their_first_tool()
    {
        Assert.Equal(["Create", "Organize", "Edit", "Learn"], ToolCatalog.ByCategory().Select(group => group.Key));
        Assert.Equal(ToolCatalog.All, ToolCatalog.ByCategory().SelectMany(group => group));
    }

    [Theory]
    [InlineData(null, new[] { "invoice", "images-to-pdf", "csv-to-pdf", "labels", "mail-merge", "markdown-to-pdf", "merge", "organize", "inspect", "page-layout", "metadata", "page-numbers", "watermark", "protect", "forms", "sign", "gallery" })]
    [InlineData("  ", new[] { "invoice", "images-to-pdf", "csv-to-pdf", "labels", "mail-merge", "markdown-to-pdf", "merge", "organize", "inspect", "page-layout", "metadata", "page-numbers", "watermark", "protect", "forms", "sign", "gallery" })]
    [InlineData("qr code", new[] { "labels" })]
    [InlineData("avery", new[] { "labels" })]
    [InlineData("rotate", new[] { "organize" })]
    [InlineData("split", new[] { "organize" })]
    [InlineData("merge", new[] { "merge", "mail-merge" })]
    [InlineData("MERGE", new[] { "merge", "mail-merge" })]
    [InlineData("combine", new[] { "merge" })]
    [InlineData("vat", new[] { "invoice" })]
    [InlineData("table", new[] { "csv-to-pdf", "markdown-to-pdf", "gallery" })]
    [InlineData("booklet", new[] { "page-layout" })]
    [InlineData("n-up", new[] { "page-layout" })]
    [InlineData("signature", new[] { "sign", "watermark" })]
    [InlineData("digital signature", new[] { "sign" })]
    [InlineData("pades", new[] { "sign" })]
    [InlineData("x509", new[] { "sign" })]
    [InlineData("readme", new[] { "markdown-to-pdf" })]
    [InlineData("markdown", new[] { "markdown-to-pdf" })]
    [InlineData("merge book", new[] { "merge" })]
    [InlineData("merge vat", new string[0])]
    [InlineData("nothing", new string[0])]
    public void Search_matches_titles_and_keywords(string? query, string[] expected)
    {
        Assert.Equal(expected, Ids(English.Search(query)));
    }

    [Fact]
    public void Search_ranks_a_title_match_above_a_keyword_match()
    {
        // "PDF" and "PDFs" start a word of the Images to PDF, CSV to PDF, Markdown to PDF, Merge, Inspect, Protect and Fill PDF forms titles; "pdf/a" is one of the Gallery's keywords.
        Assert.Equal(["images-to-pdf", "csv-to-pdf", "markdown-to-pdf", "merge", "inspect", "protect", "forms", "gallery"], Ids(English.Search("pdf")));
    }

    [Fact]
    public void Only_the_markdown_tool_loads_the_markdown_parser()
    {
        Assert.Equal(["markdown-to-pdf"], Ids(ToolCatalog.All.Where(tool => tool.NeedsMarkdown)));
        Assert.False(ToolCatalog.Find("markdown-to-pdf")!.NeedsPdfReader);
        Assert.DoesNotContain(ToolCatalog.Accepting(ToolCatalog.Pdf), tool => tool.NeedsMarkdown);
    }

    [Theory]
    [InlineData("merge", "merge")]
    [InlineData("/merge/", "merge")]
    [InlineData("Merge?from=invoice", "merge")]
    [InlineData("gallery#top", "gallery")]
    [InlineData("", null)]
    [InlineData("gallery/svg-vectors", null)]
    [InlineData("nothing", null)]
    [InlineData("fr/merge", "merge")]
    [InlineData("nl/markdown-to-pdf", "markdown-to-pdf")]
    [InlineData("fr/merge/?x=1", "merge")]
    [InlineData("fr/gallery/typography", null)]
    [InlineData("fr", null)]
    [InlineData("nl/", null)]
    [InlineData("fra/merge", null)]
    public void FindByPath_resolves_a_base_relative_path(string path, string? expected)
    {
        // A language prefix (fr/, nl/) is not part of the route: "fr" and "nl/" are the home page, which is no tool.
        Assert.Equal(expected, ToolCatalog.FindByPath(path)?.Id);
    }

    [Fact]
    public void Only_tools_that_read_pdfs_accept_them_and_load_the_pdf_reader()
    {
        Assert.Equal(["merge", "organize", "inspect", "page-layout", "metadata", "page-numbers", "watermark", "protect", "forms", "sign"], Ids(ToolCatalog.Accepting(ToolCatalog.Pdf)));
        Assert.Equal(["merge", "organize", "inspect", "page-layout", "metadata", "page-numbers", "watermark", "protect", "forms", "sign"], Ids(ToolCatalog.Accepting("APPLICATION/PDF")));
        Assert.Empty(ToolCatalog.Accepting("image/png"));
        Assert.All(ToolCatalog.Accepting(ToolCatalog.Pdf), tool => Assert.True(tool.NeedsPdfReader, tool.Id));
        Assert.Equal("merge", ToolCatalog.Find("merge")?.Href);
        Assert.Null(ToolCatalog.Find("Merge"));
    }
}
