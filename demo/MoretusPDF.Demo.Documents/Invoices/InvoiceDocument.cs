using System.Globalization;
using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Invoices;

/// <summary>
/// An A4 invoice: logo, issuer and invoice details (with a one-line running header on the next pages), the client, a
/// lines table whose header repeats on every page, totals per VAT rate kept together, payment details, notes, and a footer with the
/// issuer and "Page x / y". Labels, numbers and dates follow <see cref="Invoice.Language"/>; blank fields are left out.
/// The output is deterministic: the creation date is the issue date, the clock is never read.
/// </summary>
public sealed class InvoiceDocument : IDocument
{
    private const string Accent = "#0F4C5C";
    private const string Muted = "#6B7280";
    private const string Rule = "#E5E7EB";
    private const string HeaderFill = "#F3F4F6";

    private readonly Invoice invoice;
    private readonly InvoiceText text;
    private readonly InvoiceCulture culture;
    private readonly object? logo;

    /// <summary>
    /// Prepares the document. The logo is parsed here, so an unusable logo throws <see cref="InvoiceLogoException"/>
    /// (with a message meant for the user) before any rendering.
    /// </summary>
    public InvoiceDocument(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        this.invoice = invoice;
        text = InvoiceText.For(invoice.Language);
        culture = InvoiceCulture.For(invoice.Language);
        logo = invoice.Logo?.Load();
    }

    public DocumentMetadata GetMetadata() => new()
    {
        Title = HasText(invoice.Number) ? $"{text.Title} {invoice.Number.Trim()}" : text.Title,
        Author = HasText(invoice.Issuer.Name) ? invoice.Issuer.Name.Trim() : null,
        Subject = HasText(invoice.Client.Name) ? $"{text.Title} · {invoice.Client.Name.Trim()}" : null,
        Creator = "MoretusPDF Studio",
        CreationDate = invoice.IssueDate == default
            ? null
            : new DateTimeOffset(invoice.IssueDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
        XmpExtension = invoice.FacturX ? FacturXMetadata.Xmp : null,
    };

    /// <summary>
    /// PDF/A-2b for <see cref="Invoice.Archival"/>. For <see cref="Invoice.FacturX"/>, PDF/A-3b with the
    /// <see cref="FacturXInvoice"/> XML embedded as <c>factur-x.xml</c>, the XML being the alternative (machine-readable)
    /// representation of the printed invoice. Its <c>/Params</c> dates are the document's, i.e. the issue date.
    /// </summary>
    public DocumentSettings GetSettings() => invoice.FacturX
        ? new()
        {
            PDFA_Conformance = PDFA_Conformance.PDFA_3B,
            Attachments =
            {
                new DocumentOperation.DocumentAttachment
                {
                    Key = FacturXMetadata.DocumentFileName,
                    Content = FacturXInvoice.Build(invoice),
                    MimeType = "text/xml",
                    Description = "Factur-X invoice",
                    Relationship = DocumentOperation.DocumentAttachmentRelationship.Alternative,
                },
            },
        }
        : new()
        {
            PDFA_Conformance = invoice.Archival ? PDFA_Conformance.PDFA_2B : PDFA_Conformance.None,
        };

    public void Compose(IDocumentContainer container)
    {
        ArgumentNullException.ThrowIfNull(container);
        // A Factur-X invoice prints the EN 16931 totals (rounded lines), the very amounts of its XML.
        InvoiceTotals totals = InvoiceTotals.Compute(invoice, roundLines: invoice.FacturX);

        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(1.8f, Unit.Centimetre);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(style => style.FontSize(9.5f).FontFamily(DemoFonts.Roboto).FontColor("#1F2937"));

            // Page 1 opens with the full header (in the content); the next pages get a one-line running header.
            page.Header().SkipOnce().PaddingBottom(12).Element(ComposeRunningHeader);
            page.Content().Column(column =>
            {
                column.Spacing(16);
                column.Item().Element(ComposeHeader);
                column.Item().Element(ComposeClient);
                column.Item().Element(ComposeLines);
                column.Item().ShowEntire().AlignRight().Width(260).Element(c => ComposeTotals(c, totals));
                column.Item().Element(c => ComposePaymentAndNotes(c, totals));
            });
            page.Footer().Element(ComposeFooter);
        });
    }

    private void ComposeHeader(IContainer container) => container.Column(column =>
    {
        column.Item().Row(row =>
        {
            row.Spacing(14);
            if (logo is not null)
            {
                row.ConstantItem(96).Height(48).AlignLeft().AlignMiddle().Element(DrawLogo);
            }

            row.RelativeItem().Column(issuer =>
            {
                issuer.Spacing(1);
                Party party = invoice.Issuer;
                if (HasText(party.Name))
                {
                    issuer.Item().Text(party.Name.Trim()).FontSize(12).Bold();
                }

                foreach (string line in Lines(party.AddressLines))
                {
                    issuer.Item().Text(line).FontColor(Muted);
                }

                Labelled(issuer, text.VatNumber, party.VatNumber);
                Labelled(issuer, text.Email, party.Email);
            });

            row.ConstantItem(190).Column(details =>
            {
                details.Spacing(2);
                details.Item().AlignRight().Text(text.Title.ToUpperInvariant()).FontSize(22).Bold().FontColor(Accent).LetterSpacing(0.04f);
                Detail(details, text.InvoiceNumber, invoice.Number);
                Detail(details, text.IssueDate, invoice.IssueDate == default ? null : culture.FormatDate(invoice.IssueDate));
                Detail(details, text.DueDate, invoice.DueDate == default ? null : culture.FormatDate(invoice.DueDate));
            });
        });
        column.Item().PaddingTop(10).LineHorizontal(1.5f).LineColor(Accent);
    });

    private void ComposeRunningHeader(IContainer container) =>
        container.BorderBottom(1).BorderColor(Accent).PaddingBottom(4).Row(row =>
        {
            row.RelativeItem().Text(invoice.Issuer.Name?.Trim() ?? string.Empty).SemiBold();
            row.AutoItem().Text(HasText(invoice.Number)
                ? $"{text.Title.ToUpperInvariant()} {invoice.Number.Trim()}"
                : text.Title.ToUpperInvariant()).SemiBold().FontColor(Accent);
        });

    private void DrawLogo(IContainer container)
    {
        switch (logo)
        {
            case SvgImage svg:
                container.Svg(svg).FitArea();
                break;
            case Image image:
                container.Image(image).FitArea();
                break;
            default:
                break;
        }
    }

    private void ComposeClient(IContainer container)
    {
        Party client = invoice.Client;
        bool any = HasText(client.Name) || HasText(client.AddressLines) || HasText(client.VatNumber) || HasText(client.Email);
        if (!any)
        {
            return;
        }

        container.Width(260).Column(column =>
        {
            column.Spacing(1);
            column.Item().PaddingBottom(3).Text(text.BillTo.ToUpperInvariant()).FontSize(8).SemiBold().FontColor(Muted).LetterSpacing(0.06f);
            if (HasText(client.Name))
            {
                column.Item().Text(client.Name.Trim()).FontSize(11).Bold();
            }

            foreach (string line in Lines(client.AddressLines))
            {
                column.Item().Text(line);
            }

            Labelled(column, text.VatNumber, client.VatNumber);
            Labelled(column, text.Email, client.Email);
        });
    }

    private void ComposeLines(IContainer container) => container.Table(table =>
    {
        table.ColumnsDefinition(columns =>
        {
            columns.RelativeColumn();
            columns.ConstantColumn(46);
            columns.ConstantColumn(72);
            columns.ConstantColumn(44);
            columns.ConstantColumn(82);
        });

        table.Header(header =>
        {
            HeaderCell(header.Cell(), text.Description, alignRight: false);
            HeaderCell(header.Cell(), text.Quantity, alignRight: true);
            HeaderCell(header.Cell(), text.UnitPrice, alignRight: true);
            HeaderCell(header.Cell(), text.Vat, alignRight: true);
            HeaderCell(header.Cell(), text.Amount, alignRight: true);
        });

        if (invoice.Lines.Count == 0)
        {
            table.Cell().ColumnSpan(5).BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(12).AlignCenter()
                .Text(text.NoLines).Italic().FontColor(Muted);
            return;
        }

        foreach (InvoiceLine line in invoice.Lines)
        {
            BodyCell(table.Cell(), alignRight: false).Text(line.Description?.Trim() ?? string.Empty);
            BodyCell(table.Cell(), alignRight: true).Text(culture.FormatQuantity(line.Quantity));
            BodyCell(table.Cell(), alignRight: true).Text(culture.FormatNumber(line.UnitPrice));
            BodyCell(table.Cell(), alignRight: true).Text(culture.FormatRate(line.VatRate)).FontColor(Muted);
            BodyCell(table.Cell(), alignRight: true).Text(culture.FormatNumber(line.Net)).Medium();
        }
    });

    private static void HeaderCell(IContainer cell, string label, bool alignRight)
    {
        IContainer box = cell.Background(HeaderFill).BorderBottom(1).BorderColor(Accent).PaddingVertical(5).PaddingHorizontal(4);
        (alignRight ? box.AlignRight() : box.AlignLeft()).Text(label).FontSize(8.5f).SemiBold();
    }

    private static IContainer BodyCell(IContainer cell, bool alignRight)
    {
        IContainer box = cell.BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(4).PaddingHorizontal(4);
        return alignRight ? box.AlignRight() : box.AlignLeft();
    }

    private void ComposeTotals(IContainer container, InvoiceTotals totals) => container.Column(column =>
    {
        column.Spacing(3);
        TotalRow(column, text.Subtotal, culture.FormatAmount(totals.TotalNet, invoice.Currency));
        foreach (VatBreakdown rate in totals.ByRate)
        {
            string label = string.Format(CultureInfo.InvariantCulture, text.VatOn, culture.FormatRate(rate.Rate), culture.FormatNumber(rate.NetBase));
            TotalRow(column, label, culture.FormatAmount(rate.VatAmount, invoice.Currency));
        }

        column.Item().PaddingTop(4).Background(Accent).Padding(7).Row(row =>
        {
            row.RelativeItem().Text(text.Total).FontSize(11).Bold().FontColor(Colors.White);
            row.AutoItem().Text(culture.FormatAmount(totals.GrandTotal, invoice.Currency)).FontSize(11).Bold().FontColor(Colors.White);
        });
    });

    private static void TotalRow(ColumnDescriptor column, string label, string amount) =>
        column.Item().PaddingHorizontal(7).Row(row =>
        {
            row.RelativeItem().Text(label).FontColor(Muted);
            row.AutoItem().Text(amount);
        });

    private void ComposePaymentAndNotes(IContainer container, InvoiceTotals totals)
    {
        Party issuer = invoice.Issuer;
        bool payment = HasText(issuer.Iban) || HasText(issuer.Bic) || HasText(invoice.PaymentReference) || invoice.DueDate != default;
        bool notes = HasText(invoice.Notes);
        if (!payment && !notes)
        {
            return;
        }

        container.Row(row =>
        {
            row.Spacing(24);
            if (payment)
            {
                row.RelativeItem().ShowEntire().Border(0.5f).BorderColor(Rule).Padding(10).Column(column =>
                {
                    column.Spacing(3);
                    column.Item().PaddingBottom(2).Text(text.PaymentDetails).Bold().FontColor(Accent);
                    if (invoice.DueDate != default)
                    {
                        string instruction = string.Format(
                            CultureInfo.InvariantCulture,
                            text.PaymentInstruction,
                            culture.FormatAmount(totals.GrandTotal, invoice.Currency),
                            culture.FormatDate(invoice.DueDate));
                        column.Item().PaddingBottom(2).Text(instruction);
                    }

                    Labelled(column, text.Iban, issuer.Iban);
                    Labelled(column, text.Bic, issuer.Bic);
                    Labelled(column, text.Reference, invoice.PaymentReference);
                });
            }

            if (notes)
            {
                row.RelativeItem().Column(column =>
                {
                    column.Spacing(3);
                    column.Item().PaddingBottom(2).Text(text.Notes).Bold().FontColor(Accent);
                    foreach (string line in Lines(invoice.Notes))
                    {
                        column.Item().Text(line);
                    }
                });
            }
        });
    }

    private void ComposeFooter(IContainer container) => container.BorderTop(0.5f).BorderColor(Rule).PaddingTop(6).Row(row =>
    {
        row.RelativeItem().Text(string.Join("  ·  ", new[] { invoice.Issuer.Name, invoice.Issuer.VatNumber, invoice.Issuer.Email }
            .Where(HasText).Select(value => value.Trim()))).FontSize(8).FontColor(Muted);

        row.AutoItem().Text(page =>
        {
            page.DefaultTextStyle(style => style.FontSize(8).FontColor(Muted));
            // "Page {0} / {1}": the text around the placeholders comes from the translation.
            string[] parts = text.PageOf.Split(["{0}", "{1}"], StringSplitOptions.None);
            page.Span(parts[0]);
            page.CurrentPageNumber();
            page.Span(parts.Length > 1 ? parts[1] : " / ");
            page.TotalPages();
            if (parts.Length > 2)
            {
                page.Span(parts[2]);
            }
        });
    });

    private static void Labelled(ColumnDescriptor column, string label, string? value)
    {
        if (HasText(value))
        {
            column.Item().Text(line =>
            {
                line.Span(label + ": ").FontColor(Muted);
                line.Span(value!.Trim());
            });
        }
    }

    private static void Detail(ColumnDescriptor column, string label, string? value)
    {
        if (HasText(value))
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().AlignRight().Text(label).FontColor(Muted);
                row.ConstantItem(88).AlignRight().Text(value!.Trim()).Medium();
            });
        }
    }

    private static IEnumerable<string> Lines(string? value) =>
        (value ?? string.Empty).Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0);

    private static bool HasText(string? value) => !string.IsNullOrWhiteSpace(value);
}
