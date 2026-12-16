using System.Security.Cryptography;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;

namespace MoretusPDF.Tests;

/// <summary>
/// Pins the exact bytes of the four documents the benchmark generates (a justified report of 30 and
/// 300 paragraphs, an invoice of 100 and 1,000 lines). The hashes were recorded on main at 2efbd4c,
/// before any allocation work: a performance change must not move a single output byte, so a failure
/// here means the change is wrong, never that the constant needs re-pinning.
/// </summary>
public sealed class ReviewOutputPinTests
{
    private static readonly string[] Words =
    [
        "printing", "press", "Antwerp", "workshop", "type", "matrix", "folio", "proof", "margin", "ink",
        "plate", "quire", "colophon", "edition", "punch", "foundry", "sheet", "binding", "octavo", "imprint",
    ];

    [Theory]
    [InlineData("report", 30, "5831AB96BAEB4234CEACFA359FE1A0559DEC1FBE566846A34C4A20392CCD9CB7")]
    [InlineData("report", 300, "5CDF83925C023AC3D2019927288971B5EC328EC6E8D0D6378E7AAB3A111571E8")]
    [InlineData("invoice", 100, "E448A1513B008CDB83A93FD33D0413E74C13F122C842244B2E0C5944F187EEA2")]
    [InlineData("invoice", 1000, "6E65585F865155EA7083E3EAF2D299E1948AC43398E79B816420F0BAF2EA00A4")]
    public void The_benchmark_documents_keep_their_exact_bytes(string kind, int size, string expected)
    {
        byte[] pdf = kind == "report" ? Report(size) : Invoice(size);

        string actual = Convert.ToHexString(SHA256.HashData(pdf));
        Assert.Equal(expected, actual);
    }

    internal static byte[] Report(int count)
    {
        Random random = new(42);
        string[] paragraphs = [.. Enumerable.Range(0, count).Select(_ =>
            string.Join(' ', Enumerable.Range(0, random.Next(60, 140)).Select(_ => Words[random.Next(Words.Length)])) + ".")];

        return Document.Create(container => container.Page(page =>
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
    }

    internal static byte[] Invoice(int count)
    {
        Random random = new(7);
        (int Number, string Item, int Quantity, decimal Price)[] lines = [.. Enumerable.Range(1, count).Select(i =>
            (i, $"{Words[random.Next(Words.Length)]} {Words[random.Next(Words.Length)]}", random.Next(1, 20), random.Next(100, 100_000) / 100m))];

        return Document.Create(container => container.Page(page =>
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
                foreach ((int number, string item, int quantity, decimal price) in lines)
                {
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(4).Text($"{number}");
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(4).Text(item);
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(4).AlignRight().Text($"{quantity}");
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(4).AlignRight().Text($"{quantity * price:N2} €");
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
}
