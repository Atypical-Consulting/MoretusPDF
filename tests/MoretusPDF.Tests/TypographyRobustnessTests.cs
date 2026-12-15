using System.Buffers.Binary;
using System.Diagnostics;
using MoretusPDF.Drawing;
using MoretusPDF.Fonts;

namespace MoretusPDF.Tests;

public sealed class TypographyRobustnessTests
{
    private const int Seed = 20261215;
    private const int MutationsPerFont = 250;

    private static readonly string[] Sources = ["Roboto-Regular.ttf", "SourceSans3-Regular.otf", "Roboto-Collection.ttc", "DejaVuSans.ttf"];

    public static TheoryData<string, byte[]> Garbage => new()
    {
        { "empty", [] },
        { "4 bytes", [0, 1, 0, 0] },
        { "11 bytes", [0, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0] },
        { "text", "this is definitely not a font file, just some text"u8.ToArray() },
        { "pdf", Assets.Read("Corpus/fw9.pdf") },
        { "png", Assets.Read("Images/logo-rgba.png") },
        { "woff", [.. "wOFF"u8, .. new byte[64]] },
        { "woff2", [.. "wOF2"u8, .. new byte[64]] },
        { "ttc with absurd count", [.. "ttcf"u8, 0, 1, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF, .. new byte[32]] },
        { "ttc with face beyond the end", [.. "ttcf"u8, 0, 1, 0, 0, 0, 0, 0, 1, 0x7F, 0, 0, 0] },
        { "ttc with no face", [.. "ttcf"u8, 0, 1, 0, 0, 0, 0, 0, 0] },
        { "OTTO without tables", [.. "OTTO"u8, 0, 0, 0, 0, 0, 0, 0, 0] },
        { "table directory beyond the end", [0, 1, 0, 0, 0xFF, 0xFF, 0, 0, 0, 0, 0, 0] },
    };

    [Theory]
    [MemberData(nameof(Garbage))]
    public void Garbage_is_rejected_at_registration_with_a_documented_exception(string name, byte[] data)
    {
        Exception? error = Record.Exception(() => FontManager.RegisterFont(new MemoryStream(data)));

        Assert.True(error is NotSupportedException or InvalidDataException, $"{name}: {error}");
        Assert.Equal("Roboto-Regular", FontManager.Resolve(null, 400, italic: false).Primary.Font.PostScriptName);
    }

    [Theory]
    [InlineData("Roboto-Regular.ttf")]
    [InlineData("SourceSans3-Regular.otf")]
    [InlineData("Roboto-Collection.ttc")]
    public void Truncation_inside_any_table_is_rejected(string file)
    {
        byte[] font = Assets.Read($"Fonts/{file}");
        List<(string Tag, int Offset, int Length)> tables = Tables(font);
        Assert.NotEmpty(tables);
        foreach ((string tag, int offset, int length) in tables.Where(t => t.Length > 1))
        {
            byte[] truncated = font[..(offset + (length / 2))];
            Exception? error = Record.Exception(() => OpenTypeFont.Load(truncated));
            Assert.True(error is InvalidDataException, $"cut inside '{tag}': {error}");
        }

        foreach (int length in new[] { 0, 1, 4, 11, 12, 13, 20, 100 })
        {
            Exception? error = Record.Exception(() => OpenTypeFont.Load(font[..length]));
            Assert.True(error is NotSupportedException or InvalidDataException, $"cut at {length}: {error}");
        }
    }

    /// <summary>
    /// 1000 seeded mutations (bit flips, extreme values and garbage blocks aimed at table directories
    /// and table headers, truncations) of TrueType, CFF and collection fonts. Every one must either
    /// be rejected with NotSupportedException/InvalidDataException, or load into faces whose whole
    /// render-time surface (glyph lookup, advances, kerning, subsetting, CFF program) works.
    /// </summary>
    [Fact(Timeout = 600_000)]
    public async Task Seeded_fuzzing_never_escapes_the_documented_exceptions_or_hangs()
    {
        (int Total, int Rejected, int Accepted) result = await Task.Run(Fuzz, TestContext.Current.CancellationToken);

        TestContext.Current.TestOutputHelper?.WriteLine($"{result.Total} mutations: {result.Rejected} rejected, {result.Accepted} loaded and exercised");
        Assert.Equal(Sources.Length * MutationsPerFont, result.Total);
        Assert.True(result.Total >= 300);
        Assert.True(result.Rejected > 0, "no mutation was rejected: the fuzzer is not reaching the structures");
        Assert.True(result.Accepted > 0, "no mutation survived: the fuzzer is not exercising loaded fonts");
    }

    private static (int Total, int Rejected, int Accepted) Fuzz()
    {
        Random random = new(Seed);
        int total = 0;
        int rejected = 0;
        int accepted = 0;
        foreach (string file in Sources)
        {
            byte[] original = Assets.Read($"Fonts/{file}");
            int[] hotSpots = HotSpots(original);
            for (int i = 0; i < MutationsPerFont; i++)
            {
                byte[] mutated = Mutate(original, hotSpots, random, out string description);
                string context = $"{file} mutation {i} ({description}), seed {Seed}";
                Stopwatch clock = Stopwatch.StartNew();
                IReadOnlyList<OpenTypeFont>? faces = null;
                try
                {
                    faces = FontManager.Parse(new MemoryStream(mutated));
                }
                catch (Exception error) when (error is NotSupportedException or InvalidDataException)
                {
                    rejected++;
                }
                catch (Exception error)
                {
                    throw new Xunit.Sdk.XunitException($"{context}: unexpected {error}");
                }

                if (faces is not null)
                {
                    accepted++;
                    try
                    {
                        Exercise(faces);
                    }
                    catch (Exception error)
                    {
                        throw new Xunit.Sdk.XunitException($"{context}: font was accepted but failed later: {error}");
                    }
                }

                // A hang guard, not a benchmark: wall-clock time, so the budget leaves room for the full
                // suite of both target frameworks running at once under coverage instrumentation.
                Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"{context}: took {clock.Elapsed}");
                total++;
            }
        }

        return (total, rejected, accepted);
    }

    /// <summary>Everything the renderer does with a registered font.</summary>
    private static void Exercise(IReadOnlyList<OpenTypeFont> faces)
    {
        foreach (OpenTypeFont face in faces)
        {
            List<ushort> glyphs = [];
            for (int codePoint = 0; codePoint < 0x2200; codePoint++)
            {
                if (face.HasGlyph(codePoint))
                {
                    glyphs.Add(face.GetGlyph(codePoint));
                }
            }

            foreach (ushort left in glyphs.Take(40))
            {
                foreach (ushort right in glyphs.Take(40))
                {
                    _ = face.GetKerning(left, right) + face.GetAdvance(left);
                }
            }

            _ = (face.FamilyName, face.PostScriptName, face.BoundingBox.Count, face.Ascender, face.Descender, face.CapHeight, face.ItalicAngle);
            byte[] program = face.IsCff ? face.CffProgram() : face.Subset(glyphs);
            Assert.NotEmpty(program);
        }
    }

    private static byte[] Mutate(byte[] original, int[] hotSpots, Random random, out string description)
    {
        byte[] data = (byte[])original.Clone();
        int Spot() => Math.Min(hotSpots[random.Next(hotSpots.Length)] + random.Next(64), data.Length - 4);
        switch (random.Next(5))
        {
            case 0:
                int flips = random.Next(1, 9);
                for (int f = 0; f < flips; f++)
                {
                    data[random.Next(data.Length)] ^= (byte)(1 << random.Next(8));
                }

                description = $"{flips} random bit flips";
                return data;
            case 1:
                int at = Spot();
                data[at] = (byte)random.Next(256);
                data[at + 1] = (byte)random.Next(256);
                description = $"random bytes at {at}";
                return data;
            case 2:
                int position = Spot() & ~1;
                uint[] extremes = [0, 0xFFFF, 0x7FFF, 0x8000, 0xFFFFFFFF, 0x7FFFFFFF, 1];
                uint value = extremes[random.Next(extremes.Length)];
                if (random.Next(2) == 0)
                {
                    BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(position), (ushort)value);
                }
                else
                {
                    BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(position), value);
                }

                description = $"extreme value {value:X} at {position}";
                return data;
            case 3:
                int length = random.Next(2) == 0 ? Spot() : random.Next(data.Length);
                description = $"truncated to {length}";
                return data[..length];
            default:
                int start = Spot();
                int size = Math.Min(random.Next(16, 257), data.Length - start);
                random.NextBytes(data.AsSpan(start, size));
                description = $"{size} garbage bytes at {start}";
                return data;
        }
    }

    /// <summary>Starts of the table directories and of every table: where the structure lives.</summary>
    private static int[] HotSpots(byte[] font) => [0, .. Directories(font), .. Tables(font).Select(t => t.Offset)];

    private static IEnumerable<int> Directories(byte[] font)
    {
        if (BinaryPrimitives.ReadUInt32BigEndian(font) != 0x74746366)
        {
            return [0];
        }

        int count = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(8));
        return Enumerable.Range(0, count).Select(i => (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(12 + (i * 4))));
    }

    private static List<(string Tag, int Offset, int Length)> Tables(byte[] font)
    {
        List<(string, int, int)> tables = [];
        foreach (int directory in Directories(font))
        {
            int count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(directory + 4));
            for (int i = 0; i < count; i++)
            {
                int record = directory + 12 + (i * 16);
                tables.Add((System.Text.Encoding.ASCII.GetString(font, record, 4), (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 8)), (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 12))));
            }
        }

        return tables;
    }
}
