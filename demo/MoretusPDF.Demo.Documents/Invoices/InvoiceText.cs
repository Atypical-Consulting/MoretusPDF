namespace MoretusPDF.Demo.Documents.Invoices;

/// <summary>The labels printed on an invoice, per language. Format strings use {0}, {1} placeholders.</summary>
public sealed class InvoiceText
{
    private static readonly InvoiceText English = new()
    {
        Title = "Invoice",
        BillTo = "Bill to",
        InvoiceNumber = "Invoice number",
        IssueDate = "Issue date",
        DueDate = "Due date",
        Description = "Description",
        Quantity = "Qty",
        UnitPrice = "Unit price",
        Vat = "VAT",
        Amount = "Amount",
        NoLines = "No line items",
        Subtotal = "Subtotal excl. VAT",
        VatOn = "VAT {0} on {1}",
        Total = "Total incl. VAT",
        PaymentDetails = "Payment details",
        PaymentInstruction = "Please pay {0} by {1}.",
        Reference = "Reference",
        Iban = "IBAN",
        Bic = "BIC",
        VatNumber = "VAT number",
        Email = "Email",
        Notes = "Notes",
        PageOf = "Page {0} / {1}",
    };

    private static readonly InvoiceText French = new()
    {
        Title = "Facture",
        BillTo = "Facturé à",
        InvoiceNumber = "Numéro de facture",
        IssueDate = "Date d’émission",
        DueDate = "Date d’échéance",
        Description = "Description",
        Quantity = "Qté",
        UnitPrice = "Prix unitaire",
        Vat = "TVA",
        Amount = "Montant",
        NoLines = "Aucune ligne de facture",
        Subtotal = "Sous-total HTVA",
        VatOn = "TVA {0} sur {1}",
        Total = "Total TVAC",
        PaymentDetails = "Informations de paiement",
        PaymentInstruction = "Merci de payer {0} au plus tard le {1}.",
        Reference = "Communication",
        Iban = "IBAN",
        Bic = "BIC",
        VatNumber = "N° de TVA",
        Email = "E-mail",
        Notes = "Remarques",
        PageOf = "Page {0} / {1}",
    };

    private static readonly InvoiceText Dutch = new()
    {
        Title = "Factuur",
        BillTo = "Factuur aan",
        InvoiceNumber = "Factuurnummer",
        IssueDate = "Factuurdatum",
        DueDate = "Vervaldatum",
        Description = "Omschrijving",
        Quantity = "Aantal",
        UnitPrice = "Eenheidsprijs",
        Vat = "Btw",
        Amount = "Bedrag",
        NoLines = "Geen factuurregels",
        Subtotal = "Subtotaal excl. btw",
        VatOn = "Btw {0} over {1}",
        Total = "Totaal incl. btw",
        PaymentDetails = "Betalingsgegevens",
        PaymentInstruction = "Gelieve {0} te betalen uiterlijk op {1}.",
        Reference = "Mededeling",
        Iban = "IBAN",
        Bic = "BIC",
        VatNumber = "Btw-nummer",
        Email = "E-mail",
        Notes = "Opmerkingen",
        PageOf = "Pagina {0} / {1}",
    };

    public required string Title { get; init; }

    public required string BillTo { get; init; }

    public required string InvoiceNumber { get; init; }

    public required string IssueDate { get; init; }

    public required string DueDate { get; init; }

    public required string Description { get; init; }

    public required string Quantity { get; init; }

    public required string UnitPrice { get; init; }

    public required string Vat { get; init; }

    public required string Amount { get; init; }

    /// <summary>The row shown when the invoice has no lines.</summary>
    public required string NoLines { get; init; }

    public required string Subtotal { get; init; }

    /// <summary>{0} = rate, {1} = net base.</summary>
    public required string VatOn { get; init; }

    public required string Total { get; init; }

    public required string PaymentDetails { get; init; }

    /// <summary>{0} = total, {1} = due date.</summary>
    public required string PaymentInstruction { get; init; }

    public required string Reference { get; init; }

    public required string Iban { get; init; }

    public required string Bic { get; init; }

    public required string VatNumber { get; init; }

    public required string Email { get; init; }

    public required string Notes { get; init; }

    /// <summary>{0} = current page, {1} = total pages.</summary>
    public required string PageOf { get; init; }

    /// <summary>The labels of <paramref name="language"/>.</summary>
    public static InvoiceText For(InvoiceLanguage language) => language switch
    {
        InvoiceLanguage.French => French,
        InvoiceLanguage.Dutch => Dutch,
        _ => English,
    };
}
