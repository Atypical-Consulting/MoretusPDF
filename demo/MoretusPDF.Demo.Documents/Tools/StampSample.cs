using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>A small contract to try the watermark and signature tool on.</summary>
public static class StampSample
{
    /// <summary>The file name of the sample.</summary>
    public const string FileName = "service-agreement.pdf";

    /// <summary>The number of pages of the sample.</summary>
    public const int PageCount = 3;

    /// <summary>Creates the sample: three A4 pages of a service agreement, the last with a signature line.</summary>
    public static byte[] Create() => Document.Create(container =>
    {
        for (int number = 1; number <= PageCount; number++)
        {
            int current = number;
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(2.5f, Unit.Centimetre);
                page.DefaultTextStyle(style => style.FontFamily(DemoFonts.Roboto).FontSize(12));
                page.Content().Column(column =>
                {
                    column.Spacing(12);
                    column.Item().Text(current == PageCount ? "Signatures" : "Service agreement, part " + current.ToString(System.Globalization.CultureInfo.InvariantCulture)).FontSize(22).Bold();
                    column.Item().Text(
                        current == PageCount
                            ? "Sign on the line below. Pick a position for the signature in the tool, then press Apply."
                            : "This sample agreement has no watermark yet. Stamp DRAFT or CONFIDENTIAL over some pages, or tile it over all of them.");
                    if (current == PageCount)
                    {
                        column.Item().PaddingTop(80).Width(220).BorderBottom(1).PaddingBottom(4).Text("Client");
                    }
                });
            });
        }
    }).GeneratePdf();
}
