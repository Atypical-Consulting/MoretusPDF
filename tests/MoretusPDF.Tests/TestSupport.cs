using MoretusPDF.Drawing;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

[assembly: AssemblyFixture(typeof(MoretusPDF.Tests.FontFixture))]

namespace MoretusPDF.Tests;

/// <summary>Registers Roboto Regular, Bold and Italic once for the whole test assembly.</summary>
public sealed class FontFixture
{
    public FontFixture()
    {
        foreach (string face in new[] { "Regular", "Bold", "Italic" })
        {
            using FileStream stream = File.OpenRead(Assets.Path($"Fonts/Roboto-{face}.ttf"));
            FontManager.RegisterFont(stream);
        }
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
    /// is kept as <c>name.pid.invalid</c> for inspection (CI uploads it) and the call throws.
    /// </summary>
    public static void Save(string name, byte[] pdf)
    {
        Directory.CreateDirectory(OutputDirectory);
        string path = System.IO.Path.Combine(OutputDirectory, name);
        string pending = $"{path}.{Environment.ProcessId}.invalid"; // each target framework runs in its own process
        File.WriteAllBytes(pending, pdf);
        PdfValidation.Validate(pdf, pending);
        File.Move(pending, path, overwrite: true);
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
