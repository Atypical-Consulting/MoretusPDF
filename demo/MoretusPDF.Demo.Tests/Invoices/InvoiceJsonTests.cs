using MoretusPDF.Demo.Documents.Invoices;

namespace MoretusPDF.Demo.Tests.Invoices;

public sealed class InvoiceJsonTests
{
    [Fact]
    public void An_invoice_round_trips_through_json()
    {
        Invoice invoice = InvoiceSamples.Create();
        invoice.Language = InvoiceLanguage.Dutch;
        invoice.Archival = true;

        string json = InvoiceJson.Serialize(invoice);
        Invoice back = InvoiceJson.Deserialize(json);

        Assert.Equal(json, InvoiceJson.Serialize(back));
        Assert.Equal(invoice.Number, back.Number);
        Assert.Equal(invoice.IssueDate, back.IssueDate);
        Assert.Equal(invoice.Lines.Count, back.Lines.Count);
        Assert.Equal(invoice.Lines[0].UnitPrice, back.Lines[0].UnitPrice);
        Assert.Equal(invoice.Logo!.Data, back.Logo!.Data);
        Assert.Equal(InvoiceLanguage.Dutch, back.Language);
        Assert.True(back.Archival);
    }

    [Fact]
    public void Json_is_camel_case_indented_with_enums_as_strings()
    {
        string json = InvoiceJson.Serialize(new Invoice { Language = InvoiceLanguage.French, Number = "F-1" });

        Assert.Contains("\"language\": \"French\"", json, StringComparison.Ordinal);
        Assert.Contains("\"number\": \"F-1\"", json, StringComparison.Ordinal);
        Assert.Contains("\n", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_properties_keep_their_defaults()
    {
        Invoice invoice = InvoiceJson.Deserialize("""{ "number": "2026-001" }""");

        Assert.Equal("2026-001", invoice.Number);
        Assert.Equal("EUR", invoice.Currency);
        Assert.NotNull(invoice.Issuer);
        Assert.Empty(invoice.Lines);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{ \"lines\": 42 }")]
    [InlineData("null")]
    [InlineData("{ \"language\": \"Klingon\" }")]
    public void Invalid_json_throws_a_friendly_exception(string json)
    {
        InvoiceJsonException exception = Assert.Throws<InvoiceJsonException>(() => InvoiceJson.Deserialize(json));

        Assert.StartsWith("This file is not a MoretusPDF Studio invoice", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Null_lists_and_parties_from_json_are_replaced_by_empty_ones()
    {
        Invoice invoice = InvoiceJson.Deserialize("""{ "issuer": null, "client": null, "lines": null }""");

        Assert.NotNull(invoice.Issuer);
        Assert.NotNull(invoice.Client);
        Assert.NotNull(invoice.Lines);
    }

    [Theory]
    [InlineData("""{ "lines": [ { "quantity": 1000000001, "unitPrice": 1 } ] }""", "quantity")]
    [InlineData("""{ "lines": [ { "quantity": -1000000001, "unitPrice": 1 } ] }""", "quantity")]
    [InlineData("""{ "lines": [ { "quantity": 1, "unitPrice": 1000000000001 } ] }""", "unit price")]
    [InlineData("""{ "lines": [ { "quantity": 79228162514264337593543950335, "unitPrice": 2 } ] }""", "quantity")]
    [InlineData("""{ "lines": [ { "quantity": 1, "unitPrice": 1, "vatRate": 101 } ] }""", "VAT rate")]
    [InlineData("""{ "lines": [ { "quantity": 1, "unitPrice": 1, "vatRate": -1 } ] }""", "VAT rate")]
    public void Out_of_range_line_values_throw_a_friendly_exception(string json, string field)
    {
        InvoiceJsonException exception = Assert.Throws<InvoiceJsonException>(() => InvoiceJson.Deserialize(json));

        Assert.StartsWith("This file is not a MoretusPDF Studio invoice", exception.Message, StringComparison.Ordinal);
        Assert.Contains("line 1", exception.Message, StringComparison.Ordinal);
        Assert.Contains(field, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Line_values_at_the_limits_are_accepted()
    {
        Invoice invoice = InvoiceJson.Deserialize("""{ "lines": [ { "quantity": -1000000000, "unitPrice": 1000000000000, "vatRate": 100 } ] }""");

        InvoiceLine line = Assert.Single(invoice.Lines);
        Assert.Equal(-InvoiceLimits.MaxQuantity, line.Quantity);
        Assert.Equal(InvoiceLimits.MaxUnitPrice, line.UnitPrice);
    }

    [Fact]
    public void A_leading_byte_order_mark_is_ignored()
    {
        const char ByteOrderMark = (char)0xFEFF;
        Invoice invoice = InvoiceSamples.Create();
        string json = InvoiceJson.Serialize(invoice);

        Invoice back = InvoiceJson.Deserialize(ByteOrderMark + json);

        Assert.Equal(json, InvoiceJson.Serialize(back));
    }

    [Fact]
    public void Factur_x_and_the_country_codes_round_trip_through_json()
    {
        Invoice invoice = InvoiceSamples.Create();
        invoice.FacturX = true;

        string json = InvoiceJson.Serialize(invoice);
        Invoice back = InvoiceJson.Deserialize(json);

        Assert.Contains("\"facturX\": true", json, StringComparison.Ordinal);
        Assert.Contains("\"countryCode\": \"BE\"", json, StringComparison.Ordinal);
        Assert.True(back.FacturX);
        Assert.Equal("BE", back.Issuer.CountryCode);
        Assert.Equal("BE", back.Client.CountryCode);
    }

    [Fact]
    public void Json_from_before_factur_x_still_loads()
    {
        Invoice invoice = InvoiceJson.Deserialize("""{ "number": "2026-001", "archival": true, "issuer": { "name": "Studio" }, "client": { "name": "Client", "countryCode": null } }""");

        Assert.False(invoice.FacturX);
        Assert.True(invoice.Archival);
        Assert.Equal(string.Empty, invoice.Issuer.CountryCode);
        Assert.Equal(string.Empty, invoice.Client.CountryCode);
    }
}
