using MoretusPDF.Fluent;
using MoretusPDF.Operations;
using UglyToad.PdfPig;

namespace MoretusPDF.Tests;

/// <summary>
/// Every corpus file has an expected verdict (readable or not) and page count. A readable file must
/// merge, the result must reopen with PdfPig in strict and lenient mode, and its text must survive.
/// The verdicts follow what qpdf and PDFium make of each file (see Assets/Corpus/README.md).
/// </summary>
public sealed class PdfOpsCorpusTests
{
    /// <summary>File (under Assets/Corpus), expected verdict and expected page count.</summary>
    public static TheoryData<string, bool, int> Corpus() => new()
    {
        // Real-world files (US federal works).
        { "f1040.pdf", true, 2 },
        { "fw4.pdf", true, 5 },
        { "fw9.pdf", true, 6 },
        { "faa-airport-diagram.pdf", true, 1 },
        { "encrypted-aes256-nouserpw.pdf", true, 1 },
        { "encrypted-rc4-nouserpw.pdf", true, 1 },
        { "encrypted-userpw.pdf", false, 0 },
        { "nist-tn2250-optional-content.pdf", true, 18 },
        { "nasa-tm-2002-211805-pdf13.pdf", true, 16 },
        { "nasa-tm-2002-211897-type3.pdf", true, 16 },
        { "usgs-fs-192-97-pdf12.pdf", true, 4 },
        { "usgs-fs-190-95-scanned.pdf", true, 2 },

        // Synthetic edge cases (Synthetic/generate.py).
        { "Synthetic/pdf20-header.pdf", true, 2 },
        { "Synthetic/pdf13-classic.pdf", true, 2 },
        { "Synthetic/xref-wrong-offsets.pdf", true, 2 },
        { "Synthetic/no-startxref.pdf", true, 2 },
        { "Synthetic/no-xref-no-startxref.pdf", true, 2 },
        { "Synthetic/no-trailer.pdf", true, 2 },
        { "Synthetic/garbage-before-header.pdf", true, 2 },
        { "Synthetic/stream-length-short.pdf", true, 1 },
        { "Synthetic/stream-length-long.pdf", true, 1 },
        { "Synthetic/pagetree-cyclic.pdf", true, 2 },
        { "Synthetic/pagetree-inherited.pdf", true, 2 },
        { "Synthetic/contents-array.pdf", true, 1 },
        { "Synthetic/page-without-contents.pdf", true, 3 },
        { "Synthetic/filter-lzw.pdf", true, 1 },
        { "Synthetic/filter-ascii85.pdf", true, 1 },
        { "Synthetic/filter-runlength.pdf", true, 1 },
        { "Synthetic/filter-chain.pdf", true, 1 },
        { "Synthetic/filter-flate-corrupt.pdf", false, 0 },
        { "Synthetic/zero-pages.pdf", false, 0 },
        { "Synthetic/count-too-high.pdf", true, 2 },
        { "Synthetic/count-too-low.pdf", true, 2 },
        { "Synthetic/dangling-references.pdf", true, 1 },
        { "Synthetic/kid-missing.pdf", false, 0 },
        { "Synthetic/hybrid-xrefstm.pdf", true, 1 },
        { "Synthetic/objstm-extends.pdf", true, 1 },
        { "Synthetic/encrypted-aes128-nouserpw.pdf", true, 2 },
        { "Synthetic/encrypted-rc4-40-nouserpw.pdf", true, 2 },
        { "Synthetic/encrypted-aes128-userpw.pdf", false, 0 },
        { "Synthetic/encrypted-rc4-40-userpw.pdf", false, 0 },
    };

    [Theory]
    [MemberData(nameof(Corpus))]
    public void Verdict_page_count_and_text_survive_the_merge(string file, bool readable, int pages)
    {
        ArgumentNullException.ThrowIfNull(file);
        byte[] pdf = Assets.Read($"Corpus/{file}");
        byte[] basePdf = SampleDocuments.Simple("Base").GeneratePdf();
        Assert.Equal(readable, PdfMerger.IsReadable(pdf, out string? reason));

        MergeResult result = PdfMerger.Merge(basePdf, [new MergeGroup(null, [pdf], "Corpus")]);
        string name = Path.GetFileNameWithoutExtension(file);
        Assets.Save($"pdfops-corpus-{name}.pdf", result.Pdf);
        IReadOnlyList<string> texts = PdfPigCheck.ReopenStrictAndLenient(result.Pdf);
        int basePages = Pdf.PageTexts(basePdf).Count;
        if (!readable)
        {
            SkippedDocument skipped = Assert.Single(result.Skipped);
            Assert.Equal(reason, skipped.Reason);
            Assert.Equal(basePages, texts.Count);
            return;
        }

        Assert.Empty(result.Skipped);
        Assert.Equal(basePages + pages, texts.Count);
        string[] merged = [.. texts.Skip(basePages)];
        if (file.StartsWith("Synthetic/", StringComparison.Ordinal))
        {
            // Every synthetic page with text says "<case> p<N>" (encrypted files are copies of pdf13-classic).
            string marker = name.StartsWith("encrypted-", StringComparison.Ordinal) ? "pdf13-classic" : name;
            int textPages = name == "page-without-contents" ? 1 : pages;
            for (int page = 1; page <= textPages; page++)
            {
                Assert.Contains($"{marker} p{page}", merged[page - 1], StringComparison.Ordinal);
            }
        }
        else
        {
            // The merged pages extract exactly the text PdfPig extracts from the original.
            using PdfDocument original = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = true });
            Assert.Equal(original.GetPages().Select(p => p.Text), merged);
        }
    }

    [Fact]
    public void Inherited_attributes_of_intermediate_pages_nodes_are_written_on_each_page()
    {
        byte[] merged = PdfMerger.Merge(Assets.Read("Corpus/Synthetic/pagetree-inherited.pdf"), []).Pdf;
        using PdfDocument document = PdfDocument.Open(merged, new ParsingOptions { UseLenientParsing = false });
        foreach (UglyToad.PdfPig.Content.Page page in document.GetPages())
        {
            // The intermediate node's MediaBox (612 x 792) wins over the root's, and its Rotate applies.
            Assert.Equal(90, page.Rotation.Value);
            Assert.Equal(612, page.MediaBox.Bounds.Width, 3);
            Assert.Equal(792, page.MediaBox.Bounds.Height, 3);
            Assert.NotEmpty(page.Letters);
        }
    }
}
