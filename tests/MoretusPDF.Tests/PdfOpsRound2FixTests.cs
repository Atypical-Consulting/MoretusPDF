using System.Globalization;
using System.IO.Compression;
using System.Text;
using MoretusPDF.Operations;
using MoretusPDF.Pdf;

namespace MoretusPDF.Tests;

/// <summary>Regression tests next to the adversarial round 2 fixes of the pdfops track.</summary>
public sealed class PdfOpsRound2FixTests
{
    private const string Listing = "endstream 7 0 obj << /Length 99 0 R >>stream";

    /// <summary>
    /// "stream" inside a dictionary string (here "upstream") is not taken for a stream keyword, so
    /// the scan never lands inside the data, and the valid file is returned untouched.
    /// </summary>
    [Fact]
    public void A_dictionary_string_ending_in_stream_is_not_a_stream_keyword()
    {
        string content = $"BT /F1 8 Tf 10 100 Td ({Listing}) Tj ET";
        byte[] valid = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
            HandPdf.Stream(content, " /Note (upstream)"));

        Assert.Same(valid, PdfRepair.StreamLengths(valid));
        MergeResult result = PdfMerger.Merge(valid, []);
        Assets.Save("pdfops-round2-upstream.pdf", result.Pdf);
        Assert.Equal(Listing, PdfPigCheck.ReopenStrictAndLenient(result.Pdf)[0]);
    }

    /// <summary>
    /// A resolved indirect length lets the scan skip the data exactly, so a broken length in a
    /// later stream is still repaired, while the earlier content that mentions "endstream" is kept.
    /// </summary>
    [Fact]
    public void A_broken_length_after_a_resolved_indirect_length_is_still_repaired()
    {
        string content = $"BT /F1 8 Tf 10 100 Td ({Listing}) Tj ET";
        string second = HandPdf.Texts(("Second", 10, 50));
        byte[] pdf = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources {HandPdf.Helvetica} /Contents [4 0 R 6 0 R] >>",
            $"<< /Length 5 0 R >>\nstream\n{content}\nendstream",
            Encoding.Latin1.GetByteCount(content).ToString(CultureInfo.InvariantCulture),
            $"<< /Length 99999 >>\nstream\n{second}\nendstream");

        byte[] repaired = PdfRepair.StreamLengths(pdf);
        string text = Encoding.Latin1.GetString(repaired);
        Assert.Equal(pdf.Length, repaired.Length);
        Assert.Contains(content, text, StringComparison.Ordinal);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"/Length {Encoding.Latin1.GetByteCount(second)}"), text, StringComparison.Ordinal);
        Assert.DoesNotContain("99999", text, StringComparison.Ordinal);

        MergeResult result = PdfMerger.Merge(pdf, []);
        Assets.Save("pdfops-round2-indirect-then-broken.pdf", result.Pdf);
        string page = PdfPigCheck.ReopenStrictAndLenient(result.Pdf)[0];
        Assert.Contains(Listing, page, StringComparison.Ordinal);
        Assert.Contains("Second", page, StringComparison.Ordinal);
    }

    /// <summary>Flate data damaged partway decodes to what precedes the damage, which paints; one stray byte does not.</summary>
    [Fact]
    public void Inflate_keeps_the_part_before_the_damage()
    {
        string lines = string.Concat(Enumerable.Range(0, 200).Select(i => string.Create(CultureInfo.InvariantCulture, $"BT /F1 10 Tf 10 {i} Td (Line {i}) Tj ET\n")));
        // Valid blocks flushed to a byte boundary, then an invalid block type (BFINAL=1, BTYPE=11).
        byte[] flate;
        using (MemoryStream output = new())
        {
            using ZLibStream zlib = new(output, CompressionLevel.Optimal);
            zlib.Write(Encoding.Latin1.GetBytes(lines));
            zlib.Flush();
            flate = [.. output.ToArray(), 0x07, 0x00, 0x00];
        }

        byte[] prefix = PdfRepair.Inflate(flate, out bool damaged);
        Assert.True(damaged);
        // Everything before the damage, but the last decoded byte may be lost with the failing read.
        Assert.StartsWith(Encoding.Latin1.GetString(prefix), lines, StringComparison.Ordinal);
        Assert.InRange(prefix.Length, lines.Length - 1, lines.Length);
        Assert.True(PdfRepair.Paints(prefix));

        Assert.Empty(PdfRepair.Inflate(Zlib([]), out bool clean));
        Assert.False(clean);
        Assert.False(PdfRepair.Paints("`"u8));
        Assert.False(PdfRepair.Paints("BT /F1 10 Tf (S f \\) Tj) <53> % S f\nET"u8)); // in strings and comments
        Assert.True(PdfRepair.Paints("(a (nested) b)Tj"u8));
    }

    private static byte[] Zlib(byte[] data)
    {
        using MemoryStream output = new();
        using (ZLibStream zlib = new(output, CompressionLevel.Optimal))
        {
            zlib.Write(data);
        }

        return output.ToArray();
    }
}
