using System.Diagnostics;
using System.Security.Cryptography;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;

namespace MoretusPDF.Demo.Documents.Generation;

/// <summary>A generated PDF and the facts the UI shows about it.</summary>
/// <param name="Pdf">The PDF bytes.</param>
/// <param name="Elapsed">Time spent producing the bytes (rendering only, not the checks below).</param>
/// <param name="PageCount">Number of pages, read back with PdfPig in strict mode.</param>
/// <param name="Size">Length of <paramref name="Pdf"/> in bytes.</param>
/// <param name="Sha256Hex">SHA-256 of the bytes, lowercase hexadecimal: the same input gives the same hash.</param>
public sealed record GenerationResult(byte[] Pdf, TimeSpan Elapsed, int PageCount, long Size, string Sha256Hex);

/// <summary>Runs a generation, times it and checks that the output reads back as a PDF.</summary>
public static class PdfGenerator
{
    /// <summary>Generates <paramref name="document"/>.</summary>
    public static GenerationResult Generate(IDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Generate(document.GeneratePdf);
    }

    /// <summary>
    /// Calls <paramref name="render"/> (timed), then opens the bytes with PdfPig with lenient parsing off to
    /// count the pages, and hashes them. A PDF PdfPig cannot read throws.
    /// </summary>
    public static GenerationResult Generate(Func<byte[]> render)
    {
        ArgumentNullException.ThrowIfNull(render);

        long start = Stopwatch.GetTimestamp();
        byte[] pdf = render();
        TimeSpan elapsed = Stopwatch.GetElapsedTime(start);

        int pageCount;
        using (PdfDocument document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false }))
        {
            pageCount = document.NumberOfPages;
        }

        return new GenerationResult(pdf, elapsed, pageCount, pdf.LongLength, Convert.ToHexStringLower(SHA256.HashData(pdf)));
    }
}
