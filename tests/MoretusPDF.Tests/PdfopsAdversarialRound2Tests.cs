using System.Globalization;
using System.Text;
using MoretusPDF.Operations;

namespace MoretusPDF.Tests;

/// <summary>Adversarial round 2 on the pdfops track: each test demonstrates a defect.</summary>
public sealed class PdfopsAdversarialRound2Tests
{
    /// <summary>
    /// The round 1 fix makes StreamLengths jump from an indirect /Length to the "next endstream".
    /// When the stream's own (valid, uncompressed) content contains the word "endstream" (any PDF
    /// tutorial or syntax listing does), the scan resumes inside the content again, finds a
    /// "N 0 obj &lt;&lt; /Length 99 0 R &gt;&gt;stream" text, judges the reference missing and
    /// overwrites the page's own text with a number.
    /// </summary>
    [Fact]
    public void Stream_length_repair_never_rewrites_content_that_mentions_endstream()
    {
        const string text = "endstream 7 0 obj << /Length 99 0 R >>stream";
        string content = $"BT /F1 8 Tf 10 100 Td ({text}) Tj ET";
        byte[] valid = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
            $"<< /Length 5 0 R >>\nstream\n{content}\nendstream",
            Encoding.Latin1.GetByteCount(content).ToString(CultureInfo.InvariantCulture));
        string original = PdfPigCheck.ReopenStrictAndLenient(valid)[0];
        Assert.Equal(text, original);

        MergeResult result = PdfMerger.Merge(valid, []);
        Assets.Save("pdfops-adversarial2-endstream-text.pdf", result.Pdf);

        Assert.Equal(original, PdfPigCheck.ReopenStrictAndLenient(result.Pdf)[0]);
    }

    /// <summary>
    /// A Flate content stream whose last bytes are damaged (bit rot, a bad sector): zlib decodes the
    /// first lines, then fails with "invalid distance too far back". PDFium displays "Line 0
    /// visible" to "Line 6 visible"; pdf.js and Acrobat also draw what decoded. The new rule says
    /// it rejects what "PDFium shows as nothing", and it accepts the same stream simply truncated
    /// at the same byte ("viewers show what it holds"), yet it rejects this file, so a document
    /// the viewers display is dropped from the merge.
    /// </summary>
    [Fact]
    public void Flate_content_damaged_only_at_its_end_is_not_rejected()
    {
        byte[] damaged = Convert.FromHexString(
            "789c85d1310e83301044d19e536c09155edb18d35a22554a9f00052447110d52ce4fa83c0ac534ab2d5ef335294bff50512379bbaec6dff792f659f6558c7ccb5196cfda497ecb9c9bf4af43ac5aa91e42d5966aefab76543b5bb5a7da42e540b581cac0f404912366b4bf86668681eba9a28df19f0162b84c35abb730abcc04f4cae63b4b330199");

        // Sanity: the same bytes cut where the damage starts are accepted.
        Assert.True(PdfMerger.IsReadable(Page(damaged[..104]), out string? truncatedReason), truncatedReason);

        byte[] pdf = Page(damaged);
        Assert.True(PdfMerger.IsReadable(pdf, out string? reason), reason);

        // The merged copy is valid: the damaged stream is never copied with its corrupt zlib data.
        MergeResult merged = PdfMerger.Merge(pdf, []);
        Assets.Save("pdfops-adversarial2-flate-tail.pdf", merged.Pdf);
        Assert.Empty(merged.Skipped);

        static byte[] Page(byte[] flate) => HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
            HandPdf.Stream(Encoding.Latin1.GetString(flate), " /Filter /FlateDecode"));
    }

    /// <summary>
    /// The Flate rule only looks at a stream whose FIRST filter is Flate. The very garbage of the
    /// corpus file filter-flate-corrupt.pdf (rejected), merely ASCII85-wrapped as
    /// [/ASCII85Decode /FlateDecode], is accepted, although qpdf reports the same "invalid block
    /// type" decode error and PDFium shows the same blank page.
    /// </summary>
    [Fact]
    public void Corrupt_flate_behind_another_filter_is_rejected_like_the_corpus_case()
    {
        Assert.False(PdfMerger.IsReadable(Assets.Read("Corpus/Synthetic/filter-flate-corrupt.pdf")));
        byte[] pdf = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
            HandPdf.Stream("Gb\"g5r?-2qBlbD2F!,@=F<G+*Ao(mtAKYMlFC?;#F<G\".C]~>", " /Filter [/ASCII85Decode /FlateDecode]"));
        // The input is corrupt on purpose: it is not saved, since Assets.Save validates (qpdf rejects it).
        Assert.False(PdfMerger.IsReadable(pdf));
    }
}
