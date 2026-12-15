using System.Globalization;
using System.Text;
using MoretusPDF.Drawing;
using MoretusPDF.Images;
using static MoretusPDF.Pdf.PdfFormat;

namespace MoretusPDF.Rendering;

/// <summary>An sRGB colour parsed from "#RGB", "#ARGB", "#RRGGBB" or "#AARRGGBB" (the '#' is optional).</summary>
internal readonly record struct PdfColor(byte R, byte G, byte B, byte A)
{
    public static PdfColor Black { get; } = new(0, 0, 0, 255);

    public bool IsTransparent => A == 0;

    public static PdfColor Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        // Surrounding whitespace is trimmed (as QuestPDF does) BEFORE the length check, and the hex digits are
        // then parsed with AllowHexSpecifier only, so no whitespace can sneak into the short-form expansion.
        string hex = value.Trim().TrimStart('#');
        if (hex.Length is 3 or 4)
        {
            hex = string.Concat(hex.Select(c => new string(c, 2)));
        }

        if (hex.Length is not 6 and not 8 || !uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint argb))
        {
            throw new ArgumentException($"Invalid colour '{value}': expected #RGB, #ARGB, #RRGGBB or #AARRGGBB.", nameof(value));
        }

        byte alpha = hex.Length == 8 ? (byte)(argb >> 24) : (byte)255;
        return new PdfColor((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, alpha);
    }

    /// <summary>RGB operands for rg/RG. Partial alpha is applied separately through an ExtGState.</summary>
    public string Operands => $"{Num(R / 255.0)} {Num(G / 255.0)} {Num(B / 255.0)}";
}

/// <summary>
/// Builds one page content stream. The page is flipped once (origin top-left, y down) so that the
/// layout engine works in the same coordinates as QuestPDF.
/// </summary>
internal sealed class Canvas
{
    private readonly StringBuilder content = new();
    private readonly DocumentResources resources;

    public Canvas(DocumentResources resources, float pageHeight)
    {
        this.resources = resources;
        content.Append(CultureInfo.InvariantCulture, $"1 0 0 -1 0 {Num(pageHeight)} cm\n");
    }

    public void Translate(float x, float y)
    {
        if (x != 0 || y != 0)
        {
            content.Append(CultureInfo.InvariantCulture, $"1 0 0 1 {Num(x)} {Num(y)} cm\n");
        }
    }

    public void Save() => content.Append("q\n");

    public void Restore() => content.Append("Q\n");

    public void Scale(float factor) => Transform(factor, 0, 0, factor, 0, 0);

    /// <summary>Concatenates an affine matrix to the current one (PDF <c>cm</c>); wrap it in <see cref="Save"/>/<see cref="Restore"/>.</summary>
    public void Transform(double a, double b, double c, double d, double e, double f) =>
        content.Append(CultureInfo.InvariantCulture, $"{Num(a)} {Num(b)} {Num(c)} {Num(d)} {Num(e)} {Num(f)} cm\n");

    public void FillRectangle(float x, float y, float width, float height, PdfColor color)
    {
        if (!color.IsTransparent && width > 0 && height > 0)
        {
            (string open, string close) = Opacity(color);
            content.Append(CultureInfo.InvariantCulture, $"{open}{color.Operands} rg {Num(x)} {Num(y)} {Num(width)} {Num(height)} re f{close}\n");
        }
    }

    /// <summary>Operators that wrap a partially transparent paint in its own graphics state (nothing when opaque).</summary>
    private (string Open, string Close) Opacity(PdfColor color) =>
        color.A == 255 ? (string.Empty, string.Empty) : ($"q /{resources.Opacity(color.A)} gs ", " Q");

    public void DrawText(ResolvedFont font, float size, PdfColor color, float x, float baseline, string text)
    {
        if (color.IsTransparent || text.Length == 0)
        {
            return;
        }

        FontUsage usage = resources.Font(font.Font);
        string skew = font.SyntheticItalic ? "0.2" : "0";
        (string open, string close) = Opacity(color);
        content.Append(CultureInfo.InvariantCulture, $"{open}BT /{usage.Name} {Num(size)} Tf {color.Operands} rg ");
        if (font.SyntheticBold)
        {
            content.Append(CultureInfo.InvariantCulture, $"{color.Operands} RG {Num(size * 0.03)} w 2 Tr ");
        }

        content.Append(CultureInfo.InvariantCulture, $"1 0 {skew} -1 {Num(x)} {Num(baseline)} Tm <{usage.Encode(text)}> Tj ET{close}\n");
    }

    public void DrawImage(ImageData image, float x, float y, float width, float height)
    {
        string name = resources.Image(image);

        // Maps the unit square of the image (row 0 at the top) onto the box, applying the EXIF
        // orientation in the flipped page space: the JPEG data itself stays untouched.
        (float a, float b, float c, float d, float e, float f) = image.Orientation switch
        {
            2 => (-width, 0f, 0f, -height, x + width, y + height),
            3 => (-width, 0f, 0f, height, x + width, y),
            4 => (width, 0f, 0f, height, x, y),
            5 => (0f, height, -width, 0f, x + width, y),
            6 => (0f, height, width, 0f, x, y),
            7 => (0f, -height, width, 0f, x, y + height),
            8 => (0f, -height, -width, 0f, x + width, y + height),
            _ => (width, 0f, 0f, -height, x, y + height),
        };
        content.Append(CultureInfo.InvariantCulture, $"q {Num(a)} {Num(b)} {Num(c)} {Num(d)} {Num(e)} {Num(f)} cm /{name} Do Q\n");
    }

    /// <summary>Draws a page of another PDF, unchanged and vectorial, scaled into the given box.</summary>
    public void DrawPdfPage(byte[] pdf, int pageNumber, float x, float y, float scale, float height)
    {
        string name = resources.Form(pdf, pageNumber);
        content.Append(CultureInfo.InvariantCulture, $"q {Num(scale)} 0 0 {Num(-scale)} {Num(x)} {Num(y + height)} cm /{name} Do Q\n");
    }

    public byte[] ToBytes() => Encoding.ASCII.GetBytes(content.ToString());
}
