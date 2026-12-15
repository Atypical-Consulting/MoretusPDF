using System.Globalization;
using System.Text;
using MoretusPDF.Drawing;
using MoretusPDF.Images;
using static MoretusPDF.Pdf.PdfFormat;

namespace MoretusPDF.Rendering;

/// <summary>An sRGB colour parsed from "#RGB", "#RRGGBB" or "#AARRGGBB".</summary>
internal readonly record struct PdfColor(byte R, byte G, byte B, byte A)
{
    public static PdfColor Black { get; } = new(0, 0, 0, 255);

    public bool IsTransparent => A == 0;

    public static PdfColor Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        string hex = value.TrimStart('#');
        if (hex.Length == 3)
        {
            hex = string.Concat(hex.Select(c => new string(c, 2)));
        }

        if (hex.Length is not 6 and not 8 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb))
        {
            throw new ArgumentException($"Invalid colour '{value}': expected #RGB, #RRGGBB or #AARRGGBB.", nameof(value));
        }

        byte alpha = hex.Length == 8 ? (byte)(argb >> 24) : (byte)255;
        return new PdfColor((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, alpha);
    }

    // ponytail: partial alpha is painted opaque; add an ExtGState /ca when a document needs translucency.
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

    public void Scale(float factor) => content.Append(CultureInfo.InvariantCulture, $"{Num(factor)} 0 0 {Num(factor)} 0 0 cm\n");

    public void FillRectangle(float x, float y, float width, float height, PdfColor color)
    {
        if (!color.IsTransparent && width > 0 && height > 0)
        {
            content.Append(CultureInfo.InvariantCulture, $"{color.Operands} rg {Num(x)} {Num(y)} {Num(width)} {Num(height)} re f\n");
        }
    }

    /// <summary>
    /// Shows laid-out glyphs. Kerning becomes TJ adjustments, so the drawn advance of every glyph is
    /// exactly the one used by the layout.
    /// </summary>
    public void DrawText(ResolvedFont font, float size, PdfColor color, float x, float baseline, IReadOnlyList<ShapedGlyph> glyphs)
    {
        if (color.IsTransparent || glyphs.Count == 0)
        {
            return;
        }

        FontUsage usage = resources.Font(font.Font);
        string skew = font.SyntheticItalic ? "0.2" : "0";
        content.Append(CultureInfo.InvariantCulture, $"BT /{usage.Name} {Num(size)} Tf {color.Operands} rg ");
        if (font.SyntheticBold)
        {
            content.Append(CultureInfo.InvariantCulture, $"{color.Operands} RG {Num(size * 0.03)} w 2 Tr ");
        }

        content.Append(CultureInfo.InvariantCulture, $"1 0 {skew} -1 {Num(x)} {Num(baseline)} Tm ");
        if (glyphs.All(g => g.Kern == 0))
        {
            content.Append('<');
            foreach (ShapedGlyph glyph in glyphs)
            {
                content.Append(usage.Encode(glyph));
            }

            content.Append("> Tj ET\n");
            return;
        }

        content.Append("[<");
        double toThousandths = 1000.0 / font.Font.UnitsPerEm;
        for (int i = 0; i < glyphs.Count; i++)
        {
            if (glyphs[i].Kern != 0 && i > 0)
            {
                content.Append(CultureInfo.InvariantCulture, $"> {Num(-glyphs[i].Kern * toThousandths)} <");
            }

            content.Append(usage.Encode(glyphs[i]));
        }

        content.Append(">] TJ ET\n");
    }

    public void DrawImage(ImageData image, float x, float y, float width, float height)
    {
        string name = resources.Image(image);
        content.Append(CultureInfo.InvariantCulture, $"q {Num(width)} 0 0 {Num(-height)} {Num(x)} {Num(y + height)} cm /{name} Do Q\n");
    }

    /// <summary>Draws a page of another PDF, unchanged and vectorial, scaled into the given box.</summary>
    public void DrawPdfPage(byte[] pdf, int pageNumber, float x, float y, float scale, float height)
    {
        string name = resources.Form(pdf, pageNumber);
        content.Append(CultureInfo.InvariantCulture, $"q {Num(scale)} 0 0 {Num(-scale)} {Num(x)} {Num(y + height)} cm /{name} Do Q\n");
    }

    public byte[] ToBytes() => Encoding.ASCII.GetBytes(content.ToString());
}
