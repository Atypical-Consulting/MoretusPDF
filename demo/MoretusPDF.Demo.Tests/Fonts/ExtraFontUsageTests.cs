using MoretusPDF.Demo.Documents.Fonts;
using UglyToad.PdfPig;

namespace MoretusPDF.Demo.Tests.Fonts;

/// <summary>
/// The extra fonts are registered after the core ones, and only when a sample needs them. The test assembly
/// registers every font up front, so any document that would pick Roboto Light once it is there shows up here:
/// <see cref="DemoFonts.SampleNeedsExtras"/> must be true exactly for the documents that draw with it, or a
/// visitor's output would depend on which page they opened first.
/// </summary>
public sealed class ExtraFontUsageTests
{
    private const string SamplePrefix = "sample-";

    public static TheoryData<string> Names => PdfPageCountTests.Names;

    [Theory]
    [MemberData(nameof(Names))]
    public void Only_the_documents_that_wait_for_the_extra_fonts_draw_with_Roboto_Light(string name)
    {
        Assert.True(DemoFonts.IsRegistered);
        byte[] pdf = PdfPageCountTests.Documents[name]();
        bool needsExtras = name.StartsWith(SamplePrefix, StringComparison.Ordinal)
            && DemoFonts.SampleNeedsExtras(name[SamplePrefix.Length..]);

        using PdfDocument document = PdfText.Open(pdf);
        string[] fonts = [.. document.GetPages().SelectMany(page => page.Letters).Select(letter => letter.FontName ?? string.Empty).Distinct(StringComparer.Ordinal)];

        Assert.True(
            fonts.Any(font => font.Contains("Roboto-Light", StringComparison.Ordinal)) == needsExtras,
            $"{name}: SampleNeedsExtras is {needsExtras}, fonts used: {string.Join(", ", fonts)}");
    }
}
