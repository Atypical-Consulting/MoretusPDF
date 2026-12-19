using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace MoretusPDF.Demo.Documents.Invoices;

/// <summary>
/// Builds the Factur-X XML of an invoice: UN/CEFACT Cross Industry Invoice (CII D16B), BASIC profile, the smallest
/// Factur-X profile that is a complete EN 16931 invoice with lines. Amounts follow EN 16931: each line total is
/// rounded to 2 decimals and the totals add those rounded lines up (<see cref="InvoiceTotals.Compute"/> with
/// <c>roundLines</c>), the very totals the Factur-X PDF prints. The XML is a valid e-invoice only when
/// <see cref="Problems"/> is empty; <see cref="Build"/> still writes what it has, leaving out the characters XML cannot
/// hold, so a preview never fails.
/// </summary>
public static class FacturXInvoice
{
    /// <summary>The guideline (specification) identifier of Factur-X BASIC, BT-24.</summary>
    public const string GuidelineId = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";

    /// <summary>UNTDID 1001 document type: commercial invoice.</summary>
    public const string CommercialInvoice = "380";

    /// <summary>UN/ECE Recommendation 20 unit code: one (a piece).</summary>
    public const string UnitCode = "C62";

    /// <summary>UNTDID 4461 payment means: SEPA credit transfer.</summary>
    public const string SepaCreditTransfer = "58";

    public static XNamespace Rsm { get; } = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    public static XNamespace Ram { get; } = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    public static XNamespace Udt { get; } = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
    public static XNamespace Qdt { get; } = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";

    /// <summary>
    /// What the invoice lacks to be a valid Factur-X BASIC invoice, as sentences the form shows; empty when it is complete.
    /// </summary>
    public static IReadOnlyList<string> Problems(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        List<string> problems = [];
        if (string.IsNullOrWhiteSpace(invoice.Number))
        {
            problems.Add("Factur-X needs an invoice number.");
        }

        if (invoice.IssueDate == default)
        {
            problems.Add("Factur-X needs an issue date.");
        }

        if (invoice.DueDate == default)
        {
            problems.Add("Factur-X needs a due date.");
        }

        if (!IsLetters(Code(invoice.Currency), 3))
        {
            problems.Add("Factur-X needs a 3-letter ISO 4217 currency code, e.g. EUR.");
        }

        Party issuer = invoice.Issuer ?? new Party();
        if (string.IsNullOrWhiteSpace(issuer.Name))
        {
            problems.Add("Factur-X needs your name.");
        }

        if (!HasCountryPrefix(NormalizeVat(issuer.VatNumber)))
        {
            problems.Add("Factur-X needs your VAT number, starting with its country code, e.g. BE0123456749.");
        }

        if (!IsLetters(Code(issuer.CountryCode), 2))
        {
            problems.Add("Factur-X needs your 2-letter ISO 3166 country code, e.g. BE.");
        }

        Party client = invoice.Client ?? new Party();
        if (string.IsNullOrWhiteSpace(client.Name))
        {
            problems.Add("Factur-X needs the client's name.");
        }

        if (!string.IsNullOrWhiteSpace(client.VatNumber) && !HasCountryPrefix(NormalizeVat(client.VatNumber)))
        {
            problems.Add("The client's VAT number must start with its country code, e.g. BE0987654394.");
        }

        if (!IsLetters(Code(client.CountryCode), 2))
        {
            problems.Add("Factur-X needs the client's 2-letter ISO 3166 country code, e.g. BE.");
        }

        List<InvoiceLine> lines = invoice.Lines ?? [];
        if (lines.Count == 0)
        {
            problems.Add("Factur-X needs at least one line.");
        }

        for (int index = 0; index < lines.Count; index++)
        {
            string number = (index + 1).ToString(CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(lines[index].Description))
            {
                problems.Add($"Line {number} needs a description for Factur-X.");
            }

            if (lines[index].UnitPrice < 0)
            {
                problems.Add($"Line {number}: Factur-X refuses a negative unit price; use a negative quantity for a credit.");
            }
        }

        foreach ((string field, string value) in WrittenText(invoice, issuer, client, lines))
        {
            if (XmlSafe(value).Length != value.Length)
            {
                problems.Add($"{field} contains characters that cannot go in the e-invoice (invisible control characters, often pasted); remove them.");
            }
        }

        return problems;
    }

    /// <summary>
    /// The free texts the XML carries, as <see cref="Build"/> writes them before <see cref="XmlSafe"/>, each with the
    /// name of its field. The codes (currency, country codes) are left to their own checks.
    /// </summary>
    private static IEnumerable<(string Field, string Value)> WrittenText(Invoice invoice, Party issuer, Party client, List<InvoiceLine> lines)
    {
        yield return ("The invoice number", Text(invoice.Number));
        yield return ("The notes", Text(invoice.Notes));
        yield return ("The payment reference", Text(invoice.PaymentReference));
        yield return ("Your name", Text(issuer.Name));
        yield return ("Your address", string.Join('\n', AddressLines(issuer)));
        yield return ("Your VAT number", NormalizeVat(issuer.VatNumber));
        yield return ("Your IBAN", NormalizeIban(issuer.Iban));
        yield return ("The client's name", Text(client.Name));
        yield return ("The client's address", string.Join('\n', AddressLines(client)));
        yield return ("The client's VAT number", NormalizeVat(client.VatNumber));
        for (int index = 0; index < lines.Count; index++)
        {
            yield return ($"The description of line {(index + 1).ToString(CultureInfo.InvariantCulture)}", Text(lines[index].Description));
        }
    }

    /// <summary>The Factur-X XML: UTF-8 without a byte order mark, indented, the same bytes for the same invoice.</summary>
    public static byte[] Build(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        List<InvoiceLine> lines = invoice.Lines ?? [];
        InvoiceTotals totals = InvoiceTotals.Compute(invoice, roundLines: true);
        string currency = XmlSafe(Code(invoice.Currency));

        XElement root = new(
            Rsm + "CrossIndustryInvoice",
            new XAttribute(XNamespace.Xmlns + "rsm", Rsm.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "qdt", Qdt.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "ram", Ram.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "udt", Udt.NamespaceName),
            new XElement(Rsm + "ExchangedDocumentContext",
                R("GuidelineSpecifiedDocumentContextParameter", R("ID", GuidelineId))),
            new XElement(Rsm + "ExchangedDocument",
                R("ID", Text(invoice.Number)),
                R("TypeCode", CommercialInvoice),
                R("IssueDateTime", Date(invoice.IssueDate)),
                string.IsNullOrWhiteSpace(invoice.Notes) ? null : R("IncludedNote", R("Content", invoice.Notes.Trim()))),
            new XElement(Rsm + "SupplyChainTradeTransaction",
                lines.Select((line, index) => LineItem(line, index + 1)),
                R("ApplicableHeaderTradeAgreement",
                    TradeParty("SellerTradeParty", invoice.Issuer ?? new Party()),
                    TradeParty("BuyerTradeParty", invoice.Client ?? new Party())),
                R("ApplicableHeaderTradeDelivery"),
                Settlement(invoice, totals, currency)));

        XmlWriterSettings settings = new()
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,
            IndentChars = "  ",
            NewLineChars = "\n",
            NewLineHandling = NewLineHandling.Replace,
        };
        using MemoryStream stream = new();
        using (XmlWriter writer = XmlWriter.Create(stream, settings))
        {
            new XDocument(root).Save(writer);
        }

        return stream.ToArray();
    }

    /// <summary>A VAT number as EN 16931 wants it: no spaces, dots or dashes, upper case ("BE 0123.456.749" → "BE0123456749").</summary>
    public static string NormalizeVat(string? vatNumber) =>
        new([.. (vatNumber ?? string.Empty).Where(c => !char.IsWhiteSpace(c) && c is not '.' and not '-').Select(char.ToUpperInvariant)]);

    /// <summary>An IBAN without its spaces, upper case.</summary>
    public static string NormalizeIban(string? iban) =>
        new([.. (iban ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).Select(char.ToUpperInvariant)]);

    private static XElement LineItem(InvoiceLine line, int lineId) =>
        R("IncludedSupplyChainTradeLineItem",
            R("AssociatedDocumentLineDocument", R("LineID", lineId.ToString(CultureInfo.InvariantCulture))),
            R("SpecifiedTradeProduct", R("Name", Text(line.Description))),
            R("SpecifiedLineTradeAgreement", R("NetPriceProductTradePrice", R("ChargeAmount", Price(line.UnitPrice)))),
            R("SpecifiedLineTradeDelivery", R("BilledQuantity", new XAttribute("unitCode", UnitCode), Quantity(line.Quantity))),
            R("SpecifiedLineTradeSettlement",
                R("ApplicableTradeTax", R("TypeCode", "VAT"), R("CategoryCode", Category(line.VatRate)), R("RateApplicablePercent", Rate(line.VatRate))),
                R("SpecifiedTradeSettlementLineMonetarySummation", R("LineTotalAmount", Amount(InvoiceTotals.RoundAmount(line.Net))))));

    private static XElement TradeParty(string name, Party party)
    {
        string[] address = AddressLines(party);
        string vat = NormalizeVat(party.VatNumber);
        return R(name,
            R("Name", Text(party.Name)),
            R("PostalTradeAddress",
                address.Length > 0 ? R("LineOne", address[0]) : null,
                address.Length > 1 ? R("LineTwo", address[1]) : null,
                address.Length > 2 ? R("LineThree", string.Join(", ", address.Skip(2))) : null,
                R("CountryID", Code(party.CountryCode))),
            vat.Length == 0 ? null : R("SpecifiedTaxRegistration", R("ID", new XAttribute("schemeID", "VA"), vat)));
    }

    private static XElement Settlement(Invoice invoice, InvoiceTotals totals, string currency)
    {
        string iban = NormalizeIban(invoice.Issuer?.Iban);
        return R("ApplicableHeaderTradeSettlement",
            string.IsNullOrWhiteSpace(invoice.PaymentReference) ? null : R("PaymentReference", invoice.PaymentReference.Trim()),
            R("InvoiceCurrencyCode", currency),
            iban.Length == 0
                ? null
                : R("SpecifiedTradeSettlementPaymentMeans",
                    R("TypeCode", SepaCreditTransfer),
                    R("PayeePartyCreditorFinancialAccount", R("IBANID", iban))),
            totals.ByRate.Select(rate => R("ApplicableTradeTax",
                R("CalculatedAmount", Amount(rate.VatAmount)),
                R("TypeCode", "VAT"),
                R("BasisAmount", Amount(rate.NetBase)),
                R("CategoryCode", Category(rate.Rate)),
                R("RateApplicablePercent", Rate(rate.Rate)))),
            R("SpecifiedTradePaymentTerms", R("DueDateDateTime", Date(invoice.DueDate))),
            R("SpecifiedTradeSettlementHeaderMonetarySummation",
                R("LineTotalAmount", Amount(totals.TotalNet)),
                R("TaxBasisTotalAmount", Amount(totals.TotalNet)),
                R("TaxTotalAmount", new XAttribute("currencyID", currency), Amount(totals.TotalVat)),
                R("GrandTotalAmount", Amount(totals.GrandTotal)),
                R("DuePayableAmount", Amount(totals.GrandTotal))));
    }

    /// <summary>A <c>ram:</c> element; its text content goes through <see cref="XmlSafe"/>, so no field can make <see cref="Build"/> throw.</summary>
    private static XElement R(string name, params object?[] content) =>
        new(Ram + name, content.Select(item => item is string text ? XmlSafe(text) : item).ToArray());

    /// <summary>A date as <c>udt:DateTimeString</c> in format 102 (CCYYMMDD).</summary>
    private static XElement Date(DateOnly date) =>
        new(Udt + "DateTimeString", new XAttribute("format", "102"), date.ToString("yyyyMMdd", CultureInfo.InvariantCulture));

    /// <summary>VAT category: Z (zero rated) at 0 %, S (standard) otherwise.</summary>
    private static string Category(decimal rate) => rate == 0 ? "Z" : "S";

    private static string Amount(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Price(decimal value) => value.ToString("0.00##########", CultureInfo.InvariantCulture);

    private static string Quantity(decimal value) => value.ToString("0.##########", CultureInfo.InvariantCulture);

    private static string Rate(decimal value) => value.ToString("0.##########", CultureInfo.InvariantCulture);

    private static string Text(string? value) => value?.Trim() ?? string.Empty;

    private static string Code(string? value) => Text(value).ToUpperInvariant();

    private static bool IsLetters(string value, int length) => value.Length == length && value.All(char.IsAsciiLetterUpper);

    private static bool HasCountryPrefix(string vat) => vat.Length > 2 && char.IsAsciiLetterUpper(vat[0]) && char.IsAsciiLetterUpper(vat[1]);

    /// <summary>
    /// <paramref name="value"/> without the characters XML 1.0 cannot hold (control characters other than tab, line
    /// feed and carriage return, lone surrogates, U+FFFE and U+FFFF), which <see cref="XmlWriter"/> refuses.
    /// </summary>
    private static string XmlSafe(string value)
    {
        StringBuilder kept = new(value.Length);
        for (int index = 0; index < value.Length; index++)
        {
            if (XmlConvert.IsXmlChar(value[index]))
            {
                _ = kept.Append(value[index]);
            }
            else if (index + 1 < value.Length && XmlConvert.IsXmlSurrogatePair(value[index + 1], value[index]))
            {
                _ = kept.Append(value, index, 2);
                index++;
            }
        }

        return kept.Length == value.Length ? value : kept.ToString();
    }

    /// <summary>The address lines of <paramref name="party"/> as the XML writes them: trimmed, empty lines left out.</summary>
    private static string[] AddressLines(Party party) =>
        [.. (party.AddressLines ?? string.Empty).Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)];
}
