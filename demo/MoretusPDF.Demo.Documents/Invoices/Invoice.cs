using System.Text.Json.Serialization;

namespace MoretusPDF.Demo.Documents.Invoices;

/// <summary>Language of the invoice's labels, numbers and dates.</summary>
public enum InvoiceLanguage
{
    English,
    French,
    Dutch,
}

/// <summary>
/// An invoice as the Studio form edits it: mutable classes with settable properties, so a Blazor form binds to them
/// and <see cref="InvoiceJson"/> round-trips them. Empty or whitespace text fields are left out of the PDF.
/// </summary>
public sealed class Invoice
{
    public Party Issuer { get; set; } = new();

    public Party Client { get; set; } = new();

    public string Number { get; set; } = string.Empty;

    public DateOnly IssueDate { get; set; }

    public DateOnly DueDate { get; set; }

    /// <summary>ISO 4217 code, e.g. "EUR". See <see cref="InvoiceCulture.FormatAmount"/> for how amounts are written.</summary>
    public string Currency { get; set; } = "EUR";

    public string PaymentReference { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;

    public InvoiceLanguage Language { get; set; } = InvoiceLanguage.English;

    public List<InvoiceLine> Lines { get; set; } = [];

    /// <summary>Optional logo: SVG (drawn as vectors), PNG or JPEG.</summary>
    public InvoiceLogo? Logo { get; set; }

    /// <summary>When true, the PDF is generated as PDF/A-2b.</summary>
    public bool Archival { get; set; }

    /// <summary>
    /// When true, the PDF is a Factur-X (EN 16931, BASIC profile) e-invoice: PDF/A-3b with the
    /// <see cref="FacturXInvoice"/> XML embedded as <c>factur-x.xml</c>. It takes precedence over <see cref="Archival"/>.
    /// </summary>
    public bool FacturX { get; set; }
}

/// <summary>The issuer or the client of an invoice. IBAN and BIC are only printed for the issuer.</summary>
public sealed class Party
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Address, one line per text line.</summary>
    public string AddressLines { get; set; } = string.Empty;

    public string VatNumber { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string Iban { get; set; } = string.Empty;

    public string Bic { get; set; } = string.Empty;

    /// <summary>ISO 3166-1 alpha-2 country code, e.g. "BE". Only the Factur-X XML uses it; the address lines are printed as typed.</summary>
    public string CountryCode { get; set; } = string.Empty;
}

/// <summary>One line of an invoice.</summary>
public sealed class InvoiceLine
{
    public string Description { get; set; } = string.Empty;

    public decimal Quantity { get; set; } = 1;

    public decimal UnitPrice { get; set; }

    /// <summary>VAT rate in percent, e.g. 21 for 21 %.</summary>
    public decimal VatRate { get; set; } = 21;

    /// <summary>Quantity × unit price, not rounded.</summary>
    [JsonIgnore]
    public decimal Net => Quantity * UnitPrice;
}

/// <summary>The VAT rates offered by the form.</summary>
public static class VatRates
{
    /// <summary>The Belgian rates: 0, 6, 12 and 21 %.</summary>
    public static IReadOnlyList<decimal> Presets { get; } = [0m, 6m, 12m, 21m];
}
