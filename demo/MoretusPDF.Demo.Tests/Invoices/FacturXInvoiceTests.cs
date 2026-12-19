using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MoretusPDF.Demo.Documents.Invoices;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Demo.Tests.Invoices;

public sealed partial class FacturXInvoiceTests
{
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
    private static readonly XNamespace Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";

    private static Invoice Sample()
    {
        Invoice invoice = InvoiceSamples.Create();
        invoice.FacturX = true;
        return invoice;
    }

    /// <summary>Lines whose nets have 3 or 4 decimals, so rounding each line before summing changes the totals.</summary>
    private static Invoice Rounding()
    {
        Invoice invoice = Sample();
        invoice.Lines =
        [
            new InvoiceLine { Description = "Labels", Quantity = 3, UnitPrice = 1.115m, VatRate = 21 },     // 3.345 -> 3.35
            new InvoiceLine { Description = "Stickers", Quantity = 7, UnitPrice = 0.335m, VatRate = 21 },   // 2.345 -> 2.35
            new InvoiceLine { Description = "Paper", Quantity = 2.5m, UnitPrice = 3.333m, VatRate = 6 },    // 8.3325 -> 8.33
            new InvoiceLine { Description = "Stamps", Quantity = 1, UnitPrice = 0.005m, VatRate = 0 },      // 0.005 -> 0.01
        ];
        return invoice;
    }

    public static TheoryData<string> Invoices => ["sample", "rounding"];

    private static Invoice Named(string name) => name == "sample" ? Sample() : Rounding();

    private static XDocument Parse(Invoice invoice)
    {
        using MemoryStream stream = new(FacturXInvoice.Build(invoice));
        return XDocument.Load(stream);
    }

    private static XElement Settlement(XDocument xml) =>
        xml.Root!.Element(Rsm + "SupplyChainTradeTransaction")!.Element(Ram + "ApplicableHeaderTradeSettlement")!;

    private static XElement Summation(XDocument xml) => Settlement(xml).Element(Ram + "SpecifiedTradeSettlementHeaderMonetarySummation")!;

    private static decimal Value(XElement? element) => decimal.Parse(element!.Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    private static IEnumerable<string> Names(XElement element) => element.Elements().Select(child => child.Name.LocalName);

    [Fact]
    public void The_root_is_a_cii_invoice_with_its_four_namespaces_in_utf8_without_bom()
    {
        byte[] bytes = FacturXInvoice.Build(Sample());
        XDocument xml = Parse(Sample());

        Assert.Equal((byte)'<', bytes[0]);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        Assert.Equal(Rsm + "CrossIndustryInvoice", xml.Root!.Name);
        Assert.Equal(Rsm, xml.Root.GetNamespaceOfPrefix("rsm"));
        Assert.Equal(Ram, xml.Root.GetNamespaceOfPrefix("ram"));
        Assert.Equal(Udt, xml.Root.GetNamespaceOfPrefix("udt"));
        Assert.Equal(Qdt, xml.Root.GetNamespaceOfPrefix("qdt"));
    }

    [Fact]
    public void Elements_follow_the_xsd_order()
    {
        XDocument xml = Parse(Sample());
        XElement transaction = xml.Root!.Element(Rsm + "SupplyChainTradeTransaction")!;
        XElement line = transaction.Element(Ram + "IncludedSupplyChainTradeLineItem")!;
        XElement seller = transaction.Element(Ram + "ApplicableHeaderTradeAgreement")!.Element(Ram + "SellerTradeParty")!;

        Assert.Equal(["ExchangedDocumentContext", "ExchangedDocument", "SupplyChainTradeTransaction"], Names(xml.Root));
        Assert.Equal(["ID", "TypeCode", "IssueDateTime", "IncludedNote"], Names(xml.Root.Element(Rsm + "ExchangedDocument")!));
        Assert.Equal(
            [.. Enumerable.Repeat("IncludedSupplyChainTradeLineItem", 7), "ApplicableHeaderTradeAgreement", "ApplicableHeaderTradeDelivery", "ApplicableHeaderTradeSettlement"],
            Names(transaction));
        Assert.Equal(
            ["AssociatedDocumentLineDocument", "SpecifiedTradeProduct", "SpecifiedLineTradeAgreement", "SpecifiedLineTradeDelivery", "SpecifiedLineTradeSettlement"],
            Names(line));
        Assert.Equal(["ApplicableTradeTax", "SpecifiedTradeSettlementLineMonetarySummation"], Names(line.Element(Ram + "SpecifiedLineTradeSettlement")!));
        Assert.Equal(["TypeCode", "CategoryCode", "RateApplicablePercent"], Names(line.Descendants(Ram + "ApplicableTradeTax").Single()));
        Assert.Equal(["SellerTradeParty", "BuyerTradeParty"], Names(transaction.Element(Ram + "ApplicableHeaderTradeAgreement")!));
        Assert.Equal(["Name", "PostalTradeAddress", "SpecifiedTaxRegistration"], Names(seller));
        Assert.Equal(["LineOne", "LineTwo", "LineThree", "CountryID"], Names(seller.Element(Ram + "PostalTradeAddress")!));
        Assert.Equal(
            ["PaymentReference", "InvoiceCurrencyCode", "SpecifiedTradeSettlementPaymentMeans", .. Enumerable.Repeat("ApplicableTradeTax", 4), "SpecifiedTradePaymentTerms", "SpecifiedTradeSettlementHeaderMonetarySummation"],
            Names(Settlement(xml)));
        Assert.Equal(["CalculatedAmount", "TypeCode", "BasisAmount", "CategoryCode", "RateApplicablePercent"], Names(Settlement(xml).Element(Ram + "ApplicableTradeTax")!));
        Assert.Equal(["LineTotalAmount", "TaxBasisTotalAmount", "TaxTotalAmount", "GrandTotalAmount", "DuePayableAmount"], Names(Summation(xml)));
    }

    [Fact]
    public void The_header_has_the_basic_guideline_type_380_and_dates_in_format_102()
    {
        XDocument xml = Parse(Sample());
        XElement document = xml.Root!.Element(Rsm + "ExchangedDocument")!;

        Assert.Equal(
            "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic",
            xml.Root.Element(Rsm + "ExchangedDocumentContext")!.Element(Ram + "GuidelineSpecifiedDocumentContextParameter")!.Element(Ram + "ID")!.Value);
        Assert.Equal("2026-0142", document.Element(Ram + "ID")!.Value);
        Assert.Equal("380", document.Element(Ram + "TypeCode")!.Value);
        XElement issued = document.Element(Ram + "IssueDateTime")!.Element(Udt + "DateTimeString")!;
        Assert.Equal("102", issued.Attribute("format")!.Value);
        Assert.Equal("20261218", issued.Value);
        XElement due = Settlement(xml).Element(Ram + "SpecifiedTradePaymentTerms")!.Element(Ram + "DueDateDateTime")!.Element(Udt + "DateTimeString")!;
        Assert.Equal("102", due.Attribute("format")!.Value);
        Assert.Equal("20270117", due.Value);
    }

    [Fact]
    public void Parties_payment_and_lines_carry_normalized_codes()
    {
        XDocument xml = Parse(Sample());
        XElement agreement = xml.Root!.Descendants(Ram + "ApplicableHeaderTradeAgreement").Single();
        XElement seller = agreement.Element(Ram + "SellerTradeParty")!;
        XElement buyer = agreement.Element(Ram + "BuyerTradeParty")!;

        Assert.Equal("Studio Vrijdagmarkt SRL", seller.Element(Ram + "Name")!.Value);
        XElement vat = seller.Element(Ram + "SpecifiedTaxRegistration")!.Element(Ram + "ID")!;
        Assert.Equal("VA", vat.Attribute("schemeID")!.Value);
        Assert.Equal("BE0123456749", vat.Value);
        Assert.Equal("BE", seller.Element(Ram + "PostalTradeAddress")!.Element(Ram + "CountryID")!.Value);
        Assert.Equal("Vrijdagmarkt 22", seller.Element(Ram + "PostalTradeAddress")!.Element(Ram + "LineOne")!.Value);
        Assert.Equal("BE0987654394", buyer.Element(Ram + "SpecifiedTaxRegistration")!.Element(Ram + "ID")!.Value);
        Assert.Equal("BE", buyer.Element(Ram + "PostalTradeAddress")!.Element(Ram + "CountryID")!.Value);

        XElement means = Settlement(xml).Element(Ram + "SpecifiedTradeSettlementPaymentMeans")!;
        Assert.Equal("58", means.Element(Ram + "TypeCode")!.Value);
        Assert.Equal("BE68539007547034", means.Descendants(Ram + "IBANID").Single().Value);
        Assert.Equal("+++123/4567/89002+++", Settlement(xml).Element(Ram + "PaymentReference")!.Value);
        Assert.Equal("EUR", Settlement(xml).Element(Ram + "InvoiceCurrencyCode")!.Value);
        Assert.Equal("EUR", Summation(xml).Element(Ram + "TaxTotalAmount")!.Attribute("currencyID")!.Value);

        List<XElement> lines = [.. xml.Descendants(Ram + "IncludedSupplyChainTradeLineItem")];
        Assert.Equal(["1", "2", "3", "4", "5", "6", "7"], lines.Select(line => line.Descendants(Ram + "LineID").Single().Value));
        Assert.All(lines, line => Assert.Equal("C62", line.Descendants(Ram + "BilledQuantity").Single().Attribute("unitCode")!.Value));
        Assert.Equal(["12", "9.90"], lines[3].Descendants().Where(e => e.Name == Ram + "BilledQuantity" || e.Name == Ram + "ChargeAmount").Select(e => e.Value).Reverse());
        Assert.Equal(["S", "S", "S", "S", "S", "S", "Z"], lines.Select(line => line.Descendants(Ram + "CategoryCode").Single().Value));
        Assert.Equal(["21", "21", "21", "21", "12", "6", "0"], lines.Select(line => line.Descendants(Ram + "RateApplicablePercent").Single().Value));
        Assert.Equal("118.80", lines[3].Descendants(Ram + "LineTotalAmount").Single().Value);
    }

    [Theory]
    [MemberData(nameof(Invoices))]
    public void Every_amount_has_two_decimals(string name)
    {
        XDocument xml = Parse(Named(name));

        IEnumerable<XElement> amounts = xml.Descendants().Where(e => e.Name.LocalName.EndsWith("Amount", StringComparison.Ordinal) && e.Name.LocalName != "ChargeAmount");
        Assert.NotEmpty(amounts);
        Assert.All(amounts, amount => Assert.Matches(TwoDecimals(), amount.Value));
    }

    [Theory]
    [MemberData(nameof(Invoices))]
    public void BR_CO_10_the_line_total_is_the_sum_of_the_line_amounts(string name)
    {
        XDocument xml = Parse(Named(name));

        decimal lines = xml.Descendants(Ram + "SpecifiedTradeSettlementLineMonetarySummation").Sum(line => Value(line.Element(Ram + "LineTotalAmount")));
        Assert.Equal(lines, Value(Summation(xml).Element(Ram + "LineTotalAmount")));
    }

    [Theory]
    [MemberData(nameof(Invoices))]
    public void BR_CO_13_15_16_the_totals_add_up(string name)
    {
        XElement summation = Summation(Parse(Named(name)));
        decimal lineTotal = Value(summation.Element(Ram + "LineTotalAmount"));
        decimal basis = Value(summation.Element(Ram + "TaxBasisTotalAmount"));
        decimal vat = Value(summation.Element(Ram + "TaxTotalAmount"));
        decimal grand = Value(summation.Element(Ram + "GrandTotalAmount"));

        Assert.Equal(lineTotal, basis);                                       // BR-CO-13, no document-level allowance or charge
        Assert.Equal(basis + vat, grand);                                     // BR-CO-15
        Assert.Equal(grand, Value(summation.Element(Ram + "DuePayableAmount"))); // BR-CO-16, nothing prepaid
    }

    [Theory]
    [MemberData(nameof(Invoices))]
    public void Vat_is_computed_per_rate_on_the_rounded_lines(string name)
    {
        XDocument xml = Parse(Named(name));
        List<XElement> taxes = [.. Settlement(xml).Elements(Ram + "ApplicableTradeTax")];
        List<(decimal Rate, decimal Total)> lines = [.. xml.Descendants(Ram + "IncludedSupplyChainTradeLineItem").Select(line => (
            Rate: Value(line.Descendants(Ram + "RateApplicablePercent").Single()),
            Total: Value(line.Descendants(Ram + "LineTotalAmount").Single())))];

        Assert.Equal(lines.Select(line => line.Rate).Distinct().Order(), taxes.Select(tax => Value(tax.Element(Ram + "RateApplicablePercent"))));
        foreach (XElement tax in taxes)
        {
            decimal rate = Value(tax.Element(Ram + "RateApplicablePercent"));
            decimal basis = Value(tax.Element(Ram + "BasisAmount"));
            Assert.Equal(lines.Where(line => line.Rate == rate).Sum(line => line.Total), basis);
            Assert.Equal(Math.Round(basis * rate / 100m, 2, MidpointRounding.AwayFromZero), Value(tax.Element(Ram + "CalculatedAmount")));
            Assert.Equal(rate == 0 ? "Z" : "S", tax.Element(Ram + "CategoryCode")!.Value);
        }

        Assert.Equal(taxes.Sum(tax => Value(tax.Element(Ram + "CalculatedAmount"))), Value(Summation(xml).Element(Ram + "TaxTotalAmount")));
    }

    [Fact]
    public void Rounding_each_line_first_changes_the_totals()
    {
        XElement summation = Summation(Parse(Rounding()));

        // Rounded lines: 3.35 + 2.35 + 8.33 + 0.01 = 14.04 (unrounded: 14.0275). VAT: 5.70 x 21 % = 1.20, 8.33 x 6 % = 0.50.
        Assert.Equal("14.04", summation.Element(Ram + "LineTotalAmount")!.Value);
        Assert.Equal("1.70", summation.Element(Ram + "TaxTotalAmount")!.Value);
        Assert.Equal("15.74", summation.Element(Ram + "GrandTotalAmount")!.Value);
        Assert.Equal(14.0275m, InvoiceTotals.Compute(Rounding()).TotalNet);
    }

    [Fact]
    public void The_same_invoice_gives_the_same_xml()
    {
        Assert.Equal(FacturXInvoice.Build(Sample()), FacturXInvoice.Build(Sample()));
    }

    [Fact]
    public void The_sample_has_no_problem()
    {
        Assert.Empty(FacturXInvoice.Problems(Sample()));
    }

    [Fact]
    public void An_empty_invoice_lists_every_missing_field_and_still_builds()
    {
        Invoice invoice = new() { Currency = string.Empty };

        IReadOnlyList<string> problems = FacturXInvoice.Problems(invoice);

        Assert.Equal(10, problems.Count);
        Assert.Contains(problems, problem => problem.Contains("invoice number", StringComparison.Ordinal));
        Assert.Contains(problems, problem => problem.Contains("at least one line", StringComparison.Ordinal));
        Assert.NotEmpty(FacturXInvoice.Build(invoice));
    }

    [Theory]
    [InlineData("number", "invoice number")]
    [InlineData("issue", "issue date")]
    [InlineData("due", "due date")]
    [InlineData("currency", "currency")]
    [InlineData("issuer", "your name")]
    [InlineData("vat", "your VAT number")]
    [InlineData("vat-prefix", "your VAT number")]
    [InlineData("country", "your 2-letter")]
    [InlineData("client", "client's name")]
    [InlineData("client-country", "client's 2-letter")]
    [InlineData("client-vat", "client's VAT number")]
    [InlineData("no-lines", "at least one line")]
    [InlineData("description", "Line 2 needs a description")]
    [InlineData("negative-price", "Line 1: Factur-X refuses a negative unit price")]
    public void Each_problem_is_reported(string change, string expected)
    {
        Invoice invoice = Sample();
        switch (change)
        {
            case "number": invoice.Number = " "; break;
            case "issue": invoice.IssueDate = default; break;
            case "due": invoice.DueDate = default; break;
            case "currency": invoice.Currency = "EURO"; break;
            case "issuer": invoice.Issuer.Name = string.Empty; break;
            case "vat": invoice.Issuer.VatNumber = string.Empty; break;
            case "vat-prefix": invoice.Issuer.VatNumber = "0123.456.749"; break;
            case "country": invoice.Issuer.CountryCode = "Belgium"; break;
            case "client": invoice.Client.Name = string.Empty; break;
            case "client-country": invoice.Client.CountryCode = string.Empty; break;
            case "client-vat": invoice.Client.VatNumber = "0987 654 394"; break;
            case "no-lines": invoice.Lines.Clear(); break;
            case "description": invoice.Lines[1].Description = "  "; break;
            case "negative-price": invoice.Lines[0].UnitPrice = -1; break;
            default: throw new ArgumentOutOfRangeException(nameof(change));
        }

        string problem = Assert.Single(FacturXInvoice.Problems(invoice));
        Assert.Contains(expected, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Codes_are_accepted_in_lower_case_and_with_spaces()
    {
        Invoice invoice = Sample();
        invoice.Issuer.CountryCode = " be ";
        invoice.Currency = "eur";
        invoice.Client.VatNumber = string.Empty; // optional

        Assert.Empty(FacturXInvoice.Problems(invoice));
        XDocument xml = Parse(invoice);
        Assert.Equal("BE", xml.Descendants(Ram + "SellerTradeParty").Single().Descendants(Ram + "CountryID").Single().Value);
        Assert.Equal("EUR", Settlement(xml).Element(Ram + "InvoiceCurrencyCode")!.Value);
        Assert.Empty(xml.Descendants(Ram + "BuyerTradeParty").Single().Elements(Ram + "SpecifiedTaxRegistration"));
    }

    [Fact]
    public void The_factur_x_pdf_is_pdfa_3b_with_the_xml_embedded_and_the_factur_x_xmp()
    {
        Invoice invoice = Sample();

        byte[] pdf = new InvoiceDocument(invoice).GeneratePdf();

        // The demo CI validates this very file with Mustang (XSD, EN 16931 and Factur-X Schematron, PDF/A-3).
        PdfValidation.Validate(pdf, "facturx-basic");
        using (PdfDocument document = PdfText.Open(pdf))
        {
            Assert.True(document.Advanced.TryGetEmbeddedFiles(out IReadOnlyList<EmbeddedFile>? files));
            EmbeddedFile file = Assert.Single(files!);
            Assert.Equal("factur-x.xml", file.Name);
            Assert.Equal(FacturXInvoice.Build(invoice), file.Bytes);
        }

        string raw = Encoding.Latin1.GetString(pdf);
        Assert.Contains("/AFRelationship /Alternative", raw, StringComparison.Ordinal);
        Assert.Contains("/Subtype /text#2Fxml", raw, StringComparison.Ordinal);
        Assert.Contains("<pdfaid:part>3</pdfaid:part>", raw, StringComparison.Ordinal);
        Assert.Contains("<pdfaid:conformance>B</pdfaid:conformance>", raw, StringComparison.Ordinal);
        Assert.Contains("<fx:DocumentType>INVOICE</fx:DocumentType>", raw, StringComparison.Ordinal);
        Assert.Contains("<fx:DocumentFileName>factur-x.xml</fx:DocumentFileName>", raw, StringComparison.Ordinal);
        Assert.Contains("<fx:Version>1.0</fx:Version>", raw, StringComparison.Ordinal);
        Assert.Contains("<fx:ConformanceLevel>BASIC</fx:ConformanceLevel>", raw, StringComparison.Ordinal);
        Assert.Contains("<pdfaSchema:namespaceURI>urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#</pdfaSchema:namespaceURI>", raw, StringComparison.Ordinal);
        Assert.Equal(pdf, new InvoiceDocument(Sample()).GeneratePdf());
    }

    [Theory]
    [MemberData(nameof(Invoices))]
    public void The_printed_totals_are_the_xml_totals(string name)
    {
        Invoice invoice = Named(name);
        XElement summation = Summation(Parse(invoice));
        InvoiceCulture culture = InvoiceCulture.For(invoice.Language);

        string text = PdfText.All(new InvoiceDocument(invoice).GeneratePdf());

        Assert.Contains(culture.FormatAmount(Value(summation.Element(Ram + "GrandTotalAmount")), invoice.Currency), text, StringComparison.Ordinal);
        Assert.Contains(culture.FormatAmount(Value(summation.Element(Ram + "LineTotalAmount")), invoice.Currency), text, StringComparison.Ordinal);
        foreach (XElement tax in Settlement(Parse(invoice)).Elements(Ram + "ApplicableTradeTax"))
        {
            Assert.Contains(culture.FormatAmount(Value(tax.Element(Ram + "CalculatedAmount")), invoice.Currency), text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Without_factur_x_the_rounding_invoice_prints_the_unrounded_totals_as_before()
    {
        Invoice invoice = Rounding();
        invoice.FacturX = false;

        string text = PdfText.All(new InvoiceDocument(invoice).GeneratePdf());

        // 14.0275 + VAT (5.69 x 21 % = 1.19, 8.3325 x 6 % = 0.50) = 15.7175, printed 15.72; Factur-X prints 15.74.
        Assert.Contains("15.72", text, StringComparison.Ordinal);
        Assert.DoesNotContain("15.74", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_factur_x_the_settings_and_metadata_are_unchanged()
    {
        Invoice invoice = InvoiceSamples.Create();
        InvoiceDocument document = new(invoice);

        Assert.False(invoice.FacturX);
        Assert.Equal(PDFA_Conformance.None, document.GetSettings().PDFA_Conformance);
        Assert.Empty(document.GetSettings().Attachments);
        Assert.Null(document.GetMetadata().XmpExtension);
        invoice.Archival = true;
        Assert.Equal(PDFA_Conformance.PDFA_2B, new InvoiceDocument(invoice).GetSettings().PDFA_Conformance);
        Assert.False(PdfText.ContainsBytes(new InvoiceDocument(invoice).GeneratePdf(), "/EmbeddedFiles"));
    }

    [Fact]
    public void Factur_x_wins_over_archival()
    {
        Invoice invoice = Sample();
        invoice.Archival = true;

        Assert.Equal(PDFA_Conformance.PDFA_3B, new InvoiceDocument(invoice).GetSettings().PDFA_Conformance);
    }

    [GeneratedRegex(@"^-?\d+\.\d{2}$")]
    private static partial Regex TwoDecimals();

    [Theory]
    [InlineData("number", "The invoice number")]
    [InlineData("notes", "The notes")]
    [InlineData("payment-reference", "The payment reference")]
    [InlineData("issuer-name", "Your name")]
    [InlineData("issuer-address", "Your address")]
    [InlineData("issuer-vat", "Your VAT number")]
    [InlineData("issuer-iban", "Your IBAN")]
    [InlineData("client-name", "The client's name")]
    [InlineData("client-address", "The client's address")]
    [InlineData("description", "The description of line 2")]
    public void Characters_xml_cannot_hold_are_reported_and_left_out(string field, string expected)
    {
        // A vertical tab, a C0 control and a lone surrogate, as a paste can bring: XML 1.0 holds none of them.
        const string Pasted = "ab\u000Bcd\u0001ef\uD800";
        Invoice invoice = Sample();
        switch (field)
        {
            case "number": invoice.Number = Pasted; break;
            case "notes": invoice.Notes = Pasted; break;
            case "payment-reference": invoice.PaymentReference = Pasted; break;
            case "issuer-name": invoice.Issuer.Name = Pasted; break;
            case "issuer-address": invoice.Issuer.AddressLines = "Street 1\n" + Pasted; break;
            case "issuer-vat": invoice.Issuer.VatNumber = "BE0123\u0001456749"; break;
            case "issuer-iban": invoice.Issuer.Iban = "BE68\u00015390 0754 7034"; break;
            case "client-name": invoice.Client.Name = Pasted; break;
            case "client-address": invoice.Client.AddressLines = Pasted + "\nCity"; break;
            case "description": invoice.Lines[1].Description = Pasted; break;
            default: throw new ArgumentOutOfRangeException(nameof(field));
        }

        string xml = Parse(invoice).ToString();
        Assert.DoesNotContain('\u000B', xml);
        Assert.DoesNotContain('\u0001', xml);
        if (field is not ("issuer-vat" or "issuer-iban"))
        {
            Assert.Contains("abcdef", xml, StringComparison.Ordinal);
        }

        string problem = Assert.Single(FacturXInvoice.Problems(invoice));
        Assert.StartsWith(expected, problem, StringComparison.Ordinal);
        Assert.Contains("cannot go in the e-invoice", problem, StringComparison.Ordinal);

        // The document's settings embed the same XML, so building the document does not throw either. (Its PDF/A
        // rendering refuses the control characters as .notdef glyphs, which the page reports as a PDF/A problem.)
        Assert.Equal(FacturXInvoice.Build(invoice), Assert.Single(new InvoiceDocument(invoice).GetSettings().Attachments).Content);
    }

    [Fact]
    public void Tabs_and_line_breaks_are_not_reported()
    {
        Invoice invoice = Sample();
        invoice.Notes = "Thanks\tfor\r\nyour order";

        Assert.Empty(FacturXInvoice.Problems(invoice));
        Assert.Contains("Thanks\tfor", Parse(invoice).Descendants(Ram + "Content").Single().Value, StringComparison.Ordinal);
    }
}
