using System.Text;
using UglyToad.PdfPig.Fonts;
using UglyToad.PdfPig.Fonts.AdobeFontMetrics;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Tokens;
using PdfPigEncoding = UglyToad.PdfPig.Fonts.Encodings.Encoding;

namespace MoretusPDF.Pdf;

/// <summary>
/// The font a field's <c>/DA</c> names in <c>/AcroForm /DR</c>, when it is a simple font (Type1 or
/// TrueType, standard 14 included) with a WinAnsi, Standard or MacRoman encoding, optionally with
/// <c>/Differences</c>: what a filled appearance is drawn with when no registered family is given.
/// Codes come from the encoding through the Adobe glyph list, widths from <c>/Widths</c> or, for a
/// standard 14 font without them, from PdfPig's AFM metrics. The fill references the font object
/// already in the file; nothing is embedded.
/// </summary>
internal sealed class SimpleFieldFont
{
    private static readonly string[] Encodings = ["WinAnsiEncoding", "StandardEncoding", "MacRomanEncoding"];

    private readonly Dictionary<int, byte> codes = [];
    private readonly double[] widths = new double[256];

    private SimpleFieldFont(string resourceName, IToken entry)
    {
        ResourceName = resourceName;
        Entry = entry;
    }

    /// <summary>The resource name in <c>/DR /Font</c> (without the slash).</summary>
    public string ResourceName { get; }

    /// <summary>The <c>/DR /Font</c> entry: a reference to the font object (or the font dictionary itself).</summary>
    public IToken Entry { get; }

    /// <summary>True when the font program is embedded (<c>/FontFile</c>, <c>/FontFile2</c> or <c>/FontFile3</c>).</summary>
    public bool IsEmbedded { get; private set; }

    /// <summary>The ascent, in thousandths of the font size.</summary>
    public double Ascent { get; private set; } = 718;

    /// <summary>The descent (negative), in thousandths of the font size.</summary>
    public double Descent { get; private set; } = -207;

    /// <summary>
    /// Reads a simple font, or gives why it cannot be used in <paramref name="reason"/>: a Type0 or
    /// Type3 font, another encoding, or a font without widths.
    /// </summary>
    public static SimpleFieldFont? TryLoad(string resourceName, IToken entry, AcroFormReader reader, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(reader);
        reason = null;
        if (reader.Resolve(entry) is not DictionaryToken font)
        {
            reason = $"its font /{resourceName} is missing";
            return null;
        }

        string subtype = (reader.Resolve(font.Data.GetValueOrDefault("Subtype")) as NameToken)?.Data ?? string.Empty;
        if (subtype is not ("Type1" or "MMType1" or "TrueType"))
        {
            reason = $"its font /{resourceName} is a {(subtype.Length == 0 ? "font without a subtype" : $"{subtype} font")}, not a simple Type1 or TrueType font";
            return null;
        }

        string baseFont = (reader.Resolve(font.Data.GetValueOrDefault("BaseFont")) as NameToken)?.Data ?? string.Empty;
        AdobeFontMetrics? metrics = Standard14.IsFontInStandard14(baseFont) ? Standard14.GetAdobeFontMetrics(baseFont) : null;
        string?[]? names = Names(reader.Resolve(font.Data.GetValueOrDefault("Encoding")), reader, metrics is not null && !IsSymbolic(metrics));
        if (names is null)
        {
            reason = $"its font /{resourceName} has no WinAnsi, Standard or MacRoman encoding";
            return null;
        }

        SimpleFieldFont result = new(resourceName, entry);
        DictionaryToken? descriptor = reader.Resolve(font.Data.GetValueOrDefault("FontDescriptor")) as DictionaryToken;
        if (!result.ReadWidths(font, descriptor, metrics, names, reader))
        {
            reason = $"its font /{resourceName} has no /Widths";
            return null;
        }

        for (int code = 0; code < 256; code++)
        {
            if (names[code] is string name && GlyphList.AdobeGlyphList.NameToUnicode(name) is string unicode && unicode.Length > 0
                && Rune.TryGetRuneAt(unicode, 0, out Rune rune) && rune.Utf16SequenceLength == unicode.Length)
            {
                result.codes.TryAdd(rune.Value, (byte)code);
            }
        }

        result.IsEmbedded = descriptor is not null && (descriptor.Data.ContainsKey("FontFile") || descriptor.Data.ContainsKey("FontFile2") || descriptor.Data.ContainsKey("FontFile3"));
        if (descriptor is not null && Number(reader.Resolve(descriptor.Data.GetValueOrDefault("Ascent"))) is double ascent && ascent > 0)
        {
            result.Ascent = ascent;
            result.Descent = Number(reader.Resolve(descriptor.Data.GetValueOrDefault("Descent"))) is double descent and <= 0 ? descent : result.Descent;
        }
        else if (metrics is not null && metrics.Ascender > 0)
        {
            result.Ascent = metrics.Ascender;
            result.Descent = metrics.Descender <= 0 ? metrics.Descender : result.Descent;
        }

        return result;
    }

    /// <summary>Encodes <paramref name="text"/>, or gives the first character the encoding lacks.</summary>
    public bool TryEncode(string text, out byte[] bytes, out Rune missing)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<byte> output = [];
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (!codes.TryGetValue(rune.Value, out byte code))
            {
                bytes = [];
                missing = rune;
                return false;
            }

            output.Add(code);
        }

        bytes = [.. output];
        missing = default;
        return true;
    }

    /// <summary>The advance of encoded text at a size of 1 (in text space units).</summary>
    public double Width(ReadOnlySpan<byte> encoded)
    {
        double total = 0;
        foreach (byte code in encoded)
        {
            total += widths[code];
        }

        return total / 1000;
    }

    private static bool IsSymbolic(AdobeFontMetrics metrics) =>
        metrics.FontName is "Symbol" or "ZapfDingbats";

    /// <summary>The glyph name of every code: a known base encoding, then <c>/Differences</c>; null when the encoding is not one of the three.</summary>
    private static string?[]? Names(IToken? encoding, AcroFormReader reader, bool standardByDefault)
    {
        string? baseName = encoding switch
        {
            NameToken name => name.Data,
            DictionaryToken dictionary => (reader.Resolve(dictionary.Data.GetValueOrDefault("BaseEncoding")) as NameToken)?.Data ?? (standardByDefault ? "StandardEncoding" : null),
            _ => standardByDefault ? "StandardEncoding" : null,
        };
        if (baseName is null || !Encodings.Contains(baseName, StringComparer.Ordinal) || !PdfPigEncoding.TryGetNamedEncoding(NameToken.Create(baseName), out PdfPigEncoding? named) || named is null)
        {
            return null;
        }

        string?[] names = new string?[256];
        foreach ((int code, string name) in named.CodeToNameMap)
        {
            if (code is >= 0 and < 256)
            {
                names[code] = name;
            }
        }

        if (encoding is DictionaryToken withDifferences && reader.Resolve(withDifferences.Data.GetValueOrDefault("Differences")) is ArrayToken differences)
        {
            int code = 0;
            foreach (IToken? item in differences.Data.Select(reader.Resolve))
            {
                if (item is NumericToken start)
                {
                    code = (int)start.Long;
                }
                else if (item is NameToken glyph)
                {
                    if (code is >= 0 and < 256)
                    {
                        names[code] = glyph.Data;
                    }

                    code++;
                }
            }
        }

        return names;
    }

    private static double? Number(IToken? token) => token is NumericToken number ? number.Double : null;

    private bool ReadWidths(DictionaryToken font, DictionaryToken? descriptor, AdobeFontMetrics? metrics, string?[] names, AcroFormReader reader)
    {
        if (reader.Resolve(font.Data.GetValueOrDefault("Widths")) is ArrayToken array)
        {
            int first = Number(reader.Resolve(font.Data.GetValueOrDefault("FirstChar"))) is double firstChar ? (int)firstChar : 0;
            double missing = descriptor is not null && Number(reader.Resolve(descriptor.Data.GetValueOrDefault("MissingWidth"))) is double width ? width : 0;
            Array.Fill(widths, missing);
            for (int i = 0; i < array.Length; i++)
            {
                int code = first + i;
                if (code is >= 0 and < 256 && Number(reader.Resolve(array.Data[i])) is double advance)
                {
                    widths[code] = advance;
                }
            }

            return true;
        }

        if (metrics is null)
        {
            return false;
        }

        for (int code = 0; code < 256; code++)
        {
            widths[code] = names[code] is string name && metrics.CharacterMetrics.TryGetValue(name, out AdobeFontMetricsIndividualCharacterMetric? metric)
                ? metric.Width.X
                : 0;
        }

        return true;
    }
}
