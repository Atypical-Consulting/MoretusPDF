using System.IO.Compression;
using System.Text;
using MoretusPDF.Operations;
using MoretusPDF.Pdf;

namespace MoretusPDF.Tests;

/// <summary>The narrow repairs and stricter rules of the reader, on hand-built files.</summary>
public sealed class PdfOpsRepairTests
{
    [Fact]
    public void Empty_or_truncated_flate_content_is_accepted_but_garbage_is_not()
    {
        byte[] full = Zlib(Encoding.ASCII.GetBytes(HandPdf.Texts(("Truncated but readable", 20, 100)) + new string(' ', 2000)));
        Assert.True(PdfRepair.Inflates(Zlib([])));
        Assert.True(PdfRepair.Inflates(full));
        Assert.True(PdfRepair.Inflates(full.AsSpan(0, full.Length / 2)));
        Assert.True(PdfRepair.Inflates(full.AsSpan(2))); // raw deflate, no zlib header
        Assert.False(PdfRepair.Inflates("x\u009cÿþ garbage"u8));

        Assert.True(PdfMerger.IsReadable(WithFlateContent(Zlib([]))));
        Assert.True(PdfMerger.IsReadable(WithFlateContent(full[..(full.Length / 2)])));
        Assert.False(PdfMerger.IsReadable(WithFlateContent([0x78, 0x9C, 0xFF, 0xFE, 0x01, 0x02]), out string? reason));
        Assert.Contains("FlateDecode", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Stream_length_past_the_end_is_rewritten_in_place_with_the_same_width()
    {
        byte[] pdf = Assets.Read("Corpus/Synthetic/stream-length-long.pdf");
        byte[] repaired = PdfRepair.StreamLengths(pdf);
        Assert.Equal(pdf.Length, repaired.Length);
        Assert.Contains("/Length 53   >>", Encoding.Latin1.GetString(repaired), StringComparison.Ordinal);
        Assert.Equal(pdf.Length, pdf.Zip(repaired).Count(p => p.First == p.Second) + 4);

        // A correct file is returned as is.
        byte[] fine = Assets.Read("Corpus/fw9.pdf");
        Assert.Same(fine, PdfRepair.StreamLengths(fine));
    }

    [Fact]
    public void A_page_tree_deeper_than_256_levels_is_rejected_without_overflowing_the_stack()
    {
        List<string> objects = ["<< /Type /Catalog /Pages 2 0 R >>"];
        const int depth = 5000;
        for (int level = 0; level < depth; level++)
        {
            objects.Add($"<< /Type /Pages /Kids [{level + 3} 0 R] /Count 1 >>");
        }

        objects.Add($"<< /Type /Page /MediaBox [0 0 100 100] /Contents {depth + 3} 0 R >>");
        objects.Add(HandPdf.Stream(string.Empty));
        Assert.False(PdfMerger.IsReadable(HandPdf.Build([.. objects]), out string? reason));
        Assert.Contains("too large or too deep", reason, StringComparison.Ordinal);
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

    private static byte[] WithFlateContent(byte[] data)
    {
        string latin1 = Encoding.Latin1.GetString(data);
        return HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
            $"<< /Length {data.Length} /Filter /FlateDecode >>\nstream\n{latin1}\nendstream");
    }
}
