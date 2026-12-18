using MoretusPDF.Demo.Documents.Invoices;

namespace MoretusPDF.Demo.Tests.Invoices;

public sealed class InvoiceCultureTests
{
    [Theory]
    [InlineData(InvoiceLanguage.English, "1,234,567.89")]
    [InlineData(InvoiceLanguage.French, "1\u202F234\u202F567,89")]
    [InlineData(InvoiceLanguage.Dutch, "1.234.567,89")]
    public void Amounts_use_the_language_separators(InvoiceLanguage language, string expected) =>
        Assert.Equal(expected, InvoiceCulture.For(language).FormatNumber(1234567.891m));

    [Theory]
    [InlineData(InvoiceLanguage.English, "EUR", "1,234.50\u00A0€")]
    [InlineData(InvoiceLanguage.French, "USD", "1\u202F234,50\u00A0$")]
    [InlineData(InvoiceLanguage.Dutch, "GBP", "1.234,50\u00A0£")]
    [InlineData(InvoiceLanguage.Dutch, "CHF", "1.234,50\u00A0CHF")]
    [InlineData(InvoiceLanguage.English, "jpy", "1,234.50\u00A0JPY")]
    [InlineData(InvoiceLanguage.English, "", "1,234.50")]
    public void Currency_follows_the_amount(InvoiceLanguage language, string currency, string expected) =>
        Assert.Equal(expected, InvoiceCulture.For(language).FormatAmount(1234.5m, currency));

    [Fact]
    public void Negative_amounts_keep_their_sign() =>
        Assert.Equal("-12.00\u00A0€", InvoiceCulture.For(InvoiceLanguage.English).FormatAmount(-12m, "EUR"));

    [Theory]
    [InlineData(InvoiceLanguage.English, "18 December 2026")]
    [InlineData(InvoiceLanguage.French, "18 décembre 2026")]
    [InlineData(InvoiceLanguage.Dutch, "18 december 2026")]
    public void Dates_are_written_with_month_names(InvoiceLanguage language, string expected) =>
        Assert.Equal(expected, InvoiceCulture.For(language).FormatDate(new DateOnly(2026, 12, 18)));

    [Fact]
    public void French_writes_the_first_of_the_month_as_1er() =>
        Assert.Equal("1er février 2027", InvoiceCulture.For(InvoiceLanguage.French).FormatDate(new DateOnly(2027, 2, 1)));

    [Theory]
    [InlineData(InvoiceLanguage.English, 2.5, "2.5")]
    [InlineData(InvoiceLanguage.French, 1500, "1\u202F500")]
    [InlineData(InvoiceLanguage.Dutch, 0.125, "0,125")]
    public void Quantities_show_only_the_decimals_they_have(InvoiceLanguage language, double quantity, string expected) =>
        Assert.Equal(expected, InvoiceCulture.For(language).FormatQuantity((decimal)quantity));

    [Theory]
    [InlineData(InvoiceLanguage.English, 21, "21%")]
    [InlineData(InvoiceLanguage.French, 5.5, "5,5\u202F%")]
    [InlineData(InvoiceLanguage.Dutch, 6, "6%")]
    public void Rates_are_written_per_language(InvoiceLanguage language, double rate, string expected) =>
        Assert.Equal(expected, InvoiceCulture.For(language).FormatRate((decimal)rate));

    [Theory]
    [InlineData(InvoiceLanguage.English, "Invoice", "Bill to", "Page {0} / {1}")]
    [InlineData(InvoiceLanguage.French, "Facture", "Facturé à", "Page {0} / {1}")]
    [InlineData(InvoiceLanguage.Dutch, "Factuur", "Factuur aan", "Pagina {0} / {1}")]
    public void Labels_are_translated(InvoiceLanguage language, string title, string billTo, string page)
    {
        InvoiceText text = InvoiceText.For(language);

        Assert.Equal(title, text.Title);
        Assert.Equal(billTo, text.BillTo);
        Assert.Equal(page, text.PageOf);
    }

    [Fact]
    public void Every_label_is_filled_in_every_language()
    {
        foreach (InvoiceLanguage language in Enum.GetValues<InvoiceLanguage>())
        {
            InvoiceText text = InvoiceText.For(language);
            foreach (System.Reflection.PropertyInfo property in typeof(InvoiceText).GetProperties())
            {
                Assert.False(string.IsNullOrWhiteSpace(property.GetValue(text) as string), $"{language}.{property.Name}");
            }
        }
    }
}
