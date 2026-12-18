using System.Diagnostics;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Demo.Tests;

/// <summary>
/// Checks that a generated PDF is well-formed: PdfPig reads every page with lenient parsing off, and
/// <c>qpdf --check</c> passes when qpdf is on PATH (set MORETUS_REQUIRE_QPDF=1 to make a missing qpdf an error).
/// The file is written to MORETUS_TEST_OUTPUT when set, else to a temp directory, so a failure can be inspected.
/// </summary>
public static class PdfValidation
{
    /// <summary>Where the checked PDFs are written.</summary>
    public static string OutputDirectory { get; } =
        Environment.GetEnvironmentVariable("MORETUS_TEST_OUTPUT") is { Length: > 0 } output
            ? output
            : Path.Combine(Path.GetTempPath(), "MoretusPDF.Demo.Tests");

    private static string? QpdfPath { get; } =
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(directory => Path.Combine(directory, OperatingSystem.IsWindows() ? "qpdf.exe" : "qpdf"))
            .FirstOrDefault(File.Exists);

    /// <summary>Saves <paramref name="pdf"/> as <paramref name="name"/>.pdf and fails the test with every problem found.</summary>
    public static void Validate(byte[] pdf, string name)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        Directory.CreateDirectory(OutputDirectory);
        string path = Path.Combine(OutputDirectory, $"{name}.pdf");
        File.WriteAllBytes(path, pdf);

        List<string> errors = [];
        CheckWithPdfPig(pdf, errors);
        RunQpdf(path, errors);
        if (errors.Count > 0)
        {
            Assert.Fail($"{path} is not a valid PDF:{Environment.NewLine}{string.Join(Environment.NewLine, errors)}");
        }
    }

    /// <summary>Every page opens with lenient parsing off, and its text, letters, images and annotations are readable.</summary>
    private static void CheckWithPdfPig(byte[] pdf, List<string> errors)
    {
        try
        {
            using PdfDocument document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false });
            if (document.NumberOfPages == 0)
            {
                errors.Add("the document has no page");
            }

            for (int number = 1; number <= document.NumberOfPages; number++)
            {
                Page page = document.GetPage(number);
                _ = page.Text;
                foreach (Letter letter in page.Letters)
                {
                    _ = letter.Value;
                    _ = letter.FontName;
                }

                _ = page.GetImages().Count();
                _ = page.GetAnnotations().Count();
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            errors.Add($"PdfPig (strict) cannot read the pages: {exception.GetType().Name}: {exception.Message}");
        }
    }

    private static void RunQpdf(string path, List<string> errors)
    {
        if (QpdfPath is not string qpdf)
        {
            if (Environment.GetEnvironmentVariable("MORETUS_REQUIRE_QPDF") == "1")
            {
                errors.Add("qpdf is required (MORETUS_REQUIRE_QPDF=1) but is not on PATH");
            }

            return;
        }

        ProcessStartInfo start = new(qpdf) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add("--check");
        start.ArgumentList.Add(path);
        using Process process = Process.Start(start)!;
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(1)))
        {
            process.Kill();
            errors.Add("qpdf --check timed out");
            return;
        }

        string output = stdout.Result + stderr.Result;

        // Exit code 2 = errors, 3 = warnings: both fail, as does any WARNING line.
        if (process.ExitCode != 0 || output.Contains("WARNING", StringComparison.Ordinal))
        {
            errors.Add($"qpdf --check exit code {process.ExitCode}: {output.Trim()}");
        }
    }
}
