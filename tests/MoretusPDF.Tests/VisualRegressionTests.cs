using System.Runtime.CompilerServices;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;
using PDFtoImage;
using SkiaSharp;

namespace MoretusPDF.Tests;

/// <summary>
/// Pages rasterized with PDFium (PDFtoImage) and compared with golden PNGs under
/// Assets/Goldens. Regenerate the goldens with MORETUS_UPDATE_GOLDENS=1 after an intended change.
/// </summary>
public sealed class VisualRegressionTests
{
    [Fact]
    public void Manifest_page_1_matches_golden() => Visual.AssertMatchesGolden("manifest", SampleDocuments.Manifest(150).GeneratePdf(), 0);

    [Fact]
    public void Manifest_last_page_matches_golden()
    {
        byte[] pdf = SampleDocuments.Manifest(150).GeneratePdf();
        Visual.AssertMatchesGolden("manifest-last", pdf, Pdf.PageTexts(pdf).Count - 1);
    }

    [Fact]
    public void Background_form_matches_golden() => Visual.AssertMatchesGolden("background-form", VisualDocuments.BackgroundForm(), 0);

    [Fact]
    public void Boarding_pass_matches_golden() => Visual.AssertMatchesGolden("boarding-pass", VisualDocuments.BoardingPass(), 0);

    [Fact]
    public void Merged_document_pages_match_goldens()
    {
        byte[] pdf = VisualDocuments.Merged(out int basePages);
        Visual.AssertMatchesGolden("merged-separator", pdf, basePages);
        Visual.AssertMatchesGolden("merged-airport-diagram", pdf, basePages + 1);
        Visual.AssertMatchesGolden("merged-f1040", pdf, basePages + 2);
    }

    /// <summary>The tolerance must catch the smallest real change and ignore anti-aliasing noise.</summary>
    [Fact]
    public void Comparison_catches_an_accent_a_half_point_shift_and_a_colour_but_not_noise()
    {
        using SKBitmap reference = Visual.Render(Sample("Hélène Dupré", 0, Colors.Blue.Darken2), 0);
        using SKBitmap same = Visual.Render(Sample("Hélène Dupré", 0, Colors.Blue.Darken2), 0);
        using SKBitmap accent = Visual.Render(Sample("Hélène Dupre", 0, Colors.Blue.Darken2), 0);
        using SKBitmap moved = Visual.Render(Sample("Hélène Dupré", 0.5f, Colors.Blue.Darken2), 0);
        using SKBitmap colour = Visual.Render(Sample("Hélène Dupré", 0, Colors.Blue.Medium), 0);

        Assert.Equal(0, Visual.Compare(reference, same).DifferentPixels);
        Assert.All(new[] { accent, moved, colour }, changed => Assert.False(Visual.Compare(reference, changed).Passes, Visual.Compare(reference, changed).ToString()));

        // Anti-aliasing noise: every pixel off by up to 6 levels, plus isolated pixels off by 60.
        using SKBitmap noisy = reference.Copy(SKColorType.Rgba8888);
        Span<byte> pixels = noisy.GetPixelSpan();
        Random random = new(42);
        for (int i = 0; i < pixels.Length; i++)
        {
            int delta = (i / 4) % 997 == 0 ? 60 : random.Next(-6, 7);
            pixels[i] = (i % 4) == 3 ? pixels[i] : (byte)Math.Clamp(pixels[i] + (random.Next(2) == 0 ? delta : -delta), 0, 255);
        }

        VisualDiff noise = Visual.Compare(reference, noisy);
        Assert.True(noise.Passes, noise.ToString());
        Assert.Equal(0, noise.AreaPixels);
    }

    private static byte[] Sample(string name, float shift, string colour) =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Margin(20);
            page.DefaultTextStyle(x => x.FontFamily("Roboto").FontSize(10));
            page.Content().PaddingTop(shift).Column(column =>
            {
                column.Item().Background(colour).Padding(4).Text("Carte d'embarquement").FontColor(Colors.White).Bold();
                column.Item().Text(name);
                column.Item().Text("SN 2901 — 06:45");
            });
        })).GeneratePdf();
}

/// <summary>Documents of the spike tests, rebuilt here so the goldens track the same pages.</summary>
internal static class VisualDocuments
{
    public static byte[] BackgroundForm() =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.Background().PdfPage(Assets.Read("Corpus/fw9.pdf"));
            page.Content().PaddingTop(118).PaddingLeft(48).Column(column =>
            {
                column.Item().Text("JEAN DUPONT — Société Générale").FontSize(11).Bold().FontColor(Colors.Blue.Darken4);
                column.Item().PaddingTop(600).Text("Suite : le formulaire reste dessous.");
                column.Item().PaddingTop(400).Text("Fin.");
            });
        })).GeneratePdf();

    public static byte[] BoardingPass() =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5.Landscape());
            page.Margin(10, Unit.Millimetre);
            page.DefaultTextStyle(TextStyle.Default.FontSize(11).FontColor(Colors.Grey.Darken4));
            page.Content().Layers(layers =>
            {
                layers.Layer().AlignCenter().AlignMiddle().Text("CONFIDENTIEL").FontSize(60).FontColor(Colors.Grey.Lighten3);
                layers.PrimaryLayer().Column(column =>
                {
                    column.Spacing(8);
                    column.Item().Row(row =>
                    {
                        row.RelativeItem().Text("DUPONT/JEAN MR").FontSize(18).Bold();
                        row.ConstantItem(32).Image(Assets.Read("Images/palette-2bit.png"));
                    });
                    column.Item().LineHorizontal(0.5f);
                    column.Item().Border(1).BorderColor(Colors.Blue.Darken2).Padding(6).Text("SIÈGE 12C").Italic();
                    column.Item().MaxHeight(60).Image(Assets.Read("Images/logo-rgba.png")).FitArea();
                });
            });
        })).WithMetadata(new DocumentMetadata { Title = "Carte d'embarquement" }).GeneratePdf();

    public static byte[] Merged(out int basePages)
    {
        byte[] basePdf = SampleDocuments.Manifest(40).GeneratePdf();
        basePages = Pdf.PageTexts(basePdf).Count;
        MergeResult result = PdfMerger.Merge(basePdf,
        [
            new MergeGroup(
                SampleDocuments.Simple("Annexe A — Cartes").GeneratePdf(),
                [Assets.Read("Corpus/faa-airport-diagram.pdf"), Assets.Read("Corpus/f1040.pdf")],
                "Cartes"),
        ]);
        return result.Pdf;
    }
}

/// <summary>Rasterization and perceptual comparison.</summary>
internal static class Visual
{
    /// <summary>
    /// 96 DPI: 9 pt text is 12 px high, enough to see a changed glyph, while goldens stay small.
    /// </summary>
    public const int Dpi = 96;

    /// <summary>
    /// A pixel differs when, after a 3x3 box blur of both images, one colour channel differs by more
    /// than this. Measured: PDFium renders the goldens byte-identically on macOS arm64, Linux arm64
    /// and Linux x64 (fonts are embedded, PDFium uses no system font or GPU), so the tolerance only
    /// guards against anti-aliasing rounding: +/-6 levels on every pixel plus isolated pixels off by
    /// 60 levels stays under it (tested below).
    /// </summary>
    public const int ChannelTolerance = 12;

    /// <summary>
    /// Pages fail with more differing pixels than this. The smallest real change tested, an accent
    /// removed from one 10 pt word (é to e), moves 16 pixels at 96 DPI; a 0.5 pt shift moves thousands.
    /// </summary>
    public const int MaxDifferentPixels = 8;

    /// <summary>
    /// Second criterion, for faint changes over an area: after a 9x9 box blur, a pixel also differs
    /// when one channel differs by more than this. A light background removed or retinted (#F5F5F5
    /// to white or #EEEEEE, 7 to 10 levels) changes every pixel of the band by that much, while
    /// anti-aliasing noise averages out over 81 pixels (the noise test below passes with 0 such pixels).
    /// </summary>
    public const int AreaTolerance = 5;

    /// <summary>Radius of the blur of <see cref="AreaTolerance"/>.</summary>
    private const int AreaRadius = 4;

    private static readonly Lock Gate = new();

    private static bool Update => Environment.GetEnvironmentVariable("MORETUS_UPDATE_GOLDENS") == "1";

    public static SKBitmap Render(byte[] pdf, int pageIndex)
    {
        // PDFium is not thread-safe: tests of other classes run in parallel.
        lock (Gate)
        {
#pragma warning disable CA1416 // PDFtoImage is used only on the desktop platforms it supports (Windows, Linux, macOS).
            using SKBitmap rendered = Conversion.ToImage(pdf, pageIndex, options: new RenderOptions(Dpi: Dpi, WithAnnotations: true));
#pragma warning restore CA1416
            return rendered.Copy(SKColorType.Rgba8888);
        }
    }

    public static void AssertMatchesGolden(string name, byte[] pdf, int pageIndex, [CallerFilePath] string sourceFile = "")
    {
        Assets.Save($"visual-{name}.pdf", pdf);
        using SKBitmap actual = Render(pdf, pageIndex);
        if (Update)
        {
            string directory = Path.Combine(Path.GetDirectoryName(sourceFile)!, "Assets", "Goldens");
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, $"{name}.png"), Encode(actual));
            return;
        }

        string golden = Assets.Path($"Goldens/{name}.png");
        Assert.True(File.Exists(golden), $"No golden {golden}: run the tests once with MORETUS_UPDATE_GOLDENS=1 and commit the PNG.");
        using SKBitmap expected = SKBitmap.Decode(golden).Copy(SKColorType.Rgba8888);
        VisualDiff diff = Compare(expected, actual);
        if (!diff.Passes)
        {
            string output = Path.Combine(Assets.OutputDirectory, "visual");
            Directory.CreateDirectory(output);
            File.WriteAllBytes(Path.Combine(output, $"{name}.actual.png"), Encode(actual));
            File.WriteAllBytes(Path.Combine(output, $"{name}.expected.png"), Encode(expected));
            if (diff.Mask is bool[] mask)
            {
                File.WriteAllBytes(Path.Combine(output, $"{name}.diff.png"), DiffImage(actual, mask));
            }
        }

        Assert.True(diff.Passes, $"{name}: {diff}. Actual, expected and diff images are in {Path.Combine(Assets.OutputDirectory, "visual")}.");
    }

    public static VisualDiff Compare(SKBitmap expected, SKBitmap actual)
    {
        if (expected.Width != actual.Width || expected.Height != actual.Height)
        {
            return new VisualDiff(expected.Width * expected.Height, expected.Width * expected.Height, 255, null, $"size {actual.Width}x{actual.Height} instead of {expected.Width}x{expected.Height}");
        }

        int width = expected.Width;
        int height = expected.Height;
        bool[] mask = new bool[width * height];
        int max = 0;
        int different = Mark(expected, actual, 1, ChannelTolerance, mask, ref max);
        int area = Mark(expected, actual, AreaRadius, AreaTolerance, mask, ref max);
        return new VisualDiff(different, area, max, mask, null);
    }

    /// <summary>The actual page faded, with the differing pixels in red.</summary>
    private static byte[] DiffImage(SKBitmap actual, bool[] mask)
    {
        using SKBitmap image = actual.Copy(SKColorType.Rgba8888);
        Span<byte> pixels = image.GetPixelSpan();
        for (int p = 0; p < mask.Length; p++)
        {
            int i = p * 4;
            byte faded = (byte)(192 + (pixels[i] / 4));
            pixels[i] = mask[p] ? (byte)255 : faded;
            pixels[i + 1] = mask[p] ? (byte)0 : faded;
            pixels[i + 2] = mask[p] ? (byte)0 : faded;
            pixels[i + 3] = 255;
        }

        return Encode(image);
    }

    /// <summary>
    /// Counts the pixels whose colour differs by more than <paramref name="tolerance"/> after a box
    /// blur of the given radius, and marks them in <paramref name="mask"/>.
    /// </summary>
    private static int Mark(SKBitmap expected, SKBitmap actual, int radius, int tolerance, bool[] mask, ref int max)
    {
        byte[] a = Blur(expected.GetPixelSpan(), expected.Width, expected.Height, radius);
        byte[] b = Blur(actual.GetPixelSpan(), actual.Width, actual.Height, radius);
        int different = 0;
        for (int p = 0; p < mask.Length; p++)
        {
            int i = p * 4;
            int delta = Math.Max(Math.Abs(a[i] - b[i]), Math.Max(Math.Abs(a[i + 1] - b[i + 1]), Math.Abs(a[i + 2] - b[i + 2])));
            max = radius == 1 ? Math.Max(max, delta) : max;
            if (delta > tolerance)
            {
                mask[p] = true;
                different++;
            }
        }

        return different;
    }

    /// <summary>Box blur of the RGB channels over a (2r+1) square window clipped to the image (separable sums).</summary>
    private static byte[] Blur(ReadOnlySpan<byte> rgba, int width, int height, int radius)
    {
        int[] rows = new int[rgba.Length];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                for (int channel = 0; channel < 3; channel++)
                {
                    int sum = 0;
                    for (int nx = Math.Max(0, x - radius); nx <= Math.Min(width - 1, x + radius); nx++)
                    {
                        sum += rgba[(((y * width) + nx) * 4) + channel];
                    }

                    rows[(((y * width) + x) * 4) + channel] = sum;
                }
            }
        }

        byte[] result = new byte[rgba.Length];
        for (int y = 0; y < height; y++)
        {
            int top = Math.Max(0, y - radius);
            int bottom = Math.Min(height - 1, y + radius);
            for (int x = 0; x < width; x++)
            {
                int count = (Math.Min(width - 1, x + radius) - Math.Max(0, x - radius) + 1) * (bottom - top + 1);
                for (int channel = 0; channel < 3; channel++)
                {
                    int sum = 0;
                    for (int ny = top; ny <= bottom; ny++)
                    {
                        sum += rows[(((ny * width) + x) * 4) + channel];
                    }

                    result[(((y * width) + x) * 4) + channel] = (byte)(sum / count);
                }
            }
        }

        return result;
    }

    private static byte[] Encode(SKBitmap bitmap)
    {
        using SKData data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}

internal sealed record VisualDiff(int DifferentPixels, int AreaPixels, int MaxDelta, bool[]? Mask, string? Reason)
{
    public bool Passes => Reason is null && DifferentPixels <= Visual.MaxDifferentPixels && AreaPixels <= Visual.MaxDifferentPixels;

    public override string ToString() =>
        Reason ?? $"{DifferentPixels} pixels differ by more than {Visual.ChannelTolerance} after a 3x3 blur and {AreaPixels} by more than {Visual.AreaTolerance} after a 9x9 blur (limit {Visual.MaxDifferentPixels} each); max channel delta {MaxDelta}";
}
