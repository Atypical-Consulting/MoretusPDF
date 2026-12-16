using System.Globalization;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>CurrentPageNumber().Format(...) and TotalPages().Format(...).</summary>
public sealed class TypographyTextPageNumberTests
{
    [Fact]
    public void Page_numbers_use_the_formatter_on_every_page()
    {
        byte[] pdf = Build(text =>
        {
            text.Span("Page ");
            text.CurrentPageNumber().Format(n => n?.ToString("00", CultureInfo.InvariantCulture));
            text.Span(" of ");
            text.TotalPages().Format(Roman).Bold();
        });
        Assets.Save("typography-text-page-number-format.pdf", pdf);

        IReadOnlyList<string> pages = Pdf.PageTexts(pdf);
        Assert.Equal(3, pages.Count);
        for (int i = 0; i < pages.Count; i++)
        {
            Assert.EndsWith($"Page {i + 1:00} of III", pages[i], StringComparison.Ordinal);
        }

        Assert.Contains(Pdf.Letters(pdf), l => l.Value == "I" && l.FontName?.EndsWith("Roboto-Bold", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void The_formatter_receives_the_number_and_a_null_result_prints_nothing()
    {
        List<int?> seen = [];
        byte[] pdf = Build(text =>
        {
            text.Span("[");
            text.CurrentPageNumber().Format(n =>
            {
                seen.Add(n);
                return n == 2 ? null : $"p{n}";
            });
            text.Span("]");
        });

        Assert.Equal(["[p1]", "[]", "[p3]"], Pdf.PageTexts(pdf).Select(t => "[" + t.Split('[')[^1]));
        Assert.Contains(1, seen);
        Assert.Contains(3, seen);
        Assert.DoesNotContain(null, seen);
    }

    [Fact]
    public void The_last_Format_wins_and_the_default_is_the_invariant_number()
    {
        byte[] pdf = Build(text =>
        {
            text.CurrentPageNumber().Format(_ => "ignored").Format(n => $"<{n}>");
            text.Span(" ");
            text.TotalPages();
        });
        Assert.EndsWith("<2> 3", Pdf.PageTexts(pdf)[1], StringComparison.Ordinal);
    }

    [Fact]
    public void A_null_formatter_is_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => Build(text => text.CurrentPageNumber().Format(null!)));
    }

    [Fact]
    public void A_wider_total_from_the_formatter_is_laid_out_with_the_final_value()
    {
        // The first pass counts pages with a provisional total; the formatted text must be re-measured.
        byte[] pdf = Build(text => text.TotalPages().Format(n => new string('#', n ?? 0)).FontSize(20), alignRight: true);
        IReadOnlyList<string> pages = Pdf.PageTexts(pdf);
        Assert.All(pages, p => Assert.EndsWith("###", p, StringComparison.Ordinal));
        double right = Pdf.Letters(pdf).Where(l => l.Value == "#").Max(l => l.EndBaseLine.X);
        Assert.Equal(300 - 20, right, 0.05);
    }

    [Fact]
    public void Body_text_with_a_page_number_span_is_laid_out_with_the_final_total()
    {
        // Static text may reuse its lines between the two layout passes; text with a page number span must not,
        // or the body would print the first pass's total (0).
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(300, 200);
            page.Margin(20);
            page.Content().Column(column =>
            {
                column.Item().Text(text =>
                {
                    text.Span("Body ");
                    text.CurrentPageNumber();
                    text.Span(" of ");
                    text.TotalPages();
                });
                for (int i = 0; i < 25; i++)
                {
                    column.Item().Text($"Line {i}");
                }
            });
            page.Footer().Text(text =>
            {
                text.CurrentPageNumber();
                text.Span(" / ");
                text.TotalPages();
            });
        }))
        .WithMetadata(new DocumentMetadata { TimeProvider = new FixedClock(Typography.Now) })
        .GeneratePdf();

        IReadOnlyList<string> pages = Pdf.PageTexts(pdf);
        Assert.Equal(3, pages.Count);
        Assert.Contains("Body 1 of 3", pages[0], StringComparison.Ordinal);
        Assert.EndsWith("1 / 3", pages[0], StringComparison.Ordinal);
        Assert.EndsWith("2 / 3", pages[1], StringComparison.Ordinal);
        Assert.EndsWith("3 / 3", pages[2], StringComparison.Ordinal);
    }

    private static byte[] Build(Action<TextDescriptor> footer, bool alignRight = false) =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(300, 200);
            page.Margin(20);
            page.Content().Column(column =>
            {
                for (int i = 0; i < 25; i++)
                {
                    column.Item().Text($"Line {i}");
                }
            });
            IContainer slot = page.Footer();
            (alignRight ? slot.AlignRight() : slot).Text(footer);
        }))
        .WithMetadata(new DocumentMetadata { TimeProvider = new FixedClock(Typography.Now) })
        .GeneratePdf();

    private static string? Roman(int? number) => number switch
    {
        1 => "I",
        2 => "II",
        3 => "III",
        4 => "IV",
        _ => number?.ToString(CultureInfo.InvariantCulture),
    };
}
