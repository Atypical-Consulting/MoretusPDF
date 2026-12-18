using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Actions;
using UglyToad.PdfPig.Annotations;

namespace MoretusPDF.Tests;

/// <summary>Shared documents and read-back helpers for the section tests.</summary>
internal static class SectionDocs
{
    /// <summary>Page 1: one link per chapter (text produced by <paramref name="row"/>). Then one page per chapter, 'pagesPerChapter' pages each.</summary>
    public static byte[] Toc(Action<TextDescriptor, string> row, int chapters = 3, int pagesPerChapter = 1, bool linkRows = true)
    {
        return Document.Create(container => container.Page(page =>
        {
            page.Size(300, 200);
            page.Margin(20);
            page.Content().Column(column =>
            {
                column.Item().Column(toc =>
                {
                    for (int c = 1; c <= chapters; c++)
                    {
                        string name = $"ch{c}";
                        IContainer item = toc.Item();
                        if (linkRows)
                        {
                            item = item.SectionLink(name);
                        }

                        item.Text(text => row(text, name));
                    }
                });
                for (int c = 1; c <= chapters; c++)
                {
                    column.Item().PageBreak();
                    column.Item().Section($"ch{c}").Text($"Chapter {c} heading");
                    for (int p = 1; p < pagesPerChapter; p++)
                    {
                        column.Item().PageBreak();
                        column.Item().Section($"ch{c}").Text($"Chapter {c} continued {p}");
                    }
                }
            });
        })).GeneratePdf();
    }

    /// <summary>Each link annotation of each page: (page, GoTo destination page).</summary>
    public static List<(int Page, int Target, double Top)> Links(byte[] pdf)
    {
        using PdfDocument document = PdfDocument.Open(pdf);
        List<(int, int, double)> links = [];
        foreach (UglyToad.PdfPig.Content.Page page in document.GetPages())
        {
            foreach (Annotation link in page.GetAnnotations().Where(a => a.Type == AnnotationType.Link))
            {
                if (link.Action is AbstractGoToAction { Destination: { } destination })
                {
                    links.Add((page.Number, destination.PageNumber, destination.Coordinates.Top ?? double.NaN));
                }
            }
        }

        return links;
    }

    public static int PageOfText(byte[] pdf, string text)
    {
        IReadOnlyList<string> pages = Pdf.PageTexts(pdf);
        return pages.Select((t, i) => (t, i)).First(p => p.t.Contains(text, StringComparison.Ordinal)).i + 1;
    }
}

/// <summary>Section and container SectionLink: named destinations, GoTo actions and validation.</summary>
public sealed class LayoutSectionLinkTests
{
    [Fact]
    public void Links_resolve_through_the_name_tree_to_the_page_of_the_heading()
    {
        byte[] pdf = SectionDocs.Toc((text, name) => text.Span($"Go to {name}"));
        Assets.Save("layout-section-link.pdf", pdf);

        List<(int Page, int Target, double Top)> links = SectionDocs.Links(pdf);
        Assert.Equal(3, links.Count);
        Assert.All(links, l => Assert.Equal(1, l.Page));
        Assert.Equal([2, 3, 4], links.Select(l => l.Target));
        for (int c = 1; c <= 3; c++)
        {
            Assert.Equal(c + 1, SectionDocs.PageOfText(pdf, $"Chapter {c} heading"));
        }

        // The destination is the top of the heading's content box: the page's top margin (200 - 20).
        Assert.All(links, l => Assert.Equal(180, l.Top, 0.5));
    }

    [Fact]
    public void A_link_to_a_section_that_is_never_drawn_fails_naming_it()
    {
        DocumentLayoutException error = Assert.Throws<DocumentLayoutException>(() => Document.Create(container => container.Page(page =>
        {
            page.Size(200, 200);
            page.Content().SectionLink("nowhere").Text("x");
        })).GeneratePdf());
        Assert.Contains("nowhere", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_link_to_an_empty_section_resolves_to_where_the_section_sits()
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(200, 200);
            page.Margin(20);
            page.Content().Column(column =>
            {
                column.Item().SectionLink("gap").Text("Go to gap");
                column.Item().PageBreak();
                column.Item().Section("gap");
                column.Item().Text("After the gap");
            });
        })).GeneratePdf();
        Assets.Save("layout-section-link-empty.pdf", pdf);

        (int Page, int Target, double Top) link = Assert.Single(SectionDocs.Links(pdf));
        Assert.Equal(1, link.Page);
        Assert.Equal(2, link.Target);
        Assert.Equal(180, link.Top, 0.5);
    }

    [Fact]
    public void An_empty_section_with_no_content_at_all_is_still_a_destination()
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(200, 200);
            page.Margin(20);
            page.Content().Column(column =>
            {
                column.Item().SectionLink("e").Text("Go");
                column.Item().Section("e").Element(_ => { });
            });
        })).GeneratePdf();

        Assert.Equal(1, Assert.Single(SectionDocs.Links(pdf)).Target);
    }

    [Theory]
    [InlineData("pagebreak")]
    [InlineData("row")]
    [InlineData("skiponce")]
    [InlineData("table")]
    [InlineData("grid")]
    [InlineData("inlined")]
    [InlineData("multicolumn")]
    [InlineData("text")]
    [InlineData("column")]
    [InlineData("height0")]
    public void Empty_content_of_any_kind_still_makes_the_section_a_destination(string kind)
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(200, 200);
            page.Margin(20);
            page.Content().Column(column =>
            {
                column.Item().SectionLink("e").Text("Go");
                IContainer s = column.Item().Section("e");
                switch (kind)
                {
                    case "pagebreak": s.PageBreak(); break;
                    case "row": s.Row(r => r.RelativeItem()); break;
                    case "skiponce": s.SkipOnce().Text("a"); break;
                    case "table": s.Table(t => { t.ColumnsDefinition(c => c.RelativeColumn()); t.Cell().Text(string.Empty); }); break;
                    case "grid": s.Grid(g => { }); break;
                    case "inlined": s.Inlined(i => { }); break;
                    case "multicolumn": s.MultiColumn(m => m.Content().Text(string.Empty)); break;
                    case "text": s.Text(string.Empty); break;
                    case "column": s.Column(_ => { }); break;
                    default: s.Height(0); break;
                }
            });
        })).GeneratePdf();

        Assert.Equal(1, Assert.Single(SectionDocs.Links(pdf)).Target);
    }

    [Fact]
    public void A_section_hidden_by_ShowIf_is_not_drawn_and_the_error_explains_how_an_empty_section_differs()
    {
        DocumentLayoutException error = Assert.Throws<DocumentLayoutException>(() => Document.Create(container => container.Page(page =>
        {
            page.Size(200, 200);
            page.Content().Column(column =>
            {
                column.Item().SectionLink("hidden").Text("Go");
                column.Item().ShowIf(false).Section("hidden").Text("x");
            });
        })).GeneratePdf());

        Assert.Contains("'hidden'", error.Message, StringComparison.Ordinal);
        Assert.Contains("empty Section is still a valid target", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Section_names_must_not_be_empty()
    {
        Assert.Throws<ArgumentException>(() => Document.Create(container => container.Page(page => page.Content().Section(string.Empty).Text("x"))).GeneratePdf());
        Assert.Throws<ArgumentException>(() => Document.Create(container => container.Page(page => page.Content().SectionLink(string.Empty).Text("x"))).GeneratePdf());
        Assert.Throws<ArgumentNullException>(() => Document.Create(container => container.Page(page => page.Content().Section(null!).Text("x"))).GeneratePdf());
    }

    [Fact]
    public void Non_ascii_names_and_duplicate_sections_work_and_the_output_is_valid()
    {
        byte[] Build() => Document.Create(container => container.Page(page =>
        {
            page.Size(300, 200);
            page.Margin(20);
            page.Content().Column(column =>
            {
                column.Item().SectionLink("Éléments (1)").Text("link");
                column.Item().PageBreak();
                column.Item().Section("Éléments (1)").Text("first");
                column.Item().Section("Éléments (1)").Text("second");
                column.Item().Section("a").Text("a");
            });
        })).GeneratePdf();

        byte[] pdf = Build();
        Assets.Save("layout-section-link-names.pdf", pdf);
        Assert.Equal(pdf, Build());
        Assert.Equal(2, Assert.Single(SectionDocs.Links(pdf)).Target);
    }

    [Fact]
    public void A_document_without_sections_has_no_name_tree()
    {
        byte[] pdf = Document.Create(container => container.Page(page => page.Content().Text("plain"))).GeneratePdf();
        Assert.DoesNotContain("/Dests", System.Text.Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
    }
}

public sealed class SectionInteractionTests
{
    private static byte[] Build(bool balance, PDFA_Conformance conformance = PDFA_Conformance.None) => Document.Create(container => container.Page(page =>
    {
        page.Size(300, 400);
        page.Margin(20);
        page.Content().Column(column =>
        {
            column.Item().SectionLink("target").Text("Go to target").FontFamily("Roboto");
            column.Item().MultiColumn(columns =>
            {
                columns.Columns(2);
                if (balance)
                {
                    columns.BalanceHeight();
                }

                columns.Content().Column(content =>
                {
                    content.Item().Section("target").Text("Target heading").FontFamily("Roboto");
                    for (int i = 0; i < 6; i++)
                    {
                        content.Item().Text($"Line {i}").FontFamily("Roboto");
                    }
                });
            });
        });
    })).WithSettings(new DocumentSettings { PDFA_Conformance = conformance }).GeneratePdf();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_section_in_a_multicolumn_keeps_its_real_destination(bool balance)
    {
        // The section's first line sits just under the 20 pt margin and the 14 pt link line: measuring the columns on a scratch canvas must not record a destination.
        double top = SectionDocs.Links(Build(balance)).Single().Top;

        Assert.InRange(top, 360, 380);
    }

    [Fact]
    public void Section_links_are_printable_annotations_in_a_pdfa_document()
    {
        byte[] pdf = Build(balance: true, PDFA_Conformance.PDFA_2B);

        Assert.Single(SectionDocs.Links(pdf));
        Assert.Contains("/F 4 ", System.Text.Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
    }
}
