using System.Globalization;

namespace MoretusPDF.Demo.Documents.Invoices;

/// <summary>
/// Number, amount and date formatting for one invoice language, built by hand (separators and month names) so the
/// output never depends on ICU data: the web app runs with InvariantGlobalization.
/// <list type="bullet">
/// <item>English: 1,234.56 · 18 December 2026 · 21%</item>
/// <item>French: 1 234,56 (narrow no-break space U+202F, which Roboto has) · 18 décembre 2026, 1er février 2027 · 21 %</item>
/// <item>Dutch: 1.234,56 · 18 december 2026 · 21%</item>
/// </list>
/// </summary>
public sealed class InvoiceCulture
{
    /// <summary>Narrow no-break space: the French group separator and the space before %.</summary>
    private const string NarrowNoBreakSpace = " ";

    private const string NoBreakSpace = " ";

    private static readonly InvoiceCulture English = new(
        InvoiceLanguage.English, ",", ".", percentSuffix: "%", firstOfMonth: "1",
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"]);

    private static readonly InvoiceCulture French = new(
        InvoiceLanguage.French, NarrowNoBreakSpace, ",", percentSuffix: NarrowNoBreakSpace + "%", firstOfMonth: "1er",
        ["janvier", "février", "mars", "avril", "mai", "juin", "juillet", "août", "septembre", "octobre", "novembre", "décembre"]);

    private static readonly InvoiceCulture Dutch = new(
        InvoiceLanguage.Dutch, ".", ",", percentSuffix: "%", firstOfMonth: "1",
        ["januari", "februari", "maart", "april", "mei", "juni", "juli", "augustus", "september", "oktober", "november", "december"]);

    private readonly string percentSuffix;
    private readonly string firstOfMonth;
    private readonly string[] months;

    private InvoiceCulture(InvoiceLanguage language, string groupSeparator, string decimalSeparator, string percentSuffix, string firstOfMonth, string[] months)
    {
        Language = language;
        NumberFormatInfo numbers = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        numbers.NumberGroupSeparator = groupSeparator;
        numbers.NumberDecimalSeparator = decimalSeparator;
        numbers.NegativeSign = "-";
        Numbers = NumberFormatInfo.ReadOnly(numbers);
        this.percentSuffix = percentSuffix;
        this.firstOfMonth = firstOfMonth;
        this.months = months;
    }

    public InvoiceLanguage Language { get; }

    /// <summary>The hand-built number format of this language (read-only).</summary>
    public NumberFormatInfo Numbers { get; }

    /// <summary>The culture of <paramref name="language"/>.</summary>
    public static InvoiceCulture For(InvoiceLanguage language) => language switch
    {
        InvoiceLanguage.French => French,
        InvoiceLanguage.Dutch => Dutch,
        _ => English,
    };

    /// <summary>Two decimals with group separators: 1,234.56 / 1 234,56 / 1.234,56.</summary>
    public string FormatNumber(decimal value) => value.ToString("N2", Numbers);

    /// <summary>
    /// The rule for every currency and language: the number as <see cref="FormatNumber"/> writes it, a no-break
    /// space, then € for EUR, $ for USD, £ for GBP, or else the ISO code in capitals (CHF, JPY...): "1,234.56 €",
    /// "1 234,56 $", "1.234,56 CHF". An empty currency writes the number alone.
    /// </summary>
    public string FormatAmount(decimal value, string? currency)
    {
        string symbol = CurrencySymbol(currency);
        string number = FormatNumber(value);
        return symbol.Length == 0 ? number : number + NoBreakSpace + symbol;
    }

    /// <summary>A quantity with up to three decimals and no trailing zeros: 2.5, 1 500, 0,125.</summary>
    public string FormatQuantity(decimal value) => value.ToString("#,##0.###", Numbers);

    /// <summary>A VAT rate: 21%, 5,5 % (French puts a narrow no-break space before %).</summary>
    public string FormatRate(decimal rate) => rate.ToString("0.##", Numbers) + percentSuffix;

    /// <summary>A date with the month name: 18 December 2026, 18 décembre 2026, 18 december 2026.</summary>
    public string FormatDate(DateOnly date)
    {
        string day = date.Day == 1 ? firstOfMonth : date.Day.ToString(CultureInfo.InvariantCulture);
        return $"{day} {months[date.Month - 1]} {date.Year.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>€, $, £, or the trimmed ISO code in capitals.</summary>
    public static string CurrencySymbol(string? currency)
    {
        string code = (currency ?? string.Empty).Trim().ToUpperInvariant();
        return code switch
        {
            "EUR" => "€",
            "USD" => "$",
            "GBP" => "£",
            _ => code,
        };
    }
}
