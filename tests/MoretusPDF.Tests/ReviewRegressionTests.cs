using System.IO.Compression;
using System.Security.Cryptography;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

namespace MoretusPDF.Tests;

/// <summary>
/// Review of feat/market-ready against main: regressions and defects of the integrated tracks
/// (affine canvas and container links, PdfImporter Flate reconciliation, rebuilt text engine).
/// </summary>
public sealed class ReviewRegressionTests
{
    private const string Url = "https://example.org/review";

    private static (PdfRectangle Link, List<Letter> Letters) LinkAndLetters(Action<IContainer> content)
    {
        byte[] pdf = Placed.Page(content);
        using PdfDocument document = PdfDocument.Open(pdf);
        Page page = document.GetPage(1);
        PdfRectangle link = Assert.Single(page.GetHyperlinks()).Bounds;
        return (link, [.. page.Letters.Where(l => !string.IsNullOrWhiteSpace(l.Value))]);
    }

    private static void AssertLinkCoversLetters(PdfRectangle link, List<Letter> letters)
    {
        Assert.NotEmpty(letters);
        foreach (Letter letter in letters)
        {
            PdfPoint middle = letter.BoundingBox.Centroid;
            Assert.True(
                middle.X >= link.Left - 0.5 && middle.X <= link.Right + 0.5 && middle.Y >= link.Bottom - 0.5 && middle.Y <= link.Top + 0.5,
                $"glyph '{letter.Value}' centred at ({middle.X:0.0}, {middle.Y:0.0}) is outside the link [{link.Left:0.0} {link.Bottom:0.0} {link.Right:0.0} {link.Top:0.0}]");
        }
    }

    [Fact]
    public void A_container_link_follows_translated_content()
    {
        (PdfRectangle link, List<Letter> letters) = LinkAndLetters(c => c.Hyperlink(Url).TranslateX(150).Text("Click"));
        AssertLinkCoversLetters(link, letters);
    }

    [Fact]
    public void A_container_link_follows_horizontally_flipped_content()
    {
        (PdfRectangle link, List<Letter> letters) = LinkAndLetters(c => c.Hyperlink(Url).FlipHorizontal().Text("Flipped"));
        AssertLinkCoversLetters(link, letters);
    }

    [Fact]
    public void A_container_link_follows_content_turned_a_quarter()
    {
        (PdfRectangle link, List<Letter> letters) = LinkAndLetters(c => c.Hyperlink(Url).RotateRight().Text("Rotated"));
        AssertLinkCoversLetters(link, letters);
    }

    [Fact]
    public void A_container_link_follows_content_rotated_by_an_angle()
    {
        (PdfRectangle link, List<Letter> letters) = LinkAndLetters(c => c.PaddingTop(100).Hyperlink(Url).Rotate(-30).Text("Slanted link text"));
        AssertLinkCoversLetters(link, letters);
    }

    [Fact]
    public void A_container_link_follows_scaled_and_aligned_content()
    {
        (PdfRectangle link, List<Letter> letters) = LinkAndLetters(c => c.Hyperlink(Url).Scale(2).AlignRight().Text("Big"));
        AssertLinkCoversLetters(link, letters);
    }

    /// <summary>
    /// Main copied every stream of a merged file verbatim. The branch re-compresses an intact Flate
    /// stream whenever its last four bytes are not the Adler-32, which is the case of every stream
    /// whose /Length counts the end-of-line before endstream (common in Distiller files). The copy
    /// may leave that end-of-line out of the data (it is not stream data, ISO 32000-1 7.3.8.1, and
    /// the output must end its zlib data with the Adler-32): the zlib bytes themselves must be
    /// unchanged, so both sides are compared without a trailing end-of-line.
    /// </summary>
    [Theory]
    [InlineData("nasa-tm-2002-211805-pdf13.pdf")]
    [InlineData("nasa-tm-2002-211897-type3.pdf")]
    public void Intact_flate_streams_of_a_merged_file_are_copied_byte_for_byte(string file)
    {
        byte[] source = Assets.Read($"Corpus/{file}");
        MergeResult result = PdfMerger.Merge(SampleDocuments.Simple("Base").GeneratePdf(), [new MergeGroup(null, [source])]);
        Assert.Empty(result.Skipped);

        HashSet<string> copiedRaw = [.. FlateStreams(result.Pdf).Select(s => Hash(WithoutEol(s.Raw)))];
        HashSet<string> copiedDecoded = [.. FlateStreams(result.Pdf).Select(s => Hash(s.Decoded))];
        List<string> rewritten = [];
        foreach ((long number, byte[] raw, byte[] decoded) in FlateStreams(source))
        {
            // Copied (same decoded content in the output) but not with the same bytes.
            if (decoded.Length > 0 && copiedDecoded.Contains(Hash(decoded)) && !copiedRaw.Contains(Hash(WithoutEol(raw))))
            {
                rewritten.Add($"{number} 0 obj ({raw.Length} bytes, ends {Convert.ToHexString(raw[^5..])})");
            }
        }

        Assert.True(rewritten.Count == 0, $"{rewritten.Count} intact Flate streams were re-compressed: {string.Join(", ", rewritten.Take(5))}");
    }

    /// <summary>
    /// The importer accepts a page whose only Flate content stream is damaged at its end because its
    /// own inflater (PdfRepair) decodes text before the damage, as PDFium does ("Line 0 visible" to
    /// "Line 6 visible"). The merged copy must then show that text: a blank page is neither what a
    /// viewer shows of the source nor what README promises ("copied as far as it decodes").
    /// </summary>
    [Fact]
    public void A_flate_stream_damaged_at_its_end_is_merged_as_far_as_it_decodes()
    {
        byte[] damaged = Convert.FromHexString(
            "789c85d1310e83301044d19e536c09155edb18d35a22554a9f00052447110d52ce4fa83c0ac534ab2d5ef335294bff50512379bbaec6dff792f659f6558c7ccb5196cfda497ecb9c9bf4af43ac5aa91e42d5966aefab76543b5bb5a7da42e540b581cac0f404912366b4bf86668681eba9a28df19f0162b84c35abb730abcc04f4cae63b4b330199");
        byte[] source = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
            HandPdf.Stream(System.Text.Encoding.Latin1.GetString(damaged), " /Filter /FlateDecode"));

        MergeResult merged = PdfMerger.Merge(SampleDocuments.Simple("Base").GeneratePdf(), [new MergeGroup(null, [source])]);
        Assert.Empty(merged.Skipped);
        using PdfDocument document = PdfDocument.Open(merged.Pdf, new ParsingOptions { UseLenientParsing = true });
        Assert.Contains("Line 0 visible", document.GetPage(2).Text, StringComparison.Ordinal);
    }

    /// <summary>The same damaged page drawn with PdfPage (form XObject) and merged must show the same text.</summary>
    [Fact]
    public void A_damaged_flate_page_reads_the_same_merged_and_as_a_background()
    {
        string lines = string.Concat(Enumerable.Range(0, 40).Select(i => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"BT /F1 4 Tf 10 {i * 4} Td (Line{i}) Tj ET\n")));
        byte[] flate;
        using (MemoryStream output = new())
        {
            using ZLibStream zlib = new(output, CompressionLevel.Optimal);
            zlib.Write(System.Text.Encoding.Latin1.GetBytes(lines));
            zlib.Flush();
            flate = [.. output.ToArray(), 0x07, 0x00, 0x00]; // then an invalid block type
        }

        byte[] source = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
            HandPdf.Stream(System.Text.Encoding.Latin1.GetString(flate), " /Filter /FlateDecode"));

        byte[] background = Document.Create(c => c.Page(p => { p.Size(200, 200); p.Background().PdfPage(source); })).GeneratePdf();
        MergeResult merged = PdfMerger.Merge(source, []);
        Assert.Empty(merged.Skipped);

        using PdfDocument asForm = PdfDocument.Open(background, new ParsingOptions { UseLenientParsing = true });
        using PdfDocument asPage = PdfDocument.Open(merged.Pdf, new ParsingOptions { UseLenientParsing = true });
        Assert.Contains("Line0", asForm.GetPage(1).Text, StringComparison.Ordinal);
        Assert.Contains("Line0", asPage.GetPage(1).Text, StringComparison.Ordinal);
    }

    private static List<(long Number, byte[] Raw, byte[] Decoded)> FlateStreams(byte[] pdf)
    {
        List<(long, byte[], byte[])> streams = [];
        using PdfDocument document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = true });
        foreach (IndirectReference reference in document.Structure.CrossReferenceTable.ObjectOffsets.Keys)
        {
            if (document.Structure.GetObject(reference)?.Data is StreamToken stream
                && stream.StreamDictionary.Data.GetValueOrDefault("Filter") is NameToken { Data: "FlateDecode" }
                && stream.StreamDictionary.Data.GetValueOrDefault("Type") is not NameToken { Data: "ObjStm" or "XRef" })
            {
                byte[] raw = stream.Data.ToArray();
                streams.Add((reference.ObjectNumber, raw, Inflate(raw)));
            }
        }

        return streams;
    }

    private static byte[] Inflate(byte[] data)
    {
        try
        {
            using MemoryStream input = new(data);
            using ZLibStream zlib = new(input, CompressionMode.Decompress);
            using MemoryStream output = new();
            zlib.CopyTo(output);
            return output.ToArray();
        }
        catch (InvalidDataException)
        {
            return [];
        }
    }

    private static byte[] WithoutEol(byte[] data) => data.AsSpan().TrimEnd("\r\n"u8).ToArray();

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
}
