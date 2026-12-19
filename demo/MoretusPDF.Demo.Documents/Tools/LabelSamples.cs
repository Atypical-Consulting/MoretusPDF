using System.Globalization;
using System.Text;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>Data and templates to try the labels tool on.</summary>
public static class LabelSamples
{
    /// <summary>The label text that goes with <see cref="Addresses"/>.</summary>
    public const string AddressText = "{Name}\n{Street}\n{Postcode} {City}";

    /// <summary>The QR text that goes with <see cref="Addresses"/>.</summary>
    public const string AddressQr = "https://example.com/customer/{Id}";

    /// <summary>The label text that goes with <see cref="Lines"/>.</summary>
    public const string LineText = "{Text}";

    /// <summary>
    /// A comma-separated list of 25 customers (more than one sheet of any template, so the second sheet shows), with a quoted field that holds a comma.
    /// </summary>
    public static string Addresses()
    {
        string[] names = ["Ada Lovelace", "Grace Hopper", "Alan Turing", "Katherine Johnson", "Linus Torvalds"];
        string[] streets = ["Rue de la Loi 16", "Avenue Louise 54", "Chaussée de Namur 7", "Place Flagey 3", "Boulevard Anspach 90"];
        string[] cities = ["1000 Brussels", "5000 Namur", "6000 Charleroi", "4000 Liège", "9000 Gent"];
        StringBuilder text = new();
        text.Append("Id,Name,Street,Postcode,City\r\n");
        for (int i = 1; i <= 25; i++)
        {
            string[] place = cities[i % cities.Length].Split(' ', 2);
            string street = i == 3 ? "\"Unit 4, Rue Neuve 12\"" : streets[i % streets.Length];
            text.Append(CultureInfo.InvariantCulture, $"C{1000 + i},{(names[i % names.Length] + " " + Roman(i)).Trim()},{street},{place[0]},{place[1]}\r\n");
        }

        return text.ToString();
    }

    /// <summary>A short list, one label per line.</summary>
    public static string Lines() => "Shelf A1\nShelf A2\nShelf A3\nShelf B1\nShelf B2\nShelf B3";

    private static string Roman(int number) => number switch
    {
        <= 5 => string.Empty,
        <= 10 => "Jr",
        <= 15 => "Sr",
        <= 20 => "II",
        _ => "III",
    };
}
