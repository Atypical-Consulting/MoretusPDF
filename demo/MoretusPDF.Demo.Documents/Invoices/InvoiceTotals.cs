namespace MoretusPDF.Demo.Documents.Invoices;

/// <summary>The net base and VAT of all the lines that share one VAT rate.</summary>
/// <param name="Rate">VAT rate in percent.</param>
/// <param name="NetBase">Sum of the lines' net amounts, not rounded.</param>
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
    /// (<see cref="MidpointRounding.AwayFromZero"/>), as Belgian invoices do.
    /// </summary>
    public static InvoiceTotals Compute(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        List<VatBreakdown> byRate = [.. invoice.Lines
            .GroupBy(line => line.VatRate)
            .OrderBy(group => group.Key)
            .Select(group =>
            {
                decimal net = group.Sum(line => line.Net);
                return new VatBreakdown(group.Key, net, Math.Round(net * group.Key / 100m, 2, MidpointRounding.AwayFromZero));
            })];

        decimal totalNet = byRate.Sum(rate => rate.NetBase);
        decimal totalVat = byRate.Sum(rate => rate.VatAmount);
        return new InvoiceTotals(byRate, totalNet, totalVat, totalNet + totalVat);
    }
}
