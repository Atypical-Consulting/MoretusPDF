using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Demo.Documents.Tools;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Actions;
using UglyToad.PdfPig.Annotations;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class MarkdownDocumentTests
{
    private static MarkdownOutcome Create(string? markdown, MarkdownOptions? options = null)
    {
        MarkdownOutcome outcome = MarkdownDocument.Create(markdown, options);
        PdfValidation.Validate(outcome.Pdf, $"markdown-{Guid.NewGuid():N}");
        return outcome;
    }

    private static string Text(MarkdownOutcome outcome) => PdfText.All(outcome.Pdf);

    private static int IndexOf(string haystack, string needle) => haystack.IndexOf(needle, StringComparison.Ordinal);

    [Fact]
    public void The_sample_has_every_construct_in_reading_order()
    {
        MarkdownOutcome outcome = Create(MarkdownSample.Text);
        string text = Text(outcome);

        string[] inOrder =
        [
            "Release notes", "What is supported", "that nest", "Write some Markdown", "A blockquote", "Document.Create",
            "A table", "Company", "5,000", "Images are not fetched",
        ];
        int last = -1;
        foreach (string part in inOrder)
        {
            int at = IndexOf(text, part);
            Assert.True(at > last, $"'{part}' is missing or out of order.");
            last = at;
        }

        Assert.False(outcome.Truncated);
        Assert.Equal(1, outcome.ImageCount);
    }

    [Fact]
    public void Headings_get_smaller_with_their_level()
    {
        MarkdownOutcome outcome = Create("# One\n\n## Two\n\n###### Six\n\nBody");
        using PdfDocument document = PdfText.Open(outcome.Pdf);
        Dictionary<string, double> sizes = document.GetPages().Single().GetWords()
            .ToDictionary(word => word.Text, word => word.Letters[0].FontSize);

        Assert.True(sizes["One"] > sizes["Two"]);
        Assert.True(sizes["Two"] > sizes["Six"]);
        Assert.True(sizes["Six"] >= sizes["Body"]);
    }

    [Fact]
    public void Strong_and_emphasis_use_other_faces()
    {
        MarkdownOutcome outcome = Create("plain **strong** *slanted* end");
        using PdfDocument document = PdfText.Open(outcome.Pdf);
        Dictionary<string, string> fonts = document.GetPages().Single().GetWords()
            .ToDictionary(word => word.Text, word => word.FontName ?? string.Empty);

        Assert.NotEqual(fonts["plain"], fonts["strong"]);
        Assert.NotEqual(fonts["plain"], fonts["slanted"]);
        Assert.NotEqual(fonts["strong"], fonts["slanted"]);
    }

    [Fact]
    public void A_link_is_a_clickable_annotation_with_its_address()
    {
        MarkdownOutcome outcome = Create("Visit [the docs](https://example.com/docs) or <https://example.org> now.");
        using PdfDocument document = PdfText.Open(outcome.Pdf);
        string?[] uris = [.. document.GetPages().Single().GetAnnotations()
            .Where(annotation => annotation.Type == AnnotationType.Link)
            .Select(annotation => (annotation.Action as UriAction)?.Uri)];

        Assert.Contains("https://example.com/docs", uris);
        Assert.Contains("https://example.org", uris);
        Assert.Contains("the docs", Text(outcome));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("../relative/page.html")]
    [InlineData("file:///etc/passwd")]
    public void A_link_that_is_not_http_or_mailto_is_shown_but_not_clickable(string target)
    {
        MarkdownOutcome outcome = Create($"[click me]({target})");
        using PdfDocument document = PdfText.Open(outcome.Pdf);

        Assert.Contains("click me", Text(outcome));
        Assert.DoesNotContain(document.GetPages().Single().GetAnnotations(), annotation => annotation.Type == AnnotationType.Link);
    }

    [Fact]
    public void Lists_are_numbered_bulleted_and_nested()
    {
        MarkdownOutcome outcome = Create("3. three\n4. four\n\n- dot\n  - inner\n- next");
        string text = Text(outcome);

        Assert.Contains("3.", text, StringComparison.Ordinal);
        Assert.Contains("4.", text, StringComparison.Ordinal);
        Assert.True(IndexOf(text, "three") < IndexOf(text, "four"));
        Assert.True(IndexOf(text, "dot") < IndexOf(text, "inner"));
        Assert.True(IndexOf(text, "inner") < IndexOf(text, "next"));
        Assert.Contains('•', text);
    }

    [Fact]
    public void Fenced_code_keeps_its_lines_and_indentation()
    {
        MarkdownOutcome outcome = Create("```\nif (x)\n{\n    run();\n}\n```");
        using PdfDocument document = PdfText.Open(outcome.Pdf);
        Page page = document.GetPages().Single();
        Dictionary<string, double> left = page.GetWords().ToDictionary(word => word.Text, word => word.BoundingBox.Left, StringComparer.Ordinal);

        Assert.True(left["run();"] > left["if"] + 5, "the code's indentation is lost");
        Assert.True(page.GetWords().First(word => word.Text == "if").BoundingBox.Bottom > page.GetWords().First(word => word.Text == "run();").BoundingBox.Bottom);
    }

    [Fact]
    public void A_blockquote_is_drawn_indented_from_the_text()
    {
        MarkdownOutcome outcome = Create("Normal\n\n> Quoted **text**");
        using PdfDocument document = PdfText.Open(outcome.Pdf);
        Page page = document.GetPages().Single();

        Assert.True(page.GetWords().First(word => word.Text == "Quoted").BoundingBox.Left > page.GetWords().First(word => word.Text == "Normal").BoundingBox.Left + 5);
    }

    [Fact]
    public void A_table_aligns_its_columns_as_marked()
    {
        MarkdownOutcome outcome = Create("| Name | Qty | Price |\n|:-----|:---:|------:|\n| Apple | 3 | 1.50 |\n| Kiwi | 12 | 20.00 |");
        using PdfDocument document = PdfText.Open(outcome.Pdf);
        Page page = document.GetPages().Single();
        Dictionary<string, UglyToad.PdfPig.Content.Word> words = page.GetWords().ToDictionary(word => word.Text, StringComparer.Ordinal);

        // Left column starts together; right column ends together; centred column is centred on the same axis.
        Assert.Equal(words["Apple"].BoundingBox.Left, words["Kiwi"].BoundingBox.Left, 0.5);
        Assert.Equal(words["1.50"].BoundingBox.Right, words["20.00"].BoundingBox.Right, 0.5);
        double c3 = (words["3"].BoundingBox.Left + words["3"].BoundingBox.Right) / 2;
        double c12 = (words["12"].BoundingBox.Left + words["12"].BoundingBox.Right) / 2;
        Assert.Equal(c3, c12, 0.5);
        Assert.True(words["Name"].BoundingBox.Bottom > words["Apple"].BoundingBox.Bottom);
    }

    [Fact]
    public void A_long_table_breaks_across_pages_and_repeats_its_header()
    {
        string rows = string.Join('\n', Enumerable.Range(1, 120).Select(i => $"| row{i} | value{i} |"));
        MarkdownOutcome outcome = Create("| Key | Value |\n|---|---|\n" + rows);
        string[] pages = [.. PdfText.Pages(outcome.Pdf)];

        Assert.True(pages.Length >= 2);
        Assert.All(pages, page => Assert.Contains("Key", page, StringComparison.Ordinal));
        Assert.Contains("row120", pages[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void A_table_with_ragged_rows_still_lays_out()
    {
        MarkdownOutcome outcome = Create("| a | b | c |\n|---|---|---|\n| 1 |\n| 2 | 3 | 4 | 5 |");

        Assert.Contains("a", Text(outcome), StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(Text(outcome)));
    }

    [Fact]
    public void An_image_is_a_placeholder_with_its_alt_text_and_nothing_is_fetched()
    {
        MarkdownOutcome outcome = Create("Before ![Company logo](https://example.invalid/logo.png) after");
        using PdfDocument document = PdfText.Open(outcome.Pdf);

        Assert.Contains("[Image: Company logo]", Text(outcome), StringComparison.Ordinal);
        Assert.Empty(document.GetPages().Single().GetImages());
        Assert.Empty(document.GetPages().Single().GetAnnotations());
        Assert.Equal(1, outcome.ImageCount);
    }

    [Fact]
    public void Embedded_html_is_shown_as_text()
    {
        MarkdownOutcome outcome = Create("<div class=\"x\">raw</div>\n\nA <b>bold</b> word and <script>alert(1)</script>");
        string text = Text(outcome);

        Assert.Contains("<div", text, StringComparison.Ordinal);
        Assert.Contains("<b>", text, StringComparison.Ordinal);
        Assert.Contains("<script>", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_thematic_break_and_strikethrough_do_not_break_the_flow()
    {
        MarkdownOutcome outcome = Create("above\n\n---\n\n~~gone~~ below");
        string text = Text(outcome);

        Assert.True(IndexOf(text, "above") < IndexOf(text, "gone"));
        Assert.True(IndexOf(text, "gone") < IndexOf(text, "below"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n\n  ")]
    [InlineData(null)]
    public void An_empty_text_still_gives_a_valid_one_page_pdf(string? markdown)
    {
        MarkdownOutcome outcome = Create(markdown);

        Assert.Single(PdfText.Pages(outcome.Pdf));
    }

    [Fact]
    public void The_page_size_follows_the_option()
    {
        using PdfDocument a4 = PdfText.Open(Create("x", new MarkdownOptions { PageSize = MarkdownPageSize.A4 }).Pdf);
        using PdfDocument letter = PdfText.Open(Create("x", new MarkdownOptions { PageSize = MarkdownPageSize.Letter }).Pdf);

        Assert.Equal(595.28, a4.GetPage(1).Width, 0.5);
        Assert.Equal(612, letter.GetPage(1).Width, 0.5);
        Assert.Equal(792, letter.GetPage(1).Height, 0.5);
    }

    [Fact]
    public void The_theme_font_is_the_one_used()
    {
        using PdfDocument roboto = PdfText.Open(Create("Hello").Pdf);
        using PdfDocument source = PdfText.Open(Create("Hello", new MarkdownOptions { FontFamily = DemoFonts.SourceSans3 }).Pdf);

        Assert.Contains("Roboto", roboto.GetPage(1).GetWords().First().FontName, StringComparison.Ordinal);
        Assert.Contains("SourceSans", source.GetPage(1).GetWords().First().FontName, StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_text_gives_the_same_bytes()
    {
        Assert.Equal(MarkdownDocument.Create(MarkdownSample.Text).Pdf, MarkdownDocument.Create(MarkdownSample.Text).Pdf);
    }

    [Fact]
    public void A_very_large_text_is_cut_and_says_so()
    {
        string big = string.Concat(Enumerable.Repeat("A line of text that goes on.\n\n", 12_000));
        MarkdownOutcome outcome = MarkdownDocument.Create(big);

        Assert.True(big.Length > MarkdownDocument.MaxCharacters);
        Assert.True(outcome.Truncated);
        PdfValidation.Validate(outcome.Pdf, "markdown-large");
    }

    [Fact]
    public void Control_characters_and_broken_surrogates_are_dropped()
    {
        MarkdownOutcome outcome = Create("a\u0000b\u0007c \uD800 d\r\ne\rf \U0001F600 ");

        Assert.Contains("abc", Text(outcome), StringComparison.Ordinal);
    }

    public static TheoryData<string> Hostile =>
    [
        string.Concat(Enumerable.Repeat("> ", 300)) + "deep",
        string.Concat(Enumerable.Repeat("- ", 300)) + "deep",
        string.Concat(Enumerable.Repeat("*", 500)),
        string.Concat(Enumerable.Repeat("[", 400)) + "x" + string.Concat(Enumerable.Repeat("](u)", 400)),
        "| a |\n|---|\n" + string.Concat(Enumerable.Repeat("| x | y | z |\n", 3)),
        "```\n" + new string('x', 50_000) + "\n```",
        new string('w', 30_000),
        "[ref]: javascript:alert(1)\n\n[ref] ![ref] ![](x)",
        "| |\n|-|\n|\u0000|",
        "&amp; &#0; &#xD800; &bogus; &#99999999;",
        "‮reversed ​ zero-width ￿",
        "* [ ] task\n* [x] done",
        "1. a\n\n   code\n\n       indented code\n\n2. b",
    ];

    [Theory]
    [MemberData(nameof(Hostile))]
    public void Hostile_input_never_throws_and_always_validates(string markdown)
    {
        MarkdownOutcome outcome = Create(markdown);

        Assert.NotEmpty(outcome.Pdf);
    }

    [Fact]
    public void The_code_panel_follows_the_options()
    {
        string code = MarkdownToPdfCode.Build(new MarkdownOptions { PageSize = MarkdownPageSize.Letter, FontFamily = DemoFonts.SourceSans3 });

        Assert.Contains("PageSizes.Letter", code, StringComparison.Ordinal);
        Assert.Contains("\"Source Sans 3\"", code, StringComparison.Ordinal);
        Assert.Contains("Markdown.Parse", code, StringComparison.Ordinal);
    }
}
