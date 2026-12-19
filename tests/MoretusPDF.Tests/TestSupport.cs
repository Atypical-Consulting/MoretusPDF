using MoretusPDF.Drawing;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

[assembly: AssemblyFixture(typeof(MoretusPDF.Tests.FontFixture))]

namespace MoretusPDF.Tests;

/// <summary>
/// Registers the shared test fonts once for the whole test assembly, always in this order (the
/// order drives the default family and the registered-font fallback): Roboto (Regular, Bold,
/// Italic, Light, Medium, Black), DejaVu Sans, Source Sans 3 (CFF .otf), then the two faces of
/// Roboto-Collection.ttc under the family name "Roboto Collection".
/// </summary>
public sealed class FontFixture
{
    public const string CollectionFamily = "Roboto Collection";

    public FontFixture()
    {
        foreach (string file in new[] { "Roboto-Regular.ttf", "Roboto-Bold.ttf", "Roboto-Italic.ttf", "Roboto-Light.ttf", "Roboto-Medium.ttf", "Roboto-Black.ttf", "DejaVuSans.ttf", "SourceSans3-Regular.otf" })
        {
            using FileStream stream = File.OpenRead(Assets.Path($"Fonts/{file}"));
            FontManager.RegisterFont(stream);
        }

        using FileStream collection = File.OpenRead(Assets.Path("Fonts/Roboto-Collection.ttc"));
        FontManager.RegisterFontWithCustomName(CollectionFamily, collection);
    }
}

internal static class Assets
{
    public static string Path(string relative) => System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", relative);

    public static byte[] Read(string relative) => File.ReadAllBytes(Path(relative));

    /// <summary>
    /// Where generated files go: MORETUS_TEST_OUTPUT when set (CI uploads it), else the temp
    /// directory (the only writable place in production containers).
    /// </summary>
    public static string OutputDirectory { get; } =
        Environment.GetEnvironmentVariable("MORETUS_TEST_OUTPUT") is { Length: > 0 } output
            ? output
            : System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MoretusPDF.Tests");

    /// <summary>
    /// Saves a generated PDF and validates it strictly (<see cref="PdfValidation"/>). An invalid file
    /// is kept as <c>name.pid.invalid.pdf</c> for inspection (CI uploads it) and the call throws.
    /// </summary>
    public static void Save(string name, byte[] pdf)
    {
        Directory.CreateDirectory(OutputDirectory);
        string path = System.IO.Path.Combine(OutputDirectory, name);
        string pending = Pending(path);
        File.WriteAllBytes(pending, pdf);
        PdfValidation.Validate(pdf, pending);
        MoveOver(pending, path);
    }

    /// <summary>
    /// A file name that is stable for one case: the first 8 hex characters of the SHA-256 of its
    /// input go before the extension, so every row of a theory keeps its own PDF.
    /// </summary>
    public static string ForCase(string name, string input) =>
        System.IO.Path.ChangeExtension(name, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(input)))[..8] + ".pdf");

    /// <summary>
    /// Moves over the destination. On Windows an overwrite can be refused while a virus scanner still
    /// holds the file written a moment ago, so it is retried a fixed number of times with a short back-off.
    /// </summary>
    private static void MoveOver(string pending, string path)
    {
        const int attempts = 6;
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(pending, path, overwrite: true);
                return;
            }
            catch (Exception e) when (attempt < attempts && e is UnauthorizedAccessException or IOException)
            {
                Thread.Sleep(50 * attempt);
            }
        }
    }

    /// <summary>
    /// Where a PDF waits for validation: unique per process (each target framework runs in its own),
    /// and still ending in .pdf, because Ubuntu's AppArmor profile lets qpdf open only *.pdf files.
    /// </summary>
    public static string Pending(string path) => System.IO.Path.ChangeExtension(path, $"{Environment.ProcessId}.invalid.pdf");

    /// <summary>
    /// Saves an encrypted PDF and validates it: <c>qpdf --check</c> with <paramref name="password"/>, then the
    /// <c>qpdf --decrypt</c> result through <see cref="PdfValidation"/> (saved as <c>name.decrypted.pdf</c>, so
    /// qpdf checks it too). Returns the decrypted bytes. Without qpdf the test is skipped (fails when
    /// MORETUS_REQUIRE_QPDF=1).
    /// </summary>
    public static byte[] SaveEncrypted(string name, byte[] pdf, string password)
    {
        Directory.CreateDirectory(OutputDirectory);
        string path = System.IO.Path.Combine(OutputDirectory, name);
        string pending = Pending(path);
        File.WriteAllBytes(pending, pdf);
        PdfValidation.QpdfCheck(pending, password);
        byte[] decrypted = PdfValidation.QpdfDecrypt(pending, password);
        MoveOver(pending, path);
        Save(System.IO.Path.ChangeExtension(name, "decrypted.pdf"), decrypted);
        return decrypted;
    }
}

/// <summary>
/// CPU time of this process spent by one run of some work. Process CPU time advances in steps of
/// about 15.6 ms on Windows, so a run shorter than that reads as 0 ms: the work is repeated until
/// it has used at least the given minimum (in ms), and the time of one run is returned.
/// </summary>
internal static class CpuTime
{
    public static double PerRun(Action work, double minimum = 250)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        using System.Diagnostics.Process process = System.Diagnostics.Process.GetCurrentProcess();
        TimeSpan start = process.TotalProcessorTime;
        int runs = 0;
        double elapsed;
        do
        {
            work();
            runs++;
            process.Refresh();
            elapsed = (process.TotalProcessorTime - start).TotalMilliseconds;
        }
        while (elapsed < minimum);

        return elapsed / runs;
    }
}

internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

internal static class Pdf
{
    /// <summary>Text of every page, as PdfPig extracts it.</summary>
    public static IReadOnlyList<string> PageTexts(byte[] pdf)
    {
        using PdfDocument document = PdfDocument.Open(pdf);
        return [.. document.GetPages().Select(p => p.Text)];
    }

    public static IReadOnlyList<Letter> Letters(byte[] pdf)
    {
        using PdfDocument document = PdfDocument.Open(pdf);
        return [.. document.GetPages().SelectMany(p => p.Letters)];
    }
}

/// <summary>
/// Tests that switch a process-wide setting (<see cref="Settings.CheckIfAllTextGlyphsAreAvailable"/>) run
/// alone, so the other tests never render while it is on.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class GlobalSettingsTests
{
    /// <summary>Collection name.</summary>
    public const string Name = "Global settings";
}
