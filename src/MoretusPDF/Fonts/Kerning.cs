namespace MoretusPDF.Fonts;

/// <summary>
/// Pair kerning of one font: the GPOS 'kern' feature (pair adjustment lookups, type 2 formats 1
/// and 2, also behind extension lookups, type 9) for the DFLT and latn scripts; when the font has
/// none, the legacy 'kern' table (format 0). Values are horizontal advance adjustments in font units.
/// Immutable after construction.
/// </summary>
internal sealed class Kerning
{
    private readonly PairSubtable[][] lookups;
    private readonly Dictionary<uint, int>? pairs;

    private Kerning(PairSubtable[][] lookups, Dictionary<uint, int>? pairs)
    {
        this.lookups = lookups;
        this.pairs = pairs;
    }

    public static Kerning None { get; } = new([], null);

    /// <summary>True when the font kerns at least one pair.</summary>
    public bool HasPairs => lookups.Length > 0 || pairs?.Count > 0;

    /// <summary>Advance adjustment (font units) to apply between <paramref name="left"/> and <paramref name="right"/>.</summary>
    public int Get(ushort left, ushort right)
    {
        if (pairs is not null)
        {
            return pairs.TryGetValue(Key(left, right), out int value) ? value : 0;
        }

        int total = 0;
        foreach (PairSubtable[] lookup in lookups)
        {
            // Subtables of one lookup are tried in order until one applies (OpenType rule).
            foreach (PairSubtable subtable in lookup)
            {
                if (subtable.TryGet(left, right, out int value))
                {
                    total += value;
                    break;
                }
            }
        }

        return total;
    }

    public static Kerning Read(FontReader reader, (int Offset, int Length)? gpos, (int Offset, int Length)? kern)
    {
        Budget budget = new();
        if (gpos is { } g)
        {
            PairSubtable[][] fromGpos = new GposReader(reader, g.Offset, budget).ReadKernLookups();
            if (fromGpos.Length > 0)
            {
                return new Kerning(fromGpos, null);
            }
        }

        if (kern is { } k)
        {
            Dictionary<uint, int> fromKern = ReadKernTable(reader, k.Offset, k.Offset + k.Length, budget);
            if (fromKern.Count > 0)
            {
                return new Kerning([], fromKern);
            }
        }

        return None;
    }

    private static uint Key(ushort left, ushort right) => ((uint)left << 16) | right;

    /// <summary>Microsoft (version 0) and Apple (version 1) 'kern' tables; only horizontal format 0 subtables.</summary>
    private static Dictionary<uint, int> ReadKernTable(FontReader reader, int start, int end, Budget budget)
    {
        Dictionary<uint, int> result = [];
        bool apple = reader.U16(start) == 1;
        long tableCount = apple ? reader.U32(start + 4) : reader.U16(start + 2);
        long position = start + (apple ? 8 : 4);
        for (long t = 0; t < tableCount && position < end; t++)
        {
            budget.Spend(1);
            long length;
            bool usable;
            bool replace = false;
            long data;
            if (apple)
            {
                length = reader.U32(position);
                int coverage = reader.U16(position + 4);
                usable = (coverage & 0xE000) == 0 && (coverage & 0xFF) == 0;
                data = position + 8;
            }
            else
            {
                length = reader.U16(position + 2);
                int coverage = reader.U16(position + 4);
                usable = (coverage & 0x7) == 0x1 && (coverage >> 8) == 0;
                replace = (coverage & 0x8) != 0;
                data = position + 6;
            }

            if (usable)
            {
                int count = reader.U16(data);
                reader.Check(data + 8, count * 6L);
                budget.Spend(count);
                for (int i = 0; i < count; i++)
                {
                    long pair = data + 8 + (i * 6L);
                    uint key = Key(reader.U16(pair), reader.U16(pair + 2));
                    int value = reader.S16(pair + 4);
                    result[key] = replace || !result.TryGetValue(key, out int previous) ? value : previous + value;
                }
            }

            if (length <= 0)
            {
                break;
            }

            position += length;
        }

        return result;
    }

    /// <summary>Caps the work spent on hostile offset graphs (shared or overlapping subtables).</summary>
    private sealed class Budget
    {
        private const long Limit = 32_000_000;
        private long spent;

        public void Spend(long units)
        {
            spent += units;
            if (spent > Limit)
            {
                throw FontReader.Corrupt("the kerning data is unreasonably large");
            }
        }
    }

    private sealed class GposReader(FontReader reader, int gpos, Budget budget)
    {
        private readonly Dictionary<long, Coverage> coverages = [];
        private readonly Dictionary<long, ClassDefinition> classes = [];

        public PairSubtable[][] ReadKernLookups()
        {
            int major = reader.U16(gpos);
            if (major != 1)
            {
                return [];
            }

            long scriptList = gpos + reader.U16(gpos + 4);
            long featureList = gpos + reader.U16(gpos + 6);
            long lookupList = gpos + reader.U16(gpos + 8);

            SortedSet<int> features = [];
            int scriptCount = reader.U16(scriptList);
            for (int i = 0; i < scriptCount; i++)
            {
                long record = scriptList + 2 + (i * 6L);
                string tag = Tag(record);
                if (tag is not "DFLT" and not "latn")
                {
                    continue;
                }

                long script = scriptList + reader.U16(record + 4);
                int defaultLangSys = reader.U16(script);
                if (defaultLangSys == 0)
                {
                    continue;
                }

                long langSys = script + defaultLangSys;
                int required = reader.U16(langSys + 2);
                if (required != 0xFFFF)
                {
                    features.Add(required);
                }

                int featureCount = reader.U16(langSys + 4);
                budget.Spend(featureCount);
                for (int f = 0; f < featureCount; f++)
                {
                    features.Add(reader.U16(langSys + 6 + (f * 2L)));
                }
            }

            SortedSet<int> lookupIndices = [];
            int totalFeatures = reader.U16(featureList);
            foreach (int index in features)
            {
                if (index >= totalFeatures)
                {
                    continue;
                }

                long record = featureList + 2 + (index * 6L);
                if (Tag(record) != "kern")
                {
                    continue;
                }

                long feature = featureList + reader.U16(record + 4);
                int count = reader.U16(feature + 2);
                budget.Spend(count);
                for (int l = 0; l < count; l++)
                {
                    lookupIndices.Add(reader.U16(feature + 4 + (l * 2L)));
                }
            }

            int lookupCount = reader.U16(lookupList);
            List<PairSubtable[]> result = [];
            foreach (int index in lookupIndices.Where(i => i < lookupCount))
            {
                PairSubtable[] lookup = ReadLookup(lookupList + reader.U16(lookupList + 2 + (index * 2L)));
                if (lookup.Length > 0)
                {
                    result.Add(lookup);
                }
            }

            return [.. result];
        }

        private string Tag(long offset) => System.Text.Encoding.Latin1.GetString(reader.Span(offset, 4));

        private PairSubtable[] ReadLookup(long lookup)
        {
            int type = reader.U16(lookup);
            int count = reader.U16(lookup + 4);
            budget.Spend(count);
            List<PairSubtable> subtables = [];
            for (int s = 0; s < count; s++)
            {
                long subtable = lookup + reader.U16(lookup + 6 + (s * 2L));
                int subtableType = type;
                if (type == 9)
                {
                    if (reader.U16(subtable) != 1)
                    {
                        continue;
                    }

                    subtableType = reader.U16(subtable + 2);
                    subtable += reader.U32(subtable + 4);
                }

                if (subtableType == 2 && ReadPairSubtable(subtable) is { } pair)
                {
                    subtables.Add(pair);
                }
            }

            return [.. subtables];
        }

        private PairSubtable? ReadPairSubtable(long subtable)
        {
            int format = reader.U16(subtable);
            Coverage coverage = ReadCoverage(subtable + reader.U16(subtable + 2));
            int valueFormat1 = reader.U16(subtable + 4);
            int valueFormat2 = reader.U16(subtable + 6);
            int recordSize = ValueSize(valueFormat1) + ValueSize(valueFormat2);
            int advanceOffset = (valueFormat1 & 0x4) == 0 ? -1 : ValueSize(valueFormat1 & 0x3);
            if (format == 1)
            {
                int setCount = reader.U16(subtable + 8);
                budget.Spend(setCount);
                PairSet[] sets = new PairSet[setCount];
                for (int i = 0; i < setCount; i++)
                {
                    long set = subtable + reader.U16(subtable + 10 + (i * 2L));
                    int pairCount = reader.U16(set);
                    long size = 2 + recordSize;
                    reader.Check(set + 2, pairCount * size);
                    budget.Spend(pairCount);
                    ushort[] seconds = new ushort[pairCount];
                    short[] values = new short[pairCount];
                    for (int p = 0; p < pairCount; p++)
                    {
                        long record = set + 2 + (p * size);
                        seconds[p] = reader.U16(record);
                        values[p] = advanceOffset < 0 ? (short)0 : reader.S16(record + 2 + advanceOffset);
                    }

                    sets[i] = new PairSet(seconds, values);
                }

                return new PairFormat1(coverage, sets);
            }

            if (format == 2)
            {
                ClassDefinition first = ReadClassDefinition(subtable + reader.U16(subtable + 8));
                ClassDefinition second = ReadClassDefinition(subtable + reader.U16(subtable + 10));
                int class1Count = reader.U16(subtable + 12);
                int class2Count = reader.U16(subtable + 14);
                long cells = (long)class1Count * class2Count;
                short[]? values = null;
                if (advanceOffset >= 0)
                {
                    reader.Check(subtable + 16, cells * recordSize);
                    budget.Spend(cells);
                    values = new short[cells];
                    for (long c = 0; c < cells; c++)
                    {
                        values[c] = reader.S16(subtable + 16 + (c * recordSize) + advanceOffset);
                    }
                }

                return new PairFormat2(coverage, first, second, class1Count, class2Count, values);
            }

            return null;
        }

        private static int ValueSize(int format) => 2 * int.PopCount(format & 0xFF);

        private Coverage ReadCoverage(long offset)
        {
            if (coverages.TryGetValue(offset, out Coverage? cached))
            {
                return cached;
            }

            int format = reader.U16(offset);
            int count = reader.U16(offset + 2);
            budget.Spend(count);
            Coverage coverage;
            if (format == 1)
            {
                ushort[] glyphs = new ushort[count];
                reader.Check(offset + 4, count * 2L);
                for (int i = 0; i < count; i++)
                {
                    glyphs[i] = reader.U16(offset + 4 + (i * 2L));
                }

                coverage = new Coverage(glyphs, []);
            }
            else if (format == 2)
            {
                reader.Check(offset + 4, count * 6L);
                Range[] ranges = new Range[count];
                for (int i = 0; i < count; i++)
                {
                    long record = offset + 4 + (i * 6L);
                    ranges[i] = new Range(reader.U16(record), reader.U16(record + 2), reader.U16(record + 4));
                }

                coverage = new Coverage([], ranges);
            }
            else
            {
                coverage = new Coverage([], []);
            }

            coverages[offset] = coverage;
            return coverage;
        }

        private ClassDefinition ReadClassDefinition(long offset)
        {
            if (classes.TryGetValue(offset, out ClassDefinition? cached))
            {
                return cached;
            }

            int format = reader.U16(offset);
            ClassDefinition definition;
            if (format == 1)
            {
                ushort start = reader.U16(offset + 2);
                int count = reader.U16(offset + 4);
                reader.Check(offset + 6, count * 2L);
                budget.Spend(count);
                ushort[] values = new ushort[count];
                for (int i = 0; i < count; i++)
                {
                    values[i] = reader.U16(offset + 6 + (i * 2L));
                }

                definition = new ClassDefinition(start, values, []);
            }
            else if (format == 2)
            {
                int count = reader.U16(offset + 2);
                reader.Check(offset + 4, count * 6L);
                budget.Spend(count);
                Range[] ranges = new Range[count];
                for (int i = 0; i < count; i++)
                {
                    long record = offset + 4 + (i * 6L);
                    ranges[i] = new Range(reader.U16(record), reader.U16(record + 2), reader.U16(record + 4));
                }

                definition = new ClassDefinition(0, [], ranges);
            }
            else
            {
                definition = new ClassDefinition(0, [], []);
            }

            classes[offset] = definition;
            return definition;
        }
    }

    /// <summary>A glyph range; <see cref="Value"/> is the start coverage index or the class.</summary>
    private readonly record struct Range(ushort Start, ushort End, ushort Value)
    {
        /// <summary>Binary search over ranges sorted by start glyph, as the specification requires.</summary>
        public static int Find(Range[] ranges, ushort glyph)
        {
            int low = 0;
            int high = ranges.Length - 1;
            while (low <= high)
            {
                int middle = low + ((high - low) / 2);
                Range range = ranges[middle];
                if (glyph < range.Start)
                {
                    high = middle - 1;
                }
                else if (glyph > range.End)
                {
                    low = middle + 1;
                }
                else
                {
                    return middle;
                }
            }

            return -1;
        }
    }

    private sealed class Coverage(ushort[] glyphs, Range[] ranges)
    {
        public int IndexOf(ushort glyph)
        {
            if (glyphs.Length > 0)
            {
                int index = Array.BinarySearch(glyphs, glyph);
                return index < 0 ? -1 : index;
            }

            int found = Range.Find(ranges, glyph);
            return found < 0 ? -1 : ranges[found].Value + glyph - ranges[found].Start;
        }
    }

    private sealed class ClassDefinition(ushort start, ushort[] values, Range[] ranges)
    {
        public int ClassOf(ushort glyph)
        {
            if (values.Length > 0)
            {
                int index = glyph - start;
                return index >= 0 && index < values.Length ? values[index] : 0;
            }

            int found = Range.Find(ranges, glyph);
            return found < 0 ? 0 : ranges[found].Value;
        }
    }

    private sealed record PairSet(ushort[] Seconds, short[] Values);

    private abstract class PairSubtable
    {
        /// <summary>False when the subtable does not apply to the pair, so the next subtable is tried.</summary>
        public abstract bool TryGet(ushort left, ushort right, out int value);
    }

    private sealed class PairFormat1(Coverage coverage, PairSet[] sets) : PairSubtable
    {
        public override bool TryGet(ushort left, ushort right, out int value)
        {
            value = 0;
            int index = coverage.IndexOf(left);
            if (index < 0 || index >= sets.Length)
            {
                return false;
            }

            PairSet set = sets[index];
            int found = Array.BinarySearch(set.Seconds, right);
            if (found < 0)
            {
                return false;
            }

            value = set.Values[found];
            return true;
        }
    }

    private sealed class PairFormat2(Coverage coverage, ClassDefinition first, ClassDefinition second, int class1Count, int class2Count, short[]? values) : PairSubtable
    {
        public override bool TryGet(ushort left, ushort right, out int value)
        {
            value = 0;
            if (coverage.IndexOf(left) < 0)
            {
                return false;
            }

            int class1 = first.ClassOf(left);
            int class2 = second.ClassOf(right);
            if (class1 >= class1Count || class2 >= class2Count)
            {
                return false;
            }

            value = values is null ? 0 : values[(class1 * class2Count) + class2];
            return true;
        }
    }
}
