using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using MoretusPDF.Operations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

namespace MoretusPDF.Tests;

/// <summary>
/// Performance review of feat/market-ready against main. PdfImporter.CheckedFlate decides that a
/// FlateDecode stream is "complete" only when the Adler-32 trailer is the last 4 bytes of the stream
/// data. Real files (both NASA corpus PDFs) put the end-of-line before "endstream" inside /Length, so
/// intact streams are inflated and re-compressed with CompressionLevel.Optimal on every merge, which
/// is the main cost of the merge regression (nasa-tm-2002-211805-pdf13.pdf merges 3.7x slower than on
/// main) and breaks the documented "an intact stream is copied byte for byte".
/// </summary>
[Collection(SerialTimingTests.Name)]
public sealed class ReviewPerformanceTests
{
    [Fact]
    public void An_intact_flate_stream_whose_length_includes_the_eol_is_copied_byte_for_byte()
    {
        byte[] zlib = Compress(ContentOperators(2_000));
        byte[] exact = FlatePagePdf(zlib, string.Empty);
        byte[] withEol = FlatePagePdf(zlib, "\r\n");

        byte[] mergedExact = PdfMerger.Merge(exact, []).Pdf;
        byte[] mergedWithEol = PdfMerger.Merge(withEol, []).Pdf;

        // Control: without the trailing EOL the zlib data is copied unchanged.
        Assert.True(mergedExact.AsSpan().IndexOf(zlib) >= 0, "control: exact /Length stream must be copied verbatim");

        // The same intact zlib data followed by CR LF inside /Length is re-compressed instead.
        Assert.True(mergedWithEol.AsSpan().IndexOf(zlib) >= 0, "an intact zlib stream followed by an EOL inside /Length was re-compressed instead of copied");
    }

    [Fact]
    public void Corpus_streams_that_inflate_intact_are_not_recompressed_by_merge()
    {
        byte[] source = Assets.Read("Corpus/nasa-tm-2002-211805-pdf13.pdf");
        List<byte[]> intact = IntactZlibStreams(source);
        Assert.NotEmpty(intact);

        byte[] merged = PdfMerger.Merge(source, []).Pdf;
        int recompressed = intact.Count(z => merged.AsSpan().IndexOf(z) < 0);

        Assert.True(recompressed == 0, string.Create(CultureInfo.InvariantCulture,
            $"{recompressed} of {intact.Count} intact FlateDecode streams of the NASA corpus file were re-compressed instead of copied"));
    }

    /// <summary>
    /// Ratio, not absolute time: the same intact content stream must cost about the same to merge
    /// whether or not its /Length counts the EOL before "endstream". Today the EOL variant pays for a
    /// full CompressionLevel.Optimal re-compression.
    /// </summary>
    [Fact]
    public void Merging_an_intact_stream_with_a_trailing_eol_costs_about_the_same_as_without()
    {
        byte[] zlib = Compress(ContentOperators(40_000));
        byte[] exact = FlatePagePdf(zlib, string.Empty);
        byte[] withEol = FlatePagePdf(zlib, "\r\n");

        // Warm up both paths.
        _ = PdfMerger.Merge(exact, []);
        _ = PdfMerger.Merge(withEol, []);

        double exactMs = Median(() => PdfMerger.Merge(exact, []));
        double eolMs = Median(() => PdfMerger.Merge(withEol, []));
        double ratio = eolMs / exactMs;

        Assert.True(ratio < 1.5, string.Create(CultureInfo.InvariantCulture,
            $"merging the EOL variant took {eolMs:F1} ms vs {exactMs:F1} ms for the exact /Length ({ratio:F1}x)"));
    }

    private static double Median(Action action)
    {
        List<double> times = [];
        for (int i = 0; i < 7; i++)
        {
            Stopwatch watch = Stopwatch.StartNew();
            action();
            times.Add(watch.Elapsed.TotalMilliseconds);
        }

        times.Sort();
        return times[times.Count / 2];
    }

    private static string ContentOperators(int lines)
    {
        StringBuilder content = new();
        for (int i = 0; i < lines; i++)
        {
            content.Append(CultureInfo.InvariantCulture, $"BT /F1 6 Tf {10 + (i % 7)} {10 + (i % 180)} Td (Row {i} value {i * 37 % 1009}) Tj ET\n");
        }

        return content.ToString();
    }

    private static byte[] Compress(string text)
    {
        using MemoryStream output = new();
        using (ZLibStream zlib = new(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(Encoding.Latin1.GetBytes(text));
        }

        return output.ToArray();
    }

    /// <summary>One page whose content is <paramref name="zlib"/> followed by <paramref name="trailing"/>, both counted in /Length.</summary>
    private static byte[] FlatePagePdf(byte[] zlib, string trailing)
    {
        string data = Encoding.Latin1.GetString(zlib) + trailing;
        return HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
            string.Create(CultureInfo.InvariantCulture, $"<< /Length {data.Length} /Filter /FlateDecode >>\nstream\n{data}\nendstream"));
    }

    /// <summary>The zlib bytes (header to Adler-32 trailer) of every FlateDecode stream that inflates with a correct checksum.</summary>
    private static List<byte[]> IntactZlibStreams(byte[] pdf)
    {
        List<byte[]> result = [];
        using PdfDocument document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = true });
        foreach (IndirectReference reference in document.Structure.CrossReferenceTable.ObjectOffsets.Keys)
        {
            if (document.Structure.GetObject(reference).Data is not StreamToken stream
                || !stream.StreamDictionary.TryGet(NameToken.Filter, out IToken filter)
                || filter is not NameToken { Data: "FlateDecode" })
            {
                continue;
            }

            // The hint stream of a linearized file (/S, no /Type) belongs to the linearization, not
            // to the document: a merge drops it, as main did.
            if (stream.StreamDictionary.ContainsKey(NameToken.S) && !stream.StreamDictionary.ContainsKey(NameToken.Type))
            {
                continue;
            }

            byte[] data = stream.Data.ToArray();
            byte[] inflated;
            try
            {
                using MemoryStream input = new(data);
                using ZLibStream zlib = new(input, CompressionMode.Decompress);
                using MemoryStream output = new();
                zlib.CopyTo(output);
                inflated = output.ToArray();
            }
            catch (InvalidDataException)
            {
                continue;
            }

            uint adler = Adler32(inflated);
            for (int end = data.Length; end >= Math.Max(6, data.Length - 4); end--)
            {
                if (BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(end - 4)) == adler)
                {
                    result.Add(data[..end]);
                    break;
                }
            }
        }

        return result;
    }

    private static uint Adler32(byte[] data)
    {
        uint a = 1;
        uint b = 0;
        foreach (byte value in data)
        {
            a = (a + value) % 65521;
            b = (b + a) % 65521;
        }

        return (b << 16) | a;
    }
}
