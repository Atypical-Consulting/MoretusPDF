using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using MoretusPDF.Drawing;
using MoretusPDF.Pdf;

namespace MoretusPDF.Operations;

/// <summary>
/// Signs PDF files with a PAdES B-B signature (ETSI EN 319 142-1): <c>/Filter /Adobe.PPKLite</c>,
/// <c>/SubFilter /ETSI.CAdES.detached</c>, a <c>/ByteRange</c> that covers the whole file except the
/// <c>/Contents</c> hexadecimal string, and a detached CMS <c>SignedData</c> whose signed attributes are
/// <c>content-type</c>, <c>message-digest</c> and <c>signing-certificate-v2</c> (no <c>signing-time</c>:
/// the claimed time is the signature dictionary's <c>/M</c>). The signature is appended as an incremental
/// update, so every original byte, and every earlier signature, is kept unchanged.
/// </summary>
/// <remarks>
/// <para>
/// Determinism: the same input, certificate, key, options and <see cref="SignatureOptions.TimeProvider"/>
/// give byte-identical output with an RSA key (PKCS#1 v1.5 signatures are deterministic). With an ECDSA
/// key, .NET draws a random nonce for each signature, so two signings differ only inside <c>/Contents</c>:
/// <c>/Contents</c> has a fixed reserved size, so the file length, the <c>/ByteRange</c> and every other
/// byte are identical. The library never reads the clock.
/// </para>
/// <para>
/// Signing is not available in the browser (WebAssembly): .NET does not support <c>RSA</c>, <c>ECDsa</c>
/// or <c>X509Certificate2</c> private keys there. Sign on a server or a desktop.
/// </para>
/// </remarks>
public static class PdfSigner
{
    /// <summary>
    /// Signs <paramref name="pdf"/> and returns the original file followed by an incremental update that
    /// holds the signature. With <see cref="SignatureOptions.FieldName"/>, the signature goes into that
    /// empty signature field (for example one made by <c>SignatureField(name)</c>) and its widget gets a
    /// visible appearance: "Digitally signed by" the certificate's common name, the date of <c>/M</c>, and
    /// the reason and location when given, drawn with an embedded registered font (so a PDF/A-2b file stays
    /// valid). Without it, a new field (<c>Signature1</c>, or the first unused <c>SignatureN</c>) gets an
    /// invisible widget on page 1. The form's <c>/SigFlags</c> becomes 3.
    /// </summary>
    /// <param name="pdf">The PDF file to sign.</param>
    /// <param name="options">The certificate with its private key, the clock and the signature details.</param>
    /// <returns>The signed file. RSA output is deterministic; ECDSA output differs only inside <c>/Contents</c> (see <see cref="PdfSigner"/>).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pdf"/> or <paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <see cref="SignatureOptions.Certificate"/> or <see cref="SignatureOptions.TimeProvider"/> is null, or the
    /// certificate has no private key; <see cref="SignatureOptions.AdditionalCertificates"/> is null or holds a
    /// null; <see cref="SignatureOptions.FontFamily"/> is not a registered family;
    /// <see cref="SignatureOptions.FieldName"/> names no field, names a field that is not a signature field, or
    /// names a signature field that is already signed.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// The key is not RSA of at least 2048 bits or ECDSA on NIST P-256; the file is encrypted (signing an
    /// encrypted PDF is not supported); or the file is certified with no changes allowed
    /// (<c>/Perms /DocMDP</c> with <c>/P 1</c>).
    /// </exception>
    /// <exception cref="InvalidDataException">PdfPig cannot open the file in strict mode (repair it first, for example through <see cref="PdfMerger.Merge(byte[], IEnumerable{MergeGroup})"/>), or it has no page for an invisible signature.</exception>
    /// <exception cref="Drawing.Exceptions.DocumentDrawingException">A visible signature cannot be drawn: no font is registered, or its text has a character that no registered font has.</exception>
    [UnsupportedOSPlatform("browser")]
    public static byte[] Sign(byte[] pdf, SignatureOptions options)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Certificate is null)
        {
            throw new ArgumentException("SignatureOptions.Certificate is null: signing needs a certificate with its private key.", nameof(options));
        }

        if (options.TimeProvider is null)
        {
            throw new ArgumentException("SignatureOptions.TimeProvider is null: the signing time (/M) comes from it, never from the system clock.", nameof(options));
        }

        if (options.AdditionalCertificates is null || options.AdditionalCertificates.Any(certificate => certificate is null))
        {
            throw new ArgumentException("SignatureOptions.AdditionalCertificates is null or holds a null certificate.", nameof(options));
        }

        if (options.FontFamily is string family && !FontManager.IsRegistered(family))
        {
            throw new ArgumentException($"The font family '{family}' is not registered. Register it with FontManager.RegisterFont first.", nameof(options));
        }

        using SigningKey key = SigningKey.From(options.Certificate, nameof(options));
        PdfUpdate update;
        try
        {
            update = new PdfUpdate(pdf);
        }
        catch (NotSupportedException exception)
        {
            throw new NotSupportedException("The document is encrypted: signing an encrypted PDF is not supported. Sign it before encrypting it, or decrypt it first.", exception);
        }

        using (update)
        {
            return new DocumentSigner(update, options, key).Sign();
        }
    }
}

/// <summary>Options of <see cref="PdfSigner.Sign"/>.</summary>
/// <remarks>
/// The same input, certificate, key, options and <see cref="TimeProvider"/> give byte-identical output with
/// an RSA key; with an ECDSA key only the bytes inside <c>/Contents</c> differ, because .NET draws a random
/// nonce for each ECDSA signature (the reserved size of <c>/Contents</c> is fixed, so the length, the
/// <c>/ByteRange</c> and every other byte stay the same). Signing is not available in the browser.
/// </remarks>
public sealed class SignatureOptions
{
    /// <summary>
    /// The signing certificate, with its private key: RSA of at least 2048 bits (PKCS#1 v1.5) or ECDSA on
    /// NIST P-256, both used with SHA-256. It is embedded in the signature, and its common name is the
    /// signature's <c>/Name</c>.
    /// </summary>
    public required X509Certificate2 Certificate { get; init; }

    /// <summary>
    /// The clock of the signing time: <c>/M</c> is <see cref="System.TimeProvider.GetUtcNow"/> (the library
    /// never reads the system clock). Pass <see cref="System.TimeProvider.System"/> for the current time, or a
    /// fixed provider for reproducible output.
    /// </summary>
    public required TimeProvider TimeProvider { get; init; }

    /// <summary>
    /// The fully qualified name of an empty signature field to sign into, whose widget then shows the
    /// signature; null for a new field with an invisible widget on page 1.
    /// </summary>
    public string? FieldName { get; init; }

    /// <summary>The reason for signing (<c>/Reason</c>), also shown by a visible signature; null for none.</summary>
    public string? Reason { get; init; }

    /// <summary>Where the document was signed (<c>/Location</c>), also shown by a visible signature; null for none.</summary>
    public string? Location { get; init; }

    /// <summary>How to reach the signer (<c>/ContactInfo</c>); null for none.</summary>
    public string? ContactInfo { get; init; }

    /// <summary>
    /// More certificates to embed in the signature, such as the intermediate certificates of the signer's
    /// chain, in this order after the signing certificate. Empty by default.
    /// </summary>
    public IReadOnlyList<X509Certificate2> AdditionalCertificates { get; init; } = [];

    /// <summary>
    /// A registered font family to draw a visible signature with; it is embedded in the update. When null,
    /// the default family (the first registered one) is used.
    /// </summary>
    public string? FontFamily { get; init; }
}
