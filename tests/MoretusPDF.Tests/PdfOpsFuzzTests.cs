// A fuzz harness must observe every failure, whatever its type.
#pragma warning disable CA1031
using System.Globalization;
using System.Text;
using MoretusPDF.Fluent;
using MoretusPDF.Operations;
using MoretusPDF.Pdf;
using UglyToad.PdfPig;

namespace MoretusPDF.Tests;

/// <summary>
/// Seeded byte-mutation and truncation fuzzing of the merge: for every variant, Merge never throws,
/// IsReadable agrees with Merge, and the output reopens with PdfPig in strict and lenient mode
/// with the expected page count. Seeds are fixed, so a failure names a reproducible variant.
/// </summary>
public sealed class PdfOpsFuzzTests
{
    private static readonly int VariantsPerFamily = int.TryParse(Environment.GetEnvironmentVariable("MORETUS_FUZZ_VARIANTS"), out int count) ? count : 200;

    private static readonly byte[][] Keywords = [.. new[] { "obj", "endobj", "stream", "endstream", "xref", "trailer", "startxref", "/Length", "/Kids", "/Pages", "/Root", "/Filter", "/Count", "/Contents", "R" }.Select(Encoding.ASCII.GetBytes)];

    public static TheoryData<string> Families() =>
    [
        "Synthetic/pdf13-classic.pdf",
        "Synthetic/objstm-extends.pdf",
        "Synthetic/hybrid-xrefstm.pdf",
        "Synthetic/filter-lzw.pdf",
        "Synthetic/encrypted-aes128-nouserpw.pdf",
        "fw9.pdf",
        "faa-airport-diagram.pdf",
    ];

    [Theory]
    [MemberData(nameof(Families))]
    public void Merge_never_throws_agrees_with_IsReadable_and_always_reopens(string family)
    {
        ArgumentNullException.ThrowIfNull(family);
        byte[] original = Assets.Read($"Corpus/{family}");
        byte[] basePdf = SampleDocuments.Simple("Fuzz base").GeneratePdf();
        string[] baseTexts = [.. Pdf.PageTexts(basePdf)];
        int basePages = baseTexts.Length;
        List<string> failures = [];
        int readable = 0;
        int compared = 0;
        for (int variant = 0; variant < VariantsPerFamily; variant++)
        {
            // Stable across processes (HashCode and string.GetHashCode are randomized per process).
            int seed = (variant * 7919) + family.Sum(c => c * 31);
            (byte[] mutated, string how) = Mutate(original, new Random(seed));
            string id = string.Create(CultureInfo.InvariantCulture, $"{family} #{variant} seed {seed} ({how})");
            try
            {
                bool isReadable = PdfMerger.IsReadable(mutated, out string? reason);
                MergeResult result = PdfMerger.Merge(basePdf, [new MergeGroup(null, [mutated], "Fuzz")]);
                if (isReadable != (result.Skipped.Count == 0))
                {
                    failures.Add($"{id}: IsReadable={isReadable} but Merge skipped={result.Skipped.Count} ({reason})");
                    continue;
                }

                // The output always reopens, strict and lenient. Every page whose text PdfPig can
                // extract from the mutated source (after the same narrow repairs the importer
                // applies) starts the merged copy's text: merging never makes a page
                // less readable. Garbage content stays garbage, and a page PdfPig reads as empty
                // from the source may read better from the copy (the repairs and page-tree walk
                // can recover what PdfPig alone does not).
                foreach (bool lenient in new[] { false, true })
                {
                    string?[] merged = Texts(result.Pdf, lenient) ?? throw new InvalidDataException($"merged output does not reopen (lenient={lenient})");
                    int imported = merged.Length - basePages;
                    if (isReadable ? imported <= 0 : imported != 0)
                    {
                        failures.Add($"{id}: {merged.Length} merged pages (lenient={lenient}), readable={isReadable}");
                        break;
                    }

                    if (!merged.Take(basePages).SequenceEqual(baseTexts))
                    {
                        failures.Add($"{id}: base pages changed (lenient={lenient})");
                    }

                    if (isReadable && Texts(PdfRepair.StreamLengths(mutated), lenient) is string?[] source && source.Length == imported)
                    {
                        compared += lenient ? 1 : 0;
                        for (int page = 0; page < imported; page++)
                        {
                            // The copy may read further than the source: a Flate content stream PdfPig
                            // cannot decode is copied empty instead of as raw binary, which stops
                            // PdfPig's parsing of the page's later content streams in the source.
                            // Emptying it can also leave a later Q without its q, which only strict
                            // parsing rejects (viewers ignore it): the lenient pass still compares that page.
                            string? copy = merged[basePages + page];
                            if (copy is null && !lenient)
                            {
                                continue;
                            }

                            if (source[page] is { Length: > 0 } text && copy?.StartsWith(text, StringComparison.Ordinal) != true)
                            {
                                failures.Add($"{id}: page {page + 1} text differs after merge (lenient={lenient})");
                            }
                        }
                    }
                }

                readable += isReadable ? 1 : 0;
                if (variant % 25 == 0 && !result.Pdf.AsSpan().SequenceEqual(PdfMerger.Merge(basePdf, [new MergeGroup(null, [mutated], "Fuzz")]).Pdf))
                {
                    failures.Add($"{id}: merge is not deterministic");
                }
            }
            catch (Exception exception)
            {
                failures.Add($"{id}: {exception.GetType().Name}: {exception.Message}");
            }
        }

        Assert.True(failures.Count == 0, $"{failures.Count} failing variant(s):\n{string.Join('\n', failures)}");

        // The mutations must exercise both outcomes, or the test proves nothing.
        Assert.InRange(readable, 1, VariantsPerFamily - 1);
        Assert.True(compared >= readable / 2, $"only {compared} of {readable} readable variants had a text oracle");
    }

    /// <summary>Text of every page (null for a page PdfPig cannot read), or null when the file does not open.</summary>
    private static string?[]? Texts(byte[] pdf, bool lenient)
    {
        ParsingOptions options = new() { UseLenientParsing = lenient, SkipMissingFonts = lenient };
        PdfDocument? document = null;
        try
        {
            document = PdfDocument.Open(pdf, options);
            string?[] texts = new string?[document.NumberOfPages];
            for (int page = 1; page <= texts.Length; page++)
            {
                try
                {
                    texts[page - 1] = document.GetPage(page).Text;
                }
                catch (Exception)
                {
                    texts[page - 1] = null;
                }
            }

            return texts;
        }
        catch (Exception) when (document is null)
        {
            return null;
        }
        finally
        {
            document?.Dispose();
        }
    }

    /// <summary>One random mutation: truncation, byte flips, overwritten or deleted ranges, duplicated ranges, or a hit on a keyword.</summary>
    private static (byte[] Data, string How) Mutate(byte[] original, Random random)
    {
        List<byte> data = [.. original];
        int kind = random.Next(7);
        switch (kind)
        {
            case 0:
                int length = random.Next(1, original.Length);
                return (original[..length], $"truncate at {length}");
            case 1:
                int flips = random.Next(1, 12);
                for (int i = 0; i < flips; i++)
                {
                    data[random.Next(data.Count)] ^= (byte)random.Next(1, 256);
                }

                return ([.. data], $"flip {flips} bytes");
            case 2:
                int start = random.Next(data.Count);
                int count = Math.Min(random.Next(1, 64), data.Count - start);
                for (int i = start; i < start + count; i++)
                {
                    data[i] = (byte)random.Next(256);
                }

                return ([.. data], $"overwrite {count} at {start}");
            case 3:
                int from = random.Next(data.Count);
                int removed = Math.Min(random.Next(1, 512), data.Count - from);
                data.RemoveRange(from, removed);
                return ([.. data], $"delete {removed} at {from}");
            case 4:
                int source = random.Next(data.Count);
                int copied = Math.Min(random.Next(1, 256), data.Count - source);
                data.InsertRange(random.Next(data.Count), original.AsSpan(source, copied).ToArray());
                return ([.. data], $"duplicate {copied} from {source}");
            case 5:
                int digit = random.Next(data.Count);
                while (digit < data.Count && !char.IsAsciiDigit((char)data[digit]))
                {
                    digit++;
                }

                if (digit < data.Count)
                {
                    data[digit] = (byte)('0' + random.Next(10));
                }

                return ([.. data], $"digit at {digit}");
            default:
                byte[] keyword = Keywords[random.Next(Keywords.Length)];
                int origin = random.Next(original.Length);
                int at = original.AsSpan(origin).IndexOf(keyword);
                at = at < 0 ? original.AsSpan().IndexOf(keyword) : origin + at;
                if (at < 0)
                {
                    return (original[..(original.Length / 2)], "truncate at half");
                }

                data[Math.Min(at + random.Next(keyword.Length), data.Count - 1)] = (byte)random.Next(256);
                return ([.. data], $"hit {Encoding.ASCII.GetString(keyword)} near {at}");
        }
    }
}
