using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Demo.Documents.Tools;
using MoretusPDF.Operations;

namespace MoretusPDF.Demo.Tests.Tools;

/// <summary>
/// The /sign tool's reader: files signed here with <see cref="PdfSigner"/> (RSA and ECDSA, self-signed certificates
/// made in memory), then tampered with, updated after signing, unsigned or garbled. The Web Crypto input is checked
/// with .NET's own RSA and ECDsa, which verify exactly what the browser would.
/// </summary>
public sealed class SignatureInspectorTests
{
    [Fact]
    public void A_visible_RSA_signature_is_read_in_full_and_its_digest_and_value_verify()
    {
        X509Certificate2 certificate = SigningFixtures.RsaCertificate.Value;
        byte[] signed = SigningFixtures.Sign(SigningFixtures.Unsigned(), certificate, SignSample.FieldName);
        PdfValidation.Validate(signed, "sign-rsa-visible");

        SignatureInspection inspection = SignatureInspector.Inspect(signed);

        Assert.Equal(SignatureProblem.None, inspection.Problem);
        PdfSignature signature = Assert.Single(inspection.Signatures);
        Assert.Equal(SignatureFault.None, signature.Fault);
        Assert.Equal("approval", signature.FieldName);
        Assert.Equal("Adobe.PPKLite", signature.Filter);
        Assert.Equal("ETSI.CAdES.detached", signature.SubFilter);
        Assert.Equal("Inspector RSA signer", signature.Name);
        Assert.Equal(SignSample.Reason, signature.Reason);
        Assert.Equal(SignSample.Location, signature.Location);
        Assert.Equal(SignSample.SigningTime, signature.SigningTime);
        Assert.Equal(0, signature.ByteRange[0]);
        Assert.Equal(signed.LongLength, signature.ByteRange[2] + signature.ByteRange[3]);
        Assert.True(signature.CoversWholeFile);
        Assert.Equal(0, signature.BytesAfter);
        Assert.Equal(SignatureCheck.Valid, signature.Digest);
        Assert.Equal(SignatureCheck.Valid, signature.CertificateHash);
        Assert.Equal("SHA-256", signature.DigestAlgorithm);
        Assert.Equal("RSA PKCS #1 v1.5 with SHA-256", signature.SignatureAlgorithm);
        Assert.Equal(["content-type", "message-digest", "signing-certificate-v2"], signature.SignedAttributes);
        Assert.Equal(1, signature.CertificateCount);

        SignerCertificate signer = Assert.IsType<SignerCertificate>(signature.Signer);
        Assert.Equal(certificate.Subject, signer.Subject);
        Assert.Equal("CN=Inspector RSA signer, O=MoretusPDF demo tests, C=BE", signer.Subject);
        Assert.Equal(certificate.Issuer, signer.Issuer);
        Assert.Equal("Inspector RSA signer", signer.CommonName);
        Assert.True(signer.IsSelfIssued);
        Assert.Equal(certificate.SerialNumber, signer.SerialNumber);
        Assert.Equal(certificate.NotBefore.ToUniversalTime(), signer.NotBefore.UtcDateTime);
        Assert.Equal(certificate.NotAfter.ToUniversalTime(), signer.NotAfter.UtcDateTime);
        Assert.Equal("RSA 2048", signer.KeyAlgorithm);
        Assert.Equal(certificate.RawData, signer.Der);

        WebCryptoInput input = Assert.IsType<WebCryptoInput>(signature.WebCrypto);
        Assert.Equal("RSASSA-PKCS1-v1_5", input.Algorithm);
        Assert.Equal("SHA-256", input.Hash);
        Assert.Null(input.NamedCurve);
        Assert.Equal(certificate.PublicKey.ExportSubjectPublicKeyInfo(), input.PublicKey);
        Assert.Equal(0x31, input.SignedData[0]);
        using RSA key = RSA.Create();
        key.ImportSubjectPublicKeyInfo(input.PublicKey, out _);
        Assert.True(key.VerifyData(input.SignedData, input.Signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    [Fact]
    public void An_invisible_ECDSA_signature_gives_Web_Crypto_a_64_byte_P1363_value_that_verifies()
    {
        X509Certificate2 certificate = SigningFixtures.EcdsaCertificate.Value;
        byte[] signed = SigningFixtures.Sign(SigningFixtures.Unsigned(), certificate, field: null);
        PdfValidation.Validate(signed, "sign-ecdsa-invisible");

        PdfSignature signature = Assert.Single(SignatureInspector.Inspect(signed).Signatures);

        Assert.Equal("Signature1", signature.FieldName);
        Assert.Null(signature.Reason);
        Assert.True(signature.CoversWholeFile);
        Assert.Equal(SignatureCheck.Valid, signature.Digest);
        Assert.Equal(SignatureCheck.Valid, signature.CertificateHash);
        Assert.Equal("ECDSA with SHA-256", signature.SignatureAlgorithm);
        Assert.Equal("ECDSA P-256", signature.Signer?.KeyAlgorithm);
        Assert.Equal("CN=Inspector ECDSA signer, O=MoretusPDF demo tests", signature.Signer?.Subject);

        WebCryptoInput input = Assert.IsType<WebCryptoInput>(signature.WebCrypto);
        Assert.Equal("ECDSA", input.Algorithm);
        Assert.Equal("P-256", input.NamedCurve);
        Assert.Equal(64, input.Signature.Length);
        using ECDsa key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(input.PublicKey, out _);
        Assert.True(key.VerifyData(input.SignedData, input.Signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    }

    [Fact]
    public void ToP1363_pads_r_and_s_to_the_field_size_and_refuses_what_is_not_a_DER_pair()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] data = "data"u8.ToArray();
        for (int i = 0; i < 20; i++)
        {
            // Some signatures have an r or s shorter than 32 bytes, others a leading 0x00: every one must convert.
            byte[] der = key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
            byte[]? p1363 = SignatureInspector.ToP1363(der, 32);

            Assert.NotNull(p1363);
            Assert.Equal(64, p1363.Length);
            Assert.True(key.VerifyData(data, p1363, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        }

        Assert.Equal([0, 0, 0, 1, 0, 0, 0, 2], SignatureInspector.ToP1363([0x30, 0x06, 0x02, 0x01, 0x01, 0x02, 0x01, 0x02], 4));
        Assert.Null(SignatureInspector.ToP1363([0x30, 0x07, 0x02, 0x02, 0x01, 0x01, 0x02, 0x01, 0x02], 1)); // r needs two bytes
        Assert.Null(SignatureInspector.ToP1363([0x04, 0x02, 0x01, 0x02], 32));
        Assert.Null(SignatureInspector.ToP1363([0x30, 0x03, 0x02, 0x01], 32));
    }

    [Fact]
    public void One_changed_byte_inside_the_signed_range_fails_the_digest()
    {
        byte[] signed = SigningFixtures.Sign(SigningFixtures.Unsigned(), SigningFixtures.RsaCertificate.Value, SignSample.FieldName);
        byte[] tampered = (byte[])signed.Clone();
        // A byte of the first stream's data: the file still opens, but it is no longer what was signed.
        int stream = Encoding.Latin1.GetString(signed).IndexOf("stream\n", StringComparison.Ordinal);
        Assert.True(stream > 0);
        tampered[stream + 20] ^= 0x01;

        PdfSignature signature = Assert.Single(SignatureInspector.Inspect(tampered).Signatures);

        Assert.Equal(SignatureFault.None, signature.Fault);
        Assert.Equal(SignatureCheck.Invalid, signature.Digest);
        // The signed attributes themselves are intact: their signature still verifies, over a digest that no longer matches.
        Assert.Equal(SignatureCheck.Valid, signature.CertificateHash);
        Assert.True(signature.CoversWholeFile);
    }

    [Fact]
    public void A_change_appended_after_signing_is_outside_the_range_and_leaves_the_digest_valid()
    {
        byte[] first = SigningFixtures.Sign(SigningFixtures.Unsigned(), SigningFixtures.RsaCertificate.Value, SignSample.FieldName);
        byte[] second = SigningFixtures.Sign(first, SigningFixtures.EcdsaCertificate.Value, field: null);
        PdfValidation.Validate(second, "sign-two-signatures");

        SignatureInspection inspection = SignatureInspector.Inspect(second);

        Assert.Equal(["approval", "Signature1"], inspection.Signatures.Select(signature => signature.FieldName));
        PdfSignature earlier = inspection.Signatures[0];
        Assert.False(earlier.CoversWholeFile);
        Assert.Equal(second.LongLength - first.LongLength, earlier.BytesAfter);
        Assert.Equal(SignatureCheck.Valid, earlier.Digest);
        PdfSignature later = inspection.Signatures[1];
        Assert.True(later.CoversWholeFile);
        Assert.Equal(SignatureCheck.Valid, later.Digest);
    }

    [Fact]
    public void An_unsigned_file_and_an_empty_signature_field_have_no_signatures()
    {
        Assert.Equal(SignatureProblem.NoSignatures, SignatureInspector.Inspect(SigningFixtures.Unsigned()).Problem);
        Assert.Equal(SignatureProblem.NoSignatures, SignatureInspector.Inspect(FormSample.Create()).Problem);
        Assert.Empty(SignatureInspector.Inspect(SigningFixtures.Unsigned()).Signatures);
    }

    [Fact]
    public void Garbled_input_is_reported_and_never_throws()
    {
        SignatureInspection notPdf = SignatureInspector.Inspect("not a PDF at all"u8.ToArray());
        Assert.Equal(SignatureProblem.Unreadable, notPdf.Problem);
        Assert.False(string.IsNullOrWhiteSpace(notPdf.Message));
        Assert.Equal(SignatureProblem.Unreadable, SignatureInspector.Inspect([]).Problem);

        // The CMS replaced by zeros: the signature is listed, with a fault instead of the checks.
        byte[] signed = SigningFixtures.Sign(SigningFixtures.Unsigned(), SigningFixtures.RsaCertificate.Value, SignSample.FieldName);
        int contents = Encoding.Latin1.GetString(signed).IndexOf("/Contents <", StringComparison.Ordinal) + "/Contents <".Length;
        byte[] zeroed = (byte[])signed.Clone();
        zeroed.AsSpan(contents, 64).Fill((byte)'0');
        PdfSignature broken = Assert.Single(SignatureInspector.Inspect(zeroed).Signatures);
        Assert.Equal(SignatureFault.Cms, broken.Fault);
        Assert.Equal(SignatureCheck.NotChecked, broken.Digest);
        Assert.Null(broken.WebCrypto);

        // Cut in the middle of the CMS: the /ByteRange now points past the end of the file.
        byte[] truncated = signed[..(contents + 100)];
        SignatureInspection cut = SignatureInspector.Inspect(truncated);
        Assert.True(cut.Problem == SignatureProblem.Unreadable || cut.Signatures.All(signature => signature.Fault != SignatureFault.None));
    }

    [Theory]
    [InlineData("D:20261215100000Z", "2026-12-15T10:00:00+00:00")]
    [InlineData("D:20261215110000+01'00'", "2026-12-15T11:00:00+01:00")]
    [InlineData("D:20261215053000-04'30", "2026-12-15T05:30:00-04:30")]
    [InlineData("D:2026", "2026-01-01T00:00:00+00:00")]
    [InlineData("20261215", "2026-12-15T00:00:00+00:00")]
    public void PDF_dates_are_parsed_with_their_offset(string text, string expected)
    {
        Assert.Equal(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), SignatureInspector.ParsePdfDate(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("yesterday")]
    [InlineData("D:20261345")]
    public void Text_that_is_no_PDF_date_gives_null(string? text)
    {
        Assert.Null(SignatureInspector.ParsePdfDate(text));
    }
}

/// <summary>Self-signed certificates made in memory and files signed with them, for the /sign tests.</summary>
internal static class SigningFixtures
{
    public static readonly Lazy<X509Certificate2> RsaCertificate = new(() =>
    {
        using RSA key = RSA.Create(2048);
        CertificateRequest request = new("CN=Inspector RSA signer, O=MoretusPDF demo tests, C=BE", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(SignSample.SigningTime.AddDays(-30), SignSample.SigningTime.AddYears(5));
    });

    public static readonly Lazy<X509Certificate2> EcdsaCertificate = new(() =>
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        CertificateRequest request = new("CN=Inspector ECDSA signer, O=MoretusPDF demo tests", key, HashAlgorithmName.SHA256);
        return request.CreateSelfSigned(SignSample.SigningTime.AddDays(-30), SignSample.SigningTime.AddYears(5));
    });

    /// <summary>The sign page's sample document, unsigned.</summary>
    public static byte[] Unsigned() => SignSample.CreateUnsigned(new FixedClock(SignSample.SigningTime));

    /// <summary>
    /// Signs <paramref name="pdf"/> at <see cref="SignSample.SigningTime"/>: visibly into <paramref name="field"/> with
    /// the sample's reason and location, or invisibly into a new field when it is null.
    /// </summary>
    public static byte[] Sign(byte[] pdf, X509Certificate2 certificate, string? field) => PdfSigner.Sign(pdf, new SignatureOptions
    {
        Certificate = certificate,
        TimeProvider = new FixedClock(SignSample.SigningTime),
        FieldName = field,
        Reason = field is null ? null : SignSample.Reason,
        Location = field is null ? null : SignSample.Location,
        FontFamily = field is null ? null : DemoFonts.Roboto,
    });

    public sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
