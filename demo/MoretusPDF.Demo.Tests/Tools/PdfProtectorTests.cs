using System.Diagnostics;
using MoretusPDF.Demo.Documents.Tools;
using UglyToad.PdfPig;

namespace MoretusPDF.Demo.Tests.Tools;

/// <summary>The /protect tool: AES-256 through DocumentOperation, checked with qpdf and PdfPig. The passwords are test vectors.</summary>
public sealed class PdfProtectorTests
{
    private const string User = "open-sesame";
    private const string Owner = "owner-key";

    private static readonly string? QpdfPath =
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(directory => Path.Combine(directory, OperatingSystem.IsWindows() ? "qpdf.exe" : "qpdf"))
            .FirstOrDefault(File.Exists);

    private static string Save(byte[] pdf, string name)
    {
        Directory.CreateDirectory(PdfValidation.OutputDirectory);
        string path = Path.Combine(PdfValidation.OutputDirectory, $"{name}.pdf");
        File.WriteAllBytes(path, pdf);
        return path;
    }

    /// <summary>Runs qpdf: its exit code and output. Without qpdf the test is skipped, or fails when MORETUS_REQUIRE_QPDF=1.</summary>
    private static (int ExitCode, string Output) Qpdf(params string[] arguments)
    {
        if (QpdfPath is not string qpdf)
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

    [Fact]
    public void The_file_needs_its_password_and_passes_qpdf_check_with_either_one()
    {
        byte[] pdf = PdfProtector.Protect(InspectFixtures.Report(), new ProtectOptions { UserPassword = User, OwnerPassword = Owner });
        string path = Save(pdf, "protect-passwords");

        Assert.Equal(0, Qpdf("--requires-password", path).ExitCode); // 0: a password is needed
        foreach (string password in new[] { User, Owner })
        {
            (int exitCode, string output) = Qpdf("--check", $"--password={password}", path);
            Assert.True(exitCode == 0 && !output.Contains("WARNING", StringComparison.Ordinal), $"qpdf --check exit code {exitCode}: {output.Trim()}");
        }

        Assert.NotEqual(0, Qpdf("--check", "--password=wrong", path).ExitCode);
        using PdfDocument document = PdfDocument.Open(pdf, new ParsingOptions { Password = User, UseLenientParsing = false });
        Assert.Equal(PdfText.Pages(InspectFixtures.Report()), [.. document.GetPages().Select(page => page.Text)]);
    }

    [Fact]
    public void Qpdf_shows_aes_256_and_the_permissions_chosen()
    {
        ProtectOptions options = new() { UserPassword = User, AllowPrinting = false, AllowContentExtraction = false, AllowAssembly = false };
        string path = Save(PdfProtector.Protect(InspectFixtures.Report(), options), "protect-permissions");

        (int exitCode, string shown) = Qpdf("--show-encryption", $"--password={User}", path);

        Assert.True(exitCode == 0, shown);
        Assert.Contains("R = 6", shown, StringComparison.Ordinal);
        Assert.Contains("stream encryption method: AESv3", shown, StringComparison.Ordinal);
        Assert.Contains("print low resolution: not allowed", shown, StringComparison.Ordinal);
        Assert.Contains("print high resolution: not allowed", shown, StringComparison.Ordinal);
        Assert.Contains("extract for any purpose: not allowed", shown, StringComparison.Ordinal);
        Assert.Contains("modify document assembly: not allowed", shown, StringComparison.Ordinal);
        Assert.Contains("modify forms: allowed", shown, StringComparison.Ordinal);
        Assert.Contains("modify annotations: allowed", shown, StringComparison.Ordinal);
        Assert.Contains("modify other: allowed", shown, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_an_open_password_the_file_opens_but_is_encrypted()
    {
        string path = Save(PdfProtector.Protect(InspectFixtures.Report(), new ProtectOptions { OwnerPassword = Owner, AllowPrinting = false }), "protect-owner-only");

        Assert.Equal(3, Qpdf("--requires-password", path).ExitCode); // 3: encrypted, opens without a password
        Assert.Contains("print high resolution: not allowed", Qpdf("--show-encryption", path).Output, StringComparison.Ordinal);
    }

    [Fact]
    public void The_output_is_deterministic()
    {
        byte[] pdf = InspectFixtures.Report();
        ProtectOptions options = new() { UserPassword = User, OwnerPassword = Owner, AllowContentExtraction = false };

        Assert.Equal(PdfProtector.Protect(pdf, options), PdfProtector.Protect(pdf, options));
        Assert.NotEqual(PdfProtector.Protect(pdf, options), PdfProtector.Protect(pdf, new ProtectOptions { UserPassword = User }));
    }

    [Fact]
    public void Unreadable_protected_or_passwordless_input_is_refused_in_words()
    {
        Assert.Throws<PdfInspectException>(() => PdfProtector.Protect(InspectFixtures.Garbage(), new ProtectOptions { UserPassword = User }));
        Assert.Throws<PdfInspectException>(() => PdfProtector.Protect(InspectFixtures.Encrypted(), new ProtectOptions { UserPassword = User }));
        Assert.Throws<ArgumentException>(() => PdfProtector.Protect(InspectFixtures.Report(), new ProtectOptions()));
    }

    [Fact]
    public void The_summary_says_how_the_file_opens_and_what_it_does_not_allow()
    {
        Assert.Equal("Encrypted with AES-256; opens with the password; everything is allowed.", PdfProtector.Describe(new ProtectOptions { UserPassword = User }));
        Assert.Equal(
            "Encrypted with AES-256; opens with the password; printing, copying and page changes not allowed.",
            PdfProtector.Describe(new ProtectOptions { UserPassword = User, OwnerPassword = Owner, AllowPrinting = false, AllowContentExtraction = false, AllowAssembly = false }));
        Assert.Equal(
            "Encrypted with AES-256; opens with the password, which also lifts the restrictions (set an owner password to keep them); comments, form filling and editing not allowed.",
            PdfProtector.Describe(new ProtectOptions { UserPassword = User, AllowAnnotation = false, AllowFillingForms = false, AllowModification = false }));
        Assert.Equal(
            "Encrypted with AES-256; opens without a password, and the owner password lifts the restrictions; printing not allowed.",
            PdfProtector.Describe(new ProtectOptions { OwnerPassword = Owner, AllowPrinting = false }));
    }

    [Theory]
    [InlineData(false, true, false, "not allowed", "allowed", "not allowed")]
    [InlineData(true, false, true, "allowed", "not allowed", "allowed")]
    public void Qpdf_shows_the_comment_form_and_editing_permissions_chosen(
        bool allowAnnotation, bool allowFillingForms, bool allowModification, string annotations, string forms, string other)
    {
        ProtectOptions options = new() { UserPassword = User, OwnerPassword = Owner, AllowAnnotation = allowAnnotation, AllowFillingForms = allowFillingForms, AllowModification = allowModification };
        string path = Save(PdfProtector.Protect(InspectFixtures.Report(), options), $"protect-modify-{allowAnnotation}-{allowFillingForms}-{allowModification}");

        (int exitCode, string shown) = Qpdf("--show-encryption", $"--password={User}", path);

        Assert.True(exitCode == 0, shown);
        Assert.Contains($"modify annotations: {annotations}", shown, StringComparison.Ordinal);
        Assert.Contains($"modify forms: {forms}", shown, StringComparison.Ordinal);
        Assert.Contains($"modify other: {other}", shown, StringComparison.Ordinal);
        Assert.Contains("print high resolution: allowed", shown, StringComparison.Ordinal);
    }

    [Fact]
    public void The_code_reads_the_passwords_from_the_environment_and_never_holds_them()
    {
        ProtectOptions options = new() { UserPassword = User, OwnerPassword = Owner, AllowPrinting = false, AllowModification = false };

        string code = ProtectCode.Code(options);

        Assert.DoesNotContain(User, code, StringComparison.Ordinal);
        Assert.DoesNotContain(Owner, code, StringComparison.Ordinal);
        Assert.Contains("Encrypt(new DocumentOperation.Encryption256Bit", code, StringComparison.Ordinal);
        Assert.Contains("UserPassword = Environment.GetEnvironmentVariable(\"PDF_USER_PASSWORD\") ?? \"\",", code, StringComparison.Ordinal);
        Assert.Contains("OwnerPassword = Environment.GetEnvironmentVariable(\"PDF_OWNER_PASSWORD\") ?? \"\",", code, StringComparison.Ordinal);
        Assert.Contains("AllowPrinting = false,", code, StringComparison.Ordinal);
        Assert.Contains("AllowModification = false,", code, StringComparison.Ordinal);
        Assert.DoesNotContain("AllowAssembly", code, StringComparison.Ordinal);

        string ownerOnly = ProtectCode.Code(new ProtectOptions { OwnerPassword = Owner });
        Assert.DoesNotContain("UserPassword =", ownerOnly, StringComparison.Ordinal);
        Assert.Contains("Every permission is allowed", ownerOnly, StringComparison.Ordinal);
    }
}
