using System.Globalization;
using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>A PDF for the layout page's "Try with a sample" button. Deterministic.</summary>
public static class PageLayoutSamples
{
    /// <summary>The pages of the sample: not a multiple of 4, so that the booklet needs blank slots.</summary>
    public const int PageCount = 5;

    /// <summary>"sample-5-pages.pdf": five A5 pages, each with its number in large type.</summary>
    public static byte[] Create() => Document.Create(container =>
    {
        for (int number = 1; number <= PageCount; number++)
        {
            int current = number;
            container.Page(page =>
            {
                page.Size(PageSizes.A5);
                page.Margin(28);
                page.DefaultTextStyle(style => style.FontFamily(DemoFonts.Roboto).FontSize(12));
                page.Header().Text($"Sample, page {current.ToString(CultureInfo.InvariantCulture)} of {PageCount.ToString(CultureInfo.InvariantCulture)}").FontColor("#6B7280");
                page.Content().AlignCenter().AlignMiddle().Text(current.ToString(CultureInfo.InvariantCulture)).FontSize(140).Bold().FontColor("#0F4C5C");
            });
        }
    })
    .WithMetadata(new DocumentMetadata { Title = "Sample document", Creator = "MoretusPDF Studio" })
    .GeneratePdf();
}
