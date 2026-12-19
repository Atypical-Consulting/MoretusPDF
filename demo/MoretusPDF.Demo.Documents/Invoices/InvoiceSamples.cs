using System.Text;

namespace MoretusPDF.Demo.Documents.Invoices;

/// <summary>The invoice behind the form's "Load sample" button. Every name, number and account is fictitious.</summary>
public static class InvoiceSamples
{
    /// <summary>
    /// A small SVG logo (a printer's compass) using only shapes and paths, the subset MoretusPDF draws as vectors.
    /// </summary>
    public const string LogoSvg =
        """
        <svg xmlns="http://www.w3.org/2000/svg" width="48" height="48" viewBox="0 0 48 48">
          <rect width="48" height="48" rx="10" fill="#0F4C5C"/>
          <path d="M11 31 A14 14 0 0 0 37 31" fill="none" stroke="#F2C14E" stroke-width="2.5" stroke-linecap="round"/>
          <path d="M24 14 L14 38 M24 14 L34 38" fill="none" stroke="#FFFFFF" stroke-width="3.5" stroke-linecap="round"/>
          <circle cx="24" cy="12" r="4.5" fill="#F2C14E"/>
        </svg>
        """;

    /// <summary>A new, realistic Belgian invoice: 7 lines over the 0, 6, 12 and 21 % rates, in euros, with the SVG logo.</summary>
    public static Invoice Create() => new()
    {
        Issuer = new Party
        {
            Name = "Studio Vrijdagmarkt SRL",
            AddressLines = "Vrijdagmarkt 22\n2000 Antwerpen\nBelgium",
            VatNumber = "BE 0123.456.749",
            Email = "hello@vrijdagmarkt.example",
            Iban = "BE68 5390 0754 7034",
            Bic = "GKCCBEBB",
            CountryCode = "BE",
        },
        Client = new Party
        {
            Name = "Brasserie De Zeven Torens BV",
            AddressLines = "Korenmarkt 7\n9000 Gent\nBelgium",
            VatNumber = "BE 0987.654.394",
            Email = "boekhouding@zeventorens.example",
            CountryCode = "BE",
        },
        Number = "2026-0142",
        IssueDate = new DateOnly(2026, 12, 18),
        DueDate = new DateOnly(2027, 1, 17),
        Currency = "EUR",
        PaymentReference = "+++123/4567/89002+++",
        Notes = "Thank you for your trust. The menu files stay available for download for twelve months.",
        Language = InvoiceLanguage.English,
        Lines =
        [
            new InvoiceLine { Description = "Brand identity workshop (half day, on site)", Quantity = 1, UnitPrice = 750m, VatRate = 21 },
            new InvoiceLine { Description = "Menu card design, 4 pages in French, Dutch and English", Quantity = 1, UnitPrice = 1200m, VatRate = 21 },
            new InvoiceLine { Description = "Photography of the dishes, edited for print and web", Quantity = 12, UnitPrice = 45m, VatRate = 21 },
            new InvoiceLine { Description = "Hosting of the online menu, monthly", Quantity = 12, UnitPrice = 9.9m, VatRate = 21 },
            new InvoiceLine { Description = "Catering for the launch evening, per guest", Quantity = 18, UnitPrice = 28m, VatRate = 12 },
            new InvoiceLine { Description = "Reference book “Typography for Menus”", Quantity = 2, UnitPrice = 34.5m, VatRate = 6 },
            new InvoiceLine { Description = "Postage for the printed proofs, passed on at cost", Quantity = 1, UnitPrice = 18.6m, VatRate = 0 },
        ],
        Logo = new InvoiceLogo
        {
            FileName = "compass.svg",
            ContentType = "image/svg+xml",
            Data = Encoding.UTF8.GetBytes(LogoSvg),
        },
    };
}
