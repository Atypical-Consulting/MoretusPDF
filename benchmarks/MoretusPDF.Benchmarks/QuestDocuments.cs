using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PdfBenchmarks;

/// <summary>The benchmark documents with QuestPDF. Same body as <see cref="MoretusDocuments"/>: only the usings differ.</summary>
public static class QuestDocuments
{
    public static void RegisterFonts()
    {
        // The Community licence covers this benchmark (https://www.questpdf.com/license/).
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.UseSystemFonts = false;
        FontManager.RegisterFontFromStream(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Fonts", "Roboto-Regular.ttf")));
        FontManager.RegisterFontFromStream(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Fonts", "Roboto-Bold.ttf")));
    }

    public static byte[] Report(IReadOnlyList<string> paragraphs) => Document.Create(container => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(50);
        page.DefaultTextStyle(x => x.FontSize(11).FontFamily("Roboto"));
        page.Header().Text("Quarterly report").FontSize(16).Bold();
        page.Content().PaddingVertical(10).Column(column =>
        {
            column.Spacing(8);
            foreach (string paragraph in paragraphs)
            {
                column.Item().Text(paragraph).Justify();
            }
        });
        page.Footer().AlignCenter().Text(text =>
        {
            text.Span("Page ");
            text.CurrentPageNumber();
            text.Span(" of ");
            text.TotalPages();
        });
    })).GeneratePdf();

    public static byte[] Invoice(IReadOnlyList<InvoiceLine> lines) => Document.Create(container => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(9).FontFamily("Roboto"));
        page.Header().Row(row =>
        {
            row.RelativeItem().Text("Invoice 2026-0042").FontSize(18).Bold();
            row.ConstantItem(140).AlignRight().Text("Example Printing SRL");
        });
        page.Content().PaddingVertical(10).Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(40);
                columns.RelativeColumn();
                columns.ConstantColumn(50);
                columns.ConstantColumn(80);
            });
            table.Header(header =>
            {
                foreach (string title in new[] { "#", "Item", "Qty", "Amount" })
                {
                    header.Cell().Background(Colors.Grey.Lighten2).Padding(4).Text(title).Bold();
                }
            });
            foreach (InvoiceLine line in lines)
            {
                table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(4).Text($"{line.Number}");
                table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(4).Text(line.Item);
                table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(4).AlignRight().Text($"{line.Quantity}");
                table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(4).AlignRight().Text($"{line.Quantity * line.Price:N2} €");
            }
        });
        page.Footer().AlignRight().Text(text =>
        {
            text.CurrentPageNumber();
            text.Span(" / ");
            text.TotalPages();
        });
    })).GeneratePdf();
}
