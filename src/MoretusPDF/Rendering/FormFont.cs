using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MoretusPDF.Fonts;
using MoretusPDF.Pdf;
using static MoretusPDF.Pdf.PdfFormat;

namespace MoretusPDF.Rendering;

/// <summary>
/// The font named by the <c>/DA</c> (default appearance) of text and choice fields and listed in
/// <c>/AcroForm /DR</c>: a viewer uses it only to show what a user types into a field, because every
/// appearance the library writes is drawn by the text engine with the document's own fonts. It is a
/// registered face written as a simple <c>/TrueType</c> font with <c>/WinAnsiEncoding</c>
/// (codes 32 to 255) and <c>/Widths</c> from the face's advances. A TrueType face embeds a subset
/// with every Windows-1252 glyph the face has and a (3,1) <c>cmap</c> for them, which PDF/A requires
/// of a non-symbolic TrueType font; its subset tag is derived from the subset bytes. A CFF face
/// embeds its whole program as <c>/FontFile3 /OpenType</c>, as <see cref="FontUsage"/> does. Nothing
/// here needs a document: generation and form filling (an incremental update) write it the same way.
/// </summary>
/// <param name="font">The face.</param>
/// <param name="name">The resource name (for example <c>FormF1</c>), distinct from the <c>F</c>n page font names.</param>
internal sealed class FormFont(OpenTypeFont font, string name)
{
    /// <summary>The first code with a width (<c>/FirstChar</c>): the space.</summary>
    public const int FirstChar = 32;

    /// <summary>The last code with a width (<c>/LastChar</c>).</summary>
    public const int LastChar = 255;

    // Windows-1252 codes 0x80 to 0x9F, the only ones that differ from Latin-1 (0 = undefined). Built by
    // hand because the library does not ship System.Text.Encoding.CodePages.
    private static readonly int[] Windows1252High =
    [
        0x20AC, 0, 0x201A, 0x0192, 0x201E, 0x2026, 0x2020, 0x2021, 0x02C6, 0x2030, 0x0160, 0x2039, 0x0152, 0, 0x017D, 0,
        0, 0x2018, 0x2019, 0x201C, 0x201D, 0x2022, 0x2013, 0x2014, 0x02DC, 0x2122, 0x0161, 0x203A, 0x0153, 0, 0x017E, 0x0178,
    ];

    private static readonly Dictionary<int, byte> FromUnicode = BuildFromUnicode();

    /// <summary>The face.</summary>
    public OpenTypeFont Font { get; } = font;

    /// <summary>The resource name, without the slash.</summary>
    public string Name { get; } = name;

    /// <summary>The Unicode code point of a Windows-1252 (WinAnsi) code, or -1 when the code is undefined.</summary>
    public static int ToUnicode(int code) => code switch
    {
        < 0 or > 255 => -1,
        < 0x80 or >= 0xA0 => code,
        _ => Windows1252High[code - 0x80] is int unicode and not 0 ? unicode : -1,
    };

    /// <summary>The Windows-1252 code of a code point, when the encoding has one.</summary>
    public static bool TryEncode(int codePoint, out byte code) => FromUnicode.TryGetValue(codePoint, out code);

    /// <summary>The <c>/DA</c> string of a field drawn in this font: <c>/Name size Tf r g b rg</c>, not yet escaped as a PDF string.</summary>
    public string DefaultAppearance(float size, PdfColor color) => string.Create(CultureInfo.InvariantCulture, $"/{Name} {Num(size)} Tf {color.Operands} rg");

    /// <summary>Writes the font dictionary, its descriptor and its font program; returns the font dictionary's object number.</summary>
    public int Write(IPdfObjectSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        double scale = 1000.0 / Font.UnitsPerEm;
        SortedDictionary<int, ushort> cmap = [];
        StringBuilder widths = new();
        for (int code = FirstChar; code <= LastChar; code++)
        {
            int unicode = ToUnicode(code);
            ushort glyph = unicode >= 0 && Font.HasGlyph(unicode) ? Font.GetGlyph(unicode) : (ushort)0;
            if (glyph != 0)
            {
                cmap[unicode] = glyph;
            }

            widths.Append(code == FirstChar ? string.Empty : " ").Append(Num(glyph == 0 ? 0 : Font.GetAdvance(glyph) * scale));
        }

        string baseFont;
        string fontFile;
        if (Font.IsCff)
        {
            baseFont = PdfFormat.Name(Font.PostScriptName);
            fontFile = $"/FontFile3 {sink.AddStream(" /Subtype /OpenType", Font.CffProgram())} 0 R";
        }
        else
        {
            byte[] subset = Font.Subset(cmap.Values, cmap);
            baseFont = PdfFormat.Name(SubsetTag(subset) + "+" + Font.PostScriptName);
            fontFile = $"/FontFile2 {sink.AddStream(string.Create(CultureInfo.InvariantCulture, $" /Length1 {subset.Length}"), subset)} 0 R";
        }

        int flags = 32 | (Font.Italic ? 64 : 0);
        string bbox = string.Join(' ', Font.BoundingBox.Select(v => Num(v * scale)));
        int descriptor = sink.Add(string.Create(
            CultureInfo.InvariantCulture,
            $"<< /Type /FontDescriptor /FontName {baseFont} /Flags {flags} /FontBBox [{bbox}] /ItalicAngle {Num(Font.ItalicAngle)} " +
            $"/Ascent {Num(Font.Ascender * scale)} /Descent {Num(Font.Descender * scale)} /CapHeight {Num(Font.CapHeight * scale)} /StemV 80 {fontFile} >>"));
        return sink.Add(string.Create(
            CultureInfo.InvariantCulture,
            $"<< /Type /Font /Subtype /TrueType /BaseFont {baseFont} /FirstChar {FirstChar} /LastChar {LastChar} /Widths [{widths}] /Encoding /WinAnsiEncoding /FontDescriptor {descriptor} 0 R >>"));
    }

    /// <summary>Six capital letters derived from the embedded bytes: the same subset always gets the same tag.</summary>
    private static string SubsetTag(byte[] subset)
    {
        byte[] hash = SHA256.HashData(subset);
        return new string([.. hash.Take(6).Select(b => (char)('A' + (b % 26)))]);
    }

    private static Dictionary<int, byte> BuildFromUnicode()
    {
        Dictionary<int, byte> map = [];
        for (int code = 0; code <= 255; code++)
        {
            int unicode = ToUnicode(code);
            if (unicode >= 0)
            {
                map[unicode] = (byte)code;
            }
        }

        return map;
    }
}
