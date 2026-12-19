using System.Formats.Asn1;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Parser.Parts;
using UglyToad.PdfPig.Tokenization.Scanner;
using UglyToad.PdfPig.Tokens;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>Why a file has no signature to show.</summary>
public enum SignatureProblem
{
    /// <summary>The file has at least one signed signature field.</summary>
    None,

    /// <summary>The file is a PDF without a signed signature field.</summary>
    NoSignatures,

    /// <summary>The file cannot be read as a PDF (the message says why).</summary>
    Unreadable,
}

/// <summary>The outcome of one check of a signature.</summary>
public enum SignatureCheck
{
    /// <summary>The check was not made: the data it needs is missing or uses an algorithm this page does not know.</summary>
    NotChecked,

    /// <summary>The values match.</summary>
    Valid,

    /// <summary>The values differ.</summary>
    Invalid,
}

/// <summary>Why a signature could not be read in full.</summary>
public enum SignatureFault
{
    /// <summary>The signature was read.</summary>
    None,

    /// <summary>The <c>/ByteRange</c> is missing, malformed, outside the file, or does not frame the <c>/Contents</c> string.</summary>
    ByteRange,

    /// <summary>The <c>/Contents</c> string is not a CMS SignedData this page can read.</summary>
    Cms,
}

/// <summary>The file's signatures, or why there are none.</summary>
/// <param name="Signatures">The signed signature fields, in the order of the form's field tree.</param>
/// <param name="Problem">Why there is none, or <see cref="SignatureProblem.None"/>.</param>
/// <param name="Message">The reader's message for <see cref="SignatureProblem.Unreadable"/>, else null.</param>
public sealed record SignatureInspection(IReadOnlyList<PdfSignature> Signatures, SignatureProblem Problem, string? Message = null);

/// <summary>The signer's certificate, decoded from its DER (no X509Certificate2: this runs in the browser).</summary>
/// <param name="Subject">The subject's distinguished name, most specific part first: "CN=..., O=..., C=...".</param>
/// <param name="Issuer">The issuer's distinguished name, in the same form.</param>
/// <param name="CommonName">The subject's CN, if it has one.</param>
/// <param name="SerialNumber">The serial number, in hexadecimal.</param>
/// <param name="NotBefore">The start of the validity period.</param>
/// <param name="NotAfter">The end of the validity period.</param>
/// <param name="KeyAlgorithm">"RSA 2048", "ECDSA P-256", or the key's OID.</param>
/// <param name="Der">The certificate, DER-encoded.</param>
public sealed record SignerCertificate(
    string Subject,
    string Issuer,
    string? CommonName,
    string SerialNumber,
    DateTimeOffset NotBefore,
    DateTimeOffset NotAfter,
    string KeyAlgorithm,
    byte[] Der)
{
    /// <summary>Issued by itself: the subject and the issuer are the same name (a self-signed certificate).</summary>
    public bool IsSelfIssued => string.Equals(Subject, Issuer, StringComparison.Ordinal);
}

/// <summary>
/// What Web Crypto needs to check the signature value: <c>crypto.subtle.importKey('spki', PublicKey, ...)</c>, then
/// <c>crypto.subtle.verify(..., Signature, SignedData)</c>.
/// </summary>
/// <param name="Algorithm">"RSASSA-PKCS1-v1_5" or "ECDSA".</param>
/// <param name="Hash">"SHA-256", "SHA-384" or "SHA-512".</param>
/// <param name="NamedCurve">"P-256", "P-384" or "P-521" for ECDSA, else null.</param>
/// <param name="PublicKey">The signer's SubjectPublicKeyInfo, DER-encoded.</param>
/// <param name="Signature">The signature value: as is for RSA, converted to IEEE P1363 (r || s) for ECDSA.</param>
/// <param name="SignedData">The signed attributes as the signer signed them: their DER SET OF (tag 0x31).</param>
public sealed record WebCryptoInput(string Algorithm, string Hash, string? NamedCurve, byte[] PublicKey, byte[] Signature, byte[] SignedData);

/// <summary>One signed signature field and what its CMS says.</summary>
public sealed record PdfSignature
{
    /// <summary>The field's fully qualified name.</summary>
    public required string FieldName { get; init; }

    /// <summary>The signature dictionary's /Filter (Adobe.PPKLite), or null.</summary>
    public string? Filter { get; init; }

    /// <summary>The signature dictionary's /SubFilter (ETSI.CAdES.detached, adbe.pkcs7.detached), or null.</summary>
    public string? SubFilter { get; init; }

    /// <summary>The signature dictionary's /Name, or null.</summary>
    public string? Name { get; init; }

    /// <summary>The signature dictionary's /Reason, or null.</summary>
    public string? Reason { get; init; }

    /// <summary>The signature dictionary's /Location, or null.</summary>
    public string? Location { get; init; }

    /// <summary>The signature dictionary's /ContactInfo, or null.</summary>
    public string? ContactInfo { get; init; }

    /// <summary>The signing time the signer claims (/M), or null when absent or not a PDF date.</summary>
    public DateTimeOffset? SigningTime { get; init; }

    /// <summary>The four numbers of /ByteRange (empty when it is missing).</summary>
    public IReadOnlyList<long> ByteRange { get; init; } = [];

    /// <summary>The size of the file, in bytes.</summary>
    public long FileLength { get; init; }

    /// <summary>The ranges start at the first byte and end at the last one: nothing was added to the file after this signature.</summary>
    public bool CoversWholeFile { get; init; }

    /// <summary>The bytes after the signed ranges: later incremental updates (a form fill, another signature...).</summary>
    public long BytesAfter { get; init; }

    /// <summary>Why the signature could not be read in full, or <see cref="SignatureFault.None"/>.</summary>
    public SignatureFault Fault { get; init; }

    /// <summary>The reader's message for a <see cref="Fault"/>, in English, or null.</summary>
    public string? FaultMessage { get; init; }

    /// <summary>The signer's certificate, or null when the CMS holds none that matches its signer.</summary>
    public SignerCertificate? Signer { get; init; }

    /// <summary>The certificates the CMS carries, the signer's included.</summary>
    public int CertificateCount { get; init; }

    /// <summary>"SHA-256" (or another SHA-2), or the digest algorithm's OID.</summary>
    public string? DigestAlgorithm { get; init; }

    /// <summary>"RSA PKCS #1 v1.5 with SHA-256", "ECDSA with SHA-256", or the signature algorithm's OID.</summary>
    public string? SignatureAlgorithm { get; init; }

    /// <summary>The names of the signed attributes, in the order of the CMS.</summary>
    public IReadOnlyList<string> SignedAttributes { get; init; } = [];

    /// <summary>The hash of the two ranges against the message-digest attribute.</summary>
    public SignatureCheck Digest { get; init; }

    /// <summary>The hash of the signer's certificate against the signing-certificate-v2 attribute.</summary>
    public SignatureCheck CertificateHash { get; init; }

    /// <summary>What Web Crypto needs to check the signature value, or null when the algorithm is not one it can check.</summary>
    public WebCryptoInput? WebCrypto { get; init; }
}

/// <summary>
/// Reads the digital signatures of a PDF in the browser, without the .NET certificate and key classes (which do not
/// run there): PdfPig finds the signed signature fields, <see cref="AsnReader"/> decodes their CMS and the signer's
/// certificate, and the hashes are computed here. The signature value itself is checked by Web Crypto in the page
/// (<see cref="WebCryptoInput"/>). Nothing about trust is checked: no chain, no revocation.
/// </summary>
public static class SignatureInspector
{
    private const string IdSignedData = "1.2.840.113549.1.7.2";
    private const string IdContentType = "1.2.840.113549.1.9.3";
    private const string IdMessageDigest = "1.2.840.113549.1.9.4";
    private const string IdSigningTime = "1.2.840.113549.1.9.5";
    private const string IdSigningCertificate = "1.2.840.113549.1.9.16.2.12";
    private const string IdSigningCertificateV2 = "1.2.840.113549.1.9.16.2.47";
    private const string IdRsaEncryption = "1.2.840.113549.1.1.1";
    private const string IdEcPublicKey = "1.2.840.10045.2.1";
    private const string IdSha256 = "2.16.840.1.101.3.4.2.1";

    private static readonly Asn1Tag Context0 = new(TagClass.ContextSpecific, 0, isConstructed: true);
    private static readonly Asn1Tag Context1 = new(TagClass.ContextSpecific, 1, isConstructed: true);

    /// <summary>The signatures of <paramref name="pdf"/>; never throws for a damaged or foreign file.</summary>
    public static SignatureInspection Inspect(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        List<(string Name, DictionaryToken Value)> fields;
        try
        {
            fields = SignatureFields(pdf, lenient: false);
        }
        catch (Exception strict) when (strict is not OutOfMemoryException)
        {
            // Any file can be dropped: whatever PdfPig throws, the page shows it as a message. Strict parsing first,
            // then lenient, which reads more of the damaged files other tools write.
            try
            {
                fields = SignatureFields(pdf, lenient: true);
            }
            catch (Exception lenient) when (lenient is not OutOfMemoryException)
            {
                return new SignatureInspection([], SignatureProblem.Unreadable, strict.Message);
            }
        }

        if (fields.Count == 0)
        {
            return new SignatureInspection([], SignatureProblem.NoSignatures);
        }

        return new SignatureInspection([.. fields.Select(field => Read(pdf, field.Name, field.Value))], SignatureProblem.None);
    }

    /// <summary>
    /// Converts an ECDSA signature from its DER form (SEQUENCE of the INTEGERs r and s), as CMS carries it, to the
    /// IEEE P1363 form Web Crypto takes: r then s, each a big-endian unsigned number of <paramref name="fieldBytes"/>
    /// bytes (32 for P-256). Null when <paramref name="der"/> is not such a sequence or a number does not fit.
    /// </summary>
    public static byte[]? ToP1363(ReadOnlySpan<byte> der, int fieldBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fieldBytes);
        try
        {
            AsnReader sequence = new AsnReader(der.ToArray(), AsnEncodingRules.DER).ReadSequence();
            ReadOnlySpan<byte> r = Unsigned(sequence.ReadIntegerBytes().Span);
            ReadOnlySpan<byte> s = Unsigned(sequence.ReadIntegerBytes().Span);
            sequence.ThrowIfNotEmpty();
            if (r.Length > fieldBytes || s.Length > fieldBytes)
            {
                return null;
            }

            byte[] p1363 = new byte[2 * fieldBytes];
            r.CopyTo(p1363.AsSpan(fieldBytes - r.Length));
            s.CopyTo(p1363.AsSpan((2 * fieldBytes) - s.Length));
            return p1363;
        }
        catch (AsnContentException)
        {
            return null;
        }

        // An INTEGER's content is two's complement: a positive number may start with a 0x00 byte.
        static ReadOnlySpan<byte> Unsigned(ReadOnlySpan<byte> integer) => integer.Length > 1 && integer[0] == 0 ? integer[1..] : integer;
    }

    /// <summary>Parses a PDF date (<c>D:YYYYMMDDHHmmSSOHH'mm'</c>, every part after the year optional), or null.</summary>
    public static DateTimeOffset? ParsePdfDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string value = text.Trim();
        if (value.StartsWith("D:", StringComparison.Ordinal))
        {
            value = value[2..];
        }

        int position = 0;
        int Part(int length, int fallback)
        {
            if (position + length > value.Length || value.AsSpan(position, length).ContainsAnyExceptInRange('0', '9'))
            {
                return fallback;
            }

            int number = int.Parse(value.AsSpan(position, length), NumberStyles.None, CultureInfo.InvariantCulture);
            position += length;
            return number;
        }

        int year = Part(4, -1);
        if (year < 0)
        {
            return null;
        }

        int month = Part(2, 1), day = Part(2, 1), hour = Part(2, 0), minute = Part(2, 0), second = Part(2, 0);
        TimeSpan offset = TimeSpan.Zero;
        if (position < value.Length && value[position] is '+' or '-')
        {
            int sign = value[position] == '-' ? -1 : 1;
            position++;
            int hours = Part(2, 0);
            if (position < value.Length && value[position] == '\'')
            {
                position++;
            }

            offset = TimeSpan.FromMinutes(sign * ((hours * 60) + Part(2, 0)));
        }

        try
        {
            return new DateTimeOffset(year, month, day, hour, minute, second, offset);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    // ---------- The signature fields ----------

    /// <summary>The terminal signature fields (/FT /Sig, inherited) that hold a signature dictionary (/V), by full name.</summary>
    private static List<(string Name, DictionaryToken Value)> SignatureFields(byte[] pdf, bool lenient)
    {
        using PdfDocument document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = lenient });
        IPdfTokenScanner scanner = document.Structure.TokenScanner;
        List<(string, DictionaryToken)> found = [];
        if (Resolve<DictionaryToken>(document.Structure.Catalog.CatalogDictionary, "AcroForm", scanner) is not { } form
            || Resolve<ArrayToken>(form, "Fields", scanner) is not { } roots)
        {
            return found;
        }

        HashSet<IndirectReference> seen = [];
        foreach (IToken root in roots.Data)
        {
            Walk(root, parentName: null, inheritedType: null, depth: 0);
        }

        return found;

        void Walk(IToken token, string? parentName, string? inheritedType, int depth)
        {
            if (depth > 32 || (token is IndirectReferenceToken reference && !seen.Add(reference.Data))
                || !DirectObjectFinder.TryGet(token, scanner, out DictionaryToken? field))
            {
                return;
            }

            string? partial = Text(field, "T", scanner);
            string? name = partial is null ? parentName : parentName is null ? partial : $"{parentName}.{partial}";
            string? type = Resolve<NameToken>(field, "FT", scanner)?.Data ?? inheritedType;
            if (type == "Sig" && Resolve<DictionaryToken>(field, "V", scanner) is { } value)
            {
                found.Add((name ?? "(unnamed)", value));
                return;
            }

            // Kids with a /T are child fields; kids without one are the field's widgets, which hold no value.
            if (Resolve<ArrayToken>(field, "Kids", scanner) is { } kids)
            {
                foreach (IToken kid in kids.Data)
                {
                    Walk(kid, name, type, depth + 1);
                }
            }
        }
    }

    private static T? Resolve<T>(DictionaryToken dictionary, string key, IPdfTokenScanner scanner)
        where T : class, IToken =>
        dictionary.TryGet(NameToken.Create(key), out IToken? token) && DirectObjectFinder.TryGet(token, scanner, out T? value) ? value : null;

    /// <summary>A text string entry (literal or hexadecimal, PDFDocEncoding or UTF-16), or null.</summary>
    private static string? Text(DictionaryToken dictionary, string key, IPdfTokenScanner scanner) =>
        dictionary.TryGet(NameToken.Create(key), out IToken? token) && DirectObjectFinder.TryGet(token, scanner, out IToken? value)
            ? value switch
            {
                StringToken text => text.Data,
                HexToken hex => hex.Data,
                NameToken name => name.Data,
                _ => null,
            }
            : null;

    // ---------- One signature ----------

    private static PdfSignature Read(byte[] pdf, string fieldName, DictionaryToken value)
    {
        // The dictionary's own entries are direct (PdfSigner writes them so, as do other signers); an indirect one
        // cannot be resolved without the document, and is then shown as missing.
        string? Entry(string key) => value.TryGet(NameToken.Create(key), out IToken? token)
            ? token switch
            {
                StringToken text => text.Data,
                HexToken hex => hex.Data,
                NameToken name => name.Data,
                _ => null,
            }
            : null;

        PdfSignature signature = new()
        {
            FieldName = fieldName,
            Filter = Entry("Filter"),
            SubFilter = Entry("SubFilter"),
            Name = Entry("Name"),
            Reason = Entry("Reason"),
            Location = Entry("Location"),
            ContactInfo = Entry("ContactInfo"),
            SigningTime = ParsePdfDate(Entry("M")),
            FileLength = pdf.LongLength,
        };

        long[]? range = value.TryGet(NameToken.Create("ByteRange"), out IToken? rangeToken) && rangeToken is ArrayToken array
            && array.Data.Count == 4 && array.Data.All(item => item is NumericToken)
            ? [.. array.Data.Cast<NumericToken>().Select(number => number.Long)]
            : null;
        if (range is null)
        {
            return signature with { Fault = SignatureFault.ByteRange, FaultMessage = "The signature has no /ByteRange of four numbers." };
        }

        signature = signature with { ByteRange = range };
        long gapStart = range[0] + range[1];
        if (range.Any(number => number < 0) || gapStart > range[2] || range[2] + range[3] > pdf.LongLength)
        {
            return signature with { Fault = SignatureFault.ByteRange, FaultMessage = "The /ByteRange points outside the file." };
        }

        long end = range[2] + range[3];
        signature = signature with { CoversWholeFile = range[0] == 0 && end == pdf.LongLength, BytesAfter = pdf.LongLength - end };

        // Between the two ranges: the /Contents string, "<" hexadecimal digits ">", read from the file itself.
        ReadOnlySpan<byte> gap = pdf.AsSpan((int)gapStart, (int)(range[2] - gapStart));
        if (gap.Length < 2 || gap[0] != (byte)'<' || gap[^1] != (byte)'>' || gap.Length % 2 != 0)
        {
            return signature with { Fault = SignatureFault.ByteRange, FaultMessage = "The bytes between the two ranges are not the /Contents hexadecimal string." };
        }

        byte[] contents;
        try
        {
            contents = Convert.FromHexString(Encoding.ASCII.GetString(gap[1..^1]));
            AsnDecoder.ReadEncodedValue(contents, AsnEncodingRules.BER, out _, out _, out int consumed);
            contents = contents[..consumed]; // the string is padded with zeros after the CMS
        }
        catch (Exception exception) when (exception is FormatException or AsnContentException)
        {
            return signature with { Fault = SignatureFault.Cms, FaultMessage = exception.Message };
        }

        try
        {
            return ReadCms(pdf, range, contents, signature);
        }
        catch (Exception exception) when (exception is AsnContentException or CryptographicException or ArgumentException or InvalidOperationException or OverflowException)
        {
            return signature with { Fault = SignatureFault.Cms, FaultMessage = exception.Message };
        }
    }

    private static PdfSignature ReadCms(byte[] pdf, long[] range, byte[] contents, PdfSignature signature)
    {
        AsnReader contentInfo = new AsnReader(contents, AsnEncodingRules.BER).ReadSequence();
        string contentType = contentInfo.ReadObjectIdentifier();
        if (contentType != IdSignedData)
        {
            return signature with { Fault = SignatureFault.Cms, FaultMessage = $"The CMS content type is {contentType}, not SignedData." };
        }

        AsnReader signedData = contentInfo.ReadSequence(Context0).ReadSequence();
        _ = signedData.ReadEncodedValue(); // version
        _ = signedData.ReadEncodedValue(); // digestAlgorithms
        _ = signedData.ReadEncodedValue(); // encapContentInfo (detached: no content)
        List<byte[]> certificates = [];
        if (signedData.HasData && signedData.PeekTag().HasSameClassAndValue(Context0))
        {
            AsnReader set = signedData.ReadSetOf(Context0);
            while (set.HasData)
            {
                bool isCertificate = set.PeekTag().HasSameClassAndValue(Asn1Tag.Sequence);
                ReadOnlyMemory<byte> encoded = set.ReadEncodedValue();
                if (isCertificate)
                {
                    certificates.Add(encoded.ToArray());
                }
            }
        }

        if (signedData.HasData && signedData.PeekTag().HasSameClassAndValue(Context1))
        {
            _ = signedData.ReadEncodedValue(); // crls
        }

        AsnReader signerInfos = signedData.ReadSetOf();
        AsnReader signerInfo = signerInfos.ReadSequence();
        _ = signerInfo.ReadEncodedValue(); // version

        // The signer: issuer and serial number, or (version 3) a subject key identifier.
        byte[]? signerIssuer = null;
        byte[]? signerSerial = null;
        if (signerInfo.PeekTag().HasSameClassAndValue(Asn1Tag.Sequence))
        {
            AsnReader issuerAndSerial = signerInfo.ReadSequence();
            signerIssuer = issuerAndSerial.ReadEncodedValue().ToArray();
            signerSerial = issuerAndSerial.ReadIntegerBytes().ToArray();
        }
        else
        {
            _ = signerInfo.ReadEncodedValue();
        }

        string digestOid = signerInfo.ReadSequence().ReadObjectIdentifier();
        byte[]? signedAttributes = null;
        if (signerInfo.PeekTag().HasSameClassAndValue(Context0))
        {
            signedAttributes = signerInfo.ReadEncodedValue().ToArray();
        }

        AsnReader signatureAlgorithm = signerInfo.ReadSequence();
        string signatureOid = signatureAlgorithm.ReadObjectIdentifier();
        byte[] signatureValue = signerInfo.ReadOctetString();

        List<Certificate> decoded = [.. certificates.Select(Certificate.Decode)];
        Certificate? signer = decoded.FirstOrDefault(certificate => signerIssuer is not null && signerSerial is not null
                && certificate.IssuerDer.AsSpan().SequenceEqual(signerIssuer) && certificate.Serial.AsSpan().SequenceEqual(signerSerial))
            ?? (decoded.Count == 1 ? decoded[0] : null);

        HashAlgorithmName? digest = Hash(digestOid);
        signature = signature with
        {
            Signer = signer?.Info,
            CertificateCount = decoded.Count,
            DigestAlgorithm = digest is { } name ? HashLabel(name) : digestOid,
        };

        if (signedAttributes is null)
        {
            // Without signed attributes the signature is over the content's hash itself: rare in PDF, not checked here.
            return signature with { SignatureAlgorithm = signatureOid };
        }

        // The signer signed the attributes' DER as a SET OF: the same bytes, the [0] tag replaced by 0x31.
        byte[] signedSet = (byte[])signedAttributes.Clone();
        signedSet[0] = 0x31;
        List<string> attributeNames = [];
        byte[]? messageDigest = null;
        (HashAlgorithmName Hash, byte[] Value)? certificateHash = null;
        AsnReader attributes = new AsnReader(signedSet, AsnEncodingRules.BER).ReadSetOf();
        while (attributes.HasData)
        {
            AsnReader attribute = attributes.ReadSequence();
            string type = attribute.ReadObjectIdentifier();
            attributeNames.Add(AttributeName(type));
            AsnReader values = attribute.ReadSetOf();
            if (type == IdMessageDigest)
            {
                messageDigest = values.ReadOctetString();
            }
            else if (type == IdSigningCertificateV2)
            {
                // SigningCertificateV2 ::= SEQUENCE { certs SEQUENCE OF ESSCertIDv2, ... };
                // ESSCertIDv2 ::= SEQUENCE { hashAlgorithm DEFAULT sha256, certHash OCTET STRING, issuerSerial OPTIONAL }.
                AsnReader first = values.ReadSequence().ReadSequence().ReadSequence();
                string hashOid = first.PeekTag().HasSameClassAndValue(Asn1Tag.Sequence) ? first.ReadSequence().ReadObjectIdentifier() : IdSha256;
                if (Hash(hashOid) is { } hash)
                {
                    certificateHash = (hash, first.ReadOctetString());
                }
            }
        }

        SignatureCheck digestCheck = SignatureCheck.NotChecked;
        if (digest is { } digestName && messageDigest is not null)
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(digestName);
            hash.AppendData(pdf, (int)range[0], (int)range[1]);
            hash.AppendData(pdf, (int)range[2], (int)range[3]);
            digestCheck = hash.GetHashAndReset().AsSpan().SequenceEqual(messageDigest) ? SignatureCheck.Valid : SignatureCheck.Invalid;
        }

        SignatureCheck certificateCheck = SignatureCheck.NotChecked;
        if (signer is not null && certificateHash is { } expected)
        {
            certificateCheck = HashOf(expected.Hash, signer.Info.Der).AsSpan().SequenceEqual(expected.Value) ? SignatureCheck.Valid : SignatureCheck.Invalid;
        }

        (string Label, string? Algorithm, string? Hash) algorithm = SignatureAlgorithmOf(signatureOid, digest);
        return signature with
        {
            SignatureAlgorithm = algorithm.Label,
            SignedAttributes = attributeNames,
            Digest = digestCheck,
            CertificateHash = certificateCheck,
            WebCrypto = signer is null || algorithm.Algorithm is null || algorithm.Hash is null
                ? null
                : WebCryptoOf(algorithm.Algorithm, algorithm.Hash, signer, signatureValue, signedSet),
        };
    }

    private static WebCryptoInput? WebCryptoOf(string algorithm, string hash, Certificate signer, byte[] signatureValue, byte[] signedSet)
    {
        if (algorithm == "RSASSA-PKCS1-v1_5")
        {
            return signer.KeyOid == IdRsaEncryption ? new WebCryptoInput(algorithm, hash, null, signer.PublicKey, signatureValue, signedSet) : null;
        }

        (string Name, int Bytes)? curve = signer.CurveOid switch
        {
            "1.2.840.10045.3.1.7" => ("P-256", 32),
            "1.3.132.0.34" => ("P-384", 48),
            "1.3.132.0.35" => ("P-521", 66),
            _ => null,
        };
        return signer.KeyOid == IdEcPublicKey && curve is { } named && ToP1363(signatureValue, named.Bytes) is { } p1363
            ? new WebCryptoInput(algorithm, hash, named.Name, signer.PublicKey, p1363, signedSet)
            : null;
    }

    /// <summary>The signature algorithm's label, and its Web Crypto name and hash when Web Crypto can check it.</summary>
    private static (string Label, string? Algorithm, string? Hash) SignatureAlgorithmOf(string oid, HashAlgorithmName? digest)
    {
        HashAlgorithmName? hash = oid switch
        {
            "1.2.840.113549.1.1.11" or "1.2.840.10045.4.3.2" => HashAlgorithmName.SHA256,
            "1.2.840.113549.1.1.12" or "1.2.840.10045.4.3.3" => HashAlgorithmName.SHA384,
            "1.2.840.113549.1.1.13" or "1.2.840.10045.4.3.4" => HashAlgorithmName.SHA512,
            IdRsaEncryption or IdEcPublicKey => digest, // the key's OID alone: the hash is the digest algorithm
            _ => null,
        };
        string? family = oid switch
        {
            "1.2.840.113549.1.1.11" or "1.2.840.113549.1.1.12" or "1.2.840.113549.1.1.13" or IdRsaEncryption => "RSASSA-PKCS1-v1_5",
            "1.2.840.10045.4.3.2" or "1.2.840.10045.4.3.3" or "1.2.840.10045.4.3.4" or IdEcPublicKey => "ECDSA",
            _ => null,
        };
        if (family is null || hash is not { } name)
        {
            return (oid == "1.2.840.113549.1.1.10" ? "RSASSA-PSS" : oid, null, null);
        }

        string label = HashLabel(name);
        return (family == "ECDSA" ? $"ECDSA with {label}" : $"RSA PKCS #1 v1.5 with {label}", family, label);
    }

    private static HashAlgorithmName? Hash(string oid) => oid switch
    {
        IdSha256 => HashAlgorithmName.SHA256,
        "2.16.840.1.101.3.4.2.2" => HashAlgorithmName.SHA384,
        "2.16.840.1.101.3.4.2.3" => HashAlgorithmName.SHA512,
        _ => null,
    };

    private static string HashLabel(HashAlgorithmName hash) => hash.Name switch
    {
        "SHA256" => "SHA-256",
        "SHA384" => "SHA-384",
        "SHA512" => "SHA-512",
        _ => hash.Name ?? string.Empty,
    };

    private static byte[] HashOf(HashAlgorithmName hash, byte[] data) => hash.Name switch
    {
        "SHA384" => SHA384.HashData(data),
        "SHA512" => SHA512.HashData(data),
        _ => SHA256.HashData(data),
    };

    private static string AttributeName(string oid) => oid switch
    {
        IdContentType => "content-type",
        IdMessageDigest => "message-digest",
        IdSigningTime => "signing-time",
        IdSigningCertificate => "signing-certificate",
        IdSigningCertificateV2 => "signing-certificate-v2",
        "1.2.840.113549.1.9.52" => "cms-algorithm-protection",
        "1.2.840.113549.1.9.16.2.15" => "signature-policy-identifier",
        "1.2.840.113549.1.9.16.2.14" => "signature-time-stamp",
        _ => oid,
    };

    // ---------- The certificate ----------

    /// <summary>The parts of an X.509 certificate this page shows or needs.</summary>
    private sealed record Certificate(SignerCertificate Info, byte[] IssuerDer, byte[] Serial, byte[] PublicKey, string KeyOid, string? CurveOid)
    {
        public static Certificate Decode(byte[] der)
        {
            AsnReader certificate = new AsnReader(der, AsnEncodingRules.BER).ReadSequence();
            AsnReader tbs = certificate.ReadSequence();
            if (tbs.PeekTag().HasSameClassAndValue(Context0))
            {
                _ = tbs.ReadEncodedValue(); // [0] EXPLICIT version
            }

            byte[] serial = tbs.ReadIntegerBytes().ToArray();
            _ = tbs.ReadEncodedValue(); // signature algorithm
            byte[] issuer = tbs.ReadEncodedValue().ToArray();
            AsnReader validity = tbs.ReadSequence();
            DateTimeOffset notBefore = Time(validity);
            DateTimeOffset notAfter = Time(validity);
            byte[] subject = tbs.ReadEncodedValue().ToArray();
            byte[] publicKey = tbs.ReadEncodedValue().ToArray();

            AsnReader spki = new AsnReader(publicKey, AsnEncodingRules.BER).ReadSequence();
            AsnReader keyAlgorithm = spki.ReadSequence();
            string keyOid = keyAlgorithm.ReadObjectIdentifier();
            string? curveOid = keyOid == IdEcPublicKey && keyAlgorithm.HasData && keyAlgorithm.PeekTag().HasSameClassAndValue(Asn1Tag.ObjectIdentifier)
                ? keyAlgorithm.ReadObjectIdentifier()
                : null;
            string keyLabel = keyOid switch
            {
                IdRsaEncryption => $"RSA {RsaBits(spki.ReadBitString(out _))}",
                IdEcPublicKey => "ECDSA " + (curveOid switch
                {
                    "1.2.840.10045.3.1.7" => "P-256",
                    "1.3.132.0.34" => "P-384",
                    "1.3.132.0.35" => "P-521",
                    _ => curveOid ?? "?",
                }),
                _ => keyOid,
            };

            (string subjectText, string? commonName) = DistinguishedName(subject);
            SignerCertificate info = new(subjectText, DistinguishedName(issuer).Text, commonName, Convert.ToHexString(serial), notBefore, notAfter, keyLabel, der);
            return new Certificate(info, issuer, serial, publicKey, keyOid, curveOid);
        }

        private static DateTimeOffset Time(AsnReader reader) =>
            reader.PeekTag().HasSameClassAndValue(Asn1Tag.UtcTime) ? reader.ReadUtcTime() : reader.ReadGeneralizedTime();

        /// <summary>The size of an RSA modulus, in bits, from the RSAPublicKey in the key's BIT STRING.</summary>
        private static int RsaBits(byte[] rsaPublicKey)
        {
            ReadOnlySpan<byte> modulus = new AsnReader(rsaPublicKey, AsnEncodingRules.BER).ReadSequence().ReadIntegerBytes().Span;
            while (modulus.Length > 0 && modulus[0] == 0)
            {
                modulus = modulus[1..];
            }

            return modulus.IsEmpty ? 0 : ((modulus.Length - 1) * 8) + (8 - byte.LeadingZeroCount(modulus[0]));
        }
    }

    /// <summary>A Name as text, most specific part first ("CN=..., O=..., C=..."), and its CN.</summary>
    private static (string Text, string? CommonName) DistinguishedName(byte[] der)
    {
        List<string> parts = [];
        string? commonName = null;
        AsnReader name = new AsnReader(der, AsnEncodingRules.BER).ReadSequence();
        while (name.HasData)
        {
            AsnReader relative = name.ReadSetOf();
            while (relative.HasData)
            {
                AsnReader pair = relative.ReadSequence();
                string oid = pair.ReadObjectIdentifier();
                string value = DirectoryString(pair);
                string key = oid switch
                {
                    "2.5.4.3" => "CN",
                    "2.5.4.4" => "SN",
                    "2.5.4.5" => "SERIALNUMBER",
                    "2.5.4.6" => "C",
                    "2.5.4.7" => "L",
                    "2.5.4.8" => "ST",
                    "2.5.4.9" => "STREET",
                    "2.5.4.10" => "O",
                    "2.5.4.11" => "OU",
                    "2.5.4.12" => "T",
                    "2.5.4.42" => "G",
                    "2.5.4.97" => "organizationIdentifier",
                    "1.2.840.113549.1.9.1" => "E",
                    "0.9.2342.19200300.100.1.25" => "DC",
                    _ => oid,
                };
                if (key == "CN")
                {
                    commonName ??= value;
                }

                parts.Add($"{key}={(value.AsSpan().ContainsAny(",+;\"=") ? $"\"{value.Replace("\"", "\\\"", StringComparison.Ordinal)}\"" : value)}");
            }
        }

        parts.Reverse();
        return (string.Join(", ", parts), commonName);
    }

    /// <summary>An attribute value: any of the string types a certificate uses, else its DER in hexadecimal.</summary>
    private static string DirectoryString(AsnReader reader)
    {
        Asn1Tag tag = reader.PeekTag();
        if (tag.TagClass == TagClass.Universal)
        {
            UniversalTagNumber number = (UniversalTagNumber)tag.TagValue;
            if (number is UniversalTagNumber.UTF8String or UniversalTagNumber.PrintableString or UniversalTagNumber.IA5String
                or UniversalTagNumber.BMPString or UniversalTagNumber.T61String or UniversalTagNumber.VisibleString
                or UniversalTagNumber.NumericString)
            {
                return reader.ReadCharacterString(number);
            }
        }

        return "#" + Convert.ToHexString(reader.ReadEncodedValue().Span);
    }
}
