using System.Globalization;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>Documents shaped like the first consumer's: a passenger manifest table over several pages.</summary>
internal static class SampleDocuments
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-BE");

    public static string PassengerName(int index) => $"Hélène Dupré-Çelik {index:000}";

    public static Document Manifest(int rows, TimeProvider? clock = null) =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(1.5f, Unit.Centimetre);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(x => x.FontSize(9).FontFamily("Roboto"));

            page.Header().PaddingBottom(8).Row(row =>
            {
                row.RelativeItem().Column(column =>
                {
                    column.Item().Text("Manifeste passagers").FontSize(16).Bold();
                    column.Item().Text(text =>
                    {
                        text.Span("Vol ");
                        text.Span("SN 2901").Bold();
                        text.Span(" — Bruxelles – Nice, départ 06:45").Italic();
                    });
                });
                row.ConstantItem(64).Height(32).Image(Assets.Read("Images/logo-rgba.png")).FitArea();
            });

            page.Content().Column(column =>
            {
                column.Spacing(6);
                column.Item().LineHorizontal(1).LineColor(Colors.Grey.Medium);
                column.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(32);
                        columns.RelativeColumn(3);
                        columns.RelativeColumn(2);
                        columns.RelativeColumn();
                    });

                    table.Header(header =>
                    {
                        foreach (string title in new[] { "#", "Passager", "Siège", "Tarif" })
                        {
                            header.Cell().Element(HeaderCell).Text(title).Bold().FontColor(Colors.White);
                        }
                    });

                    for (int i = 1; i <= rows; i++)
                    {
                        table.Cell().Element(Cell).Text(i.ToString(CultureInfo.InvariantCulture));
                        table.Cell().Element(Cell).Text(PassengerName(i));
                        table.Cell().Element(Cell).Text($"{(i % 30) + 1}{(char)('A' + (i % 6))}");
                        table.Cell().Element(Cell).AlignRight().Text((129.5 + i).ToString("0.00", French) + " €");
                    }
                });
            });

            page.Footer().AlignCenter().Text(text =>
            {
                text.Span("Page ");
                text.CurrentPageNumber();
                text.Span(" sur ");
                text.TotalPages();
            });
        }))
        .WithMetadata(new DocumentMetadata { Title = "Manifeste SN 2901", Author = "MoretusPDF tests", TimeProvider = clock });

    public static Document Simple(string text, TimeProvider? clock = null) =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(2, Unit.Centimetre);
            page.Content().AlignMiddle().AlignCenter().Text(text).FontSize(28).Bold();
        }))
        .WithMetadata(new DocumentMetadata { TimeProvider = clock });

    private static IContainer HeaderCell(IContainer container) =>
        container.Background(Colors.Blue.Darken2).PaddingVertical(4).PaddingHorizontal(3);

    private static IContainer Cell(IContainer container) =>
        container.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(3).PaddingHorizontal(3);
}
