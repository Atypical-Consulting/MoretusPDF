using System.Buffers.Binary;
using System.Text;

namespace MoretusPDF.Fonts;

/// <summary>
/// One parsed face of an OpenType font: TrueType outlines (glyf) or CFF outlines (.otf), from a
/// single font file or a collection (.ttc/.otc). Immutable once constructed, so it is shared freely
/// between threads; per-document glyph usage lives in <see cref="Rendering.FontUsage"/>.
/// Every structure the renderer relies on is validated here, so a damaged file fails at registration
/// with <see cref="NotSupportedException"/> or <see cref="InvalidDataException"/>, never later.
/// </summary>
internal sealed class OpenTypeFont
{
    private const uint TrueTypeVersion = 0x00010000;
    private const uint AppleTrueTypeVersion = 0x74727565; // 'true'
    private const uint CffVersion = 0x4F54544F; // 'OTTO'
    private const uint CollectionTag = 0x74746366; // 'ttcf'

    private static readonly string[] TrueTypeTables = ["cvt ", "fpgm", "glyf", "head", "hhea", "hmtx", "loca", "maxp", "prep"];
    private static readonly string[] CffTables = ["CFF ", "OS/2", "cmap", "head", "hhea", "hmtx", "maxp", "name", "post"];

    private readonly FontReader reader;
    private readonly Dictionary<string, (int Offset, int Length)> tables = new(StringComparer.Ordinal);
    private readonly Dictionary<int, ushort> cmap = [];
    private readonly ushort[] advances;
    private readonly int[] glyphOffsets = [];
    private readonly Kerning kerning;

    private OpenTypeFont(byte[] data, int directory)
    {
        reader = new FontReader(data);
        uint version = reader.U32(directory);
        if (version is not TrueTypeVersion and not AppleTrueTypeVersion and not CffVersion)
        {
            throw new NotSupportedException(version switch
            {
                0x774F4646 or 0x774F4632 => "WOFF/WOFF2 web fonts are not supported: use the .ttf or .otf file.",
                CollectionTag => "Nested font collections are not supported.",
                _ => "Not an OpenType font file (.ttf, .otf, .ttc or .otc expected).",
            });
        }

        int count = reader.U16(directory + 4);
        reader.Check(directory + 12, count * 16L);
        for (int i = 0; i < count; i++)
        {
            int record = directory + 12 + (i * 16);
            string tag = Encoding.Latin1.GetString(reader.Span(record, 4));
            int offset = reader.Offset32(record + 8);
            int length = reader.Offset32(record + 12);
            reader.Check(offset, length);
            tables.TryAdd(tag, (offset, length));
        }

        IsCff = tables.ContainsKey("CFF ") && !tables.ContainsKey("glyf");
        if (!IsCff && !tables.ContainsKey("glyf") && tables.ContainsKey("CFF2"))
        {
            throw new NotSupportedException("CFF2 (variable OpenType) fonts are not supported: use a static .otf or .ttf font.");
        }

        string[] required = IsCff
            ? ["head", "hhea", "maxp", "hmtx", "cmap", "CFF "]
            : ["head", "hhea", "maxp", "hmtx", "loca", "glyf", "cmap"];
        foreach (string tag in required)
        {
            if (!tables.ContainsKey(tag))
            {
                throw new NotSupportedException($"Font has no '{tag}' table: only TrueType (glyf) and CFF outline fonts are supported.");
            }
        }

        int head = Table("head", 54);
        UnitsPerEm = reader.U16(head + 18);
        if (UnitsPerEm is < 16 or > 16384)
        {
            throw FontReader.Corrupt("invalid unitsPerEm");
        }

        BoundingBox = [reader.S16(head + 36), reader.S16(head + 38), reader.S16(head + 40), reader.S16(head + 42)];

        int hhea = Table("hhea", 36);
        Ascender = reader.S16(hhea + 4);
        Descender = reader.S16(hhea + 6);
        LineGap = reader.S16(hhea + 8);
        int metricsCount = reader.U16(hhea + 34);

        GlyphCount = reader.U16(Table("maxp", 6) + 4);
        if (GlyphCount == 0 || metricsCount == 0)
        {
            throw FontReader.Corrupt("the font has no glyph");
        }

        metricsCount = Math.Min(metricsCount, GlyphCount);
        int hmtx = Table("hmtx", metricsCount * 4);
        advances = new ushort[GlyphCount];
        for (int g = 0; g < GlyphCount; g++)
        {
            advances[g] = reader.U16(hmtx + (Math.Min(g, metricsCount - 1) * 4));
        }

        if (IsCff)
        {
            CheckCff();
        }
        else
        {
            glyphOffsets = ReadLoca(reader.S16(head + 50));
        }

        if (tables.TryGetValue("OS/2", out (int Offset, int Length) os2) && os2.Length >= 64)
        {
            int weight = reader.U16(os2.Offset + 4);
            Weight = weight switch
            {
                >= 1 and <= 9 => weight * 100,
                0 or > 1000 => 400,
                _ => weight,
            };
            Italic = (reader.U16(os2.Offset + 62) & 1) != 0;
            CapHeight = reader.U16(os2.Offset) >= 2 && os2.Length >= 90 ? reader.S16(os2.Offset + 88) : Ascender;
            StrikeoutSize = reader.S16(os2.Offset + 26);
            StrikeoutPosition = reader.S16(os2.Offset + 28);
        }
        else
        {
            int macStyle = reader.U16(head + 44);
            Weight = (macStyle & 1) != 0 ? 700 : 400;
            Italic = (macStyle & 2) != 0;
            CapHeight = Ascender;
        }

        ItalicAngle = tables.TryGetValue("post", out (int Offset, int Length) post) && post.Length >= 8 ? reader.S32(post.Offset + 4) / 65536.0 : 0;
        if (post.Length >= 12)
        {
            UnderlinePosition = reader.S16(post.Offset + 8);
            UnderlineThickness = reader.S16(post.Offset + 10);
        }

        // Missing or nonsensical decoration metrics fall back to common proportions of the em.
        if (UnderlineThickness <= 0 || UnderlineThickness > UnitsPerEm / 4)
        {
            (UnderlinePosition, UnderlineThickness) = (-UnitsPerEm / 10, UnitsPerEm / 20);
        }

        if (StrikeoutSize <= 0 || StrikeoutSize > UnitsPerEm / 4 || StrikeoutPosition <= 0 || StrikeoutPosition > UnitsPerEm)
        {
            (StrikeoutPosition, StrikeoutSize) = (UnitsPerEm * 26 / 100, UnderlineThickness);
        }

        FamilyName = ReadName(16) ?? ReadName(1) ?? "Unknown";
        string postScript = new([.. (ReadName(6) ?? FamilyName).Where(c => c is > ' ' and < (char)0x7F)]);
        PostScriptName = postScript.Length > 0 ? postScript : "Font";
        ReadCmap();
        kerning = ReadKerning();
    }

    public string FamilyName { get; }

    public string PostScriptName { get; }

    public int Weight { get; }

    public bool Italic { get; }

    /// <summary>True for CFF outlines (.otf): embedded as CIDFontType0 with a FontFile3 /OpenType program.</summary>
    public bool IsCff { get; }

    public int UnitsPerEm { get; }

    public int Ascender { get; }

    public int Descender { get; }

    public int LineGap { get; }

    public int CapHeight { get; }

    public double ItalicAngle { get; }

    /// <summary>Top of the underline relative to the baseline (post table), in font units; negative is below.</summary>
    public int UnderlinePosition { get; }

    /// <summary>Underline thickness (post table), in font units.</summary>
    public int UnderlineThickness { get; }

    /// <summary>Top of the strikeout stroke above the baseline (OS/2 table), in font units.</summary>
    public int StrikeoutPosition { get; }

    /// <summary>Strikeout stroke thickness (OS/2 table), in font units.</summary>
    public int StrikeoutSize { get; }

    public int GlyphCount { get; }

    public IReadOnlyList<int> BoundingBox { get; }

    public bool HasKerning => kerning.HasPairs;

    /// <summary>Every face of a font file or font collection (.ttc/.otc), in file order.</summary>
    public static IReadOnlyList<OpenTypeFont> Load(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        FontReader reader = new(data);
        if (data.Length < 12)
        {
            throw FontReader.Corrupt("the file is too short to be a font");
        }

        if (reader.U32(0) != CollectionTag)
        {
            return [new OpenTypeFont(data, 0)];
        }

        uint count = reader.U32(8);
        reader.Check(12, count * 4L);
        if (count == 0)
        {
            throw FontReader.Corrupt("the font collection is empty");
        }

        OpenTypeFont[] faces = new OpenTypeFont[count];
        for (int i = 0; i < count; i++)
        {
            faces[i] = new OpenTypeFont(data, reader.Offset32(12 + (i * 4L)));
        }

        return faces;
    }

    public ushort GetGlyph(int codePoint) => cmap.TryGetValue(codePoint, out ushort glyph) ? glyph : (ushort)0;

    public bool HasGlyph(int codePoint) => cmap.ContainsKey(codePoint);

    /// <summary>Advance width in font units.</summary>
    public int GetAdvance(ushort glyph) => glyph < advances.Length ? advances[glyph] : 0;

    /// <summary>Kerning between two glyphs in font units (negative tightens).</summary>
    public int GetKerning(ushort left, ushort right) => kerning.Get(left, right);

    /// <summary>
    /// Builds a TrueType file keeping glyph ids unchanged (so the PDF CIDToGIDMap stays Identity), with
    /// outline data only for glyphs, their composite components and .notdef. With
    /// <paramref name="cmap"/>, the file also gets a <c>cmap</c> table holding one format 4
    /// (Windows, Unicode BMP) subtable that maps those code points to those glyphs: a simple
    /// TrueType font with a non-symbolic encoding finds its glyphs through it (PDF/A requires it).
    /// </summary>
    public byte[] Subset(IEnumerable<ushort> used, IReadOnlyDictionary<int, ushort>? cmap = null)
    {
        if (IsCff)
        {
            throw new InvalidOperationException("CFF fonts are embedded with CffProgram().");
        }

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

        int glyf = tables["glyf"].Offset;
        using MemoryStream glyphs = new();
        byte[] loca = new byte[(GlyphCount + 1) * 4];
        for (int g = 0; g < GlyphCount; g++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(g * 4), (uint)glyphs.Length);
            if (keep.Contains(g))
            {
                glyphs.Write(reader.Data, glyf + glyphOffsets[g], glyphOffsets[g + 1] - glyphOffsets[g]);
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
        foreach (string tag in TrueTypeTables.Where(tables.ContainsKey))
        {
            output[tag] = tag switch
            {
                "glyf" => glyphs.ToArray(),
                "loca" => loca,
                "head" => head,
                _ => Slice(tag),
            };
        }

        if (cmap is not null)
        {
            output["cmap"] = WindowsUnicodeCmap(cmap);
        }

        return Assemble(TrueTypeVersion, output);
    }

    /// <summary>
    /// A <c>cmap</c> table with a single (3,1) format 4 subtable: one segment per run of consecutive
    /// code points (glyph ids listed in the glyph id array), then the closing 0xFFFF segment. Code
    /// points outside the BMP and those mapped to glyph 0 are left out.
    /// </summary>
    private static byte[] WindowsUnicodeCmap(IReadOnlyDictionary<int, ushort> map)
    {
        int[] codes = [.. map.Where(e => e.Key is >= 0 and < 0xFFFF && e.Value != 0).Select(e => e.Key).Order()];
        List<(int Start, int End)> runs = [];
        foreach (int code in codes)
        {
            if (runs.Count > 0 && runs[^1].End == code - 1)
            {
                runs[^1] = (runs[^1].Start, code);
            }
            else
            {
                runs.Add((code, code));
            }
        }

        int segments = runs.Count + 1;
        int searchRange = 2;
        int entrySelector = 0;
        while (searchRange * 2 <= segments * 2)
        {
            searchRange *= 2;
            entrySelector++;
        }

        int subtableLength = 16 + (segments * 8) + (codes.Length * 2);
        byte[] table = new byte[12 + subtableLength];
        Span<byte> span = table;
        BinaryPrimitives.WriteUInt16BigEndian(span[2..], 1);
        BinaryPrimitives.WriteUInt16BigEndian(span[4..], 3);
        BinaryPrimitives.WriteUInt16BigEndian(span[6..], 1);
        BinaryPrimitives.WriteUInt32BigEndian(span[8..], 12);

        Span<byte> subtable = span[12..];
        BinaryPrimitives.WriteUInt16BigEndian(subtable, 4);
        BinaryPrimitives.WriteUInt16BigEndian(subtable[2..], (ushort)subtableLength);
        BinaryPrimitives.WriteUInt16BigEndian(subtable[6..], (ushort)(segments * 2));
        BinaryPrimitives.WriteUInt16BigEndian(subtable[8..], (ushort)searchRange);
        BinaryPrimitives.WriteUInt16BigEndian(subtable[10..], (ushort)entrySelector);
        BinaryPrimitives.WriteUInt16BigEndian(subtable[12..], (ushort)((segments * 2) - searchRange));
        int ends = 14;
        int starts = ends + (segments * 2) + 2;
        int deltas = starts + (segments * 2);
        int offsets = deltas + (segments * 2);
        int glyphIds = offsets + (segments * 2);
        int listed = 0;
        for (int s = 0; s < runs.Count; s++)
        {
            (int start, int end) = runs[s];
            BinaryPrimitives.WriteUInt16BigEndian(subtable[(ends + (2 * s))..], (ushort)end);
            BinaryPrimitives.WriteUInt16BigEndian(subtable[(starts + (2 * s))..], (ushort)start);
            int rangeOffset = glyphIds + (2 * listed) - (offsets + (2 * s));
            BinaryPrimitives.WriteUInt16BigEndian(subtable[(offsets + (2 * s))..], (ushort)rangeOffset);
            for (int code = start; code <= end; code++)
            {
                BinaryPrimitives.WriteUInt16BigEndian(subtable[(glyphIds + (2 * listed++))..], map[code]);
            }
        }

        int last = runs.Count;
        BinaryPrimitives.WriteUInt16BigEndian(subtable[(ends + (2 * last))..], 0xFFFF);
        BinaryPrimitives.WriteUInt16BigEndian(subtable[(starts + (2 * last))..], 0xFFFF);
        BinaryPrimitives.WriteUInt16BigEndian(subtable[(deltas + (2 * last))..], 1);
        return table;
    }

    /// <summary>
    /// A standalone OpenType (CFF) program for FontFile3 /OpenType: the whole CFF outline table plus
    /// the tables a reader needs, layout tables dropped. Also extracts a face out of a collection.
    /// </summary>
    // ponytail: the CFF table is embedded whole (no charstring subsetting); subset CFF when .otf file size matters.
    public byte[] CffProgram()
    {
        SortedDictionary<string, byte[]> output = new(StringComparer.Ordinal);
        foreach (string tag in CffTables.Where(tables.ContainsKey))
        {
            output[tag] = Slice(tag);
        }

        BinaryPrimitives.WriteUInt32BigEndian(output["head"].AsSpan(8), 0);
        return Assemble(CffVersion, output);
    }

    private static byte[] Assemble(uint version, SortedDictionary<string, byte[]> output)
    {
        int count = output.Count;
        int entrySelector = (int)Math.Floor(Math.Log2(count));
        int searchRange = (1 << entrySelector) * 16;
        using MemoryStream file = new();
        Span<byte> header = stackalloc byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(header, version);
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
            Encoding.Latin1.GetBytes(tag, record);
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

    private int[] ReadLoca(short format)
    {
        if (format is not 0 and not 1)
        {
            throw FontReader.Corrupt("invalid indexToLocFormat");
        }

        bool longLoca = format == 1;
        int loca = Table("loca", (GlyphCount + 1) * (longLoca ? 4 : 2));
        int glyfLength = tables["glyf"].Length;
        int[] offsets = new int[GlyphCount + 1];
        for (int g = 0; g <= GlyphCount; g++)
        {
            offsets[g] = longLoca ? reader.Offset32(loca + (g * 4L)) : reader.U16(loca + (g * 2L)) * 2;
            if (offsets[g] > glyfLength || (g > 0 && offsets[g] < offsets[g - 1]))
            {
                throw FontReader.Corrupt("invalid glyph location table");
            }
        }

        // Walk every composite glyph now so that subsetting at render time cannot fail.
        int glyf = tables["glyf"].Offset;
        for (int g = 0; g < GlyphCount; g++)
        {
            ReadComponents(glyf, offsets, g).Clear();
        }

        return offsets;
    }

    private List<int> CompositeComponents(int glyph) => ReadComponents(tables["glyf"].Offset, glyphOffsets, glyph);

    private List<int> ReadComponents(int glyf, int[] offsets, int glyph)
    {
        List<int> components = [];
        int start = glyf + offsets[glyph];
        int end = glyf + offsets[glyph + 1];
        if (end - start < 10 || reader.S16(start) >= 0)
        {
            return components;
        }

        long position = start + 10;
        while (true)
        {
            if (position + 4 > end)
            {
                throw FontReader.Corrupt("invalid composite glyph");
            }

            int flags = reader.U16(position);
            components.Add(reader.U16(position + 2));
            position += 4 + ((flags & 0x1) != 0 ? 4 : 2);
            position += (flags & 0x8) != 0 ? 2 : (flags & 0x40) != 0 ? 4 : (flags & 0x80) != 0 ? 8 : 0;
            if ((flags & 0x20) == 0)
            {
                return components;
            }
        }
    }

    /// <summary>
    /// Validates the CFF header and top DICT. CID-keyed CFF (with an ROS operator) is refused: its
    /// glyphs are selected through a charset the PDF CIDs would have to follow.
    /// </summary>
    private void CheckCff()
    {
        (int cff, int length) = tables["CFF "];
        int end = cff + length;
        if (reader.U8(cff) != 1)
        {
            throw new NotSupportedException("Only CFF version 1 outlines are supported.");
        }

        long names = cff + reader.U8(cff + 2);
        long topIndex = SkipIndex(names, end);
        int count = reader.U16(topIndex);
        if (count == 0)
        {
            throw FontReader.Corrupt("the CFF table has no top DICT");
        }

        int offSize = reader.U8(topIndex + 2);
        long first = ReadOffset(topIndex + 3, offSize);
        long second = ReadOffset(topIndex + 3 + offSize, offSize);
        long dataStart = topIndex + 2 + ((count + 1L) * offSize);
        long position = dataStart + first;
        long dictEnd = dataStart + second;
        if (first < 1 || second < first || dictEnd > end)
        {
            throw FontReader.Corrupt("invalid CFF top DICT");
        }

        while (position < dictEnd)
        {
            int b0 = reader.U8(position++);
            if (b0 == 12)
            {
                if (reader.U8(position++) == 30)
                {
                    throw new NotSupportedException("CID-keyed CFF fonts are not supported: use a name-keyed .otf or a .ttf font.");
                }
            }
            else if (b0 == 28)
            {
                position += 2;
            }
            else if (b0 == 29)
            {
                position += 4;
            }
            else if (b0 == 30)
            {
                while (position < dictEnd && (reader.U8(position) & 0x0F) != 0x0F && (reader.U8(position) & 0xF0) != 0xF0)
                {
                    position++;
                }

                position++;
            }
            else if (b0 is >= 247 and <= 254)
            {
                position++;
            }
        }
    }

    private long SkipIndex(long index, int end)
    {
        int count = reader.U16(index);
        if (count == 0)
        {
            return index + 2;
        }

        int offSize = reader.U8(index + 2);
        long last = ReadOffset(index + 3 + ((long)count * offSize), offSize);
        long next = index + 2 + ((count + 1L) * offSize) + last;
        if (next > end)
        {
            throw FontReader.Corrupt("invalid CFF INDEX");
        }

        return next;
    }

    private long ReadOffset(long position, int size)
    {
        if (size is < 1 or > 4)
        {
            throw FontReader.Corrupt("invalid CFF offset size");
        }

        long value = 0;
        for (int i = 0; i < size; i++)
        {
            value = (value << 8) | reader.U8(position + i);
        }

        return value;
    }

    private void ReadCmap()
    {
        int cmapTable = Table("cmap", 4);
        int count = reader.U16(cmapTable + 2);
        long best = -1;
        int bestScore = 0;
        for (int i = 0; i < count; i++)
        {
            int record = cmapTable + 4 + (i * 8);
            int platform = reader.U16(record);
            int encoding = reader.U16(record + 2);
            long offset = cmapTable + (long)reader.U32(record + 4);
            int format = reader.U16(offset);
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

        if (reader.U16(best) == 12)
        {
            uint groups = reader.U32(best + 12);
            reader.Check(best + 16, groups * 12L);
            long previousLast = -1;
            for (long i = 0; i < groups; i++)
            {
                long group = best + 16 + (i * 12);
                uint first = reader.U32(group);
                uint last = reader.U32(group + 4);
                uint glyph = reader.U32(group + 8);
                if (first <= previousLast || last < first || last > 0x10FFFF)
                {
                    throw FontReader.Corrupt("invalid cmap groups");
                }

                previousLast = last;
                for (uint c = first; c <= last; c++)
                {
                    long id = glyph + (long)(c - first);
                    if (id > 0 && id < GlyphCount)
                    {
                        cmap.TryAdd((int)c, (ushort)id);
                    }
                }
            }

            return;
        }

        int segments = reader.U16(best + 6) / 2;
        long ends = best + 14;
        long starts = ends + (segments * 2L) + 2;
        long deltas = starts + (segments * 2L);
        long rangeOffsets = deltas + (segments * 2L);
        reader.Check(ends, (segments * 8L) + 2);
        int previousEnd = -1;
        for (int s = 0; s < segments; s++)
        {
            int end = reader.U16(ends + (s * 2L));
            int start = reader.U16(starts + (s * 2L));
            if (start > end)
            {
                continue;
            }

            if (start <= previousEnd)
            {
                throw FontReader.Corrupt("invalid cmap segments");
            }

            previousEnd = end;
            int delta = reader.S16(deltas + (s * 2L));
            long rangeOffsetPosition = rangeOffsets + (s * 2L);
            int rangeOffset = reader.U16(rangeOffsetPosition);
            for (int c = start; c <= end && c != 0xFFFF; c++)
            {
                int glyph = (c + delta) & 0xFFFF;
                if (rangeOffset != 0)
                {
                    int raw = reader.U16(rangeOffsetPosition + rangeOffset + ((c - start) * 2L));
                    glyph = raw == 0 ? 0 : (raw + delta) & 0xFFFF;
                }

                if (glyph != 0 && glyph < GlyphCount)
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

        int count = reader.U16(name.Offset + 2);
        long storage = name.Offset + reader.U16(name.Offset + 4);
        string? fallback = null;
        for (int i = 0; i < count; i++)
        {
            long record = name.Offset + 6 + (i * 12L);
            if (reader.U16(record + 6) != nameId)
            {
                continue;
            }

            int platform = reader.U16(record);
            int length = reader.U16(record + 8);
            long offset = storage + reader.U16(record + 10);
            if (platform is 3 or 0)
            {
                return Encoding.BigEndianUnicode.GetString(reader.Span(offset, length));
            }

            fallback ??= Encoding.Latin1.GetString(reader.Span(offset, length));
        }

        return fallback;
    }

    /// <summary>Damaged kerning data only loses the kerning, not the whole font.</summary>
    private Kerning ReadKerning()
    {
        try
        {
            return Kerning.Read(reader, Optional("GPOS"), Optional("kern"));
        }
        catch (InvalidDataException)
        {
            return Kerning.None;
        }
    }

    private (int Offset, int Length)? Optional(string tag) => tables.TryGetValue(tag, out (int Offset, int Length) table) ? table : null;

    /// <summary>Offset of a table that must hold at least <paramref name="minimumLength"/> bytes.</summary>
    private int Table(string tag, int minimumLength)
    {
        (int offset, int length) = tables[tag];
        if (length < minimumLength)
        {
            throw FontReader.Corrupt($"the '{tag.Trim()}' table is too short");
        }

        return offset;
    }

    private byte[] Slice(string tag) => reader.Span(tables[tag].Offset, tables[tag].Length).ToArray();
}
