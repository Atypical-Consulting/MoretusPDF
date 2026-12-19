using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;

namespace MoretusPDF.Tests;

/// <summary>
/// AES-256 encryption through the public API: <see cref="DocumentSettings.Encryption"/>, <see cref="MergeOptions.Encryption"/>
/// and <see cref="DocumentOperation"/>, plus the passwords that open encrypted sources (<see cref="MergeOptions.BasePassword"/>,
/// <see cref="MergeDocument.Password"/>, <see cref="DocumentOperation.FromBinaryData"/>). Checked with qpdf and PdfPig.
/// </summary>
public sealed partial class EncryptionTests
{
    private const string Encrypted = "The document is encrypted and requires a password.";

    private const string MissingPassword =
        "The base document cannot be read: it is encrypted and no password was given (MergeOptions.BasePassword, or the DocumentOperation password).";

    private const string WrongPassword =
        "The base document cannot be read: it is encrypted and the password given (MergeOptions.BasePassword, or the DocumentOperation password) is wrong.";

    [Fact]
    public void A_generated_document_needs_a_password_and_opens_with_either_one()
    {
        byte[] plain = Report().GeneratePdf();
        byte[] encrypted = Report(new() { UserPassword = "u", OwnerPassword = "o" }).GeneratePdf();

        byte[] decrypted = CheckEncrypted("encryption-generated.pdf", encrypted);
        Assert.Equal(Pdf.PageTexts(plain), Pdf.PageTexts(decrypted));

        foreach (string password in new[] { "u", "o" })
        {
            using PdfDocument document = PdfDocument.Open(encrypted, new ParsingOptions { Password = password, UseLenientParsing = false });
            Assert.Equal(2, document.NumberOfPages);
            Assert.Equal(Pdf.PageTexts(plain), [.. document.GetPages().Select(page => page.Text)]);
        }

        Assert.Throws<PdfDocumentEncryptedException>(() =>
        {
            using PdfDocument document = PdfDocument.Open(encrypted, new ParsingOptions { UseLenientParsing = false });
            _ = document.GetPage(1).Text;
        });
    }

    [Fact]
    public void Qpdf_reports_revision_6_aes_and_the_restricted_permissions()
    {
        byte[] pdf = Report(new() { UserPassword = "u", OwnerPassword = "o", AllowPrinting = false, AllowContentExtraction = false }).GeneratePdf();
        Assets.SaveEncrypted("encryption-permissions.pdf", pdf, "u");
        string shown = PdfValidation.QpdfShowEncryption(Path.Combine(Assets.OutputDirectory, "encryption-permissions.pdf"), "u");

        Assert.Contains("R = 6", shown, StringComparison.Ordinal);
        Assert.Contains("stream encryption method: AESv3", shown, StringComparison.Ordinal);
        Assert.Contains("string encryption method: AESv3", shown, StringComparison.Ordinal);
        Assert.Contains("print low resolution: not allowed", shown, StringComparison.Ordinal);
        Assert.Contains("print high resolution: not allowed", shown, StringComparison.Ordinal);
        Assert.Contains("extract for any purpose: not allowed", shown, StringComparison.Ordinal);
        Assert.Contains("modify document assembly: allowed", shown, StringComparison.Ordinal);
        Assert.Contains("modify forms: allowed", shown, StringComparison.Ordinal);
        Assert.Contains("modify annotations: allowed", shown, StringComparison.Ordinal);
        Assert.Contains("modify other: allowed", shown, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, -4)]
    [InlineData(false, -3392)]
    public void Permission_flags_are_minus_4_when_all_allowed_and_minus_3392_when_all_denied(bool allowed, int expected)
    {
        DocumentOperation.Encryption256Bit encryption = new()
        {
            UserPassword = "u",
            OwnerPassword = "o",
            AllowPrinting = allowed,
            AllowContentExtraction = allowed,
            AllowAnnotation = allowed,
            AllowModification = allowed,
            AllowFillingForms = allowed,
            AllowAssembly = allowed,
        };
        byte[] pdf = Report(encryption).GeneratePdf();
        string name = $"encryption-p-{(allowed ? "allowed" : "denied")}.pdf";
        Assets.SaveEncrypted(name, pdf, "u");

        Assert.Contains($"/P {expected} ", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
        Assert.Contains($"P = {expected}", PdfValidation.QpdfShowEncryption(Path.Combine(Assets.OutputDirectory, name), "u"), StringComparison.Ordinal);
    }

    [Fact]
    public void Output_is_deterministic_and_the_file_key_follows_passwords_permissions_and_content()
    {
        static DocumentOperation.Encryption256Bit Settings() => new() { UserPassword = "u", OwnerPassword = "o" };
        byte[] first = Report(Settings()).GeneratePdf();
        byte[] second = Report(Settings()).GeneratePdf();
        Assert.Equal(first, second);

        string key = FileKey(first);
        DocumentOperation.Encryption256Bit otherPassword = Settings();
        otherPassword.OwnerPassword = "p";
        DocumentOperation.Encryption256Bit otherPermission = Settings();
        otherPermission.AllowAssembly = false;
        Assert.NotEqual(key, FileKey(Report(otherPassword).GeneratePdf()));
        Assert.NotEqual(key, FileKey(Report(otherPermission).GeneratePdf()));
        Assert.NotEqual(key, FileKey(Report(Settings(), body: "Quarterly figurez").GeneratePdf()));
    }

    [Fact]
    public void An_injected_deterministic_source_gives_identical_bytes_and_a_fresh_source_different_ones()
    {
        byte[] first = Report(new() { UserPassword = "u", OwnerPassword = "o", Randomness = new CountingRandom() }).GeneratePdf();
        byte[] second = Report(new() { UserPassword = "u", OwnerPassword = "o", Randomness = new CountingRandom() }).GeneratePdf();
        Assert.Equal(first, second);

        using RandomNumberGenerator random = RandomNumberGenerator.Create();
        byte[] fresh1 = Report(new() { UserPassword = "u", OwnerPassword = "o", Randomness = random }).GeneratePdf();
        byte[] fresh2 = Report(new() { UserPassword = "u", OwnerPassword = "o", Randomness = random }).GeneratePdf();
        Assert.NotEqual(fresh1, fresh2);
        CheckEncrypted("encryption-fresh-1.pdf", fresh1);
        CheckEncrypted("encryption-fresh-2.pdf", fresh2);
    }

    [Fact]
    public void PDFA_and_encryption_together_throw_before_the_document_is_composed()
    {
        bool composed = false;
        Document document = Report(new() { UserPassword = "u" }, conformance: PDFA_Conformance.PDFA_2B, composed: () => composed = true);

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => document.GeneratePdf());
        Assert.Equal("PDF/A (ISO 19005) forbids encryption: set DocumentSettings.PDFA_Conformance to None or remove DocumentSettings.Encryption.", exception.Message);
        Assert.False(composed);
    }

    [Fact]
    public void Missing_passwords_throw_before_the_document_is_composed()
    {
        bool composed = false;
        Document document = Report(new() { UserPassword = null!, OwnerPassword = string.Empty }, composed: () => composed = true);

        Assert.Throws<ArgumentException>(() => document.GeneratePdf());
        Assert.False(composed);
        Assert.Throws<ArgumentException>(() => PdfMerger.Merge(Report().GeneratePdf(), [], new MergeOptions { Encryption = new() }));
    }

    [Fact]
    public void An_empty_user_password_opens_without_a_password_but_keeps_the_restrictions()
    {
        byte[] pdf = Report(new() { OwnerPassword = "o", AllowModification = false }).GeneratePdf();
        byte[] decrypted = Assets.SaveEncrypted("encryption-owner-only.pdf", pdf, "o");
        string path = Path.Combine(Assets.OutputDirectory, "encryption-owner-only.pdf");

        PdfValidation.QpdfCheck(path, string.Empty);
        Assert.Contains("modify other: not allowed", PdfValidation.QpdfShowEncryption(path, string.Empty), StringComparison.Ordinal);
        Assert.Equal(Pdf.PageTexts(Report().GeneratePdf()), Pdf.PageTexts(decrypted));

        // An owner-only source is imported by a merge without any password, as before.
        MergeResult merged = PdfMerger.Merge(Report().GeneratePdf(), [new MergeGroup(null, [pdf])]);
        Assert.Empty(merged.Skipped);
        Assets.Save("encryption-owner-only-merged.pdf", merged.Pdf);
    }

    [Fact]
    public void A_merge_result_is_encrypted()
    {
        byte[] first = Report().GeneratePdf();
        byte[] second = Report(body: "Annual figures").GeneratePdf();
        byte[] plain = PdfMerger.Merge(first, [new MergeGroup(null, [second], "Annual")]).Pdf;
        MergeResult encrypted = PdfMerger.Merge(first, [new MergeGroup(null, [second], "Annual")], new MergeOptions { Encryption = new() { UserPassword = "u", OwnerPassword = "o" } });

        Assert.Empty(encrypted.Skipped);
        byte[] decrypted = CheckEncrypted("encryption-merge.pdf", encrypted.Pdf);
        Assert.Equal(Pdf.PageTexts(plain), Pdf.PageTexts(decrypted));
    }

    [Fact]
    public void A_source_password_makes_a_protected_document_importable()
    {
        byte[] main = Report().GeneratePdf();
        byte[] secret = Report(new() { UserPassword = "secret", OwnerPassword = "owner" }, body: "Protected figures").GeneratePdf();
        MergeDocument[] items =
        [
            new(secret) { Password = "secret" },
            new(secret),
            new(secret) { Password = "wrong" },
            new(secret, PageSelection.Of(1)) { Password = "owner" },
        ];

        MergeResult result = PdfMerger.Merge(main, [MergeGroup.From(null, items, "Protected")]);

        Assert.Equal([1, 2], result.Skipped.Select(skipped => skipped.Position));
        Assert.All(result.Skipped, skipped => Assert.Equal(Encrypted, skipped.Reason));
        Assets.Save("encryption-merge-protected-source.pdf", result.Pdf);
        IReadOnlyList<string> texts = Pdf.PageTexts(result.Pdf);
        Assert.Equal(5, texts.Count);
        Assert.Contains("Protected figures", texts[2], StringComparison.Ordinal);
        Assert.Contains("Protected figures", texts[4], StringComparison.Ordinal);
    }

    [Fact]
    public void The_base_password_opens_an_encrypted_base_document_and_a_wrong_one_throws()
    {
        byte[] secret = Report(new() { UserPassword = "secret", OwnerPassword = "owner" }).GeneratePdf();

        byte[] opened = PdfMerger.Merge(secret, [], new MergeOptions { BasePassword = "secret" }).Pdf;
        Assets.Save("encryption-merge-base-password.pdf", opened);
        Assert.Equal(Pdf.PageTexts(Report().GeneratePdf()), Pdf.PageTexts(opened));

        InvalidDataException wrong = Assert.Throws<InvalidDataException>(() => PdfMerger.Merge(secret, [], new MergeOptions { BasePassword = "wrong" }));
        Assert.Contains(WrongPassword, wrong.Message, StringComparison.Ordinal);
        Assert.IsType<PdfDocumentEncryptedException>(wrong.InnerException);

        InvalidDataException missing = Assert.Throws<InvalidDataException>(() => PdfMerger.Merge(secret, []));
        Assert.Contains(MissingPassword, missing.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DocumentOperation_encrypts_bytes()
    {
        byte[] plain = Report().GeneratePdf();
        byte[] encrypted = DocumentOperation.FromBinaryData(plain)
            .Encrypt(new() { UserPassword = "u", OwnerPassword = "o" })
            .Save();

        byte[] decrypted = CheckEncrypted("encryption-operation.pdf", encrypted);
        Assert.Equal(Pdf.PageTexts(plain), Pdf.PageTexts(decrypted));
    }

    [Fact]
    public void DocumentOperation_save_keeps_the_information_dictionary_but_not_the_xmp_packet()
    {
        byte[] source = Report(conformance: PDFA_Conformance.PDFA_2B)
            .WithMetadata(new DocumentMetadata
            {
                Title = "Archived report",
                Author = "Christophe Plantin",
                TimeProvider = new FixedClock(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero)),
            })
            .GeneratePdf();
        using (PdfDocument original = PdfDocument.Open(source))
        {
            Assert.True(original.TryGetXmpMetadata(out _));
        }

        byte[] saved = DocumentOperation.FromBinaryData(source).Save();
        Assets.Save("encryption-operation-saved.pdf", saved);

        using PdfDocument document = PdfDocument.Open(saved, new ParsingOptions { UseLenientParsing = false });
        Assert.Equal("Archived report", document.Information.Title);
        Assert.Equal("Christophe Plantin", document.Information.Author);
        Assert.False(document.TryGetXmpMetadata(out _));
        Assert.DoesNotContain("/Metadata", Encoding.Latin1.GetString(saved), StringComparison.Ordinal);
        Assert.DoesNotContain("/Encrypt", Encoding.Latin1.GetString(saved), StringComparison.Ordinal);
        Assert.Equal(Pdf.PageTexts(source), Pdf.PageTexts(saved));
    }

    [Fact]
    public void Unencrypted_metadata_is_declared_in_the_encryption_dictionary()
    {
        byte[] pdf = Report(new() { UserPassword = "u", EncryptMetadata = false }).GeneratePdf();
        string text = Encoding.Latin1.GetString(pdf);

        // Generated documents carry XMP only for PDF/A, which cannot be encrypted: no metadata stream to keep in clear.
        Assert.Contains("/EncryptMetadata false", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/EncryptMetadata true", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/Type /Metadata", text, StringComparison.Ordinal);

        byte[] decrypted = Assets.SaveEncrypted("encryption-metadata-in-clear.pdf", pdf, "u");
        string path = Path.Combine(Assets.OutputDirectory, "encryption-metadata-in-clear.pdf");
        PdfValidation.QpdfCheck(path, "u");
        string shown = PdfValidation.QpdfShowEncryption(path, "u");
        Assert.Contains("R = 6", shown, StringComparison.Ordinal);
        Assert.Contains("stream encryption method: AESv3", shown, StringComparison.Ordinal);
        Assert.Equal(Pdf.PageTexts(Report().GeneratePdf()), Pdf.PageTexts(decrypted));
        Assert.Contains("/EncryptMetadata true", Encoding.Latin1.GetString(Report(new() { UserPassword = "u" }).GeneratePdf()), StringComparison.Ordinal);
    }

    [Fact]
    public void DocumentOperation_encrypts_a_file_and_the_last_encryption_wins()
    {
        Assets.Save("encryption-operation-source.pdf", Report().GeneratePdf());
        string source = Path.Combine(Assets.OutputDirectory, "encryption-operation-source.pdf");
        string target = Assets.Pending(Path.Combine(Assets.OutputDirectory, "encryption-operation-file.pdf"));
        byte[] saved;
        try
        {
            DocumentOperation.LoadFile(source)
                .Encrypt(new() { UserPassword = "first" })
                .Encrypt(new() { UserPassword = "u", OwnerPassword = "o" })
                .Save(target);
            saved = File.ReadAllBytes(target);
        }
        finally
        {
            File.Delete(target);
        }

        byte[] decrypted = CheckEncrypted("encryption-operation-file.pdf", saved);
        Assert.Equal(Pdf.PageTexts(File.ReadAllBytes(source)), Pdf.PageTexts(decrypted));
        Assert.NotEqual(0, PdfValidation.Qpdf("--check", "--password=first", Path.Combine(Assets.OutputDirectory, "encryption-operation-file.pdf")).ExitCode);
    }

    [Fact]
    public void DocumentOperation_opens_an_encrypted_source_with_its_password()
    {
        byte[] secret = Report(new() { UserPassword = "secret", OwnerPassword = "owner" }).GeneratePdf();

        byte[] clear = DocumentOperation.FromBinaryData(secret, "secret").Save();
        Assets.Save("encryption-operation-decrypted.pdf", clear);
        Assert.Equal(Pdf.PageTexts(Report().GeneratePdf()), Pdf.PageTexts(clear));

        byte[] reencrypted = DocumentOperation.FromBinaryData(secret, "owner").Encrypt(new() { UserPassword = "u", OwnerPassword = "o" }).Save();
        CheckEncrypted("encryption-operation-reencrypted.pdf", reencrypted);

        InvalidDataException missing = Assert.Throws<InvalidDataException>(() => DocumentOperation.FromBinaryData(secret).Save());
        Assert.Contains(MissingPassword, missing.Message, StringComparison.Ordinal);
        InvalidDataException wrong = Assert.Throws<InvalidDataException>(() => DocumentOperation.FromBinaryData(secret, "wrong").Save());
        Assert.Contains(WrongPassword, wrong.Message, StringComparison.Ordinal);
        Assert.IsType<PdfDocumentEncryptedException>(wrong.InnerException);
        Assert.Throws<InvalidDataException>(() => DocumentOperation.FromBinaryData("not a pdf"u8.ToArray()).Save());
    }

    [Fact]
    public void DocumentOperation_rejects_null_arguments()
    {
        Assert.Throws<ArgumentNullException>(() => DocumentOperation.FromBinaryData(null!));
        Assert.Throws<ArgumentNullException>(() => DocumentOperation.FromBinaryData([]).Encrypt(null!));
        Assert.Throws<ArgumentException>(() => DocumentOperation.LoadFile(string.Empty));
        Assert.Throws<ArgumentException>(() => DocumentOperation.FromBinaryData([]).Save(string.Empty));
    }

    [Theory]
    [InlineData("\uFF50\uFF41\uFF53\uFF53")]
    [InlineData("cafe\u0301")]
    [InlineData("a\u00A0b")]
    public void A_password_SASLprep_changes_reopens_the_file_it_encrypted(string password)
    {
        byte[] secret = Report(new() { UserPassword = password }).GeneratePdf();

        byte[] clear = DocumentOperation.FromBinaryData(secret, password).Save();

        Assert.Equal(Pdf.PageTexts(Report().GeneratePdf()), Pdf.PageTexts(clear));
    }

    [Fact]
    public void Encryption_settings_default_to_every_permission_allowed()
    {
        DocumentOperation.Encryption256Bit encryption = new();

        Assert.Equal(string.Empty, encryption.UserPassword);
        Assert.Equal(string.Empty, encryption.OwnerPassword);
        Assert.True(encryption.AllowPrinting && encryption.AllowContentExtraction && encryption.AllowAnnotation);
        Assert.True(encryption.AllowModification && encryption.AllowFillingForms && encryption.AllowAssembly);
        Assert.True(encryption.EncryptMetadata);
        Assert.Null(encryption.Randomness);
        Assert.Null(new DocumentSettings().Encryption);
    }

    /// <summary>
    /// Saves an encrypted PDF whose passwords are "u" and "o" and checks acceptance criteria 1 and 2: qpdf --check
    /// with either password, --requires-password, a wrong password refused, and the decrypted copy fully valid.
    /// </summary>
    private static byte[] CheckEncrypted(string name, byte[] pdf)
    {
        byte[] decrypted = Assets.SaveEncrypted(name, pdf, "u");
        string path = Path.Combine(Assets.OutputDirectory, name);
        PdfValidation.QpdfCheck(path, "o");
        Assert.Equal(0, PdfValidation.QpdfRequiresPassword(path));
        Assert.NotEqual(0, PdfValidation.Qpdf("--check", "--password=wrong", path).ExitCode);
        Assert.Equal(Pdf.PageTexts(decrypted).Count, PdfDocumentPages(pdf));
        return decrypted;
    }

    private static int PdfDocumentPages(byte[] pdf)
    {
        using PdfDocument document = PdfDocument.Open(pdf, new ParsingOptions { Password = "u", UseLenientParsing = false });
        return document.NumberOfPages;
    }

    /// <summary>The /UE entry: the file key encrypted under the user password.</summary>
    private static string FileKey(byte[] pdf) => UserKey().Match(Encoding.Latin1.GetString(pdf)).Groups[1].Value;

    [GeneratedRegex("/UE <([0-9A-F]{64})>")]
    private static partial Regex UserKey();

    /// <summary>Two pages with a fixed clock, so that the same arguments give the same bytes.</summary>
    private static Document Report(
        DocumentOperation.Encryption256Bit? encryption = null,
        string body = "Quarterly figures",
        PDFA_Conformance conformance = PDFA_Conformance.None,
        Action? composed = null) =>
        Document.Create(container =>
        {
            composed?.Invoke();
            container.Page(page =>
            {
                page.Size(PageSizes.A5);
                page.Margin(30);
                page.Content().Column(column =>
                {
                    column.Item().Text(body);
                    column.Item().Hyperlink("https://example.org/report").Text("Online version");
                    column.Item().PageBreak();
                    column.Item().Text("Second page");
                });
            });
        })
        .WithMetadata(new DocumentMetadata
        {
            Title = "Encrypted report",
            TimeProvider = new FixedClock(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero)),
        })
        .WithSettings(new DocumentSettings { Encryption = encryption, PDFA_Conformance = conformance });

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
