using System.Globalization;
using System.Text;
using UglyToad.PdfPig;

namespace MoretusPDF.Tests;

/// <summary>Builds small, exact PDFs by hand (objects in order, correct xref) for the pdfops tests.</summary>
internal static class HandPdf
{
    /// <summary>A PDF whose object n is <c>objects[n - 1]</c>, catalog = object 1.</summary>
    public static byte[] Build(params string[] objects)
    {
        StringBuilder output = new("%PDF-1.7\n");
        List<int> offsets = [];
        for (int i = 0; i < objects.Length; i++)
        {
            offsets.Add(output.Length);
            output.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        int xref = output.Length;
        output.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f\r\n");
        foreach (int offset in offsets)
        {
            output.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n\r\n");
        }

        output.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(output.ToString());
    }

    /// <summary>An uncompressed stream object.</summary>
    public static string Stream(string content, string extra = "") =>
        string.Create(CultureInfo.InvariantCulture, $"<< /Length {Encoding.Latin1.GetByteCount(content)}{extra} >>\nstream\n{content}\nendstream");

    /// <summary>Helvetica, as a resources dictionary.</summary>
    public const string Helvetica = "<< /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >> >> >>";

    /// <summary>Content stream drawing each (text, x, y) in 12 pt Helvetica.</summary>
    public static string Texts(params (string Text, double X, double Y)[] items) =>
        string.Concat(items.Select(t => string.Create(CultureInfo.InvariantCulture, $"BT /F1 12 Tf {t.X} {t.Y} Td ({t.Text}) Tj ET\n")));
}

internal static class PdfPigCheck
{
    /// <summary>Opens with PdfPig in strict mode, then lenient mode, and returns the page texts (both must agree).</summary>
    public static IReadOnlyList<string> ReopenStrictAndLenient(byte[] pdf)
    {
        using PdfDocument strict = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false });
        string[] strictTexts = [.. strict.GetPages().Select(p => p.Text)];
        using PdfDocument lenient = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = true });
        string[] lenientTexts = [.. lenient.GetPages().Select(p => p.Text)];
        Assert.Equal(strictTexts, lenientTexts);
        return strictTexts;
    }
}
