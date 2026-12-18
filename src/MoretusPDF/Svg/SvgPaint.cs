using System.Globalization;

namespace MoretusPDF.Svg;

/// <summary>An sRGB colour with its own opacity (0 to 1), as SVG and CSS write it.</summary>
internal readonly record struct SvgColor(byte R, byte G, byte B, double Alpha)
{
    public static SvgColor Black { get; } = new(0, 0, 0, 1);
}

internal enum SvgPaintKind
{
    None,
    Color,
    CurrentColor,
    Reference,
}

/// <summary>
/// A fill or stroke value: none, a colour, currentColor, or a url(#id) reference. A reference
/// carries its fallback (url(#id) red) as <see cref="Fallback"/> and <see cref="Color"/>: None when
/// it names none.
/// </summary>
internal readonly record struct SvgPaintValue(SvgPaintKind Kind, SvgColor Color, string? Reference = null, SvgPaintKind Fallback = SvgPaintKind.None)
{
    public static SvgPaintValue None { get; } = new(SvgPaintKind.None, default);
}

/// <summary>Colour, paint, length and number parsing for SVG attribute values.</summary>
internal static class SvgPaint
{
    /// <summary>CSS pixels per point: 1 px = 0.75 pt.</summary>
    public const double PointsPerPixel = 0.75;

    private static readonly Dictionary<string, SvgColor> Named = BuildNamed();

    public static SvgPaintValue ParsePaint(string value)
    {
        string text = value.Trim();
        if (text.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
        {
            int end = text.IndexOf(')', StringComparison.Ordinal);
            string target = (end < 0 ? text[4..] : text[4..end]).Trim().Trim('"', '\'');
            string rest = end < 0 ? string.Empty : text[(end + 1)..].Trim();
            SvgPaintValue fallback = rest.Length == 0 ? SvgPaintValue.None : ParsePaint(rest);
            return fallback.Kind == SvgPaintKind.Reference
                ? throw new InvalidDataException($"SVG paint '{value}' names two references.")
                : new SvgPaintValue(SvgPaintKind.Reference, fallback.Color, target, fallback.Kind);
        }

        return text switch
        {
            "none" => SvgPaintValue.None,
            "currentColor" or "currentcolor" => new SvgPaintValue(SvgPaintKind.CurrentColor, default),
            _ => new SvgPaintValue(SvgPaintKind.Color, ParseColor(text)),
        };
    }

    /// <summary>Parses #rgb, #rgba, #rrggbb, #rrggbbaa, rgb()/rgba(), hsl()/hsla(), transparent and the CSS colour names.</summary>
    public static SvgColor ParseColor(string value)
    {
        string text = value.Trim();
        if (text is ['#', ..])
        {
            return Hex(text);
        }

        int open = text.IndexOf('(', StringComparison.Ordinal);
        if (open > 0 && text is [.., ')'])
        {
            string function = text[..open].Trim().ToUpperInvariant();
            string[] parts = text[(open + 1)..^1].Split([',', ' ', '/', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length is 3 or 4)
            {
                double alpha = parts.Length == 4 ? Fraction(parts[3]) : 1;
                if (function is "RGB" or "RGBA")
                {
                    return new SvgColor(Channel(parts[0]), Channel(parts[1]), Channel(parts[2]), alpha);
                }

                if (function is "HSL" or "HSLA")
                {
                    return Hsl(Number(parts[0].Replace("deg", string.Empty, StringComparison.Ordinal)), Fraction(parts[1]), Fraction(parts[2]), alpha);
                }
            }

            throw Invalid(value);
        }

        return text.Equals("transparent", StringComparison.OrdinalIgnoreCase) ? new SvgColor(0, 0, 0, 0)
            : Named.TryGetValue(text, out SvgColor color) ? color
            : throw Invalid(value);
    }

    /// <summary>An opacity: a number or a percentage, clamped to 0..1.</summary>
    public static double ParseOpacity(string value) => Math.Clamp(Fraction(value.Trim()), 0, 1);

    /// <summary>A length in user units (px): a number with an optional unit; % is relative to <paramref name="percentBase"/>.</summary>
    public static double ParseLength(string value, double percentBase)
    {
        string text = value.Trim();
        int position = 0;
        if (!SvgNumbers.TryRead(text, ref position, out double number))
        {
            throw new InvalidDataException($"SVG length '{value}' is not a number.");
        }

        string unit = text[position..].Trim().ToUpperInvariant();
        double factor = unit switch
        {
            "" or "PX" => 1,
            "PT" => 1 / PointsPerPixel,
            "PC" => 12 / PointsPerPixel,
            "IN" => 96,
            "CM" => 96 / 2.54,
            "MM" => 96 / 25.4,
            "Q" => 96 / 101.6,
            "EM" => 16,
            "EX" => 8,
            "%" => percentBase / 100,
            _ => throw new InvalidDataException($"SVG length '{value}' has an unknown unit."),
        };
        return SvgNumbers.Check(number * factor, value);
    }

    private static double Number(string value)
    {
        int position = 0;
        return SvgNumbers.TryRead(value, ref position, out double number) && position == value.Length
            ? number
            : throw new InvalidDataException($"SVG value '{value}' is not a number.");
    }

    private static double Fraction(string value) =>
        value is [.., '%'] ? Number(value[..^1]) / 100 : Number(value);

    private static byte Channel(string value)
    {
        double channel = value is [.., '%'] ? Number(value[..^1]) * 255 / 100 : Number(value);
        return (byte)Math.Round(Math.Clamp(channel, 0, 255), MidpointRounding.AwayFromZero);
    }

    private static SvgColor Hex(string text)
    {
        string hex = text[1..];
        if (hex.Length is 3 or 4)
        {
            hex = string.Concat(hex.Select(c => new string(c, 2)));
        }

        if (hex.Length is not 6 and not 8 || !uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgba))
        {
            throw Invalid(text);
        }

        // CSS order: the alpha comes last (#RRGGBBAA), unlike the #AARRGGBB of the fluent API.
        if (hex.Length == 6)
        {
            rgba = (rgba << 8) | 0xFF;
        }

        return new SvgColor((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba / 255.0);
    }

    private static SvgColor Hsl(double hue, double saturation, double lightness, double alpha)
    {
        double h = ((hue % 360) + 360) % 360 / 360;
        double s = Math.Clamp(saturation, 0, 1);
        double l = Math.Clamp(lightness, 0, 1);
        double q = l < 0.5 ? l * (1 + s) : l + s - (l * s);
        double p = (2 * l) - q;
        return new SvgColor(ToByte(Hue(p, q, h + (1.0 / 3))), ToByte(Hue(p, q, h)), ToByte(Hue(p, q, h - (1.0 / 3))), alpha);

        static byte ToByte(double channel) => (byte)Math.Round(Math.Clamp(channel, 0, 1) * 255);

        static double Hue(double p, double q, double t)
        {
            t = t < 0 ? t + 1 : t > 1 ? t - 1 : t;
            return t < 1.0 / 6 ? p + ((q - p) * 6 * t)
                : t < 0.5 ? q
                : t < 2.0 / 3 ? p + ((q - p) * ((2.0 / 3) - t) * 6)
                : p;
        }
    }

    private static InvalidDataException Invalid(string value) => new($"SVG colour '{value}' is not valid.");

    private static Dictionary<string, SvgColor> BuildNamed()
    {
        const string Table =
            "aliceblue f0f8ff antiquewhite faebd7 aqua 00ffff aquamarine 7fffd4 azure f0ffff beige f5f5dc bisque ffe4c4 " +
            "black 000000 blanchedalmond ffebcd blue 0000ff blueviolet 8a2be2 brown a52a2a burlywood deb887 " +
            "cadetblue 5f9ea0 chartreuse 7fff00 chocolate d2691e coral ff7f50 cornflowerblue 6495ed cornsilk fff8dc " +
            "crimson dc143c cyan 00ffff darkblue 00008b darkcyan 008b8b darkgoldenrod b8860b darkgray a9a9a9 " +
            "darkgreen 006400 darkgrey a9a9a9 darkkhaki bdb76b darkmagenta 8b008b darkolivegreen 556b2f " +
            "darkorange ff8c00 darkorchid 9932cc darkred 8b0000 darksalmon e9967a darkseagreen 8fbc8f " +
            "darkslateblue 483d8b darkslategray 2f4f4f darkslategrey 2f4f4f darkturquoise 00ced1 darkviolet 9400d3 " +
            "deeppink ff1493 deepskyblue 00bfff dimgray 696969 dimgrey 696969 dodgerblue 1e90ff firebrick b22222 " +
            "floralwhite fffaf0 forestgreen 228b22 fuchsia ff00ff gainsboro dcdcdc ghostwhite f8f8ff gold ffd700 " +
            "goldenrod daa520 gray 808080 green 008000 greenyellow adff2f grey 808080 honeydew f0fff0 hotpink ff69b4 " +
            "indianred cd5c5c indigo 4b0082 ivory fffff0 khaki f0e68c lavender e6e6fa lavenderblush fff0f5 " +
            "lawngreen 7cfc00 lemonchiffon fffacd lightblue add8e6 lightcoral f08080 lightcyan e0ffff " +
            "lightgoldenrodyellow fafad2 lightgray d3d3d3 lightgreen 90ee90 lightgrey d3d3d3 lightpink ffb6c1 " +
            "lightsalmon ffa07a lightseagreen 20b2aa lightskyblue 87cefa lightslategray 778899 lightslategrey 778899 " +
            "lightsteelblue b0c4de lightyellow ffffe0 lime 00ff00 limegreen 32cd32 linen faf0e6 magenta ff00ff " +
            "maroon 800000 mediumaquamarine 66cdaa mediumblue 0000cd mediumorchid ba55d3 mediumpurple 9370db " +
            "mediumseagreen 3cb371 mediumslateblue 7b68ee mediumspringgreen 00fa9a mediumturquoise 48d1cc " +
            "mediumvioletred c71585 midnightblue 191970 mintcream f5fffa mistyrose ffe4e1 moccasin ffe4b5 " +
            "navajowhite ffdead navy 000080 oldlace fdf5e6 olive 808000 olivedrab 6b8e23 orange ffa500 " +
            "orangered ff4500 orchid da70d6 palegoldenrod eee8aa palegreen 98fb98 paleturquoise afeeee " +
            "palevioletred db7093 papayawhip ffefd5 peachpuff ffdab9 peru cd853f pink ffc0cb plum dda0dd " +
            "powderblue b0e0e6 purple 800080 rebeccapurple 663399 red ff0000 rosybrown bc8f8f royalblue 4169e1 " +
            "saddlebrown 8b4513 salmon fa8072 sandybrown f4a460 seagreen 2e8b57 seashell fff5ee sienna a0522d " +
            "silver c0c0c0 skyblue 87ceeb slateblue 6a5acd slategray 708090 slategrey 708090 snow fffafa " +
            "springgreen 00ff7f steelblue 4682b4 tan d2b48c teal 008080 thistle d8bfd8 tomato ff6347 " +
            "turquoise 40e0d0 violet ee82ee wheat f5deb3 white ffffff whitesmoke f5f5f5 yellow ffff00 yellowgreen 9acd32";
        string[] words = Table.Split(' ');
        Dictionary<string, SvgColor> named = new(words.Length / 2, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < words.Length; i += 2)
        {
            named.Add(words[i], Hex("#" + words[i + 1]));
        }

        return named;
    }
}

/// <summary>The SVG number grammar (signs and dots also separate numbers, as in "1.5.5-2"), shared by every list parser.</summary>
internal static class SvgNumbers
{
    /// <summary>Largest magnitude accepted for any coordinate, length or matrix entry.</summary>
    public const double Limit = 1e6;

    /// <summary>Skips whitespace and at most one comma.</summary>
    public static void SkipSeparators(ReadOnlySpan<char> text, ref int position)
    {
        while (position < text.Length && IsSpace(text[position]))
        {
            position++;
        }

        if (position < text.Length && text[position] == ',')
        {
            position++;
            while (position < text.Length && IsSpace(text[position]))
            {
                position++;
            }
        }
    }

    public static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';

    /// <summary>Reads one number at the position; false (position unchanged) when there is none.</summary>
    public static bool TryRead(ReadOnlySpan<char> text, ref int position, out double value)
    {
        int start = position;
        int i = position;
        if (i < text.Length && text[i] is '+' or '-')
        {
            i++;
        }

        int digits = 0;
        while (i < text.Length && char.IsAsciiDigit(text[i]))
        {
            i++;
            digits++;
        }

        if (i < text.Length && text[i] == '.')
        {
            i++;
            while (i < text.Length && char.IsAsciiDigit(text[i]))
            {
                i++;
                digits++;
            }
        }

        if (digits == 0)
        {
            value = 0;
            return false;
        }

        if (i < text.Length && text[i] is 'e' or 'E')
        {
            int exponent = i + 1;
            if (exponent < text.Length && text[exponent] is '+' or '-')
            {
                exponent++;
            }

            if (exponent < text.Length && char.IsAsciiDigit(text[exponent]))
            {
                i = exponent;
                while (i < text.Length && char.IsAsciiDigit(text[i]))
                {
                    i++;
                }
            }
        }

        value = double.Parse(text[start..i], NumberStyles.Float, CultureInfo.InvariantCulture);
        if (!double.IsFinite(value) || Math.Abs(value) > 1e9)
        {
            throw new InvalidDataException($"SVG number '{text[start..i]}' is out of range.");
        }

        position = i;
        return true;
    }

    /// <summary>A whitespace- or comma-separated list of numbers.</summary>
    public static double[] ParseList(string text, string what)
    {
        List<double> values = [];
        int position = 0;
        SkipSeparators(text, ref position);
        while (position < text.Length)
        {
            if (!TryRead(text, ref position, out double value))
            {
                throw new InvalidDataException($"SVG {what} '{text}' is not a list of numbers.");
            }

            values.Add(value);
            SkipSeparators(text, ref position);
        }

        return [.. values];
    }

    /// <summary>Rejects a value outside ±<see cref="Limit"/>.</summary>
    public static double Check(double value, string source) =>
        double.IsFinite(value) && Math.Abs(value) <= Limit
            ? value
            : throw new InvalidDataException($"SVG value '{source}' is out of range ({value.ToString(CultureInfo.InvariantCulture)}).");
}
