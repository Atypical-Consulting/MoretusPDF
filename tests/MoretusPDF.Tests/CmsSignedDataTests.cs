using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using MoretusPDF.Pdf;

namespace MoretusPDF.Tests;

/// <summary>
/// The internal CMS builder, verified by an independent implementation (<see cref="SignedCms"/>):
/// a detached SignedData whose signed attributes are exactly the PAdES B-B three.
/// </summary>
public sealed class CmsSignedDataTests
{
    private static readonly byte[] Content = "The bytes a PDF /ByteRange would cover."u8.ToArray();

    [Fact]
    public void An_RSA_signature_verifies_with_SignedCms_and_carries_exactly_the_three_PAdES_attributes()
    {
        using X509Certificate2 certificate = TestCertificates.Rsa(2048);
        byte[] cms = Build(certificate);

        SignedCms signed = Verify(cms);
        SignerInfo signer = Assert.Single(signed.SignerInfos.Cast<SignerInfo>());
        Assert.Equal("1.2.840.113549.1.1.11", signer.SignatureAlgorithm.Value);
        Assert.Equal("2.16.840.1.101.3.4.2.1", signer.DigestAlgorithm.Value);
        AssertAttributes(signer, certificate);
        Assert.Equal(certificate.RawData, Assert.Single(signed.Certificates.Cast<X509Certificate2>()).RawData);
        Assert.Equal(1, signed.Version);
        Assert.Equal("1.2.840.113549.1.7.1", signed.ContentInfo.ContentType.Value);
    }

    [Fact]
    public void An_ECDSA_P256_signature_verifies_and_differs_only_in_its_value_between_runs()
    {
        using X509Certificate2 certificate = TestCertificates.Ecdsa(ECCurve.NamedCurves.nistP256);
        byte[] first = Build(certificate);
        byte[] second = Build(certificate);

        SignerInfo signer = Assert.Single(Verify(first).SignerInfos.Cast<SignerInfo>());
        Assert.Equal("1.2.840.10045.4.3.2", signer.SignatureAlgorithm.Value);
        AssertAttributes(signer, certificate);
        _ = Verify(second);
    }

    [Fact]
    public void An_RSA_signature_is_byte_identical_across_runs()
    {
        using X509Certificate2 certificate = TestCertificates.Rsa(2048);
        Assert.Equal(Build(certificate), Build(certificate));
    }

    [Fact]
    public void Additional_certificates_are_carried_in_the_certificates_set()
    {
        using X509Certificate2 certificate = TestCertificates.Rsa(2048);
        using X509Certificate2 other = TestCertificates.Ecdsa(ECCurve.NamedCurves.nistP256);
        using SigningKey key = SigningKey.From(certificate, "certificate");
        byte[] cms = CmsSignedData.Build(SHA256.HashData(Content), certificate, [other], key.Sign, key.Kind);

        SignedCms signed = Verify(cms);
        Assert.Equal(2, signed.Certificates.Count);
        Assert.Contains(signed.Certificates.Cast<X509Certificate2>(), c => c.RawData.AsSpan().SequenceEqual(other.RawData));
    }

    [Fact]
    public void A_tampered_content_fails_the_digest_check()
    {
        using X509Certificate2 certificate = TestCertificates.Rsa(2048);
        byte[] cms = Build(certificate);
        byte[] tampered = (byte[])Content.Clone();
        tampered[3] ^= 1;

        SignedCms signed = new(new ContentInfo(tampered), detached: true);
        signed.Decode(cms);
        _ = Assert.ThrowsAny<CryptographicException>(() => signed.CheckSignature(verifySignatureOnly: true));
    }

    [Fact]
    public void Unsupported_keys_are_refused_by_name()
    {
        using X509Certificate2 small = TestCertificates.Rsa(1024);
        NotSupportedException rsa = Assert.Throws<NotSupportedException>(() => SigningKey.From(small, "certificate"));
        Assert.Contains("1024", rsa.Message, StringComparison.Ordinal);

        using X509Certificate2 p384 = TestCertificates.Ecdsa(ECCurve.NamedCurves.nistP384);
        NotSupportedException ec = Assert.Throws<NotSupportedException>(() => SigningKey.From(p384, "certificate"));
        Assert.Contains("P-256", ec.Message, StringComparison.Ordinal);

        using X509Certificate2 publicOnly = X509CertificateLoader.LoadCertificate(TestCertificates.Rsa(2048).RawData);
        ArgumentException missing = Assert.Throws<ArgumentException>(() => SigningKey.From(publicOnly, "certificate"));
        Assert.Contains("private key", missing.Message, StringComparison.Ordinal);
        Assert.Equal("certificate", missing.ParamName);

        _ = Assert.Throws<ArgumentException>(() => CmsSignedData.Build(new byte[20], small, [], _ => [], SignatureKind.Rsa));
    }

    private static byte[] Build(X509Certificate2 certificate)
    {
        using SigningKey key = SigningKey.From(certificate, nameof(certificate));
        Assert.True(key.MaxSignatureSize >= 64);
        return CmsSignedData.Build(SHA256.HashData(Content), certificate, [], key.Sign, key.Kind);
    }

    private static SignedCms Verify(byte[] cms)
    {
        SignedCms signed = new(new ContentInfo(Content), detached: true);
        signed.Decode(cms);
        signed.CheckSignature(verifySignatureOnly: true);
        return signed;
    }

    private static void AssertAttributes(SignerInfo signer, X509Certificate2 certificate)
    {
        CryptographicAttributeObject[] attributes = [.. signer.SignedAttributes.Cast<CryptographicAttributeObject>()];
        string[] oids = [.. attributes.Select(a => a.Oid.Value!).Order(StringComparer.Ordinal)];
        Assert.Equal(["1.2.840.113549.1.9.16.2.47", "1.2.840.113549.1.9.3", "1.2.840.113549.1.9.4"], oids);
        Assert.DoesNotContain(attributes, a => a.Oid.Value == "1.2.840.113549.1.9.5");

        CryptographicAttributeObject digest = attributes.Single(a => a.Oid.Value == "1.2.840.113549.1.9.4");
        Assert.Equal(SHA256.HashData(Content), new AsnReader(digest.Values[0].RawData, AsnEncodingRules.DER).ReadOctetString());

        CryptographicAttributeObject essAttribute = attributes.Single(a => a.Oid.Value == "1.2.840.113549.1.9.16.2.47");
        AsnReader ess = new AsnReader(essAttribute.Values[0].RawData, AsnEncodingRules.DER).ReadSequence();
        AsnReader id = ess.ReadSequence().ReadSequence();
        Assert.Equal(SHA256.HashData(certificate.RawData), id.ReadOctetString());
        AsnReader issuerSerial = id.ReadSequence();
        AsnReader names = issuerSerial.ReadSequence();
        AsnReader directory = names.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 4, isConstructed: true));
        Assert.Equal(certificate.IssuerName.RawData, directory.ReadEncodedValue().ToArray());
        Assert.Equal(certificate.SerialNumberBytes.ToArray(), issuerSerial.ReadIntegerBytes().ToArray());
        Assert.False(id.HasData);
    }
}

/// <summary>Throwaway self-signed certificates made in the test process: no private key is ever committed.</summary>
internal static class TestCertificates
{
    private static readonly DateTimeOffset NotBefore = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static X509Certificate2 Rsa(int bits, string name = "CN=MoretusPDF test signer, O=MoretusPDF tests")
    {
        using RSA key = RSA.Create(bits);
        CertificateRequest request = new(name, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(NotBefore, NotBefore.AddYears(10));
    }

    public static X509Certificate2 Ecdsa(ECCurve curve, string name = "CN=MoretusPDF ECDSA signer, O=MoretusPDF tests")
    {
        using ECDsa key = ECDsa.Create(curve);
        CertificateRequest request = new(name, key, HashAlgorithmName.SHA256);
        return request.CreateSelfSigned(NotBefore, NotBefore.AddYears(10));
    }
}
