using MoretusPDF.Fluent;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Annotations;

namespace MoretusPDF.Tests;

/// <summary>TextDescriptor.SectionLink: link annotations over the span, GoTo to the section.</summary>
public sealed class TypographyTextSectionLinkTests
{
    private static byte[] Build(float width, Action<TextDescriptor> text) => Document.Create(container => container.Page(page =>
    {
        page.Size(width, 200);
        page.Margin(20);
        page.Content().Column(column =>
        {
            column.Item().Text(text);
            column.Item().PageBreak();
            column.Item().Section("ch2").Text("Chapter 2");
        });
    })).GeneratePdf();

    [Fact]
    public void A_section_link_span_covers_its_words_and_goes_to_the_section()
    {
        byte[] pdf = Build(300, t =>
        {
            t.Span("See ");
            t.SectionLink("chapter 2", "ch2");
            t.Span(" now");
        });
        Assets.Save("typography-text-section-link.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        Annotation link = Assert.Single(document.GetPage(1).GetAnnotations(), a => a.Type == AnnotationType.Link);
        Assert.Equal(2, Assert.IsAssignableFrom<UglyToad.PdfPig.Actions.AbstractGoToAction>(link.Action).Destination!.PageNumber);
        List<UglyToad.PdfPig.Content.Word> words = document.GetPage(1).GetWords().ToList();
        double left = words.First(w => w.Text == "chapter").BoundingBox.Left;
        double right = words.First(w => w.Text == "2").BoundingBox.Right;
        Assert.Equal(left, link.Rectangle.Left, 1.0);
        Assert.Equal(right, link.Rectangle.Right, 1.0);
    }

    [Fact]
    public void A_wrapped_section_link_gives_one_annotation_per_line()
    {
        byte[] pdf = Build(110, t => t.SectionLink("alpha beta gamma delta epsilon zeta", "ch2"));
        using PdfDocument document = PdfDocument.Open(pdf);
        Assert.True(document.GetPage(1).GetAnnotations().Count(a => a.Type == AnnotationType.Link) >= 2);
    }

    [Fact]
    public void Url_and_section_links_next_to_each_other_stay_separate()
    {
        byte[] pdf = Build(300, t =>
        {
            t.Hyperlink("web", "https://example.org/");
            t.SectionLink("sec", "ch2");
        });
        using PdfDocument document = PdfDocument.Open(pdf);
        Assert.Equal(2, document.GetPage(1).GetAnnotations().Count(a => a.Type == AnnotationType.Link));
    }

    [Fact]
    public void An_empty_section_name_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => Build(300, t => t.SectionLink("x", string.Empty)));
    }
}
