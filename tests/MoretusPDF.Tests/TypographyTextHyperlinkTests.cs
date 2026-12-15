using System.Text.RegularExpressions;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace MoretusPDF.Tests;

/// <summary>Hyperlink spans and containers: /Link annotations with /URI actions, proven with PdfPig.</summary>
public sealed partial class TypographyTextHyperlinkTests
{
    private const string Url = "https://www.museumplantinmoretus.be/en";

    [Fact]
    public void A_hyperlink_span_covers_exactly_its_drawn_text()
    {
        byte[] pdf = Typography.Render(c => c.Text(t =>
        {
            t.Span("Visit the ");
            t.Hyperlink("Plantin-Moretus Museum", Url).Underline().FontColor(Colors.Blue.Darken2);
            t.Span(" in Antwerp.");
        }));
        Assets.Save("typography-text-hyperlink-span.pdf", pdf);

        (PdfRectangle Bounds, string Uri, IReadOnlyList<Letter> Letters) link = Assert.Single(Links(pdf));
        Assert.Equal(Url, link.Uri);
        List<Letter> line = Assert.Single(TextLayout.Lines(pdf));
        string text = TextLayout.Text(line);
        int start = text.IndexOf("Plantin", StringComparison.Ordinal);
        int end = text.IndexOf("Museum", StringComparison.Ordinal) + "Museum".Length;
        for (int i = 0; i < line.Count; i++)
        {
            bool covered = Covers(link.Bounds, line[i]);
            Assert.True(covered == (i >= start && i < end), $"letter {i} '{line[i].Value}' covered: {covered}");
        }

        Assert.All(line.GetRange(start, end - start), l => TextLayout.Inside(l.BoundingBox, link.Bounds));
        Assert.Equal(line[start].StartBaseLine.X, link.Bounds.Left, 0.01);
        Assert.Equal(line[end - 1].EndBaseLine.X, link.Bounds.Right, 0.01);
        Assert.Equal("Plantin-Moretus Museum", Squeeze(string.Concat(link.Letters.Select(l => l.Value))));
    }

    [Fact]
    public void A_hyperlink_span_that_wraps_gets_one_area_per_line()
    {
        byte[] pdf = Typography.Render(c => c.Width(120).Text(t =>
        {
            t.Span("See ");
            t.Hyperlink("the museum website for opening hours and tickets", Url);
        }));
        Assets.Save("typography-text-hyperlink-wrap.pdf", pdf);

        List<(PdfRectangle Bounds, string Uri, IReadOnlyList<Letter> Letters)> links = Links(pdf);
        List<List<Letter>> lines = TextLayout.Lines(pdf);
        Assert.Equal(lines.Count, links.Count);
        Assert.All(links, l => Assert.Equal(Url, l.Uri));

        // Each line's link letters lie inside the area of that line, and "See" is never covered.
        List<Letter> linked = [.. lines.SelectMany(l => l).Skip(3)];
        Assert.All(linked, letter => Assert.Contains(links, l => Covers(l.Bounds, letter)));
        Assert.All(lines[0].Take(3), letter => Assert.DoesNotContain(links, l => Covers(l.Bounds, letter)));
        Assert.Equal(links.Count, links.Select(l => Math.Round(l.Bounds.Bottom, 2)).Distinct().Count());
    }

    [Fact]
    public void A_hyperlink_span_split_across_pages_is_linked_on_every_page()
    {
        string text = string.Join(' ', Enumerable.Repeat("Plantin-Moretus", 40));
        byte[] pdf = Typography.Render(c => c.Text(t => t.Hyperlink(text, Url)), height: 120);
        Assets.Save("typography-text-hyperlink-pages.pdf", pdf);

        int pages = TextLayout.PageCount(pdf);
        Assert.True(pages >= 2);
        for (int page = 1; page <= pages; page++)
        {
            List<(PdfRectangle Bounds, string Uri, IReadOnlyList<Letter> Letters)> links = Links(pdf, page);
            List<List<Letter>> lines = TextLayout.Lines(pdf, page);
            Assert.Equal(lines.Count, links.Count);
            Assert.All(lines.SelectMany(l => l), letter => Assert.Contains(links, l => Covers(l.Bounds, letter)));
        }
    }

    [Fact]
    public void A_hyperlink_container_covers_the_space_its_content_occupies()
    {
        byte[] pdf = Typography.Render(c => c.Column(column =>
        {
            column.Item().Text("Above");
            column.Item().PaddingLeft(30).Hyperlink(Url).Background("#E3F2FD").Height(50).Text("Click anywhere in the box");
        }));
        Assets.Save("typography-text-hyperlink-container.pdf", pdf);

        (PdfRectangle Bounds, string Uri, IReadOnlyList<Letter> Letters) link = Assert.Single(Links(pdf));
        (PdfRectangle box, _) = Assert.Single(TextLayout.Fills(pdf));
        Assert.Equal(Url, link.Uri);

        // QuestPDF semantics: the link covers the measured size of its content (the 50 pt tall text block,
        // as wide as its text), while the background fills all the width the column offers.
        Assert.Equal("Clickanywhereinthebox", string.Concat(link.Letters.Where(l => !string.IsNullOrWhiteSpace(l.Value)).Select(l => l.Value)));
        Assert.Equal(box.Left, link.Bounds.Left, 0.01);
        Assert.Equal(box.Top, link.Bounds.Top, 0.01);
        Assert.Equal(Typography.Margin + 30, link.Bounds.Left, 0.01);
        Assert.Equal(50, link.Bounds.Height, 0.01);
        Assert.Equal(link.Letters[^1].EndBaseLine.X, link.Bounds.Right, 0.01);
        Assert.True(link.Bounds.Right < box.Right - 100, $"link {TextLayout.Describe(link.Bounds)} should stop at the text, box {TextLayout.Describe(box)}");
    }

    [Fact]
    public void A_hyperlink_container_inside_ScaleToFit_follows_the_scale()
    {
        byte[] pdf = Typography.Render(c => c.Padding(10).Width(100).Height(30).ScaleToFit().Hyperlink(Url).Background("#FFCDD2").Width(400).Height(60));
        Assets.Save("typography-text-hyperlink-scaled.pdf", pdf);

        (PdfRectangle Bounds, string Uri, IReadOnlyList<Letter> Letters) link = Assert.Single(Links(pdf));
        (PdfRectangle box, _) = Assert.Single(TextLayout.Fills(pdf));

        // The 400 x 60 content is scaled by 1/4 to fit the 100 pt width: the link is its scaled size, 100 x 15,
        // at the top left of the 100 x 30 box the background fills, to within the few hundredths of a point
        // of the numerical search of the scale factor (12 bisection steps: 400 pt x 1/4096 = 0.1 pt).
        Assert.Equal(box.Left, link.Bounds.Left, 0.01);
        Assert.Equal(box.Top, link.Bounds.Top, 0.01);
        Assert.Equal(100, box.Width, 0.05);
        Assert.Equal(30, box.Height, 0.05);
        Assert.Equal(100, link.Bounds.Width, 0.1);
        Assert.Equal(15, link.Bounds.Height, 0.05);
        Assert.Equal(Typography.Margin + 10, link.Bounds.Left, 0.01);
    }

    [Fact]
    public void A_hyperlink_container_spanning_pages_is_linked_on_every_page()
    {
        byte[] pdf = Typography.Render(c => c.Hyperlink(Url).Column(column =>
        {
            for (int i = 0; i < 30; i++)
            {
                column.Item().Text($"Row {i}");
            }
        }), height: 150);
        Assets.Save("typography-text-hyperlink-container-pages.pdf", pdf);

        int pages = TextLayout.PageCount(pdf);
        Assert.True(pages >= 3);
        for (int page = 1; page <= pages; page++)
        {
            (PdfRectangle Bounds, string Uri, IReadOnlyList<Letter> Letters) link = Assert.Single(Links(pdf, page));
            Assert.Equal(Url, link.Uri);
            Assert.All(TextLayout.Lines(pdf, page).SelectMany(l => l), letter => TextLayout.Inside(letter.BoundingBox, link.Bounds));
        }
    }

    [Fact]
    public void A_link_in_a_repeated_header_is_written_on_every_page_and_pages_without_links_have_no_annots()
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(300, 200);
            page.Margin(20);
            page.Header().Text(t => t.Hyperlink("Home", "https://example.com/"));
            page.Content().Column(column =>
            {
                for (int i = 0; i < 20; i++)
                {
                    column.Item().Text($"Line {i}");
                }
            });
        }))
        .WithMetadata(new DocumentMetadata { TimeProvider = new FixedClock(Typography.Now) })
        .GeneratePdf();
        Assets.Save("typography-text-hyperlink-header.pdf", pdf);

        int pages = TextLayout.PageCount(pdf);
        Assert.True(pages >= 2);
        for (int page = 1; page <= pages; page++)
        {
            Assert.Equal("https://example.com/", Assert.Single(Links(pdf, page)).Uri);
        }

        byte[] plain = Typography.Render(c => c.Text("No link"));
        Assert.DoesNotContain(Typography.Objects(plain).Values, d => d.Contains("/Annots", StringComparison.Ordinal));
    }

    [Fact]
    public void The_annotation_is_a_borderless_printable_URI_link_with_an_ASCII_escaped_URI()
    {
        const string url = "https://example.com/a b/(x)\\/café?q=1";
        byte[] pdf = Typography.Render(c => c.Text(t => t.Hyperlink("odd", url)));
        Assets.Save("typography-text-hyperlink-escaping.pdf", pdf);

        string annotation = Assert.Single(Typography.Objects(pdf).Values, d => d.Contains("/Subtype /Link", StringComparison.Ordinal));
        Assert.Matches(AnnotationPattern(), annotation);
        Assert.Contains(@"/URI (https://example.com/a%20b/\(x\)\\/caf%C3%A9?q=1)", annotation, StringComparison.Ordinal);
        Assert.Equal("https://example.com/a%20b/(x)\\/caf%C3%A9?q=1", Assert.Single(Links(pdf)).Uri);
        Assert.Contains(Typography.Objects(pdf).Values, d => d.Contains("/Type /Page ", StringComparison.Ordinal) && d.Contains("/Annots [", StringComparison.Ordinal));
    }

    [Fact]
    public void Empty_urls_are_rejected()
    {
        Assert.ThrowsAny<ArgumentException>(() => Typography.Render(c => c.Text(t => t.Hyperlink("x", ""))));
        Assert.ThrowsAny<ArgumentException>(() => Typography.Render(c => c.Text(t => t.Hyperlink("x", null!))));
        Assert.ThrowsAny<ArgumentException>(() => Typography.Render(c => c.Hyperlink(" ").Text("x")));
    }

    [Fact]
    public void Linked_output_is_deterministic()
    {
        byte[] Build() => Typography.Render(c => c.Column(column =>
        {
            column.Item().Text(t => t.Hyperlink("first", "https://example.com/1"));
            column.Item().Hyperlink("https://example.com/2").Text("second");
        }));
        Assert.Equal(Build(), Build());
    }

    private static List<(PdfRectangle Bounds, string Uri, IReadOnlyList<Letter> Letters)> Links(byte[] pdf, int page = 1)
    {
        using PdfDocument document = PdfDocument.Open(pdf);
        return [.. document.GetPage(page).GetHyperlinks().Select(h => (h.Bounds, h.Uri, h.Letters))];
    }

    /// <summary>True when the centre of the letter box lies in the link area.</summary>
    private static bool Covers(PdfRectangle area, Letter letter)
    {
        PdfPoint centre = letter.BoundingBox.Centroid;
        return centre.X >= area.Left && centre.X <= area.Right && centre.Y >= area.Bottom && centre.Y <= area.Top;
    }

    private static string Squeeze(string value) => string.Join(' ', value.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    [GeneratedRegex(@"^<< /Type /Annot /Subtype /Link /Rect \[[\d. ]+\] /Border \[0 0 0\] /F 4 /A << /Type /Action /S /URI /URI \(.*\) >> >>\s*$", RegexOptions.Singleline)]
    private static partial Regex AnnotationPattern();
}
