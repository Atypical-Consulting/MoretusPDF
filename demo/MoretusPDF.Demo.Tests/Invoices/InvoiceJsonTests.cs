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
}
