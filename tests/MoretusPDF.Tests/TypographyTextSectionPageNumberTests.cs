using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>Begin/End/PageNumberWithin/TotalPagesWithin section spans and the multi-pass convergence they need.</summary>
public sealed class TypographyTextSectionPageNumberTests
{
    [Fact]
    public void A_toc_prints_the_start_end_and_length_of_every_chapter()
    {
        byte[] pdf = SectionDocs.Toc(
            (t, name) =>
            {
                t.Span($"{name}:");
                t.BeginPageNumberOfSection(name);
                t.Span("-");
                t.EndPageNumberOfSection(name);
                t.Span("/");
                t.TotalPagesWithinSection(name);
            },
            pagesPerChapter: 2);
        Assets.Save("typography-section-page-numbers.pdf", pdf);

        string toc = Pdf.PageTexts(pdf)[0];
        Assert.Contains("ch1:2-3/2", toc, StringComparison.Ordinal);
        Assert.Contains("ch2:4-5/2", toc, StringComparison.Ordinal);
        Assert.Contains("ch3:6-7/2", toc, StringComparison.Ordinal);
        Assert.Equal(4, SectionDocs.PageOfText(pdf, "Chapter 2 heading"));
        Assert.All(SectionDocs.Links(pdf), l => Assert.Equal(1, l.Page));
        Assert.Equal([2, 4, 6], SectionDocs.Links(pdf).Select(l => l.Target));
    }

    [Fact]
    public void Page_number_within_a_section_counts_from_one_and_is_null_outside()
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(300, 200);
            page.Margin(20);
            page.Content().Column(column =>
            {
                column.Item().Text("front");
                column.Item().PageBreak();
                column.Item().Section("s").Text("a");
                column.Item().PageBreak();
                column.Item().Section("s").Text("b");
                column.Item().PageBreak();
                column.Item().Section("s").Text("c");
                column.Item().PageBreak();
                column.Item().Text("back");
            });
            page.Footer().Text(t => t.PageNumberWithinSection("s").Format(n => n is null ? "out" : $"in{n}"));
        })).GeneratePdf();

        IReadOnlyList<string> pages = Pdf.PageTexts(pdf);
        Assert.Equal(["out", "in1", "in2", "in3", "out"], pages.Select(p => p[^(p.EndsWith("out", StringComparison.Ordinal) ? 3 : 3)..]));
    }

    [Fact]
    public void Numbers_that_change_the_layout_converge()
    {
        // Each number prints as many '#' as its value: a long TOC pushes content, so chapters move between passes.
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(300, 200);
            page.Margin(20);
            page.Content().Column(column =>
            {
                column.Item().Text(t => t.BeginPageNumberOfSection("late").Format(n => new string('#', (n ?? 0) * 30)));
                column.Item().Height(100);
                column.Item().Section("late").Text("late heading");
            });
        })).GeneratePdf();

        int page = SectionDocs.PageOfText(pdf, "late heading");
        string toc = Pdf.PageTexts(pdf)[0];
        Assert.Equal(page * 30, toc.Count(c => c == '#'));
    }

    private sealed class CountingDocument(bool printNumbers) : IDocument
    {
        public int Composed { get; private set; }

        public void Compose(IDocumentContainer container)
        {
            Composed++;
            container.Page(page =>
            {
                page.Size(300, 200);
                page.Content().Column(column =>
                {
                    column.Item().SectionLink("s").Text(t =>
                    {
                        t.Span("toc ");
                        if (printNumbers)
                        {
                            t.BeginPageNumberOfSection("s");
                        }
                    });
                    column.Item().Section("s").Text("heading");
                });
            });
        }
    }

    [Fact]
    public void Sections_and_links_alone_need_a_single_pass_and_are_deterministic()
    {
        CountingDocument document = new(printNumbers: false);
        byte[] first = document.GeneratePdf();
        Assert.Equal(1, document.Composed);
        Assert.Equal(first, new CountingDocument(false).GeneratePdf());
        Assert.Contains("toc", Pdf.PageTexts(first)[0], StringComparison.Ordinal);

        Assert.Contains("toc 1", Pdf.PageTexts(new CountingDocument(true).GeneratePdf())[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Reading_an_undeclared_section_fails_naming_it()
    {
        DocumentLayoutException error = Assert.Throws<DocumentLayoutException>(() => Document.Create(container => container.Page(page =>
            page.Content().Text(t => t.BeginPageNumberOfSection("ghost")))).GeneratePdf());
        Assert.Contains("ghost", error.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => Document.Create(container => container.Page(page =>
            page.Content().Text(t => t.EndPageNumberOfSection(string.Empty)))).GeneratePdf());
    }
}
