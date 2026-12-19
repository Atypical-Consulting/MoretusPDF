using MoretusPDF.Demo.Documents.Invoices;

namespace MoretusPDF.Demo.Tests.Invoices;

public sealed class InvoiceTotalsTests
{
    [Fact]
    public void Totals_are_grouped_by_vat_rate_in_rate_order()
    {
        Invoice invoice = new()
        {
            Lines =
            [
                new InvoiceLine { Description = "Consulting", Quantity = 3, UnitPrice = 100m, VatRate = 21 },
                new InvoiceLine { Description = "Book", Quantity = 2, UnitPrice = 12.5m, VatRate = 6 },
                new InvoiceLine { Description = "Training", Quantity = 1, UnitPrice = 200m, VatRate = 21 },
                new InvoiceLine { Description = "Export", Quantity = 1, UnitPrice = 50m, VatRate = 0 },
            ],
        };

        InvoiceTotals totals = InvoiceTotals.Compute(invoice);

        Assert.Equal([0m, 6m, 21m], totals.ByRate.Select(r => r.Rate));
        Assert.Equal([50m, 25m, 500m], totals.ByRate.Select(r => r.NetBase));
        Assert.Equal([0m, 1.5m, 105m], totals.ByRate.Select(r => r.VatAmount));
        Assert.Equal(575m, totals.TotalNet);
        Assert.Equal(106.5m, totals.TotalVat);
        Assert.Equal(681.5m, totals.GrandTotal);
    }

    [Fact]
    public void Vat_is_rounded_per_rate_away_from_zero()
    {
        // Per line, 1.25 x 21 % = 0.2625 -> 0.26 twice = 0.52. Per rate: 2.50 x 21 % = 0.525 -> 0.53
        // (away from zero, not banker's 0.52).
        Invoice invoice = new()
        {
            Lines =
            [
                new InvoiceLine { Quantity = 1, UnitPrice = 1.25m, VatRate = 21 },
                new InvoiceLine { Quantity = 1, UnitPrice = 1.25m, VatRate = 21 },
            ],
        };

        InvoiceTotals totals = InvoiceTotals.Compute(invoice);

        VatBreakdown only = Assert.Single(totals.ByRate);
        Assert.Equal(2.5m, only.NetBase);
        Assert.Equal(0.53m, only.VatAmount);
        Assert.Equal(3.03m, totals.GrandTotal);
    }

    [Fact]
    public void An_invoice_without_lines_totals_zero()
    {
        InvoiceTotals totals = InvoiceTotals.Compute(new Invoice());

        Assert.Empty(totals.ByRate);
        Assert.Equal(0m, totals.TotalNet);
        Assert.Equal(0m, totals.TotalVat);
        Assert.Equal(0m, totals.GrandTotal);
    }

    [Fact]
    public void Line_net_is_quantity_times_unit_price() =>
        Assert.Equal(7.5m, new InvoiceLine { Quantity = 2.5m, UnitPrice = 3m }.Net);

    [Fact]
    public void Vat_presets_are_the_belgian_rates() =>
        Assert.Equal([0m, 6m, 12m, 21m], VatRates.Presets);

    [Fact]
    public void Totals_at_the_limits_do_not_overflow()
    {
        // A thousand lines at the largest quantity and unit price, at the highest VAT rate: 10^24 net, 10^24 VAT.
        Invoice invoice = new()
        {
            Lines =
            [
                .. Enumerable.Range(0, 1000).Select(_ => new InvoiceLine
                {
                    Quantity = InvoiceLimits.MaxQuantity,
                    UnitPrice = InvoiceLimits.MaxUnitPrice,
                    VatRate = InvoiceLimits.MaxVatRate,
                }),
                new InvoiceLine { Quantity = -InvoiceLimits.MaxQuantity, UnitPrice = InvoiceLimits.MaxUnitPrice, VatRate = InvoiceLimits.MinVatRate },
            ],
        };

        InvoiceTotals totals = InvoiceTotals.Compute(invoice);

        Assert.Equal(1e21m, invoice.Lines[0].Net);
        Assert.Equal(999e21m, totals.TotalNet);
        Assert.Equal(1000e21m, totals.TotalVat);
        Assert.Equal(1999e21m, totals.GrandTotal);
    }

    [Fact]
    public void Rounding_lines_first_sums_the_rounded_line_nets()
    {
        // 3 x 1.115 = 3.345 -> 3.35 and 7 x 0.335 = 2.345 -> 2.35: 5.70 rounded, 5.69 (5.690) unrounded.
        Invoice invoice = new()
        {
            Lines =
            [
                new InvoiceLine { Quantity = 3, UnitPrice = 1.115m, VatRate = 21 },
                new InvoiceLine { Quantity = 7, UnitPrice = 0.335m, VatRate = 21 },
            ],
        };

        InvoiceTotals rounded = InvoiceTotals.Compute(invoice, roundLines: true);
        InvoiceTotals unrounded = InvoiceTotals.Compute(invoice);

        Assert.Equal(5.70m, rounded.TotalNet);
        Assert.Equal(1.20m, rounded.TotalVat);
        Assert.Equal(6.90m, rounded.GrandTotal);
        Assert.Equal(5.690m, unrounded.TotalNet);
        Assert.Equal(1.19m, unrounded.TotalVat);
    }
}
