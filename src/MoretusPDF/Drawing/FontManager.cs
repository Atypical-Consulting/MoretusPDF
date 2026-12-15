using System.Collections.Immutable;
using MoretusPDF.Fonts;

namespace MoretusPDF.Drawing;

/// <summary>
/// Process-wide registry of TrueType fonts supplied by the application. Registered fonts are
/// immutable and read through a lock-free snapshot, so concurrent renders never interfere.
/// </summary>
public static class FontManager
{
    private static readonly Lock Gate = new();
    private static ImmutableArray<(string Family, TrueTypeFont Font)> fonts = [];

    /// <summary>Registers a TrueType font under the family name read from the font file.</summary>
    public static void RegisterFont(Stream stream) => Register(null, stream);

    /// <summary>Registers a TrueType font under <paramref name="fontName"/> as family name.</summary>
    public static void RegisterFontWithCustomName(string fontName, Stream stream)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontName);
        Register(fontName, stream);
    }

    internal static ResolvedFont Resolve(string? family, bool bold, bool italic)
    {
        ImmutableArray<(string Family, TrueTypeFont Font)> snapshot = fonts;
        if (snapshot.IsEmpty)
        {
            throw new InvalidOperationException("No font is registered. Call FontManager.RegisterFont(stream) with a TrueType font before generating a document.");
        }

        string wanted = family is not null && snapshot.Any(f => string.Equals(f.Family, family, StringComparison.OrdinalIgnoreCase))
            ? family
            : snapshot[0].Family;
        int weight = bold ? 700 : 400;
        TrueTypeFont best = snapshot
            .Where(f => string.Equals(f.Family, wanted, StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Font)
            .OrderBy(f => (f.Italic == italic ? 0 : 1000) + Math.Abs(f.Weight - weight))
            .First();
        return new ResolvedFont(best, SyntheticBold: bold && best.Weight < 600, SyntheticItalic: italic && !best.Italic);
    }

    private static void Register(string? family, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using MemoryStream buffer = new();
        stream.CopyTo(buffer);
        TrueTypeFont font = new(buffer.ToArray());
        string name = family ?? font.FamilyName;
        lock (Gate)
        {
            if (!fonts.Any(f => f.Family == name && f.Font.PostScriptName == font.PostScriptName))
            {
                fonts = fonts.Add((name, font));
            }
        }
    }
}

internal readonly record struct ResolvedFont(TrueTypeFont Font, bool SyntheticBold, bool SyntheticItalic);
