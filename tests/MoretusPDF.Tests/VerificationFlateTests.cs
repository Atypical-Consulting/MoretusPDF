using System.Globalization;
using System.IO.Compression;
using System.Text;
using MoretusPDF.Fluent;
using MoretusPDF.Operations;

namespace MoretusPDF.Tests;

/// <summary>How the merger copies FlateDecode streams it cannot pass through verbatim.</summary>
public sealed class VerificationFlateTests
{
    private const string Content = "BT /F1 24 Tf 72 700 Td (Bonjour Flate) Tj ET";

    [Fact]
    public void A_stream_that_does_not_inflate_makes_the_document_skipped_and_reported()
    {
        byte[] zlib = Deflate(Content);
        zlib[2] |= 0b110; // first deflate block of type 3, which does not exist: nothing decodes
        byte[] pdf = MinimalPdf(zlib);

        Assert.False(PdfMerger.IsReadable(pdf, out string? reason));
        Assert.Contains("FlateDecode", reason, StringComparison.Ordinal);

        MergeResult result = PdfMerger.Merge(SampleDocuments.Simple("Base").GeneratePdf(), [new MergeGroup(null, [pdf])]);
        Assets.Save("verification-flate-corrupt-skipped.pdf", result.Pdf);
        SkippedDocument skipped = Assert.Single(result.Skipped);
        Assert.Contains("FlateDecode", skipped.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// The Adler-32 trailer is damaged but the data inflates in full. Viewers draw what decodes, so
    /// the page is kept, and the copy is re-compressed (valid zlib), never copied with its wrong checksum.
    /// </summary>
    [Fact]
    public void A_stream_with_a_wrong_checksum_is_kept_and_recompressed_as_viewers_decode_it()
    {
        byte[] zlib = Deflate(Content);
        zlib[^1] ^= 0xFF;
        byte[] pdf = MinimalPdf(zlib);

        Assert.True(PdfMerger.IsReadable(pdf, out string? reason), reason);
        MergeResult result = PdfMerger.Merge(SampleDocuments.Simple("Base").GeneratePdf(), [new MergeGroup(null, [pdf])]);
        Assets.Save("verification-flate-checksum-recompressed.pdf", result.Pdf);

        Assert.Empty(result.Skipped);
        Assert.True(result.Pdf.AsSpan().IndexOf(zlib) < 0);
        Assert.Contains("Bonjour Flate", Pdf.PageTexts(result.Pdf)[1], StringComparison.Ordinal);
    }

    [Fact]
    public void A_stream_without_its_checksum_is_recompressed_and_keeps_its_content()
    {
        byte[] zlib = Deflate(Content);
        byte[] pdf = MinimalPdf(zlib[..^4]); // inflates, but the Adler-32 trailer is missing

        Assert.True(PdfMerger.IsReadable(pdf));
        MergeResult result = PdfMerger.Merge(SampleDocuments.Simple("Base").GeneratePdf(), [new MergeGroup(null, [pdf])]);
        Assets.Save("verification-flate-truncated-recompressed.pdf", result.Pdf);

        Assert.Empty(result.Skipped);
        IReadOnlyList<string> pages = Pdf.PageTexts(result.Pdf);
        Assert.Equal(2, pages.Count);
        Assert.Contains("Bonjour Flate", pages[1], StringComparison.Ordinal);
    }

    [Fact]
    public void An_intact_stream_is_copied_byte_for_byte()
    {
        byte[] zlib = Deflate(Content);
        MergeResult result = PdfMerger.Merge(SampleDocuments.Simple("Base").GeneratePdf(), [new MergeGroup(null, [MinimalPdf(zlib)])]);
        Assets.Save("verification-flate-intact.pdf", result.Pdf);

        Assert.Empty(result.Skipped);
        Assert.True(result.Pdf.AsSpan().IndexOf(zlib) >= 0);
    }

    private static byte[] Deflate(string text)
    {
        using MemoryStream output = new();
        using (ZLibStream zlib = new(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(Encoding.ASCII.GetBytes(text));
        }

        return output.ToArray();
    }

    /// <summary>A one-page PDF (Helvetica) whose content stream is <paramref name="zlib"/>, with an exact xref.</summary>
    private static byte[] MinimalPdf(byte[] zlib)
    {
        using MemoryStream output = new();
        List<long> offsets = [];
        void Write(string text) => output.Write(Encoding.Latin1.GetBytes(text));
        void Object(string body)
        {
            offsets.Add(output.Position);
            Write($"{offsets.Count} 0 obj\n{body}\nendobj\n");
        }

        Write("%PDF-1.7\n");
        Object("<< /Type /Catalog /Pages 2 0 R >>");
        Object("<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
        Object("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>");
        offsets.Add(output.Position);
        Write($"4 0 obj\n<< /Length {zlib.Length} /Filter /FlateDecode >>\nstream\n");
        output.Write(zlib);
        Write("\nendstream\nendobj\n");
        Object("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        long xref = output.Position;
        Write($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (long offset in offsets)
        {
            Write(string.Create(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n"));
        }

        Write($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return output.ToArray();
    }
}
