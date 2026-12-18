using System.Globalization;
using System.Text;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>CSV text to try the CSV to PDF tool on.</summary>
public static class CsvSamples
{
    /// <summary>The file name of <see cref="Sales"/>.</summary>
    public const string SalesFileName = "sales.csv";

    /// <summary>
    /// A semicolon-separated sales table of 120 rows (enough to break across pages), with a decimal comma, a quoted
    /// field holding the delimiter, a doubled quote and a line break, and a short row.
    /// </summary>
    public static string Sales()
    {
        string[] regions = ["North", "South", "East", "West"];
        string[] products = ["Notebook", "Desk lamp", "Monitor stand", "USB hub", "Chair mat"];
        StringBuilder text = new();
        text.Append("Order;Region;Product;Quantity;Unit price;Total;Note\r\n");
        for (int order = 1; order <= 120; order++)
        {
            int quantity = 1 + ((order * 7) % 12);
            decimal price = 4.5m + ((order * 13) % 40);
            string note = order switch
            {
                3 => "\"Gift; wrap, please\"",
                7 => "\"Said \"\"urgent\"\"\nship today\"",
                11 => string.Empty,
                _ => string.Empty,
            };
            text.Append(CultureInfo.InvariantCulture, $"A-{1000 + order};{regions[order % regions.Length]};{products[order % products.Length]};{quantity};");
            text.Append(DecimalComma(price));
            text.Append(';');
            text.Append(DecimalComma(price * quantity));
            if (order != 11)
            {
                text.Append(';').Append(note);
            }

            text.Append("\r\n");
        }

        return text.ToString();
    }

    // The browser build runs without ICU, so no culture is looked up: the comma is written by hand.
    private static string DecimalComma(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',');
}
