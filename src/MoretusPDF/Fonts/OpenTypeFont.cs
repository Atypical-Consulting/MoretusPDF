using System.Buffers.Binary;
using System.Text;

namespace MoretusPDF.Fonts;

/// <summary>
/// A parsed TrueType (glyf-based) font. Immutable once constructed, so it is shared freely
/// between threads; per-document glyph usage lives in <see cref="Rendering.FontUsage"/>.
/// </summary>
internal sealed class TrueTypeFont
{
    private static readonly string[] KeptTables = ["cvt ", "fpgm", "glyf", "head", "hhea", "hmtx", "loca", "maxp", "prep"];

    private readonly byte[] data;
    private readonly Dictionary<string, (int Offset, int Length)> tables = new(StringComparer.Ordinal);
    private readonly Dictionary<int, ushort> cmap = [];
    private readonly ushort[] advances;
    private readonly int[] glyphOffsets;

    public TrueTypeFont(byte[] data)
    {
        this.data = data;
        uint version = U32(0);
        if (version == 0x4F54544F)
        {
            throw new NotSupportedException("CFF-based OpenType fonts (.otf) are not supported: use a TrueType (.ttf) font.");
        }

        if (version is not 0x00010000 and not 0x74727565)
        {
            throw new NotSupportedException("Not a TrueType font file (font collections .ttc are not supported).");
        }

        int count = U16(4);
        for (int i = 0; i < count; i++)
        {
            int record = 12 + (i * 16);
            tables[Encoding.ASCII.GetString(data, record, 4)] = ((int)U32(record + 8), (int)U32(record + 12));
        }

        foreach (string required in new[] { "head", "hhea", "maxp", "hmtx", "loca", "glyf", "cmap" })
        {
            if (!tables.ContainsKey(required))
            {
                throw new NotSupportedException($"Font has no '{required}' table: only TrueType outline fonts are supported.");
            }
        }

        int head = Table("head");
        UnitsPerEm = U16(head + 18);
        BoundingBox = [S16(head + 36), S16(head + 38), S16(head + 40), S16(head + 42)];
        bool longLoca = S16(head + 50) == 1;

        int hhea = Table("hhea");
        Ascender = S16(hhea + 4);
        Descender = S16(hhea + 6);
        LineGap = S16(hhea + 8);
        int metricsCount = U16(hhea + 34);

        GlyphCount = U16(Table("maxp") + 4);
        advances = new ushort[GlyphCount];
        int hmtx = Table("hmtx");
        for (int g = 0; g < GlyphCount; g++)
        {
            advances[g] = U16(hmtx + (Math.Min(g, metricsCount - 1) * 4));
        }

        int loca = Table("loca");
        glyphOffsets = new int[GlyphCount + 1];
        for (int g = 0; g <= GlyphCount; g++)
        {
            glyphOffsets[g] = longLoca ? (int)U32(loca + (g * 4)) : U16(loca + (g * 2)) * 2;
        }

        if (tables.TryGetValue("OS/2", out (int Offset, int Length) os2))
        {
            Weight = U16(os2.Offset + 4);
            Italic = (U16(os2.Offset + 62) & 1) != 0;
            CapHeight = U16(os2.Offset) >= 2 && os2.Length >= 90 ? S16(os2.Offset + 88) : Ascender;
        }
        else
        {
            int macStyle = U16(head + 44);
            Weight = (macStyle & 1) != 0 ? 700 : 400;
            Italic = (macStyle & 2) != 0;
            CapHeight = Ascender;
        }

        ItalicAngle = tables.TryGetValue("post", out (int Offset, int Length) post) ? S32(post.Offset + 4) / 65536.0 : 0;
        FamilyName = ReadName(16) ?? ReadName(1) ?? "Unknown";
        PostScriptName = (ReadName(6) ?? FamilyName).Replace(" ", string.Empty, StringComparison.Ordinal);
        ReadCmap();
    }

    public string FamilyName { get; }

    public string PostScriptName { get; }

    public int Weight { get; }

    public bool Italic { get; }

    public int UnitsPerEm { get; }

    public int Ascender { get; }

    public int Descender { get; }

    public int LineGap { get; }

    public int CapHeight { get; }

    public double ItalicAngle { get; }

    public int GlyphCount { get; }

    public IReadOnlyList<int> BoundingBox { get; }

    public ushort GetGlyph(int codePoint) => cmap.TryGetValue(codePoint, out ushort glyph) ? glyph : (ushort)0;

    public bool HasGlyph(int codePoint) => cmap.ContainsKey(codePoint);

    /// <summary>Advance width in font units.</summary>
    public int GetAdvance(ushort glyph) => glyph < advances.Length ? advances[glyph] : 0;

    /// <summary>
    /// Builds a TrueType file keeping glyph ids unchanged (so the PDF CIDToGIDMap stays Identity),
    /// with outline data only for <paramref name="used"/> glyphs, their composite components and .notdef.
    /// </summary>
    public byte[] Subset(IEnumerable<ushort> used)
    {
        SortedSet<int> keep = [];
        Stack<int> pending = new(used.Select(g => (int)g));
        pending.Push(0);
        while (pending.Count > 0)
        {
            int glyph = pending.Pop();
            if (glyph >= GlyphCount || !keep.Add(glyph))
            {
                continue;
            }

            foreach (int component in CompositeComponents(glyph))
            {
                if (!keep.Contains(component))
                {
                    pending.Push(component);
                }
            }
        }

        int glyf = Table("glyf");
        using MemoryStream glyphs = new();
        byte[] loca = new byte[(GlyphCount + 1) * 4];
        for (int g = 0; g < GlyphCount; g++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(g * 4), (uint)glyphs.Length);
            if (keep.Contains(g))
            {
                glyphs.Write(data, glyf + glyphOffsets[g], glyphOffsets[g + 1] - glyphOffsets[g]);
                while (glyphs.Length % 4 != 0)
                {
                    glyphs.WriteByte(0);
                }
            }
        }

        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(GlyphCount * 4), (uint)glyphs.Length);

        byte[] head = Slice("head");
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(8), 0);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), 1);

        SortedDictionary<string, byte[]> output = new(StringComparer.Ordinal);
        foreach (string tag in KeptTables.Where(tables.ContainsKey))
        {
            output[tag] = tag switch
            {
                "glyf" => glyphs.ToArray(),
                "loca" => loca,
                "head" => head,
                _ => Slice(tag),
            };
        }

        return Assemble(output);
    }

    private static byte[] Assemble(SortedDictionary<string, byte[]> output)
    {
        int count = output.Count;
        int entrySelector = (int)Math.Floor(Math.Log2(count));
        int searchRange = (1 << entrySelector) * 16;
        using MemoryStream file = new();
        Span<byte> header = stackalloc byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(header, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(header[4..], (ushort)count);
        BinaryPrimitives.WriteUInt16BigEndian(header[6..], (ushort)searchRange);
        BinaryPrimitives.WriteUInt16BigEndian(header[8..], (ushort)entrySelector);
        BinaryPrimitives.WriteUInt16BigEndian(header[10..], (ushort)((count * 16) - searchRange));
        file.Write(header);

        int offset = 12 + (count * 16);
        int headOffset = 0;
        byte[] records = new byte[count * 16];
        int index = 0;
        foreach ((string tag, byte[] table) in output)
        {
            Span<byte> record = records.AsSpan(index * 16, 16);
            Encoding.ASCII.GetBytes(tag, record);
            BinaryPrimitives.WriteUInt32BigEndian(record[4..], Checksum(table));
            BinaryPrimitives.WriteUInt32BigEndian(record[8..], (uint)offset);
            BinaryPrimitives.WriteUInt32BigEndian(record[12..], (uint)table.Length);
            if (tag == "head")
            {
                headOffset = offset;
            }

            offset += (table.Length + 3) & ~3;
            index++;
        }

        file.Write(records);
        foreach (byte[] table in output.Values)
        {
            file.Write(table);
            file.Write(new byte[((table.Length + 3) & ~3) - table.Length]);
        }

        byte[] result = file.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(headOffset + 8), 0xB1B0AFBA - Checksum(result));
        return result;
    }

    private static uint Checksum(byte[] table)
    {
        uint sum = 0;
        for (int i = 0; i < table.Length; i += 4)
        {
            uint word = 0;
            for (int j = 0; j < 4; j++)
            {
                word = (word << 8) | (i + j < table.Length ? table[i + j] : 0u);
            }

            sum += word;
        }

        return sum;
    }

    private IEnumerable<int> CompositeComponents(int glyph)
    {
        int start = Table("glyf") + glyphOffsets[glyph];
        if (glyphOffsets[glyph + 1] - glyphOffsets[glyph] < 10 || S16(start) >= 0)
        {
            yield break;
        }

        int position = start + 10;
        while (true)
        {
            int flags = U16(position);
            yield return U16(position + 2);
            position += 4 + ((flags & 0x1) != 0 ? 4 : 2);
            position += (flags & 0x8) != 0 ? 2 : (flags & 0x40) != 0 ? 4 : (flags & 0x80) != 0 ? 8 : 0;
            if ((flags & 0x20) == 0)
            {
                yield break;
            }
        }
    }

    private void ReadCmap()
    {
        int cmapTable = Table("cmap");
        int count = U16(cmapTable + 2);
        int best = -1;
        int bestScore = 0;
        for (int i = 0; i < count; i++)
        {
            int record = cmapTable + 4 + (i * 8);
            int platform = U16(record);
            int encoding = U16(record + 2);
            int offset = cmapTable + (int)U32(record + 4);
            int format = U16(offset);
            int score = (platform, encoding, format) switch
            {
                (3, 10, 12) => 4,
                (0, _, 12) => 3,
                (3, 1, 4) => 2,
                (0, _, 4) => 1,
                _ => 0,
            };
            if (score > bestScore)
            {
                bestScore = score;
                best = offset;
            }
        }

        if (best < 0)
        {
            throw new NotSupportedException("Font has no Unicode character map (cmap format 4 or 12).");
        }

        if (U16(best) == 12)
        {
            uint groups = U32(best + 12);
            for (int i = 0; i < groups; i++)
            {
                int group = best + 16 + (i * 12);
                uint first = U32(group);
                uint last = U32(group + 4);
                uint glyph = U32(group + 8);
                for (uint c = first; c <= last && c <= 0x10FFFF; c++)
                {
                    cmap.TryAdd((int)c, (ushort)(glyph + c - first));
                }
            }

            return;
        }

        int segments = U16(best + 6) / 2;
        int ends = best + 14;
        int starts = ends + (segments * 2) + 2;
        int deltas = starts + (segments * 2);
        int rangeOffsets = deltas + (segments * 2);
        for (int s = 0; s < segments; s++)
        {
            int end = U16(ends + (s * 2));
            int start = U16(starts + (s * 2));
            int delta = S16(deltas + (s * 2));
            int rangeOffsetPosition = rangeOffsets + (s * 2);
            int rangeOffset = U16(rangeOffsetPosition);
            for (int c = start; c <= end && c != 0xFFFF; c++)
            {
                int glyph = (c + delta) & 0xFFFF;
                if (rangeOffset != 0)
                {
                    int raw = U16(rangeOffsetPosition + rangeOffset + ((c - start) * 2));
                    glyph = raw == 0 ? 0 : (raw + delta) & 0xFFFF;
                }

                if (glyph != 0)
                {
                    cmap.TryAdd(c, (ushort)glyph);
                }
            }
        }
    }

    private string? ReadName(int nameId)
    {
        if (!tables.TryGetValue("name", out (int Offset, int Length) name))
        {
            return null;
        }

        int count = U16(name.Offset + 2);
        int storage = name.Offset + U16(name.Offset + 4);
        string? fallback = null;
        for (int i = 0; i < count; i++)
        {
            int record = name.Offset + 6 + (i * 12);
            if (U16(record + 6) != nameId)
            {
                continue;
            }

            int platform = U16(record);
            int length = U16(record + 8);
            int offset = storage + U16(record + 10);
            if (platform == 3 || platform == 0)
            {
                return Encoding.BigEndianUnicode.GetString(data, offset, length);
            }

            fallback ??= Encoding.Latin1.GetString(data, offset, length);
        }

        return fallback;
    }

    private int Table(string tag) => tables[tag].Offset;

    private byte[] Slice(string tag) => data.AsSpan(tables[tag].Offset, tables[tag].Length).ToArray();

    private ushort U16(int offset) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset));

    private short S16(int offset) => BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(offset));

    private uint U32(int offset) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset));

    private int S32(int offset) => BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset));
}
