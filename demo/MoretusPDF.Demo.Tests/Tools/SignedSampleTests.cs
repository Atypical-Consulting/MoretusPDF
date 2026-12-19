using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using MoretusPDF.Demo.Documents.Tools;
using MoretusPDF.Demo.Tests.Site;

namespace MoretusPDF.Demo.Tests.Tools;

/// <summary>
/// The /sign page's sample, demo/MoretusPDF.Demo/wwwroot/samples/signed-sample.pdf: a real <c>PdfSigner</c> signature
/// made with a throwaway self-signed RSA-2048 certificate. Its key lives in memory for the time of one signature and is
/// never written anywhere. Set MORETUS_REGENERATE_SIGNED_SAMPLE=1 to make a new key and write a new sample; otherwise
/// the committed file is checked with <see cref="SignedCms"/> and with <see cref="SignatureInspector"/>.
/// </summary>
public sealed class SignedSampleTests
{
    private static string SamplePath => Path.Combine(SiteFiles.AppDirectory, "wwwroot", SignSample.Path);

    [Fact]
    public void The_sample_is_a_self_signed_signature_that_SignedCms_and_the_inspector_both_verify()
    {
        if (Environment.GetEnvironmentVariable("MORETUS_REGENERATE_SIGNED_SAMPLE") == "1")
        {
            Regenerate();
        }

        byte[] pdf = File.ReadAllBytes(SamplePath);
        PdfValidation.Validate(pdf, "signed-sample");

        SignatureInspection inspection = SignatureInspector.Inspect(pdf);
        PdfSignature signature = Assert.Single(inspection.Signatures);
        Assert.Equal(SignSample.FieldName, signature.FieldName);
        Assert.Equal("ETSI.CAdES.detached", signature.SubFilter);
        Assert.Equal(SignSample.Reason, signature.Reason);
        Assert.Equal(SignSample.Location, signature.Location);
        Assert.Equal(SignSample.SigningTime, signature.SigningTime);
        Assert.True(signature.CoversWholeFile);
        Assert.Equal(SignatureCheck.Valid, signature.Digest);
        Assert.Equal(SignatureCheck.Valid, signature.CertificateHash);
        SignerCertificate signer = Assert.IsType<SignerCertificate>(signature.Signer);
        Assert.Equal("MoretusPDF Studio demo, self-signed", signer.CommonName);
        Assert.Equal(SignSample.Subject, signer.Subject);
        Assert.True(signer.IsSelfIssued);
        Assert.Equal("RSA 2048", signer.KeyAlgorithm);

        // An independent CMS implementation over the same two ranges.
        long[] range = [.. signature.ByteRange];
        byte[] covered = [.. pdf.AsSpan((int)range[0], (int)range[1]), .. pdf.AsSpan((int)range[2], (int)range[3])];
        int hexStart = (int)(range[0] + range[1]) + 1; // after "<"
        byte[] contents = Convert.FromHexString(Encoding.ASCII.GetString(pdf, hexStart, (int)range[2] - 1 - hexStart));
        AsnDecoder.ReadEncodedValue(contents, AsnEncodingRules.DER, out _, out _, out int consumed);
        SignedCms cms = new(new ContentInfo(covered), detached: true);
        cms.Decode(contents.AsSpan(0, consumed));
        cms.CheckSignature(verifySignatureOnly: true);
        X509Certificate2 certificate = Assert.Single(cms.SignerInfos.Cast<SignerInfo>()).Certificate!;
        Assert.Equal(certificate.RawData, signer.Der);
        Assert.Equal(certificate.Subject, signer.Subject);

        // And the input the page hands to Web Crypto verifies with the certificate's own key.
        WebCryptoInput input = Assert.IsType<WebCryptoInput>(signature.WebCrypto);
        using RSA key = certificate.GetRSAPublicKey()!;
        Assert.True(key.VerifyData(input.SignedData, input.Signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    [Fact]
    public void No_key_or_certificate_file_is_served_or_committed_with_the_app()
    {
        string[] keyFiles = [.. Directory.EnumerateFiles(SiteFiles.AppDirectory, "*", SearchOption.AllDirectories)
            .Where(file => Path.GetRelativePath(SiteFiles.AppDirectory, file).Split(Path.DirectorySeparatorChar)[0] is not ("bin" or "obj"))
            .Where(file => Path.GetExtension(file).ToLowerInvariant() is ".pfx" or ".p12" or ".pem" or ".key" or ".cer" or ".crt" or ".der")];

        Assert.Empty(keyFiles);
    }

    /// <summary>A new throwaway key and certificate, the sample signed with them, and only the signed PDF written.</summary>
    private static void Regenerate()
    {
        using RSA key = RSA.Create(2048);
        CertificateRequest request = new(SignSample.Subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using X509Certificate2 certificate = request.CreateSelfSigned(SignSample.SigningTime.AddDays(-14), SignSample.SigningTime.AddYears(10));
        byte[] signed = SigningFixtures.Sign(SigningFixtures.Unsigned(), certificate, SignSample.FieldName);
        Directory.CreateDirectory(Path.GetDirectoryName(SamplePath)!);
        File.WriteAllBytes(SamplePath, signed);
    }
}
