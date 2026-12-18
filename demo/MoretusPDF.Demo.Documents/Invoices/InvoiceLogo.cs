using System.Text;
using System.Text.Json.Serialization;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Invoices;

/// <summary>
/// A logo file uploaded for an invoice. SVG (content type image/svg+xml, or data starting with '&lt;') is drawn as
/// vectors; PNG and JPEG are embedded as images. Call <see cref="TryValidate"/> at upload time to reject a file
/// MoretusPDF cannot draw before it reaches the document.
/// </summary>
public sealed class InvoiceLogo
{
    public string FileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public byte[] Data { get; set; } = [];

    /// <summary>True when the logo is SVG markup rather than a PNG or JPEG image.</summary>
    [JsonIgnore]
    public bool IsSvg =>
        string.Equals(ContentType, "image/svg+xml", StringComparison.OrdinalIgnoreCase) || StartsWithMarkup(Data);

    /// <summary>True when the logo can be drawn; otherwise false and <paramref name="error"/> is a message for the user.</summary>
    public bool TryValidate(out string? error)
    {
        try
        {
            Validate();
            error = null;
            return true;
        }
        catch (InvoiceLogoException exception)
        {
            error = exception.Message;
            return false;
        }
    }

    /// <summary>Parses the logo once; throws <see cref="InvoiceLogoException"/> with a friendly message when it cannot be drawn.</summary>
    public void Validate() => _ = Load();

    /// <summary>The parsed logo: an <see cref="SvgImage"/> or an <see cref="Image"/>.</summary>
    internal object Load()
    {
        string name = string.IsNullOrWhiteSpace(FileName) ? "The logo" : $"The logo \"{FileName}\"";
        if (Data is not { Length: > 0 })
        {
            throw new InvoiceLogoException($"{name} is empty.");
        }

        if (IsSvg)
        {
            try
            {
                return SvgImage.FromText(SvgText());
            }
            catch (NotSupportedException exception)
            {
                throw new InvoiceLogoException($"{name} uses an SVG feature MoretusPDF does not draw yet: {exception.Message}", exception);
            }
            catch (Exception exception) when (exception is InvalidDataException or ArgumentException or FormatException)
            {
                throw new InvoiceLogoException($"{name} is not a valid SVG file: {exception.Message}", exception);
            }
        }

        try
        {
            return Image.FromBinaryData(Data);
        }
        catch (NotSupportedException exception)
        {
            throw new InvoiceLogoException($"{name} is not supported: use an SVG, PNG or JPEG file. {exception.Message}", exception);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw new InvoiceLogoException($"{name} could not be read as a PNG or JPEG image: {exception.Message}", exception);
        }
    }

    private string SvgText() => Encoding.UTF8.GetString(Data).TrimStart('﻿', ' ', '\t', '\r', '\n');

    private static bool StartsWithMarkup(byte[]? data)
    {
        if (data is null)
        {
            return false;
        }

        ReadOnlySpan<byte> span = data;
        if (span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            span = span[3..];
        }

        span = span.TrimStart(" \t\r\n"u8);
        return !span.IsEmpty && span[0] == (byte)'<';
    }
}

/// <summary>A logo that cannot be drawn. The message is meant for the end user.</summary>
public sealed class InvoiceLogoException : Exception
{
    public InvoiceLogoException()
    {
    }

    public InvoiceLogoException(string message)
        : base(message)
    {
    }

    public InvoiceLogoException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
