using System.Globalization;

namespace MoretusPDF.Demo.Documents.Invoices;

/// <summary>
/// The values an invoice line accepts. Within them a line's net (at most 10^21) and the totals of any realistic
/// invoice stay far below <see cref="decimal.MaxValue"/> (about 7.9 × 10^28), so computing and drawing an invoice
/// never overflows. The form and the JSON import both enforce them.
/// </summary>
public static class InvoiceLimits
{
    /// <summary>The largest quantity, in absolute value (negative quantities are credit lines).</summary>
    public const decimal MaxQuantity = 1_000_000_000m;

    /// <summary>The largest unit price, in absolute value.</summary>
    public const decimal MaxUnitPrice = 1_000_000_000_000m;

    /// <summary>The lowest VAT rate, in percent.</summary>
    public const decimal MinVatRate = 0m;

    /// <summary>The highest VAT rate, in percent.</summary>
    public const decimal MaxVatRate = 100m;

    /// <summary>Why <paramref name="quantity"/> is refused, or <see langword="null"/> when it is accepted.</summary>
    public static string? QuantityError(decimal quantity) =>
        Math.Abs(quantity) <= MaxQuantity ? null : $"The quantity must be between -{Format(MaxQuantity)} and {Format(MaxQuantity)}.";

    /// <summary>Why <paramref name="unitPrice"/> is refused, or <see langword="null"/> when it is accepted.</summary>
    public static string? UnitPriceError(decimal unitPrice) =>
        Math.Abs(unitPrice) <= MaxUnitPrice ? null : $"The unit price must be between -{Format(MaxUnitPrice)} and {Format(MaxUnitPrice)}.";

    /// <summary>Why <paramref name="vatRate"/> is refused, or <see langword="null"/> when it is accepted.</summary>
    public static string? VatRateError(decimal vatRate) =>
        vatRate is >= MinVatRate and <= MaxVatRate ? null : $"The VAT rate must be between {Format(MinVatRate)} and {Format(MaxVatRate)} %.";

    private static string Format(decimal value) => value.ToString("#,0", CultureInfo.InvariantCulture);
}
