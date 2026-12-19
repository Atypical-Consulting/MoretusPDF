using System.Formats.Asn1;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;
using MoretusPDF.Pdf;
using UglyToad.PdfPig.Tokens;

namespace MoretusPDF.Tests;

/// <summary>
/// <see cref="PdfSigner.Sign"/>: PAdES B-B signatures appended as incremental updates, checked by an independent
/// CMS implementation (<see cref="SignedCms"/>) over the <c>/ByteRange</c> and, through <see cref="PdfValidation.PdfSig"/>,
/// by poppler's pdfsig. Every signed file goes through <see cref="Assets.Save"/> (PdfPig strict, the update chain, qpdf).
/// </summary>
public sealed partial class PdfSignerTests
{
    private const string Signer = "MoretusPDF test signer";

    private static readonly Lazy<X509Certificate2> RsaCertificate = new(() => TestCertificates.Rsa(2048));
    private static readonly Lazy<X509Certificate2> EcdsaCertificate = new(() => TestCertificates.Ecdsa(ECCurve.NamedCurves.nistP256));

    [Fact]
    public void An_invisible_signature_on_a_generated_document_verifies()
    {
        byte[] pdf = Generated();
        byte[] signed = PdfSigner.Sign(pdf, Options(RsaCertificate.Value));
        Save("signed-invisible.pdf", signed);

        Assert.Equal(pdf, signed.AsSpan(0, pdf.Length).ToArray());
        string field = FormFillSupport.FieldDictionary(signed, "Signature1");
        Assert.Contains("/FT /Sig", field, StringComparison.Ordinal);
        Assert.Contains("/Subtype /Widget", field, StringComparison.Ordinal);
        Assert.Contains("/Rect [0 0 0 0]", field, StringComparison.Ordinal);
        Assert.Contains("/F 132", field, StringComparison.Ordinal);
        Assert.DoesNotContain("/AP", field, StringComparison.Ordinal);
        Assert.Equal(3, Assert.IsType<NumericToken>(FormFillSupport.AcroFormOf(signed).Data["SigFlags"]).Int);
        FormField signature = Assert.Single(PdfForm.GetFields(signed));
        Assert.Equal(FormFieldType.Signature, signature.Type);
        Assert.Equal(1, signature.PageNumber);
        _ = Verify(signed, Assert.Single(Signatures(signed)), RsaCertificate.Value);
    }

    [Fact]
    public void A_visible_signature_fills_the_signature_field_and_draws_the_signer_date_reason_and_location()
    {
        byte[] pdf = SignatureForm();
        SignatureOptions options = Options(RsaCertificate.Value, field: "approval.signature");
        byte[] signed = PdfSigner.Sign(pdf, options);
        Save("signed-visible.pdf", signed);

        Assert.Equal(pdf, signed.AsSpan(0, pdf.Length).ToArray());
        string text = Assert.Single(FormFillSupport.AppearanceTexts(signed, "approval.signature"));
        Assert.Contains("Digitallysignedby" + Signer.Replace(" ", string.Empty, StringComparison.Ordinal), text, StringComparison.Ordinal);
        Assert.Contains("Date:2026-12-1510:00:00UTC", text, StringComparison.Ordinal);
        Assert.Contains("Reason:Approval", text, StringComparison.Ordinal);
        Assert.Contains("Location:Antwerp", text, StringComparison.Ordinal);
        string field = FormFillSupport.FieldDictionary(signed, "approval.signature");
        Assert.Matches(@"/V \d+ 0 R", field);
        Assert.Contains("/F 4", field, StringComparison.Ordinal);
        Assert.Equal(3, Assert.IsType<NumericToken>(FormFillSupport.AcroFormOf(signed).Data["SigFlags"]).Int);
        Assert.Equal(["applicant.name", "approval.signature"], PdfForm.GetFields(signed).Select(f => f.Name));
        _ = Verify(signed, Assert.Single(Signatures(signed)), RsaCertificate.Value);
    }

    [Fact]
    public void A_corpus_form_with_xref_streams_earlier_updates_and_usage_rights_is_signed()
    {
        byte[] pdf = Assets.Read("Corpus/fw4.pdf");
        byte[] signed = PdfSigner.Sign(pdf, Options(RsaCertificate.Value));
        Save("signed-fw4.pdf", signed);

        Assert.Equal(pdf, signed.AsSpan(0, pdf.Length).ToArray());
        Assert.Contains(PdfForm.GetFields(signed), f => f.Name == "Signature1" && f.Type == FormFieldType.Signature);
        _ = Verify(signed, Assert.Single(Signatures(signed)), RsaCertificate.Value);
    }

    [Fact]
    public void The_byte_range_covers_the_whole_file_except_the_contents_string_and_the_CMS_is_PAdES_B_B()
    {
        byte[] pdf = Generated();
        byte[] signed = PdfSigner.Sign(pdf, Options(RsaCertificate.Value, reason: "Approval", location: "Antwerp", contactInfo: "signer@example.com"));
        Save("signed-geometry.pdf", signed);

        Assert.Equal(pdf, signed.AsSpan(0, pdf.Length).ToArray());
        Signature signature = Assert.Single(Signatures(signed));
        Assert.Equal(0, signature.Range[0]);
        Assert.True(signature.Range[1] > pdf.Length);
        Assert.Equal((byte)'<', signed[signature.Range[1]]);
        Assert.Equal((byte)'>', signed[signature.Range[2] - 1]);
        Assert.Equal(signed.Length, signature.Range[2] + signature.Range[3]);
        Assert.Equal(signature.Hex.Length + 2, signature.Range[2] - signature.Range[1]);
        Assert.Matches(@"^/ByteRange \[0 \d{10} \d{10} \d{10}\]$", signature.ByteRangeText);
        Assert.Equal(signature.Hex.ToUpperInvariant(), signature.Hex);

        int reserved = RsaCertificate.Value.RawData.Length + 256 + DocumentSigner.ExtraReserve;
        Assert.Equal(2 * reserved, signature.Hex.Length);

        string dictionary = signature.Dictionary;
        Assert.Contains("/Type /Sig /Filter /Adobe.PPKLite /SubFilter /ETSI.CAdES.detached", dictionary, StringComparison.Ordinal);
        Assert.Contains("/M (D:20261215100000+00'00')", dictionary, StringComparison.Ordinal);
        Assert.Contains($"/Name ({Signer})", dictionary, StringComparison.Ordinal);
        Assert.Contains("/Reason (Approval)", dictionary, StringComparison.Ordinal);
        Assert.Contains("/Location (Antwerp)", dictionary, StringComparison.Ordinal);
        Assert.Contains("/ContactInfo (signer@example.com)", dictionary, StringComparison.Ordinal);

        SignedCms cms = Verify(signed, signature, RsaCertificate.Value);
        Assert.True(cms.Detached);
        SignerInfo signer = Assert.Single(cms.SignerInfos.Cast<SignerInfo>());
        CryptographicAttributeObject[] attributes = [.. signer.SignedAttributes.Cast<CryptographicAttributeObject>()];
        Assert.Equal(
            ["1.2.840.113549.1.9.16.2.47", "1.2.840.113549.1.9.3", "1.2.840.113549.1.9.4"],
            attributes.Select(a => a.Oid.Value!).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(attributes, a => a.Oid.Value == "1.2.840.113549.1.9.5");
        Pkcs9MessageDigest digest = Assert.IsType<Pkcs9MessageDigest>(attributes.Single(a => a.Oid.Value == "1.2.840.113549.1.9.4").Values[0]);
        Assert.Equal(SHA256.HashData(Covered(signed, signature)), digest.MessageDigest);

        // signing-certificate-v2: SigningCertificateV2 { certs: SEQUENCE OF ESSCertIDv2 { certHash (SHA-256 by default), … } }.
        CryptographicAttributeObject essAttribute = attributes.Single(a => a.Oid.Value == "1.2.840.113549.1.9.16.2.47");
        AsnReader ess = new AsnReader(essAttribute.Values[0].RawData, AsnEncodingRules.DER).ReadSequence();
        AsnReader certId = ess.ReadSequence().ReadSequence();
        Assert.Equal(SHA256.HashData(RsaCertificate.Value.RawData), certId.ReadOctetString());
    }

    [Fact]
    public void Changing_one_byte_inside_the_ranges_breaks_the_signature()
    {
        byte[] signed = PdfSigner.Sign(Generated(), Options(RsaCertificate.Value));
        Signature signature = Assert.Single(Signatures(signed));
        _ = Verify(signed, signature, RsaCertificate.Value);

        foreach (int offset in new[] { 20, signature.Range[1] - 1, signature.Range[2], signed.Length - 2 })
        {
            byte[] tampered = (byte[])signed.Clone();
            tampered[offset] ^= 0x01;
            Assert.ThrowsAny<CryptographicException>(() => Verify(tampered, signature, RsaCertificate.Value));
        }
    }

    [Fact]
    public void Two_successive_signatures_both_verify_over_their_own_ranges()
    {
        byte[] pdf = SignatureForm();
        byte[] first = PdfSigner.Sign(pdf, Options(RsaCertificate.Value, field: "approval.signature"));
        byte[] second = PdfSigner.Sign(first, Options(EcdsaCertificate.Value));
        Save("signed-twice.pdf", second);

        Assert.Equal(first, second.AsSpan(0, first.Length).ToArray());
        IReadOnlyList<Signature> signatures = Signatures(second);
        Assert.Equal(2, signatures.Count);
        Assert.Equal(first.Length, signatures[0].Range[2] + signatures[0].Range[3]);
        Assert.Equal(second.Length, signatures[1].Range[2] + signatures[1].Range[3]);
        _ = Verify(second, signatures[0], RsaCertificate.Value);
        _ = Verify(second, signatures[1], EcdsaCertificate.Value);
        Assert.Equal(
            [("applicant.name", FormFieldType.Text), ("approval.signature", FormFieldType.Signature), ("Signature1", FormFieldType.Signature)],
            PdfForm.GetFields(second).Select(f => (f.Name, f.Type)));

        byte[] third = PdfSigner.Sign(second, Options(RsaCertificate.Value));
        Save("signed-thrice.pdf", third);
        Assert.Contains(PdfForm.GetFields(third), f => f.Name == "Signature2");
        IReadOnlyList<Signature> all = Signatures(third);
        Assert.Equal(3, all.Count);
        _ = Verify(third, all[0], RsaCertificate.Value);
        _ = Verify(third, all[1], EcdsaCertificate.Value);
        _ = Verify(third, all[2], RsaCertificate.Value);
    }

    [Fact]
    public void RSA_signing_is_byte_identical_across_runs()
    {
        byte[] pdf = SignatureForm();
        SignatureOptions options = Options(RsaCertificate.Value, field: "approval.signature");
        byte[] visible = PdfSigner.Sign(pdf, options);
        Assert.Equal(visible, PdfSigner.Sign(pdf, options));
        Save("signed-deterministic-visible.pdf", visible);

        byte[] invisible = PdfSigner.Sign(pdf, Options(RsaCertificate.Value));
        Assert.Equal(invisible, PdfSigner.Sign(pdf, Options(RsaCertificate.Value)));
        Save("signed-deterministic-invisible.pdf", invisible);
    }

    [Fact]
    public void ECDSA_signings_differ_only_inside_Contents_and_both_verify()
    {
        byte[] pdf = Generated();
        byte[] first = PdfSigner.Sign(pdf, Options(EcdsaCertificate.Value));
        byte[] second = PdfSigner.Sign(pdf, Options(EcdsaCertificate.Value));
        Save("signed-ecdsa.pdf", first);

        Assert.Equal(first.Length, second.Length);
        Signature signature = Assert.Single(Signatures(first));
        Assert.Equal(signature.Range, Assert.Single(Signatures(second)).Range);
        Assert.Equal(first.AsSpan(0, signature.Range[1]).ToArray(), second.AsSpan(0, signature.Range[1]).ToArray());
        Assert.Equal(first.AsSpan(signature.Range[2]).ToArray(), second.AsSpan(signature.Range[2]).ToArray());
        SignedCms cms = Verify(first, signature, EcdsaCertificate.Value);
        Assert.Equal("1.2.840.10045.4.3.2", Assert.Single(cms.SignerInfos.Cast<SignerInfo>()).SignatureAlgorithm.Value);
        _ = Verify(second, Assert.Single(Signatures(second)), EcdsaCertificate.Value);
    }

    [Fact]
    public void Missing_options_certificates_and_clocks_are_refused()
    {
        byte[] pdf = Generated();
        X509Certificate2 certificate = RsaCertificate.Value;

        Assert.Throws<ArgumentNullException>(() => PdfSigner.Sign(null!, Options(certificate)));
        Assert.Throws<ArgumentNullException>(() => PdfSigner.Sign(pdf, null!));
        Assert.Contains("Certificate", Assert.Throws<ArgumentException>(() => PdfSigner.Sign(pdf, new SignatureOptions { Certificate = null!, TimeProvider = TimeProvider.System })).Message, StringComparison.Ordinal);
        Assert.Contains("TimeProvider", Assert.Throws<ArgumentException>(() => PdfSigner.Sign(pdf, new SignatureOptions { Certificate = certificate, TimeProvider = null! })).Message, StringComparison.Ordinal);
        Assert.Contains("AdditionalCertificates", Assert.Throws<ArgumentException>(() => PdfSigner.Sign(pdf, new SignatureOptions { Certificate = certificate, TimeProvider = TimeProvider.System, AdditionalCertificates = null! })).Message, StringComparison.Ordinal);
        Assert.Contains("not registered", Assert.Throws<ArgumentException>(() => PdfSigner.Sign(pdf, Options(certificate, fontFamily: "No Such Family"))).Message, StringComparison.Ordinal);

        using X509Certificate2 publicOnly = X509CertificateLoader.LoadCertificate(certificate.RawData);
        Assert.Contains("no private key", Assert.Throws<ArgumentException>(() => PdfSigner.Sign(pdf, Options(publicOnly))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unsupported_keys_are_refused()
    {
        byte[] pdf = Generated();
        using X509Certificate2 small = TestCertificates.Rsa(1024);
        using X509Certificate2 p384 = TestCertificates.Ecdsa(ECCurve.NamedCurves.nistP384);

        Assert.Contains("1024 bits", Assert.Throws<NotSupportedException>(() => PdfSigner.Sign(pdf, Options(small))).Message, StringComparison.Ordinal);
        Assert.Contains("not supported", Assert.Throws<NotSupportedException>(() => PdfSigner.Sign(pdf, Options(p384))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Field_names_that_are_unknown_not_signature_fields_or_already_signed_are_refused()
    {
        byte[] pdf = SignatureForm();

        Assert.Contains("no field named 'missing'", Assert.Throws<ArgumentException>(() => PdfSigner.Sign(pdf, Options(RsaCertificate.Value, field: "missing"))).Message, StringComparison.Ordinal);
        Assert.Contains("'approval'", Assert.Throws<ArgumentException>(() => PdfSigner.Sign(pdf, Options(RsaCertificate.Value, field: "approval"))).Message, StringComparison.Ordinal);
        ArgumentException text = Assert.Throws<ArgumentException>(() => PdfSigner.Sign(pdf, Options(RsaCertificate.Value, field: "applicant.name")));
        Assert.Contains("'applicant.name' is not a signature field", text.Message, StringComparison.Ordinal);

        byte[] signed = PdfSigner.Sign(pdf, Options(RsaCertificate.Value, field: "approval.signature"));
        ArgumentException again = Assert.Throws<ArgumentException>(() => PdfSigner.Sign(signed, Options(RsaCertificate.Value, field: "approval.signature")));
        Assert.Contains("'approval.signature' is already signed", again.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Encrypted_certified_and_unreadable_documents_are_refused()
    {
        SignatureOptions options = Options(RsaCertificate.Value);

        NotSupportedException encrypted = Assert.Throws<NotSupportedException>(() => PdfSigner.Sign(Assets.Read("Corpus/encrypted-aes256-nouserpw.pdf"), options));
        Assert.Contains("signing an encrypted PDF is not supported", encrypted.Message, StringComparison.Ordinal);

        string certification = "<< /Type /Sig /Reference [<< /Type /SigRef /TransformMethod /DocMDP /TransformParams << /Type /TransformParams /P 1 /V /1.2 >> >>] >>";
        byte[] certified = FormFillSupport.HandForm(" /Perms << /DocMDP 14 0 R >>", extraObjects: certification);
        Assert.Contains("/DocMDP with /P 1", Assert.Throws<NotSupportedException>(() => PdfSigner.Sign(certified, options)).Message, StringComparison.Ordinal);

        byte[] fillable = FormFillSupport.HandForm(" /Perms << /DocMDP 14 0 R >>", extraObjects: certification.Replace("/P 1", "/P 2", StringComparison.Ordinal));
        Save("signed-certified-p2.pdf", PdfSigner.Sign(fillable, options));

        Assert.Throws<InvalidDataException>(() => PdfSigner.Sign("not a pdf"u8.ToArray(), options));
    }

    [Fact]
    public void A_visible_signature_with_a_character_no_registered_font_has_is_refused()
    {
        byte[] pdf = SignatureForm();
        SignatureOptions options = Options(RsaCertificate.Value, field: "approval.signature", reason: "漢字");

        DocumentDrawingException exception = Assert.Throws<DocumentDrawingException>(() => PdfSigner.Sign(pdf, options));
        Assert.Contains("font", exception.Message, StringComparison.Ordinal);

        // The same reason in an invisible signature is only written to /Reason, as a text string.
        Save("signed-cjk-reason.pdf", PdfSigner.Sign(pdf, Options(RsaCertificate.Value, reason: "漢字")));
    }

    [Fact]
    public void A_signature_on_a_hand_built_form_with_an_inline_AcroForm_and_an_indirect_Annots_array_verifies()
    {
        // Object 4 is an indirect /Annots array; the form lives inside the catalog.
        byte[] pdf = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [5 0 R] >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources << >> /Annots 4 0 R >>",
            "[5 0 R]",
            "<< /Type /Annot /Subtype /Widget /F 4 /P 3 0 R /FT /Tx /T (name) /Rect [10 250 150 270] >>");
        byte[] signed = PdfSigner.Sign(pdf, Options(RsaCertificate.Value));
        Save("signed-hand-inline-form.pdf", signed);

        Dictionary<int, string> objects = Typography.Objects(signed);
        Assert.Matches(@"/Annots \[5 0 R \d+ 0 R\]", objects[3]);
        Assert.Matches(@"/AcroForm << /Fields \[5 0 R \d+ 0 R\] /SigFlags 3 >>", objects[1]);
    }

    [Fact]
    public void A_visible_signature_on_a_widget_turned_by_MK_R_is_drawn_upright_in_the_turned_box_and_turned_back()
    {
        // The widget is 60 wide and 200 tall on the page, turned 90 degrees: its appearance is laid out in a 200 x 60 box.
        byte[] pdf = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R /AcroForm 4 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources << >> /Annots [5 0 R] >>",
            "<< /Fields [5 0 R] >>",
            "<< /Type /Annot /Subtype /Widget /F 4 /P 3 0 R /FT /Sig /T (turned) /Rect [20 20 80 220] /MK << /R 90 >> >>");
        byte[] signed = PdfSigner.Sign(pdf, Options(RsaCertificate.Value, field: "turned"));
        Save("signed-rotated-widget.pdf", signed);

        DictionaryToken appearance = NormalAppearance(signed, "turned");
        Assert.Equal(new double[] { 0, 0, 200, 60 }, Numbers(appearance.Data["BBox"]));
        Assert.Equal(new double[] { 0, 1, -1, 0, 60, 0 }, Numbers(appearance.Data["Matrix"]));
        string text = Assert.Single(FormFillSupport.AppearanceTexts(signed, "turned"));
        Assert.Contains("Digitallysignedby" + Signer.Replace(" ", string.Empty, StringComparison.Ordinal), text, StringComparison.Ordinal);
        Assert.Contains("Reason:Approval", text, StringComparison.Ordinal);
        _ = Verify(signed, Assert.Single(Signatures(signed)), RsaCertificate.Value);
    }

    [Fact]
    public void Signing_a_form_that_relied_on_NeedAppearances_and_XFA_removes_both_and_draws_the_fields_that_had_no_appearance()
    {
        // NeedAppearances true and an /XFA stream: a viewer would regenerate the appearances (or show the XFA form) and
        // report the signed document as modified. The text field has a value but no appearance.
        byte[] pdf = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R /AcroForm 4 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources << >> /Annots [5 0 R 6 0 R] >>",
            "<< /Fields [5 0 R 6 0 R] /DR << /Font << /Helv 7 0 R >> >> /DA (/Helv 0 Tf 0 g) /NeedAppearances true /XFA 8 0 R >>",
            "<< /Type /Annot /Subtype /Widget /F 4 /P 3 0 R /FT /Tx /T (name) /V (Jane Doe) /Rect [10 250 150 270] >>",
            "<< /Type /Annot /Subtype /Widget /F 4 /P 3 0 R /FT /Sig /T (sig) /Rect [10 150 210 230] >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            HandPdf.Stream("<xdp:xdp xmlns:xdp=\"http://ns.adobe.com/xdp/\"/>"));
        byte[] signed = PdfSigner.Sign(pdf, Options(RsaCertificate.Value, field: "sig"));
        Save("signed-need-appearances-xfa.pdf", signed);

        string update = Encoding.Latin1.GetString(signed, pdf.Length, signed.Length - pdf.Length);
        Assert.DoesNotContain("/NeedAppearances", update, StringComparison.Ordinal);
        Assert.DoesNotContain("/XFA", update, StringComparison.Ordinal);
        DictionaryToken acroForm = FormFillSupport.AcroFormOf(signed);
        Assert.False(acroForm.Data.ContainsKey("NeedAppearances"));
        Assert.False(acroForm.Data.ContainsKey("XFA"));
        Assert.Equal(3, Assert.IsType<NumericToken>(acroForm.Data["SigFlags"]).Int);
        Assert.Equal(["JaneDoe"], FormFillSupport.AppearanceTexts(signed, "name"));
        Assert.Equal("Jane Doe", FormFillSupport.PigValue(signed, "name"));
        Assert.Contains("Reason:Approval", Assert.Single(FormFillSupport.AppearanceTexts(signed, "sig")), StringComparison.Ordinal);
        _ = Verify(signed, Assert.Single(Signatures(signed)), RsaCertificate.Value);

        // An invisible signature removes them too.
        byte[] invisible = PdfSigner.Sign(pdf, Options(RsaCertificate.Value));
        Save("signed-need-appearances-xfa-invisible.pdf", invisible);
        Assert.False(FormFillSupport.AcroFormOf(invisible).Data.ContainsKey("NeedAppearances"));
        Assert.False(FormFillSupport.AcroFormOf(invisible).Data.ContainsKey("XFA"));
        Assert.Equal(["JaneDoe"], FormFillSupport.AppearanceTexts(invisible, "name"));
    }

    [Fact]
    public void Additional_certificates_are_embedded_in_the_signature_and_fit_the_reserve()
    {
        X509Certificate2 extra = EcdsaCertificate.Value;
        SignatureOptions options = new()
        {
            Certificate = RsaCertificate.Value,
            TimeProvider = new FixedClock(Typography.Now),
            AdditionalCertificates = [extra],
        };
        byte[] signed = PdfSigner.Sign(Generated(), options);
        Save("signed-additional-certificates.pdf", signed);

        Signature signature = Assert.Single(Signatures(signed));
        SignedCms cms = Verify(signed, signature, RsaCertificate.Value);
        Assert.Equal(2, cms.Certificates.Count);
        Assert.Contains(cms.Certificates.Cast<X509Certificate2>(), c => c.RawData.AsSpan().SequenceEqual(extra.RawData));
        Assert.Equal(2 * (RsaCertificate.Value.RawData.Length + extra.RawData.Length + 256 + DocumentSigner.ExtraReserve), signature.Hex.Length);
    }

    /// <summary>One signature dictionary of a signed file, as raw text and parsed geometry.</summary>
    internal sealed record Signature(int[] Range, string Hex, string ByteRangeText, string Dictionary);

    /// <summary>Options at <see cref="Typography.Now"/>; a visible signature (<paramref name="field"/>) gets a reason and a location by default.</summary>
    internal static SignatureOptions Options(X509Certificate2 certificate, string? field = null, string? reason = null, string? location = null, string? contactInfo = null, string? fontFamily = null) => new()
    {
        Certificate = certificate,
        TimeProvider = new FixedClock(Typography.Now),
        FieldName = field,
        Reason = reason ?? (field is null ? null : "Approval"),
        Location = location ?? (field is null ? null : "Antwerp"),
        ContactInfo = contactInfo,
        FontFamily = fontFamily,
    };

    /// <summary>A one-page generated document without a form.</summary>
    internal static byte[] Generated() => SampleDocuments.Simple("Signed document", new FixedClock(Typography.Now)).GeneratePdf();

    /// <summary>A text field and an empty signature field, as <see cref="SignatureFieldTests"/> generates them.</summary>
    internal static byte[] SignatureForm() => Document.Create(container => container.Page(page =>
        {
            page.Size(300, 400);
            page.Margin(20);
            page.Content().Column(column =>
            {
                column.Spacing(6);
                column.Item().TextField("applicant.name").Value("Jane Doe");
                column.Item().Height(60).SignatureField("approval.signature").Tooltip("Sign here");
            });
        }))
        .WithMetadata(new DocumentMetadata { TimeProvider = new FixedClock(Typography.Now) })
        .GeneratePdf();

    /// <summary>
    /// Saves a signed file through <see cref="Assets.Save"/> (which validates it) and requires poppler's pdfsig to find
    /// every signature in it valid (<see cref="PdfValidation.PdfSig"/>); returns the saved file's path.
    /// </summary>
    internal static string Save(string name, byte[] pdf)
    {
        Assets.Save(name, pdf);
        string path = Path.Combine(Assets.OutputDirectory, name);
        PdfValidation.PdfSig(path, Signatures(pdf).Count);
        return path;
    }

    /// <summary>Every signature dictionary of the file, in file order.</summary>
    internal static IReadOnlyList<Signature> Signatures(byte[] pdf)
    {
        string text = Encoding.Latin1.GetString(pdf);
        return [.. SignatureDictionary().Matches(text).Select(match => new Signature(
            [.. Enumerable.Range(1, 4).Select(i => int.Parse(match.Groups[i].Value, CultureInfo.InvariantCulture))],
            match.Groups["hex"].Value,
            match.Groups["range"].Value,
            match.Value))];
    }

    /// <summary>The bytes the signature covers: both ranges, concatenated.</summary>
    internal static byte[] Covered(byte[] pdf, Signature signature) =>
        [.. pdf.AsSpan(signature.Range[0], signature.Range[1]), .. pdf.AsSpan(signature.Range[2], signature.Range[3])];

    /// <summary>The stream dictionary of the normal appearance of the only widget of field <paramref name="name"/>, as PdfPig strict reads it.</summary>
    internal static DictionaryToken NormalAppearance(byte[] pdf, string name)
    {
        using UglyToad.PdfPig.PdfDocument document = UglyToad.PdfPig.PdfDocument.Open(pdf, new UglyToad.PdfPig.ParsingOptions { UseLenientParsing = false });
        AcroFormReader form = new(document);
        AcroFormWidget widget = Assert.Single(form.Fields.Single(field => field.Name == name).Widgets);
        DictionaryToken appearance = Assert.IsType<DictionaryToken>(form.Resolve(widget.Dictionary.Data["AP"]));
        return Assert.IsType<StreamToken>(form.Resolve(appearance.Data["N"])).StreamDictionary;
    }

    /// <summary>The numbers of a direct PDF array.</summary>
    internal static double[] Numbers(IToken array) => [.. Assert.IsType<ArrayToken>(array).Data.Select(number => Assert.IsType<NumericToken>(number).Double)];

    /// <summary>Decodes the CMS of <paramref name="signature"/> and checks it over its ranges of <paramref name="pdf"/>.</summary>
    internal static SignedCms Verify(byte[] pdf, Signature signature, X509Certificate2 certificate)
    {
        byte[] contents = Convert.FromHexString(signature.Hex);
        AsnDecoder.ReadEncodedValue(contents, AsnEncodingRules.DER, out _, out _, out int consumed);
        Assert.All(contents[consumed..], b => Assert.Equal(0, b));
        SignedCms cms = new(new ContentInfo(Covered(pdf, signature)), detached: true);
        cms.Decode(contents.AsSpan(0, consumed));
        cms.CheckSignature(verifySignatureOnly: true);
        Assert.Equal(certificate.RawData, Assert.Single(cms.SignerInfos.Cast<SignerInfo>()).Certificate!.RawData);
        return cms;
    }

    [GeneratedRegex(@"<< /Type /Sig /Filter /Adobe\.PPKLite /SubFilter /ETSI\.CAdES\.detached (?<range>/ByteRange \[(\d+) (\d+) (\d+) (\d+)\]) /Contents <(?<hex>[0-9A-Fa-f]+)>[^\n]*?>>")]
    private static partial Regex SignatureDictionary();
}

/// <summary>
/// A visible signature in a PDF/A-2b document stays PDF/A-2b (veraPDF): the appearance font is embedded and the
/// XMP metadata is untouched. A separate class, so CI's veraPDF job can select it.
/// </summary>
public sealed class PdfSignerPdfATests
{
    [Fact]
    public void A_PDFA_2B_document_signed_visibly_stays_valid()
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
            {
                page.Size(300, 400);
                page.Margin(20);
                page.DefaultTextStyle(style => style.FontFamily("Roboto"));
                page.Content().Column(column =>
                {
                    column.Spacing(6);
                    column.Item().TextField("applicant.name").Value("Jane Doe");
                    column.Item().Height(60).SignatureField("approval.signature").Tooltip("Sign here");
                });
            }))
            .WithMetadata(new DocumentMetadata { Title = "Signed PDF/A", TimeProvider = new FixedClock(Typography.Now) })
            .WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_2B })
            .GeneratePdf();

        using X509Certificate2 certificate = TestCertificates.Rsa(2048);
        byte[] signed = PdfSigner.Sign(pdf, PdfSignerTests.Options(certificate, field: "approval.signature", fontFamily: "Roboto"));
        PdfSignerTests.Save("signed-pdfa-2b.pdf", signed);

        Assert.Contains("DigitallysignedbyMoretusPDFtestsigner", Assert.Single(FormFillSupport.AppearanceTexts(signed, "approval.signature")), StringComparison.Ordinal);

        // The XMP metadata is untouched: the update writes no metadata stream and does not replace the catalog, so the
        // catalog's /Metadata still points at the original object.
        string update = Encoding.Latin1.GetString(signed, pdf.Length, signed.Length - pdf.Length);
        Assert.DoesNotContain("/Metadata", update, StringComparison.Ordinal);
        Assert.Equal(MetadataReference(pdf), MetadataReference(signed));
        Assert.Empty(PdfValidation.CheckPdfA(signed, "2b"));
    }

    /// <summary>The object the newest catalog's <c>/Metadata</c> refers to.</summary>
    private static UglyToad.PdfPig.Core.IndirectReference MetadataReference(byte[] pdf)
    {
        using UglyToad.PdfPig.PdfDocument document = UglyToad.PdfPig.PdfDocument.Open(pdf, new UglyToad.PdfPig.ParsingOptions { UseLenientParsing = false });
        return Assert.IsType<IndirectReferenceToken>(new AcroFormReader(document).Catalog.Data["Metadata"]).Data;
    }
}
