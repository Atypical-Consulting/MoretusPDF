using System.Globalization;
using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Demo.Documents.Merging;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>
/// Files for the organize page's "Try with sample files" button: a handbook with links and bookmarks (to show they
/// survive), the merge page's budget and its damaged scan (to show a file that cannot be read is reported). Deterministic.
/// </summary>
public static class OrganizeSamples
{
    private static readonly (string Section, string Title, string Body)[] Chapters =
    [
        ("hours", "Working hours", "The office is open from 8:00 to 18:30. Core hours are 10:00 to 16:00; the rest is yours to arrange with your team."),
        ("leave", "Leave", "Everyone has 25 days of paid leave a year, plus the public holidays. Ask for leave in the planning tool two weeks ahead."),
        ("expenses", "Expenses", "Keep every receipt. Travel, training and books for your work are paid back within ten days of the claim."),
    ];

    /// <summary>handbook.pdf (6 pages, links and 2 bookmarks), budget-2027.pdf (2 pages) and scan-damaged.pdf.</summary>
    public static IReadOnlyList<(string FileName, byte[] Data)> Create()
    {
        IReadOnlyList<MergeInput> merge = MergeSamples.Create();
        return
        [
            ("handbook.pdf", Handbook()),
            (merge[1].FileName, merge[1].Data),
            (merge[2].FileName, merge[2].Data),
        ];
    }

    /// <summary>
    /// A contents page linking to three chapters, then two appendices appended by <see cref="PdfMerger"/> under a
    /// bookmark each: links, named destinations and an outline, all of which the organize tool keeps.
    /// </summary>
    public static byte[] Handbook()
    {
        byte[] body = Document.Create(container =>
        {
            container.Page(page =>
            {
                Setup(page);
                page.Content().Column(column =>
                {
                    column.Spacing(10);
                    column.Item().Text("Staff handbook").FontSize(22).Bold().FontColor("#0F4C5C");
                    column.Item().Text("Contents: each line is a link to its chapter.").FontColor("#6B7280");
                    for (int i = 0; i < Chapters.Length; i++)
                    {
                        (string section, string title, _) = Chapters[i];
                        column.Item().SectionLink(section).Text($"{(i + 1).ToString(CultureInfo.InvariantCulture)}. {title}").FontColor("#1D4ED8").Underline();
                    }
                });
            });
            foreach ((string section, string title, string body) in Chapters)
            {
                container.Page(page =>
                {
                    Setup(page);
                    page.Content().Section(section).Column(column =>
                    {
                        column.Spacing(10);
                        column.Item().Text(title).FontSize(18).Bold().FontColor("#0F4C5C");
                        column.Item().Text(body).FontSize(11);
                    });
                });
            }
        })
        .WithMetadata(new DocumentMetadata { Title = "Staff handbook", Creator = "MoretusPDF Studio" })
        .GeneratePdf();

        return PdfMerger.Merge(body,
        [
            new MergeGroup(null, [Appendix("Appendix A: holidays 2027", "New Year's Day, Easter Monday, Labour Day, Ascension, Whit Monday, National Day.")], "Appendix A"),
            new MergeGroup(null, [Appendix("Appendix B: contacts", "People team: people@example.com. IT help desk: help@example.com.")], "Appendix B"),
        ]).Pdf;
    }

    private static byte[] Appendix(string title, string body) => Document.Create(container => container.Page(page =>
    {
        Setup(page);
        page.Content().Column(column =>
        {
            column.Spacing(10);
            column.Item().Text(title).FontSize(18).Bold().FontColor("#0F4C5C");
            column.Item().Text(body).FontSize(11);
        });
    })).GeneratePdf();

    private static void Setup(PageDescriptor page)
    {
        page.Size(PageSizes.A5);
        page.Margin(1.5f, Unit.Centimetre);
        page.DefaultTextStyle(style => style.FontSize(10).FontFamily(DemoFonts.Roboto));
    }
}
