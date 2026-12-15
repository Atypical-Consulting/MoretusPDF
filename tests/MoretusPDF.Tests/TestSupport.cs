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

    /// <summary>Saves a generated PDF under the temp directory (the only writable place in production containers).</summary>
    public static void Save(string name, byte[] pdf)
    {
        string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MoretusPDF.Tests");
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(System.IO.Path.Combine(directory, name), pdf);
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
