using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MoretusPDF.Pdf.Security;

namespace MoretusPDF.Tests;

/// <summary>
/// The AES-256 (R6) standard security handler: password validation per ISO 32000-2 Algorithms 11
/// and 12, /UE, /OE and /Perms, the /P mapping, SASLprep, the derived and drawn randomness, and
/// qpdf as the outside oracle for the Algorithm 2.B hash in both directions.
/// </summary>
public sealed class SecurityHandlerTests
{
    private static readonly byte[] ContentHash = SHA256.HashData("1 0 obj body"u8);

    private static readonly EncryptionOptions Defaults = new() { UserPassword = "u", OwnerPassword = "o" };

    [Fact]
    public void User_and_owner_passwords_validate_and_unwrap_the_same_file_key()
    {
        StandardSecurityHandler handler = new(Defaults, ContentHash);
        byte[] user = SaslPrep.Prepare("u");
        byte[] owner = SaslPrep.Prepare("o");

        Assert.Equal(48, handler.U.Length);
        Assert.Equal(48, handler.O.Length);
        Assert.Equal(32, handler.UE.Length);
        Assert.Equal(32, handler.OE.Length);
        Assert.Equal(32, handler.FileKey.Length);

        // Algorithm 11: hash(user, U validation salt) == U[0..32]; Algorithm 12: the same for O with U as udata.
        Assert.Equal(handler.U[..32], StandardSecurityHandler.Hash(user, handler.U.AsSpan(32, 8), []));
        Assert.Equal(handler.O[..32], StandardSecurityHandler.Hash(owner, handler.O.AsSpan(32, 8), handler.U));
        Assert.NotEqual(handler.U[..32], StandardSecurityHandler.Hash(owner, handler.U.AsSpan(32, 8), []));

        Assert.Equal(handler.FileKey, DecryptCbc(StandardSecurityHandler.Hash(user, handler.U.AsSpan(40, 8), []), handler.UE));
        Assert.Equal(handler.FileKey, DecryptCbc(StandardSecurityHandler.Hash(owner, handler.O.AsSpan(40, 8), handler.U), handler.OE));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Perms_decrypts_to_P_and_adb(bool encryptMetadata)
    {
        StandardSecurityHandler handler = new(Defaults with { AllowPrinting = false, EncryptMetadata = encryptMetadata }, ContentHash);

        using Aes aes = Aes.Create();
        aes.Key = handler.FileKey;
        byte[] perms = aes.DecryptEcb(handler.Perms, PaddingMode.None);

        Assert.Equal(handler.Permissions, BinaryPrimitives.ReadInt32LittleEndian(perms));
        Assert.Equal("FFFFFFFF", Convert.ToHexString(perms, 4, 4));
        Assert.Equal(encryptMetadata ? (byte)'T' : (byte)'F', perms[8]);
        Assert.Equal("adb"u8.ToArray(), perms[9..12]);
        Assert.Equal(encryptMetadata, handler.EncryptMetadata);
        Assert.Contains($"/EncryptMetadata {(encryptMetadata ? "true" : "false")} >>", handler.EncryptDictionary(), StringComparison.Ordinal);
    }

    [Fact]
    public void Permission_flags_follow_table_22()
    {
        EncryptionOptions none = Defaults with
        {
            AllowPrinting = false,
            AllowModification = false,
            AllowContentExtraction = false,
            AllowAnnotation = false,
            AllowFillingForms = false,
            AllowAssembly = false,
        };

        Assert.Equal(-4, StandardSecurityHandler.PermissionFlags(Defaults));
        Assert.Equal(-3392, StandardSecurityHandler.PermissionFlags(none));

        // Printing (bits 3 and 12) and extraction (bit 5) denied, the rest allowed.
        Assert.Equal(-4 - 4 - 2048 - 16, StandardSecurityHandler.PermissionFlags(Defaults with { AllowPrinting = false, AllowContentExtraction = false }));
        Assert.Equal(-4 - 8, StandardSecurityHandler.PermissionFlags(Defaults with { AllowModification = false }));
        Assert.Equal(-4 - 32, StandardSecurityHandler.PermissionFlags(Defaults with { AllowAnnotation = false }));
        Assert.Equal(-4 - 256, StandardSecurityHandler.PermissionFlags(Defaults with { AllowFillingForms = false }));
        Assert.Equal(-4 - 1024, StandardSecurityHandler.PermissionFlags(Defaults with { AllowAssembly = false }));
        Assert.Contains(" /P -3392 ", new StandardSecurityHandler(none, ContentHash).EncryptDictionary(), StringComparison.Ordinal);
    }

    [Fact]
    public void Encrypt_dictionary_and_catalog_entry_have_the_R6_shape()
    {
        StandardSecurityHandler handler = new(Defaults, ContentHash);
        string dictionary = handler.EncryptDictionary();

        Assert.Matches(
            "^<< /Filter /Standard /V 5 /R 6 /Length 256 /CF << /StdCF << /AuthEvent /DocOpen /CFM /AESV3 /Length 32 >> >> /StmF /StdCF /StrF /StdCF "
            + "/O <[0-9A-F]{96}> /U <[0-9A-F]{96}> /OE <[0-9A-F]{64}> /UE <[0-9A-F]{64}> /P -4 /Perms <[0-9A-F]{32}> /EncryptMetadata true >>$",
            dictionary);
        Assert.Contains($"/UE <{Convert.ToHexString(handler.UE)}>", dictionary, StringComparison.Ordinal);
        Assert.Equal(" /Extensions << /ADBE << /BaseVersion /1.7 /ExtensionLevel 8 >> >>", StandardSecurityHandler.CatalogEntry);
    }

    [Fact]
    public void Empty_owner_password_takes_the_user_password()
    {
        StandardSecurityHandler handler = new(new EncryptionOptions { UserPassword = "secret" }, ContentHash);

        Assert.Equal(handler.O[..32], StandardSecurityHandler.Hash("secret"u8, handler.O.AsSpan(32, 8), handler.U));
        Assert.Throws<ArgumentException>(() => new StandardSecurityHandler(new EncryptionOptions(), ContentHash));
        Assert.Throws<ArgumentException>(() => StandardSecurityHandler.PreparePasswords(new EncryptionOptions { OwnerPassword = string.Empty }));
    }

    [Theory]
    [InlineData("\u200B", "")]
    [InlineData("secret", "\u00AD")]
    [InlineData("\uFEFF", "owner")]
    public void A_password_SASLprep_reduces_to_nothing_is_refused(string user, string owner)
    {
        ArgumentException refused = Assert.Throws<ArgumentException>(
            () => StandardSecurityHandler.PreparePasswords(new EncryptionOptions { UserPassword = user, OwnerPassword = owner }));

        Assert.Contains("SASLprep", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Derived_salts_do_not_depend_on_the_passwords_but_the_file_key_does()
    {
        StandardSecurityHandler first = new(Defaults, ContentHash);
        StandardSecurityHandler otherUser = new(Defaults with { UserPassword = "v" }, ContentHash);
        StandardSecurityHandler otherOwner = new(Defaults with { OwnerPassword = "p" }, ContentHash);

        foreach (StandardSecurityHandler other in (StandardSecurityHandler[])[otherUser, otherOwner])
        {
            Assert.Equal(first.U[32..], other.U[32..]);
            Assert.Equal(first.O[32..], other.O[32..]);
            Assert.NotEqual(first.FileKey, other.FileKey);
        }
    }

    [Fact]
    public void Empty_user_password_with_an_owner_password_validates_the_empty_string()
    {
        StandardSecurityHandler handler = new(new EncryptionOptions { OwnerPassword = "o" }, ContentHash);

        Assert.Equal(handler.U[..32], StandardSecurityHandler.Hash([], handler.U.AsSpan(32, 8), []));
        Assert.Equal(handler.O[..32], StandardSecurityHandler.Hash("o"u8, handler.O.AsSpan(32, 8), handler.U));
    }

    [Fact]
    public void SaslPrep_maps_drops_and_truncates()
    {
        Assert.Equal("Abc 123~!"u8.ToArray(), SaslPrep.Prepare("Abc 123~!"));
        Assert.Equal("a b"u8.ToArray(), SaslPrep.Prepare("a\u00A0b"));
        Assert.Equal("a b"u8.ToArray(), SaslPrep.Prepare("a\u3000b"));
        Assert.Equal("ab"u8.ToArray(), SaslPrep.Prepare("a\u00ADb"));
        Assert.Equal("ab"u8.ToArray(), SaslPrep.Prepare("a\u200Bb"));
        Assert.Empty(SaslPrep.Prepare(string.Empty));

        Assert.Equal(127, SaslPrep.Prepare(new string('x', 200)).Length);
        Assert.Equal(Encoding.ASCII.GetBytes(new string('x', 127)), SaslPrep.Prepare(new string('x', 200)));
    }

    [Theory]
    [InlineData("a\u0007b")]
    [InlineData("tab\there")]
    [InlineData("del\u007F")]
    [InlineData("c1\u0085")]
    [InlineData("private\uE000")]
    [InlineData("rtl\u200F")]
    [InlineData("nonchar\uFFFE")]
    [InlineData("nonchar\uFDD0")]
    [InlineData("replacement\uFFFD")]
    [InlineData("idc\u2FF0")]
    [InlineData("lone\uD800")]
    public void SaslPrep_refuses_prohibited_characters(string password)
    {
        Assert.Throws<ArgumentException>(() => SaslPrep.Prepare(password, FakeNfkc));
    }

    [Theory]
    [InlineData("\U000E0001")]
    [InlineData("\U0001FFFF")]
    [InlineData("\U000F0000")]
    public void SaslPrep_refuses_prohibited_supplementary_characters(string password)
    {
        Assert.Throws<ArgumentException>(() => SaslPrep.Prepare(password, FakeNfkc));
    }

    [Fact]
    public void SaslPrep_normalises_non_ASCII_to_NFKC_when_the_runtime_can()
    {
        if ("\uFB01".Normalize(NormalizationForm.FormKC) == "fi")
        {
            Assert.Equal("fi"u8.ToArray(), SaslPrep.Prepare("\uFB01"));
            Assert.Equal(Encoding.UTF8.GetBytes("\u00E9t\u00E9"), SaslPrep.Prepare("e\u0301te\u0301"));

            // 100 two-byte characters: cut to 127 bytes, inside the last sequence, as the standard says.
            Assert.Equal(Encoding.UTF8.GetBytes(new string('\u00E9', 100))[..127], SaslPrep.Prepare(new string('\u00E9', 100)));
        }
        else
        {
            Assert.Throws<NotSupportedException>(() => SaslPrep.Prepare("\uFB01"));
        }
    }

    [Fact]
    public void SaslPrep_without_normalisation_data_refuses_only_non_ASCII()
    {
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => SaslPrep.Prepare("p\u00E4ss", Identity));
        Assert.Contains("globalization-invariant", error.Message, StringComparison.Ordinal);

        // ASCII needs no normalisation, even after mapping a non-ASCII space.
        Assert.Equal("a b"u8.ToArray(), SaslPrep.Prepare("a\u00A0b", Identity));
        Assert.Equal("pass"u8.ToArray(), SaslPrep.Prepare("pass", Identity));
    }

    [Fact]
    public void Derived_randomness_is_deterministic_and_sensitive_to_every_input()
    {
        StandardSecurityHandler first = new(Defaults, ContentHash);
        StandardSecurityHandler second = new(Defaults, ContentHash);

        Assert.Equal(first.EncryptDictionary(), second.EncryptDictionary());
        Assert.Equal(first.Encrypt(7, "text"u8), second.Encrypt(7, "text"u8));

        StandardSecurityHandler[] changed =
        [
            new(Defaults with { UserPassword = "v" }, ContentHash),
            new(Defaults with { OwnerPassword = "p" }, ContentHash),
            new(Defaults with { AllowPrinting = false }, ContentHash),
            new(Defaults with { EncryptMetadata = false }, ContentHash),
            new(Defaults, SHA256.HashData("1 0 obj bodz"u8)),
        ];

        foreach (StandardSecurityHandler other in changed)
        {
            Assert.NotEqual(first.FileKey, other.FileKey);
            Assert.NotEqual(first.UE, other.UE);
        }
    }

    [Fact]
    public void Derived_ivs_depend_on_object_and_ordinal_not_on_call_order()
    {
        StandardSecurityHandler forward = new(Defaults, ContentHash);
        StandardSecurityHandler backward = new(Defaults, ContentHash);

        byte[] a0 = forward.Encrypt(1, "a"u8);
        byte[] a1 = forward.Encrypt(1, "a"u8);
        byte[] b0 = forward.Encrypt(2, "a"u8);

        Assert.Equal(b0, backward.Encrypt(2, "a"u8));
        Assert.Equal(a0, backward.Encrypt(1, "a"u8));
        Assert.Equal(a1, backward.Encrypt(1, "a"u8));
        Assert.NotEqual(a0[..16], a1[..16]);
        Assert.NotEqual(a0[..16], b0[..16]);

        byte[] message = new byte[10];
        "iv"u8.CopyTo(message);
        BinaryPrimitives.WriteInt32LittleEndian(message.AsSpan(2), 1);
        BinaryPrimitives.WriteInt32LittleEndian(message.AsSpan(6), 1);
        Assert.Equal(HMACSHA256.HashData(forward.FileKey, message)[..16], a1[..16]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(1000)]
    public void Encrypt_writes_the_iv_then_padded_cbc(int length)
    {
        StandardSecurityHandler handler = new(Defaults, ContentHash);
        byte[] plain = [.. Enumerable.Range(0, length).Select(i => (byte)i)];

        byte[] encrypted = handler.Encrypt(3, plain);

        Assert.Equal(16 + ((length / 16) + 1) * 16, encrypted.Length);
        using Aes aes = Aes.Create();
        aes.Key = handler.FileKey;
        Assert.Equal(plain, aes.DecryptCbc(encrypted.AsSpan(16), encrypted.AsSpan(0, 16), PaddingMode.PKCS7));
    }

    [Fact]
    public void Caller_randomness_is_drawn_in_the_documented_order()
    {
        using CountingRandom source = new();
        StandardSecurityHandler handler = new(Defaults with { Randomness = source }, ContentHash);
        byte[] iv = handler.Encrypt(9, "x"u8)[..16];

        byte[] expected = [.. Enumerable.Range(0, 84).Select(i => (byte)i)];
        Assert.Equal(expected[..32], handler.FileKey);
        Assert.Equal(expected[32..48], handler.U[32..]);
        Assert.Equal(expected[48..64], handler.O[32..]);
        Assert.Equal(expected[68..84], iv);

        using Aes aes = Aes.Create();
        aes.Key = handler.FileKey;
        Assert.Equal(expected[64..68], aes.DecryptEcb(handler.Perms, PaddingMode.None)[12..]);
    }

    [Fact]
    public void A_fixed_caller_source_gives_the_same_output_twice_and_ignores_the_content_hash()
    {
        using CountingRandom firstSource = new();
        using CountingRandom secondSource = new();
        StandardSecurityHandler first = new(Defaults with { Randomness = firstSource }, ContentHash);
        StandardSecurityHandler second = new(Defaults with { Randomness = secondSource }, SHA256.HashData("other"u8));

        Assert.Equal(first.EncryptDictionary(), second.EncryptDictionary());
        Assert.Equal(first.Encrypt(4, "s"u8), second.Encrypt(4, "s"u8));
        Assert.NotEqual(new StandardSecurityHandler(Defaults, ContentHash).FileKey, first.FileKey);

        using RandomNumberGenerator fresh = RandomNumberGenerator.Create();
        Assert.NotEqual(first.FileKey, new StandardSecurityHandler(Defaults with { Randomness = fresh }, ContentHash).FileKey);
    }

    [Fact]
    public void The_managed_AES_path_gives_the_same_handler()
    {
        StandardSecurityHandler platform = new(Defaults, ContentHash);
        byte[] platformData = platform.Encrypt(5, "stream"u8);
        using (AesCipher.ForceManaged())
        {
            StandardSecurityHandler managed = new(Defaults, ContentHash);
            Assert.Equal(platform.EncryptDictionary(), managed.EncryptDictionary());
            Assert.Equal(platformData, managed.Encrypt(5, "stream"u8));
        }
    }

    [Fact]
    public void Hash_validates_the_U_O_UE_and_Perms_qpdf_writes()
    {
        string path = TempPath();
        try
        {
            Qpdf("--empty", "--encrypt", "u", "o", "256", "--", path);
            string file = Encoding.Latin1.GetString(File.ReadAllBytes(path));
            byte[] u = Entry(file, "U");
            byte[] o = Entry(file, "O");
            byte[] fileKey = Convert.FromHexString(Regex.Match(Qpdf("--show-encryption", "--show-encryption-key", "--password=u", path), "Encryption key = ([0-9a-fA-F]{64})").Groups[1].Value);

            Assert.Equal(u[..32], StandardSecurityHandler.Hash("u"u8, u.AsSpan(32, 8), []));
            Assert.Equal(o[..32], StandardSecurityHandler.Hash("o"u8, o.AsSpan(32, 8), u));
            Assert.Equal(fileKey, DecryptCbc(StandardSecurityHandler.Hash("u"u8, u.AsSpan(40, 8), []), Entry(file, "UE")));
            Assert.Equal(fileKey, DecryptCbc(StandardSecurityHandler.Hash("o"u8, o.AsSpan(40, 8), u), Entry(file, "OE")));

            using Aes aes = Aes.Create();
            aes.Key = fileKey;
            byte[] perms = aes.DecryptEcb(Entry(file, "Perms"), PaddingMode.None);
            Assert.Equal(-4, BinaryPrimitives.ReadInt32LittleEndian(perms));
            Assert.Equal("adb"u8.ToArray(), perms[9..12]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Qpdf_accepts_the_handler_encrypt_dictionary()
    {
        StandardSecurityHandler handler = new(Defaults with { AllowPrinting = false, AllowContentExtraction = false }, ContentHash);
        string path = TempPath();
        try
        {
            File.WriteAllBytes(path, SmallEncryptedPdf(handler));
            string key = Convert.ToHexString(handler.FileKey);

            Assert.Contains($"Encryption key = {key}", Qpdf("--show-encryption", "--show-encryption-key", "--password=u", path), StringComparison.OrdinalIgnoreCase);
            string owner = Qpdf("--show-encryption", "--show-encryption-key", "--password=o", path);
            Assert.Contains($"Encryption key = {key}", owner, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("R = 6", owner, StringComparison.Ordinal);
            Assert.Contains("P = -2072", owner, StringComparison.Ordinal);
            Assert.Contains("print high resolution: not allowed", owner, StringComparison.Ordinal);
            Assert.Contains("extract for any purpose: not allowed", owner, StringComparison.Ordinal);
            Assert.Contains("modify document assembly: allowed", owner, StringComparison.Ordinal);
            Qpdf("--check", "--password=u", path);
            Assert.Contains("/Title (Hello R6)", Qpdf("--password=u", "--show-object=5", path), StringComparison.Ordinal);
            Assert.Equal("0 0 m 10 10 l S", Qpdf("--password=o", "--show-object=4", "--filtered-stream-data", path));
            Assert.NotEqual(0, RunQpdf("--check", "--password=wrong", path).ExitCode);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>A runtime without normalisation data: the input comes back unchanged.</summary>
    private static string Identity(string text) => text;

    /// <summary>Just enough NFKC to pass the probe, so the prohibited-output checks run on any runtime.</summary>
    private static string FakeNfkc(string text) => text == "\uFB01" ? "fi" : text;

    private static byte[] DecryptCbc(byte[] key, byte[] data)
    {
        using Aes aes = Aes.Create();
        aes.Key = key;
        return aes.DecryptCbc(data, new byte[16], PaddingMode.None);
    }

    private static byte[] Entry(string file, string key) =>
        Convert.FromHexString(Regex.Match(file, $"/{key} <([0-9a-fA-F]+)>").Groups[1].Value);

    private static string TempPath()
    {
        Directory.CreateDirectory(Assets.OutputDirectory);
        return Path.Combine(Assets.OutputDirectory, $"r6-{Environment.ProcessId}-{Guid.NewGuid():N}.pdf");
    }

    /// <summary>
    /// One empty page with an encrypted content stream (object 4), an /Info with an encrypted title
    /// (object 5) and the handler's /Encrypt dictionary (object 6).
    /// </summary>
    private static byte[] SmallEncryptedPdf(StandardSecurityHandler handler)
    {
        byte[] content = handler.Encrypt(4, "0 0 m 10 10 l S"u8);
        string title = Convert.ToHexString(handler.Encrypt(5, "Hello R6"u8));
        byte[][] bodies =
        [
            Encoding.ASCII.GetBytes($"<< /Type /Catalog /Pages 2 0 R{StandardSecurityHandler.CatalogEntry} >>"),
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>"u8.ToArray(),
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /Resources << >> /Contents 4 0 R >>"u8.ToArray(),
            [.. Encoding.ASCII.GetBytes($"<< /Length {content.Length.ToString(CultureInfo.InvariantCulture)} >>\nstream\n"), .. content, .. "\nendstream"u8],
            Encoding.ASCII.GetBytes($"<< /Title <{title}> >>"),
            Encoding.ASCII.GetBytes(handler.EncryptDictionary()),
        ];
        using MemoryStream pdf = new();
        pdf.Write("%PDF-1.7\n"u8);
        List<long> offsets = [];
        for (int i = 0; i < bodies.Length; i++)
        {
            offsets.Add(pdf.Position);
            pdf.Write(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n")));
            pdf.Write(bodies[i]);
            pdf.Write("\nendobj\n"u8);
        }

        StringBuilder trailer = new();
        trailer.Append(CultureInfo.InvariantCulture, $"xref\n0 {bodies.Length + 1}\n0000000000 65535 f\r\n");
        offsets.ForEach(offset => trailer.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n\r\n"));
        string id = new('A', 32);
        trailer.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {bodies.Length + 1} /Root 1 0 R /Info 5 0 R /Encrypt 6 0 R /ID [<{id}> <{id}>] >>\nstartxref\n{pdf.Position}\n%%EOF\n");
        pdf.Write(Encoding.ASCII.GetBytes(trailer.ToString()));
        return pdf.ToArray();
    }

    private static string Qpdf(params string[] arguments)
    {
        (int exitCode, string output) = RunQpdf(arguments);
        Assert.True(exitCode == 0, $"qpdf {string.Join(' ', arguments)} exit code {exitCode}: {output}");
        return output;
    }

    private static (int ExitCode, string Output) RunQpdf(params string[] arguments)
    {
        if (PdfValidation.QpdfPath is not string qpdf)
        {
            Assert.SkipWhen(Environment.GetEnvironmentVariable("MORETUS_REQUIRE_QPDF") != "1", "qpdf is not on PATH");
            Assert.Fail("qpdf is required (MORETUS_REQUIRE_QPDF=1) but is not on PATH");
            return default;
        }

        ProcessStartInfo start = new(qpdf) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(TimeSpan.FromMinutes(1)), "qpdf timed out");
        return (process.ExitCode, stdout.Result + stderr.Result);
    }

    /// <summary>A deterministic source: 0, 1, 2, … 255, 0, …</summary>
    private sealed class CountingRandom : RandomNumberGenerator
    {
        private byte next;

        public override void GetBytes(byte[] data)
        {
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = next++;
            }
        }
    }
}
