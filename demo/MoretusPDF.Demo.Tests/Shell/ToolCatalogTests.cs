using MoretusPDF.Demo.Services;
using MoretusPDF.Demo.Tests.Site;

namespace MoretusPDF.Demo.Tests.Shell;

public sealed class ToolCatalogTests
{
    private static string[] Ids(IEnumerable<ToolInfo> tools) => [.. tools.Select(tool => tool.Id)];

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

        string icons = File.ReadAllText(Path.Combine(SiteFiles.AppDirectory, "Components", "UiIcon.razor"));
        foreach (ToolInfo tool in ToolCatalog.All)
        {
            Assert.Contains($"case \"{tool.Icon}\":", icons, StringComparison.Ordinal);
            Assert.StartsWith("/", tool.Route, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(tool.Description), tool.Id);
            Assert.All(tool.Keywords, keyword => Assert.Equal(keyword.ToLowerInvariant(), keyword));
        }
    }

    [Fact]
    public void Categories_keep_the_order_of_their_first_tool()
    {
        Assert.Equal(["Create", "Organize", "Edit", "Learn"], ToolCatalog.ByCategory().Select(group => group.Key));
        Assert.Equal(ToolCatalog.All, ToolCatalog.ByCategory().SelectMany(group => group));
    }

    [Theory]
    [InlineData(null, new[] { "invoice", "images-to-pdf", "csv-to-pdf", "labels", "mail-merge", "markdown-to-pdf", "merge", "organize", "inspect", "page-layout", "metadata", "page-numbers", "watermark", "protect", "gallery" })]
    [InlineData("  ", new[] { "invoice", "images-to-pdf", "csv-to-pdf", "labels", "mail-merge", "markdown-to-pdf", "merge", "organize", "inspect", "page-layout", "metadata", "page-numbers", "watermark", "protect", "gallery" })]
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
    [InlineData("signature", new[] { "watermark" })]
    [InlineData("readme", new[] { "markdown-to-pdf" })]
    [InlineData("markdown", new[] { "markdown-to-pdf" })]
    [InlineData("merge book", new[] { "merge" })]
    [InlineData("merge vat", new string[0])]
    [InlineData("nothing", new string[0])]
    public void Search_matches_titles_and_keywords(string? query, string[] expected)
    {
        Assert.Equal(expected, Ids(ToolCatalog.Search(query)));
    }

    [Fact]
    public void Search_ranks_a_title_match_above_a_keyword_match()
    {
        // "PDF" and "PDFs" start a word of the Images to PDF, CSV to PDF, Markdown to PDF, Merge, Inspect and Protect titles; "pdf/a" is one of the Gallery's keywords.
        Assert.Equal(["images-to-pdf", "csv-to-pdf", "markdown-to-pdf", "merge", "inspect", "protect", "gallery"], Ids(ToolCatalog.Search("pdf")));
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
    public void FindByPath_resolves_a_base_relative_path(string path, string? expected)
    {
        Assert.Equal(expected, ToolCatalog.FindByPath(path)?.Id);
    }

    [Fact]
    public void Only_tools_that_read_pdfs_accept_them_and_load_the_pdf_reader()
    {
        Assert.Equal(["merge", "organize", "inspect", "page-layout", "metadata", "page-numbers", "watermark", "protect"], Ids(ToolCatalog.Accepting(ToolCatalog.Pdf)));
        Assert.Equal(["merge", "organize", "inspect", "page-layout", "metadata", "page-numbers", "watermark", "protect"], Ids(ToolCatalog.Accepting("APPLICATION/PDF")));
        Assert.Empty(ToolCatalog.Accepting("image/png"));
        Assert.All(ToolCatalog.Accepting(ToolCatalog.Pdf), tool => Assert.True(tool.NeedsPdfReader, tool.Id));
        Assert.Equal("merge", ToolCatalog.Find("merge")?.Href);
        Assert.Null(ToolCatalog.Find("Merge"));
    }
}
