using System.Globalization;
using MoretusPDF.Rendering;

namespace MoretusPDF.Infrastructure;

/// <summary>
/// An sRGB colour with alpha, packed as 0xAARRGGBB. It converts implicitly to and from hex strings and
/// <see cref="uint"/>, so QuestPDF code that stores colours in <c>Color</c> variables compiles unchanged: every
/// MoretusPDF method takes the colour as a string, and the conversion supplies it.
/// </summary>
/// <param name="Hex">The colour as 0xAARRGGBB.</param>
public readonly record struct Color(uint Hex)
{
    /// <summary>Alpha channel, 0 (transparent) to 255 (opaque).</summary>
    public byte Alpha => (byte)(Hex >> 24);

    /// <summary>Red channel.</summary>
    public byte Red => (byte)(Hex >> 16);

    /// <summary>Green channel.</summary>
    public byte Green => (byte)(Hex >> 8);

    /// <summary>Blue channel.</summary>
    public byte Blue => (byte)Hex;

    /// <summary>Parses "#RGB", "#ARGB", "#RRGGBB" or "#AARRGGBB" (the '#' is optional).</summary>
    /// <exception cref="ArgumentException">The string is not a valid colour.</exception>
    public static Color FromHex(string hex)
    {
        PdfColor color = PdfColor.Parse(hex);
        return FromARGB(color.A, color.R, color.G, color.B);
    }

    /// <summary>An opaque colour.</summary>
    public static Color FromRGB(byte red, byte green, byte blue) => FromARGB(255, red, green, blue);

    /// <summary>A colour with an explicit alpha.</summary>
    public static Color FromARGB(byte alpha, byte red, byte green, byte blue) =>
        new(((uint)alpha << 24) | ((uint)red << 16) | ((uint)green << 8) | blue);

    /// <summary>Converts a packed 0xAARRGGBB value.</summary>
    public static Color FromUInt32(uint hex) => new(hex);

    /// <summary>The same colour with another alpha.</summary>
    public Color WithAlpha(byte alpha) => FromARGB(alpha, Red, Green, Blue);

    /// <summary>"#RRGGBB" when opaque, "#AARRGGBB" otherwise: the format every MoretusPDF colour parameter accepts.</summary>
    public override string ToString() => Alpha == 255
        ? string.Create(CultureInfo.InvariantCulture, $"#{Hex & 0xFFFFFF:X6}")
        : string.Create(CultureInfo.InvariantCulture, $"#{Hex:X8}");

    /// <summary>The packed 0xAARRGGBB value.</summary>
    public uint ToUInt32() => Hex;

#pragma warning disable CA2225 // The named alternate is FromHex, as in QuestPDF.
    /// <summary>Parses a hex string, see <see cref="FromHex"/>.</summary>
    public static implicit operator Color(string hex) => FromHex(hex);
#pragma warning restore CA2225

    /// <summary>Formats the colour, see <see cref="ToString"/>.</summary>
    public static implicit operator string(Color color) => color.ToString();

    /// <summary>Wraps a packed 0xAARRGGBB value.</summary>
    public static implicit operator Color(uint hex) => new(hex);

    /// <summary>The packed 0xAARRGGBB value.</summary>
    public static implicit operator uint(Color color) => color.Hex;
}
