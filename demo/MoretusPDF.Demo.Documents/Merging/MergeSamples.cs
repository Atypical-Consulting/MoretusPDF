using System.Globalization;
using System.Text;
using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Merging;

/// <summary>
/// Files for the merge page's "Try with sample files" button: two small generated PDFs and one deliberately damaged
/// file, to show that a damaged file is reported and does not break the merge. Deterministic.
/// </summary>
public static class MergeSamples
{
    /// <summary>agenda.pdf (1 page), budget-2027.pdf (2 pages) and scan-damaged.pdf (a PDF cut off in its first page).</summary>
    public static IReadOnlyList<MergeInput> Create()
    {
        byte[] agenda = Agenda().GeneratePdf();
        byte[] budget = Budget().GeneratePdf();

        // A download that stopped in the middle of its first page: the catalog and page tree are there, the page,
        // the cross-reference table and the trailer are not.
        byte[] damaged = Encoding.ASCII.GetBytes(
            "%PDF-1.7\n1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\n" +
            "endobj\n3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Conte");

        return
        [
            new MergeInput("agenda.pdf", "Board meeting agenda", agenda),
            new MergeInput("budget-2027.pdf", "Budget 2027", budget),
            new MergeInput("scan-damaged.pdf", null, damaged),
        ];
    }

    private static IDocument Agenda() => Document.Create(container => container.Page(page =>
    {
        Setup(page);
        page.Content().Column(column =>
        {
            column.Spacing(10);
            column.Item().Text("Board meeting agenda").FontSize(22).Bold().FontColor("#0F4C5C");
            column.Item().Text("Thursday 14 January 2027, 9:30 to 11:00, meeting room Plantin").FontColor("#6B7280");
            string[] items =
            [
                "Welcome and approval of the minutes of 10 December",
                "Results of the fourth quarter",
                "Budget 2027: questions on the attached proposal",
                "Hiring plan for the design team",
                "Any other business",
            ];
            for (int i = 0; i < items.Length; i++)
            {
                column.Item().Text($"{(i + 1).ToString(CultureInfo.InvariantCulture)}. {items[i]}").FontSize(12);
            }
        });
    }))
    .WithMetadata(new DocumentMetadata { Title = "Board meeting agenda", Creator = "MoretusPDF Studio" });

    private static IDocument Budget() => Document.Create(container => container.Page(page =>
    {
        Setup(page);
        page.Footer().AlignRight().Text(text =>
        {
            text.Span("Budget 2027 · page ");
            text.CurrentPageNumber();
            text.Span(" / ");
            text.TotalPages();
        });
        page.Content().Column(column =>
        {
            column.Spacing(10);
            column.Item().Text("Budget 2027").FontSize(22).Bold().FontColor("#0F4C5C");
            column.Item().Text("Proposal for the board, amounts in euros, excluding VAT.").FontColor("#6B7280");
            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.ConstantColumn(90);
                });
                (string Item, int Amount)[] rows =
                [
                    ("Salaries and social charges", 412_000), ("Office rent, Antwerp", 54_000), ("Software licences", 18_500),
                    ("Hardware renewal", 22_000), ("Training", 9_500), ("Travel", 7_200), ("Marketing", 31_000),
                ];
                foreach ((string item, int amount) in rows)
                {
                    table.Cell().BorderBottom(0.5f).BorderColor("#E5E7EB").PaddingVertical(4).Text(item);
                    table.Cell().BorderBottom(0.5f).BorderColor("#E5E7EB").PaddingVertical(4).AlignRight()
                        .Text(amount.ToString("#,##0", CultureInfo.InvariantCulture));
                }
            });
            column.Item().PageBreak();
            column.Item().Text("Notes").FontSize(16).Bold();
            column.Item().Text(
                "Salaries include the two designers we plan to hire in the spring. The rent stays the same until the lease " +
                "ends in 2028. The hardware line replaces the laptops bought in 2022, which are now five years old.");
        });
    }))
    .WithMetadata(new DocumentMetadata { Title = "Budget 2027", Creator = "MoretusPDF Studio" });

    private static void Setup(PageDescriptor page)
    {
        page.Size(PageSizes.A5);
        page.Margin(1.5f, Unit.Centimetre);
        page.DefaultTextStyle(style => style.FontSize(10).FontFamily(DemoFonts.Roboto));
    }
}
