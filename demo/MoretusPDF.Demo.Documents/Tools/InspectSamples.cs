using System.Text;
using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>
/// Files for the Inspect page's "Try with a sample" buttons: a small report with Info fields, a bookmark and two
/// page sizes, and the same report with its cross-reference table cut off, which only a repair can open strictly. Deterministic.
/// </summary>
public static class InspectSamples
{
    /// <summary>The file name of <see cref="Report"/>.</summary>
    public const string ReportName = "quarterly-report.pdf";

    /// <summary>The file name of <see cref="Damaged"/>.</summary>
    public const string DamagedName = "quarterly-report-damaged.pdf";

    /// <summary>A two-page PDF (A4, then Letter) with Info fields, Roboto text and one bookmark.</summary>
    public static byte[] Report()
    {
        byte[] cover = Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(2.5f, Unit.Centimetre);
                    page.DefaultTextStyle(style => style.FontSize(11).FontFamily(DemoFonts.Roboto));
                    page.Content().Column(column =>
                    {
                        column.Spacing(8);
                        column.Item().Text("Quarterly report").FontSize(26).Bold().FontColor("#0F4C5C");
                        column.Item().Text("Revenue grew by 12 % over the third quarter, driven by the new archive offer.");
                    });
                });
            })
            .WithMetadata(new DocumentMetadata { Title = "Quarterly report", Author = "Studio Vrijdagmarkt", Subject = "Fourth quarter 2026", Keywords = "finance, quarterly", Creator = "MoretusPDF Studio" })
            .GeneratePdf();

        byte[] appendix = Document.Create(container => container.Page(page =>
            {
                page.Size(PageSizes.Letter);
                page.Margin(2.5f, Unit.Centimetre);
                page.DefaultTextStyle(style => style.FontSize(11).FontFamily(DemoFonts.Roboto));
                page.Content().Text("Appendix: figures are in euros, rounded to the nearest thousand.");
            }))
            .GeneratePdf();

        // The appendix is added as a named group, which gives the file one bookmark.
        return PdfMerger.Merge(cover, [new MergeGroup(null, [appendix], "Appendix")]).Pdf;
    }

    /// <summary>The report without its cross-reference table and trailer, as a download that stopped near the end leaves it.</summary>
    public static byte[] Damaged()
    {
        byte[] pdf = Report();
        string text = Encoding.Latin1.GetString(pdf);
        int xref = text.LastIndexOf("\nxref", StringComparison.Ordinal);
        return pdf[..(xref + 1)];
    }
}
