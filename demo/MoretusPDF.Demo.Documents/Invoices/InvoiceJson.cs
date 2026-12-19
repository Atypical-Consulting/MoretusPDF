using System.Text.Json;
using System.Text.Json.Serialization;

namespace MoretusPDF.Demo.Documents.Invoices;

/// <summary>Source-generated (trim-safe) JSON metadata for <see cref="Invoice"/>: camelCase, enums as strings, indented.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    WriteIndented = true,
    AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(Invoice))]
public sealed partial class InvoiceJsonContext : JsonSerializerContext;

/// <summary>Exports and imports invoices as JSON (the logo's bytes are base64).</summary>
public static class InvoiceJson
{
    public static string Serialize(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return JsonSerializer.Serialize(invoice, InvoiceJsonContext.Default.Invoice);
    }

    /// <summary>
    /// Reads an invoice. A leading byte order mark is ignored. Missing properties keep their defaults and null
    /// parties, lists or texts become empty ones. Throws <see cref="InvoiceJsonException"/>, whose message can be
    /// shown as is, when the text is not an invoice or a line is outside <see cref="InvoiceLimits"/>.
    /// </summary>
    public static Invoice Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        Invoice? invoice;
        try
        {
            invoice = JsonSerializer.Deserialize(json.TrimStart(ByteOrderMark), InvoiceJsonContext.Default.Invoice);
        }
        catch (JsonException exception)
        {
            string where = exception.LineNumber is long line ? $" near line {line + 1}" : string.Empty;
            throw new InvoiceJsonException($"This file is not a MoretusPDF Studio invoice: the JSON is invalid{where}.", exception);
        }

        return invoice is null
            ? throw new InvoiceJsonException("This file is not a MoretusPDF Studio invoice: it holds no invoice.")
            : Normalize(invoice);
    }

    private static Invoice Normalize(Invoice invoice)
    {
        invoice.Issuer = Normalize(invoice.Issuer);
        invoice.Client = Normalize(invoice.Client);
        invoice.Number ??= string.Empty;
        invoice.Currency ??= string.Empty;
        invoice.PaymentReference ??= string.Empty;
        invoice.Notes ??= string.Empty;
        invoice.Lines = [.. (invoice.Lines ?? []).OfType<InvoiceLine>()];
        for (int index = 0; index < invoice.Lines.Count; index++)
        {
            InvoiceLine line = invoice.Lines[index];
            line.Description ??= string.Empty;
            string? error = InvoiceLimits.QuantityError(line.Quantity)
                ?? InvoiceLimits.UnitPriceError(line.UnitPrice)
                ?? InvoiceLimits.VatRateError(line.VatRate);
            if (error is not null)
            {
                throw new InvoiceJsonException($"This file is not a MoretusPDF Studio invoice: line {index + 1} is out of range. {error}");
            }
        }

        if (invoice.Logo is { } logo)
        {
            logo.FileName ??= string.Empty;
            logo.ContentType ??= string.Empty;
            logo.Data ??= [];
        }

        return invoice;
    }

    private static Party Normalize(Party? party)
    {
        party ??= new Party();
        party.Name ??= string.Empty;
        party.AddressLines ??= string.Empty;
        party.VatNumber ??= string.Empty;
        party.Email ??= string.Empty;
        party.Iban ??= string.Empty;
        party.Bic ??= string.Empty;
        party.CountryCode ??= string.Empty;
        return party;
    }

    /// <summary>U+FEFF, which some editors write at the start of a UTF-8 file.</summary>
    private const char ByteOrderMark = (char)0xFEFF;
}

/// <summary>An imported file that is not an invoice. The message is meant for the end user.</summary>
public sealed class InvoiceJsonException : Exception
{
    public InvoiceJsonException()
    {
    }

    public InvoiceJsonException(string message)
        : base(message)
    {
    }

    public InvoiceJsonException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
