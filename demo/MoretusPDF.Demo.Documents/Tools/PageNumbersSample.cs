using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>A small unnumbered PDF to try the page numbers tool on.</summary>
public static class PageNumbersSample
{
    /// <summary>The file name of the sample.</summary>
    public const string FileName = "unnumbered-report.pdf";

    /// <summary>The number of pages of the sample.</summary>
    public const int PageCount = 5;

    /// <summary>Creates the sample: five A4 pages, each with a title and a paragraph, and no page number.</summary>
    public static byte[] Create() => Document.Create(container =>
    {
        for (int chapter = 1; chapter <= PageCount; chapter++)
        {
            int number = chapter;
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(2.5f, Unit.Centimetre);
                page.DefaultTextStyle(style => style.FontFamily(DemoFonts.Roboto).FontSize(12));
                page.Content().Column(column =>
                {
                    column.Spacing(12);
                    column.Item().Text("Chapter " + number.ToString(System.Globalization.CultureInfo.InvariantCulture)).FontSize(24).Bold();
                    column.Item().Text(
                        "This report has no page numbers yet. Pick a format and a position, and the tool stamps them over every page "
                        + "as vector text, without changing what is already on the page.");
                });
            });
        }
    }).GeneratePdf();
}
