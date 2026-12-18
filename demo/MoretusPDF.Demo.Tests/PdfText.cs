using UglyToad.PdfPig;

namespace MoretusPDF.Demo.Tests;

/// <summary>Reads back what a generated PDF says, with PdfPig in strict mode.</summary>
internal static class PdfText
{
    /// <summary>The text of every page, in page order.</summary>
    public static IReadOnlyList<string> Pages(byte[] pdf)
    {
        using PdfDocument document = Open(pdf);
        return [.. document.GetPages().Select(page => page.Text)];
    }

    /// <summary>The number of images drawn on every page, in page order.</summary>
    public static IReadOnlyList<int> ImageCounts(byte[] pdf)
    {
        using PdfDocument document = Open(pdf);
        return [.. document.GetPages().Select(page => page.GetImages().Count())];
    }

    public static PdfDocument Open(byte[] pdf) => PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false });

    public static string All(byte[] pdf) => string.Join("\n", Pages(pdf));

    /// <summary>True when <paramref name="pdf"/> contains <paramref name="ascii"/> as raw bytes (e.g. an XMP key).</summary>
    public static bool ContainsBytes(byte[] pdf, string ascii) =>
        pdf.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(ascii)) >= 0;
}
