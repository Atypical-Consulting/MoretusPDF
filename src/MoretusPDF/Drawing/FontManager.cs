using System.Collections.Concurrent;
using System.Collections.Immutable;
using MoretusPDF.Fonts;

namespace MoretusPDF.Drawing;

/// <summary>
/// Process-wide registry of the fonts supplied by the application. Registered fonts are
/// immutable and read through a lock-free snapshot, so concurrent renders never interfere.
/// Registration order matters: the first family registered is the default one, and characters
/// that no requested family has are looked up in the registered families in that order.
/// </summary>
public static class FontManager
{
    private static readonly Lock Gate = new();
    private static ImmutableArray<(string Family, OpenTypeFont Font)> fonts = [];

    // Font sets already resolved against the current registry; replaced (not cleared) when a font is registered.
    private static ConcurrentDictionary<(string Families, int Weight, bool Italic), FontSet> resolved = new();

    /// <summary>
    /// Registers every face of a font file (.ttf, .otf) or font collection (.ttc, .otc) under the
    /// family name read from each face.
    /// </summary>
    /// <exception cref="NotSupportedException">The data is not a supported font format.</exception>
    /// <exception cref="InvalidDataException">The font data is truncated or corrupt.</exception>
    public static void RegisterFont(Stream stream) => Register(null, stream);

    /// <summary>Registers every face of a font file or collection under <paramref name="fontName"/> as family name.</summary>
    /// <exception cref="NotSupportedException">The data is not a supported font format.</exception>
    /// <exception cref="InvalidDataException">The font data is truncated or corrupt.</exception>
    public static void RegisterFontWithCustomName(string fontName, Stream stream)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontName);
        Register(fontName, stream);
    }

    /// <summary>
    /// The fonts for one text style: <paramref name="families"/> that are registered, in the given
    /// order (the first registered family when none is), then every other registered family in
    /// registration order. Family names are case-insensitive. In each family the face is chosen with
    /// the CSS font matching rules.
    /// </summary>
    internal static FontSet Resolve(IReadOnlyList<string>? families, int weight, bool italic)
    {
        // Every text span resolves its style: a table of thousands of cells asks for the same few sets.
        // Read before the registry: Register publishes the new registry before a new cache (release/acquire).
        ConcurrentDictionary<(string Families, int Weight, bool Italic), FontSet> cache = Volatile.Read(ref resolved);
        (string, int, bool) key = (families is null ? string.Empty : string.Join('\n', families), weight, italic);
        if (cache.TryGetValue(key, out FontSet? set))
        {
            return set;
        }

        set = Resolve(fonts, families, weight, italic);
        _ = cache.TryAdd(key, set);
        return set;
    }

    private static FontSet Resolve(ImmutableArray<(string Family, OpenTypeFont Font)> snapshot, IReadOnlyList<string>? families, int weight, bool italic)
    {
        if (snapshot.IsEmpty)
        {
            throw new InvalidOperationException("No font is registered. Call FontManager.RegisterFont(stream) with a TrueType or OpenType font before generating a document.");
        }

        List<string> registered = [];
        foreach ((string family, _) in snapshot)
        {
            if (!registered.Contains(family, StringComparer.OrdinalIgnoreCase))
            {
                registered.Add(family);
            }
        }

        List<string> order = [];
        foreach (string requested in families ?? [])
        {
            string? match = registered.Find(f => string.Equals(f, requested, StringComparison.OrdinalIgnoreCase));
            if (match is not null && !order.Contains(match, StringComparer.Ordinal))
            {
                order.Add(match);
            }
        }

        if (order.Count == 0)
        {
            order.Add(registered[0]);
        }

        order.AddRange(registered.Where(f => !order.Contains(f, StringComparer.Ordinal)));

        // Family names compare without case everywhere, so every face registered under any spelling
        // of a family belongs to it, whichever spelling was registered first.
        ResolvedFont[] candidates = [.. order.Select(family => Match([.. snapshot.Where(f => string.Equals(f.Family, family, StringComparison.OrdinalIgnoreCase)).Select(f => f.Font)], weight, italic))];
        return new FontSet(candidates);
    }

    /// <summary>Parses every face of a font file or collection without registering it.</summary>
    internal static IReadOnlyList<OpenTypeFont> Parse(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using MemoryStream buffer = new();
        stream.CopyTo(buffer);
        return OpenTypeFont.Load(buffer.ToArray());
    }

    /// <summary>
    /// CSS Fonts level 4 matching: faces of the requested style first (italic or upright, any if
    /// none), then by weight. Desired 400 to 500: heavier up to 500, then lighter, then heavier.
    /// Below 400: lighter, then heavier. Above 500: heavier, then lighter. Bold is synthesized only
    /// when 600 or more is requested and the best face is lighter than 600.
    /// </summary>
    internal static ResolvedFont Match(IReadOnlyList<OpenTypeFont> faces, int weight, bool italic)
    {
        IReadOnlyList<OpenTypeFont> styled = [.. faces.Where(f => f.Italic == italic)];
        if (styled.Count == 0)
        {
            styled = faces;
        }

        OpenTypeFont best = styled.OrderBy(f => WeightRank(f.Weight, weight)).First();
        return new ResolvedFont(best, SyntheticBold: weight >= 600 && best.Weight < 600, SyntheticItalic: italic && !best.Italic);
    }

    private static int WeightRank(int available, int desired)
    {
        const int Group = 100_000;
        if (desired is >= 400 and <= 500)
        {
            return available >= desired && available <= 500 ? available - desired
                : available < desired ? Group + (desired - available)
                : (2 * Group) + (available - desired);
        }

        if (desired < 400)
        {
            return available <= desired ? desired - available : Group + (available - desired);
        }

        return available >= desired ? available - desired : Group + (desired - available);
    }

    private static void Register(string? family, Stream stream)
    {
        IReadOnlyList<OpenTypeFont> faces = Parse(stream);
        lock (Gate)
        {
            foreach (OpenTypeFont face in faces)
            {
                string name = family ?? face.FamilyName;
                if (!fonts.Any(f => string.Equals(f.Family, name, StringComparison.OrdinalIgnoreCase) && f.Font.PostScriptName == face.PostScriptName))
                {
                    fonts = fonts.Add((name, face));
                }
            }

            Volatile.Write(ref resolved, new());
        }
    }

    /// <summary>Same as <see cref="RegisterFont(Stream)"/>; the name QuestPDF uses since 2026.9.0.</summary>
    public static void RegisterFontFromStream(Stream stream) => RegisterFont(stream);

    /// <summary>Same as <see cref="RegisterFont(Stream)"/> for a font file on disk; the name QuestPDF uses since 2026.9.0.</summary>
    public static void RegisterFontFromFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);
        using FileStream file = File.OpenRead(filePath);
        RegisterFont(file);
    }

    /// <summary>Same as <see cref="RegisterFont(Stream)"/> for the bytes of a font file; the name QuestPDF uses since 2026.9.0.</summary>
    public static void RegisterFontFromBinaryData(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        using MemoryStream stream = new(data, writable: false);
        RegisterFont(stream);
    }

    /// <summary>True when a face was registered under <paramref name="family"/> (compared without case).</summary>
    internal static bool IsRegistered(string family) =>
        fonts.Any(font => string.Equals(font.Family, family, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A face plus the synthetic emboldening/slant needed to honour the requested style.</summary>
internal readonly record struct ResolvedFont(OpenTypeFont Font, bool SyntheticBold, bool SyntheticItalic);

/// <summary>The fallback chain of one text style. Immutable.</summary>
internal sealed class FontSet(ResolvedFont[] candidates)
{
    /// <summary>The font whose metrics drive line height, and whose .notdef shows missing characters.</summary>
    public ResolvedFont Primary => candidates[0];

    /// <summary>The first font of the chain that has a glyph for <paramref name="codePoint"/>; else the primary font.</summary>
    public ResolvedFont For(int codePoint)
    {
        foreach (ResolvedFont candidate in candidates)
        {
            if (candidate.Font.HasGlyph(codePoint))
            {
                return candidate;
            }
        }

        return Primary;
    }
}

/// <summary>One glyph laid out: its id, the character it shows, and the kerning (font units) applied before it.</summary>
internal readonly record struct ShapedGlyph(ushort Id, int CodePoint, int Kern);
