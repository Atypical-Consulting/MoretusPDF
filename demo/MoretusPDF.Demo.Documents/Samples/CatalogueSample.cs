using System.Globalization;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Samples;

/// <summary>
/// A product catalogue: a Grid lays the product cards out two per row, and a Decoration puts a header above the grid
/// that is repeated on every page the grid spans.
/// </summary>
public sealed class CatalogueSample : ISample
{
    public string Id => "catalogue";

    public string Title => "Catalogue with a grid";

    public string Description => "Eighteen teas in a two-column grid over two pages; the section header is repeated on each page.";

    public string Feature => "Grid · Decoration (repeating header)";

    private static readonly (string Name, string Origin, string Notes, decimal PricePer100g)[] Teas =
    [
        ("Darjeeling first flush", "India", "Picked in early spring. Light, floral and slightly astringent, best without milk.", 14.50m),
        ("Assam second flush", "India", "Malty and full-bodied, the classic base of a breakfast blend. Takes milk well.", 7.80m),
        ("Ceylon Nuwara Eliya", "Sri Lanka", "Grown above 1,800 metres. Bright, citrusy and very clean.", 9.20m),
        ("Keemun", "China", "A smooth black tea with notes of cocoa and dried fruit.", 10.40m),
        ("Lapsang souchong", "China", "Leaves dried over pinewood fires, for a deep, smoky cup.", 8.90m),
        ("Earl Grey", "Blend", "Black tea scented with bergamot oil. Our version uses Ceylon leaves.", 7.20m),
        ("Sencha", "Japan", "Steamed green tea, grassy and fresh. Brew at 70 °C for one minute.", 11.60m),
        ("Gyokuro", "Japan", "Shaded for three weeks before picking, which makes it sweet and rich in umami.", 32.00m),
        ("Genmaicha", "Japan", "Green tea with roasted brown rice: toasty, mild and good with food.", 6.90m),
        ("Hojicha", "Japan", "Roasted green tea with little caffeine, pleasant in the evening.", 8.40m),
        ("Dragon Well", "China", "Pan-fired flat leaves from Hangzhou with a chestnut-like taste.", 18.70m),
        ("Jasmine pearls", "China", "Green tea rolled into pearls and layered with fresh jasmine flowers.", 16.30m),
        ("Silver Needle", "China", "Only the downy buds of the tea plant: delicate, honeyed white tea.", 29.50m),
        ("Tie Guan Yin", "China", "A lightly oxidised oolong with an orchid fragrance. Several infusions per serving.", 15.80m),
        ("Oriental Beauty", "Taiwan", "An oolong whose leaves are nibbled by leafhoppers, giving notes of muscat grape.", 24.00m),
        ("Aged pu-erh", "China", "Fermented and stored for years. Earthy, smooth and dark.", 19.90m),
        ("Rooibos", "South Africa", "Not a tea but a caffeine-free infusion with a natural sweetness.", 5.60m),
        ("Moroccan mint", "Blend", "Gunpowder green tea and spearmint, traditionally served sweet.", 6.40m),
    ];

    public IDocument Create() =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(1.5f, Unit.Centimetre);
            page.DefaultTextStyle(style => style.FontSize(10).FontFamily("Roboto"));

            page.Content().Decoration(decoration =>
            {
                // Repeated at the top of every page the grid below spans.
                decoration.Before().PaddingBottom(12).Row(row =>
                {
                    row.RelativeItem().Column(column =>
                    {
                        column.Item().Text("Winter catalogue · Teas and infusions").FontSize(18).Bold().FontColor(Colors.Green.Darken3);
                        column.Item().Text("Prices per 100 g, VAT included").FontSize(9).FontColor(Colors.Grey.Darken1);
                    });
                    row.AutoItem().AlignBottom().Text("Theehuis Schelde").FontSize(10).SemiBold().FontColor(Colors.Green.Darken2);
                });

                decoration.Content().Grid(grid =>
                {
                    grid.Columns(2);
                    grid.Spacing(10);
                    foreach ((string name, string origin, string notes, decimal price) in Teas)
                    {
                        // ShowEntire keeps a card in one piece: it moves to the next page instead of splitting.
                        grid.Item().ShowEntire().Border(0.75f).BorderColor(Colors.Green.Lighten3).Background(Colors.Green.Lighten5).Padding(10).Column(card =>
                        {
                            card.Spacing(4);
                            card.Item().Row(row =>
                            {
                                row.RelativeItem().Text(name).FontSize(12).Bold();
                                row.AutoItem().Text($"€ {price.ToString("0.00", CultureInfo.InvariantCulture)}").FontSize(12).SemiBold().FontColor(Colors.Green.Darken3);
                            });
                            card.Item().Text(origin.ToUpperInvariant()).FontSize(8).LetterSpacing(0.08f).FontColor(Colors.Grey.Darken1);
                            card.Item().MinHeight(26).Text(notes).FontColor(Colors.Grey.Darken3);
                        });
                    }
                });

                decoration.After().PaddingTop(8).Text("Free delivery in Belgium from € 40.").FontSize(8).FontColor(Colors.Grey.Medium);
            });

            page.Footer().AlignRight().Text(text =>
            {
                text.DefaultTextStyle(style => style.FontSize(8).FontColor(Colors.Grey.Medium));
                text.Span("Page ");
                text.CurrentPageNumber();
                text.Span(" of ");
                text.TotalPages();
            });
        }))
        .WithMetadata(new DocumentMetadata { Title = "Winter catalogue", Creator = "MoretusPDF Studio" });
}
