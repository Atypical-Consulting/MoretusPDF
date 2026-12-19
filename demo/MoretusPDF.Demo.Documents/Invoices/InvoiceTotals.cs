namespace MoretusPDF.Demo.Documents.Invoices;

/// <summary>The net base and VAT of all the lines that share one VAT rate.</summary>
/// <param name="Rate">VAT rate in percent.</param>
/// <param name="NetBase">Sum of the lines' net amounts, not rounded (each net is rounded first with <c>roundLines</c>).</param>
/// <param name="VatAmount">NetBase × Rate / 100, rounded to 2 decimals away from zero.</param>
public sealed record VatBreakdown(decimal Rate, decimal NetBase, decimal VatAmount);

/// <summary>The totals of an invoice.</summary>
/// <param name="ByRate">One entry per VAT rate used, ordered by rate.</param>
/// <param name="TotalNet">Sum of the lines' net amounts.</param>
/// <param name="TotalVat">Sum of the per-rate VAT amounts.</param>
/// <param name="GrandTotal">TotalNet + TotalVat.</param>
public sealed record InvoiceTotals(IReadOnlyList<VatBreakdown> ByRate, decimal TotalNet, decimal TotalVat, decimal GrandTotal)
{
    /// <summary>
    /// Computes the totals. VAT is computed once per rate on the summed net base and rounded to 2 decimals
    /// (<see cref="MidpointRounding.AwayFromZero"/>), as Belgian invoices do. With <paramref name="roundLines"/>, each
    /// line's net is first rounded to 2 decimals (away from zero) and the rounded nets are summed, as EN 16931 requires
    /// (BT-131 has 2 decimals and BR-CO-10 sums them): the Factur-X invoice prints these totals.
    /// </summary>
    public static InvoiceTotals Compute(Invoice invoice, bool roundLines = false)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        List<VatBreakdown> byRate = [.. invoice.Lines
            .GroupBy(line => line.VatRate)
            .OrderBy(group => group.Key)
            .Select(group =>
            {
                decimal net = group.Sum(line => roundLines ? RoundAmount(line.Net) : line.Net);
                return new VatBreakdown(group.Key, net, RoundAmount(net * group.Key / 100m));
            })];

        decimal totalNet = byRate.Sum(rate => rate.NetBase);
        decimal totalVat = byRate.Sum(rate => rate.VatAmount);
        return new InvoiceTotals(byRate, totalNet, totalVat, totalNet + totalVat);
    }

    /// <summary>Rounds an amount to 2 decimals, away from zero.</summary>
    public static decimal RoundAmount(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
