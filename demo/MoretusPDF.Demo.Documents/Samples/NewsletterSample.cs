using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Samples;

/// <summary>
/// A newsletter whose articles flow through two columns, like a magazine page: MultiColumn fills the left column,
/// then the right one, and BalanceHeight evens them out on the last page.
/// </summary>
public sealed class NewsletterSample : ISample
{
    public string Id => "newsletter";

    public string Title => "Newsletter in two columns";

    public string Description => "Three short articles flowing through two balanced columns under a full-width masthead.";

    public string Feature => "MultiColumn · BalanceHeight";

    private static readonly (string Heading, string[] Paragraphs)[] Articles =
    [
        ("Documents that never leave your browser",
        [
            "Most online tools that make PDFs send your data to a server, build the file there and send it back. This studio works differently: the library runs inside the page, compiled to WebAssembly, so your invoice and your files stay on your own machine.",
            "It also means the tools keep working once the page is loaded, even on a train with a weak connection. The only files the page downloads are its own code and two font families.",
        ]),
        ("Three rules for a readable invoice",
        [
            "First, put the total where the eye lands: bottom right, in bold, with the currency. Second, write dates with the month in words, because 04/05 means April to some readers and May to others.",
            "Third, keep the payment details together: account number, reference and due date in one box. A client who has to hunt for the reference pays later, or pays without it.",
        ]),
        ("Why fonts are embedded",
        [
            "A PDF looks the same everywhere because it carries its fonts. Only the characters you actually use are stored, so a one-page letter adds a few kilobytes, not the whole font file.",
            "Licences matter here. Roboto is published under the Apache licence and Source Sans 3 under the SIL Open Font License, and both allow embedding in documents you distribute.",
        ]),
    ];

    public IDocument Create() =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(1.6f, Unit.Centimetre);
            page.DefaultTextStyle(style => style.FontSize(10.5f).FontFamily("Source Sans 3", "Roboto").LineHeight(1.35f));

            page.Header().PaddingBottom(14).Column(masthead =>
            {
                masthead.Item().Text("Studio Notes").FontSize(32).FontFamily("Roboto").Bold().FontColor(Colors.Teal.Darken3);
                masthead.Item().Text("Winter 2026 · news from MoretusPDF Studio").FontSize(11).FontColor(Colors.Grey.Darken1);
                masthead.Item().PaddingTop(8).LineHorizontal(2).LineColor(Colors.Teal.Darken3);
            });

            page.Content().MultiColumn(columns =>
            {
                columns.Columns(2);
                columns.Spacing(22);
                columns.BalanceHeight();
                columns.Content().Column(column =>
                {
                    column.Spacing(8);
                    foreach ((string heading, string[] paragraphs) in Articles)
                    {
                        column.Item().PaddingTop(6).Text(heading).FontSize(15).FontFamily("Roboto").Bold().FontColor(Colors.Teal.Darken2);
                        foreach (string paragraph in paragraphs)
                        {
                            column.Item().Text(paragraph).Justify();
                        }
                    }
                });
            });

            page.Footer().AlignCenter().Text("You receive this newsletter because you tried MoretusPDF Studio. Nothing was tracked.")
                .FontSize(8).FontColor(Colors.Grey.Medium);
        }))
        .WithMetadata(new DocumentMetadata { Title = "Studio Notes, Winter 2026", Creator = "MoretusPDF Studio" });
}
