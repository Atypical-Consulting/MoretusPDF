using System.Formats.Asn1;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace MoretusPDF.Pdf;

/// <summary>The public-key algorithm of a signing key, which selects the CMS signature algorithm.</summary>
internal enum SignatureKind
{
    /// <summary>RSA PKCS#1 v1.5 with SHA-256 (<c>sha256WithRSAEncryption</c>).</summary>
    Rsa = 0,

    /// <summary>ECDSA on NIST P-256 with SHA-256 (<c>ecdsa-with-SHA256</c>).</summary>
    Ecdsa = 1,
}

/// <summary>
/// Builds a detached CMS <c>SignedData</c> (RFC 5652) with the PAdES B-B signed attributes
/// (ETSI EN 319 122-1): <c>content-type</c>, <c>message-digest</c> and <c>signing-certificate-v2</c>,
/// and no <c>signing-time</c>. Everything is written with <see cref="AsnWriter"/> in DER, so the
/// only variable part of the output is the signature value the <c>sign</c> delegate returns.
/// </summary>
[UnsupportedOSPlatform("browser")]
internal static class CmsSignedData
{
    private const string IdData = "1.2.840.113549.1.7.1";
    private const string IdSignedData = "1.2.840.113549.1.7.2";
    private const string IdSha256 = "2.16.840.1.101.3.4.2.1";
    private const string IdContentType = "1.2.840.113549.1.9.3";
    private const string IdMessageDigest = "1.2.840.113549.1.9.4";
    private const string IdSigningCertificateV2 = "1.2.840.113549.1.9.16.2.47";
    private const string IdSha256WithRsa = "1.2.840.113549.1.1.11";
    private const string IdEcdsaWithSha256 = "1.2.840.10045.4.3.2";

    /// <summary>
    /// Returns the DER <c>ContentInfo</c> of a detached <c>SignedData</c> over content whose SHA-256
    /// is <paramref name="digest"/>. <paramref name="sign"/> receives the DER <c>SET OF</c> encoding
    /// of the signed attributes (tag 0x31, as RFC 5652 §5.4 requires) and returns the signature value.
    /// </summary>
    public static byte[] Build(
        ReadOnlySpan<byte> digest,
        X509Certificate2 signer,
        IReadOnlyList<X509Certificate2> extra,
        Func<ReadOnlySpan<byte>, byte[]> sign,
        SignatureKind kind)
    {
        ArgumentNullException.ThrowIfNull(signer);
        ArgumentNullException.ThrowIfNull(extra);
        ArgumentNullException.ThrowIfNull(sign);
        if (digest.Length != SHA256.HashSizeInBytes)
        {
            throw new ArgumentException("The digest must be a SHA-256 hash (32 bytes).", nameof(digest));
        }

        byte[] signedAttributes = SignedAttributes(digest, signer);
        byte[] signature = sign(signedAttributes);

        AsnWriter writer = new(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteObjectIdentifier(IdSignedData);
            using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true)))
            using (writer.PushSequence())
            {
                writer.WriteInteger(1);
                using (writer.PushSetOf())
                {
                    WriteSha256(writer);
                }

                using (writer.PushSequence())
                {
                    writer.WriteObjectIdentifier(IdData);
                }

                using (writer.PushSetOf(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true)))
                {
                    writer.WriteEncodedValue(signer.RawData);
                    foreach (X509Certificate2 certificate in extra)
                    {
                        writer.WriteEncodedValue(certificate.RawData);
                    }
                }

                using (writer.PushSetOf())
                using (writer.PushSequence())
                {
                    writer.WriteInteger(1);
                    using (writer.PushSequence())
                    {
                        writer.WriteEncodedValue(signer.IssuerName.RawData);
                        writer.WriteEncodedValue(SerialNumber(signer));
                    }

                    WriteSha256(writer);

                    // The same bytes that were signed, with the SET tag replaced by [0] IMPLICIT.
                    byte[] implicitAttributes = (byte[])signedAttributes.Clone();
                    implicitAttributes[0] = 0xA0;
                    writer.WriteEncodedValue(implicitAttributes);

                    using (writer.PushSequence())
                    {
                        if (kind == SignatureKind.Rsa)
                        {
                            writer.WriteObjectIdentifier(IdSha256WithRsa);
                            writer.WriteNull();
                        }
                        else
                        {
                            writer.WriteObjectIdentifier(IdEcdsaWithSha256);
                        }
                    }

                    writer.WriteOctetString(signature);
                }
            }
        }

        return writer.Encode();
    }

    private static byte[] SignedAttributes(ReadOnlySpan<byte> digest, X509Certificate2 signer)
    {
        AsnWriter writer = new(AsnEncodingRules.DER);
        using (writer.PushSetOf())
        {
            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier(IdContentType);
                using (writer.PushSetOf())
                {
                    writer.WriteObjectIdentifier(IdData);
                }
            }

            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier(IdMessageDigest);
                using (writer.PushSetOf())
                {
                    writer.WriteOctetString(digest);
                }
            }

            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier(IdSigningCertificateV2);
                using (writer.PushSetOf())
                using (writer.PushSequence())
                using (writer.PushSequence())
                using (writer.PushSequence())
                {
                    // ESSCertIDv2: hashAlgorithm is omitted because SHA-256 is its DER default.
                    writer.WriteOctetString(SHA256.HashData(signer.RawData));
                    using (writer.PushSequence())
                    {
                        using (writer.PushSequence())
                        using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 4, isConstructed: true)))
                        {
                            writer.WriteEncodedValue(signer.IssuerName.RawData);
                        }

                        writer.WriteEncodedValue(SerialNumber(signer));
                    }
                }
            }
        }

        return writer.Encode();
    }

    private static void WriteSha256(AsnWriter writer)
    {
        using (writer.PushSequence())
        {
            writer.WriteObjectIdentifier(IdSha256);
        }
    }

    /// <summary>
    /// The certificate's serialNumber INTEGER exactly as its TBSCertificate encodes it. Copying the
    /// TLV, rather than re-encoding the serial bytes with <c>AsnWriter.WriteInteger</c>, keeps a legacy
    /// serial with a non-minimal leading byte (which <c>WriteInteger</c> refuses) and makes
    /// issuerSerial match the certificate byte for byte.
    /// </summary>
    private static byte[] SerialNumber(X509Certificate2 certificate)
    {
        AsnReader tbs = new AsnReader(certificate.RawData, AsnEncodingRules.BER).ReadSequence().ReadSequence();
        if (tbs.PeekTag().HasSameClassAndValue(new Asn1Tag(TagClass.ContextSpecific, 0)))
        {
            _ = tbs.ReadEncodedValue();
        }

        return tbs.ReadEncodedValue().ToArray();
    }
}

/// <summary>
/// The private key of a signing certificate, checked against what PAdES B-B signing supports here:
/// RSA of at least 2048 bits (PKCS#1 v1.5) or ECDSA on NIST P-256, both with SHA-256.
/// </summary>
[UnsupportedOSPlatform("browser")]
internal sealed class SigningKey : IDisposable
{
    private const string NistP256 = "1.2.840.10045.3.1.7";

    private readonly RSA? rsa;
    private readonly ECDsa? ecdsa;

    private SigningKey(RSA? rsa, ECDsa? ecdsa)
    {
        this.rsa = rsa;
        this.ecdsa = ecdsa;
    }

    /// <summary>The CMS signature algorithm this key produces.</summary>
    public SignatureKind Kind => rsa is null ? SignatureKind.Ecdsa : SignatureKind.Rsa;

    /// <summary>The largest signature value, in bytes, this key can produce.</summary>
    public int MaxSignatureSize => rsa is null ? 72 : (rsa.KeySize + 7) / 8;

    /// <summary>Opens the private key of <paramref name="certificate"/>, or throws when it is missing or unsupported.</summary>
    public static SigningKey From(X509Certificate2 certificate, string paramName)
    {
        ArgumentNullException.ThrowIfNull(certificate, paramName);
        if (!certificate.HasPrivateKey)
        {
            throw new ArgumentException($"The certificate '{certificate.Subject}' has no private key; signing needs one.", paramName);
        }

        RSA? rsa = certificate.GetRSAPrivateKey();
        if (rsa is not null)
        {
            if (rsa.KeySize < 2048)
            {
                int size = rsa.KeySize;
                rsa.Dispose();
                throw new NotSupportedException($"An RSA key of {size} bits is not supported; use RSA of at least 2048 bits or ECDSA P-256.");
            }

            return new SigningKey(rsa, null);
        }

        ECDsa? ecdsa = certificate.GetECDsaPrivateKey();
        if (ecdsa is not null)
        {
            ECCurve curve = ecdsa.ExportParameters(includePrivateParameters: false).Curve;
            if (curve.Oid?.Value != NistP256 && curve.Oid?.FriendlyName is not ("nistP256" or "ECDSA_P256"))
            {
                string name = curve.Oid?.FriendlyName ?? curve.Oid?.Value ?? $"{ecdsa.KeySize}-bit curve";
                ecdsa.Dispose();
                throw new NotSupportedException($"An ECDSA key on {name} is not supported; use ECDSA on NIST P-256 or RSA of at least 2048 bits.");
            }

            return new SigningKey(null, ecdsa);
        }

        string algorithm = certificate.PublicKey.Oid.FriendlyName ?? certificate.PublicKey.Oid.Value ?? "unknown";
        throw new NotSupportedException($"A {algorithm} key is not supported; use RSA of at least 2048 bits or ECDSA P-256.");
    }

    /// <summary>Signs <paramref name="data"/> with SHA-256: PKCS#1 v1.5 for RSA, a DER (RFC 3279) value for ECDSA.</summary>
    public byte[] Sign(ReadOnlySpan<byte> data) => rsa is not null
        ? rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
        : ecdsa!.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

    /// <inheritdoc/>
    public void Dispose()
    {
        rsa?.Dispose();
        ecdsa?.Dispose();
    }
}
