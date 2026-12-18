using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Hello;

/// <summary>The minimal document of the home page. <see cref="Source"/> is the code shown there; <see cref="Create"/> runs it.</summary>
public static class HelloSample
{
    /// <summary>The C# shown on the home page. Keep it in step with <see cref="Create"/>.</summary>
    public const string Source = """
        using MoretusPDF.Fluent;
        using MoretusPDF.Helpers;
        using MoretusPDF.Infrastructure;

        byte[] pdf = Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(2, Unit.Centimetre);
            page.DefaultTextStyle(style => style.FontSize(12));

            page.Header().Text("Hello from MoretusPDF").FontSize(24).Bold();

            page.Content().PaddingVertical(16).Column(column =>
            {
                column.Spacing(8);
                column.Item().Text("This PDF was made by .NET code running in your browser.");
                column.Item().Text("Same input, same bytes.").Italic();
            });

            page.Footer().AlignCenter().Text(text =>
            {
                text.Span("Page ");
                text.CurrentPageNumber();
                text.Span(" / ");
                text.TotalPages();
            });
        })).GeneratePdf();
        """;

    /// <summary>Generates the document of <see cref="Source"/>.</summary>
    public static byte[] Create() => Document.Create(document => document.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(2, Unit.Centimetre);
        page.DefaultTextStyle(style => style.FontSize(12));

        page.Header().Text("Hello from MoretusPDF").FontSize(24).Bold();

        page.Content().PaddingVertical(16).Column(column =>
        {
            column.Spacing(8);
            column.Item().Text("This PDF was made by .NET code running in your browser.");
            column.Item().Text("Same input, same bytes.").Italic();
        });

        page.Footer().AlignCenter().Text(text =>
        {
            text.Span("Page ");
            text.CurrentPageNumber();
            text.Span(" / ");
            text.TotalPages();
        });
    })).GeneratePdf();
}
