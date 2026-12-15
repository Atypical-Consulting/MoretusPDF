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

/// <summary>A clickable area of a page, in PDF user space (origin bottom-left), opening an external URL.</summary>
internal readonly record struct LinkAnnotation(float Left, float Bottom, float Right, float Top, string Url);

/// <summary>
/// Builds one page content stream. The page is flipped once (origin top-left, y down) so that the
/// layout engine works in the same coordinates as QuestPDF. The canvas also tracks the current
/// transformation, so that link areas can be placed in page coordinates.
/// </summary>
internal sealed class Canvas
{
    private readonly StringBuilder content = new();
    private readonly DocumentResources resources;
    private readonly float pageHeight;
    private readonly Stack<(float X, float Y, float Scale)> saved = new();
    private (float X, float Y, float Scale) transform = (0, 0, 1);

    public Canvas(DocumentResources resources, float pageHeight)
    {
        this.resources = resources;
        this.pageHeight = pageHeight;
        content.Append(CultureInfo.InvariantCulture, $"1 0 0 -1 0 {Num(pageHeight)} cm\n");
    }

    /// <summary>Link areas of this page, in drawing order.</summary>
    public List<LinkAnnotation> Links { get; } = [];

    public void Translate(float x, float y)
    {
        if (x != 0 || y != 0)
        {
            transform = (transform.X + (x * transform.Scale), transform.Y + (y * transform.Scale), transform.Scale);
            content.Append(CultureInfo.InvariantCulture, $"1 0 0 1 {Num(x)} {Num(y)} cm\n");
        }
    }

    public void Save()
    {
        saved.Push(transform);
        content.Append("q\n");
    }

    public void Restore()
    {
        transform = saved.Pop();
        content.Append("Q\n");
    }

    public void Scale(float factor)
    {
        // Track the factor as written (4 decimals), so link areas match the drawn content exactly.
        factor = (float)Math.Round(factor, 4);
        transform = (transform.X, transform.Y, transform.Scale * factor);
        content.Append(CultureInfo.InvariantCulture, $"{Num(factor)} 0 0 {Num(factor)} 0 0 cm\n");
    }

    /// <summary>Makes a rectangle (current coordinates) a link to <paramref name="url"/>.</summary>
    public void AddLink(float x, float y, float width, float height, string url)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        float left = transform.X + (x * transform.Scale);
        float top = transform.Y + (y * transform.Scale);
        Links.Add(new LinkAnnotation(left, pageHeight - top - (height * transform.Scale), left + (width * transform.Scale), pageHeight - top, url));
    }

    public void FillRectangle(float x, float y, float width, float height, PdfColor color)
    {
        if (!color.IsTransparent && width > 0 && height > 0)
        {
            content.Append(CultureInfo.InvariantCulture, $"{color.Operands} rg {Num(x)} {Num(y)} {Num(width)} {Num(height)} re f\n");
        }
    }

    /// <summary>
    /// Shows laid-out glyphs. Kerning becomes TJ adjustments, so the drawn advance of every glyph is
    /// exactly the one used by the layout. Letter spacing becomes the character spacing (Tc).
    /// </summary>
    public void DrawText(ResolvedFont font, float size, PdfColor color, float x, float baseline, IReadOnlyList<ShapedGlyph> glyphs, float letterSpacing = 0)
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

        if (letterSpacing != 0)
        {
            content.Append(CultureInfo.InvariantCulture, $"{Num(letterSpacing)} Tc ");
        }

        // Tc belongs to the graphics state, which outlives the text object: reset it before ET.
        string end = letterSpacing != 0 ? "0 Tc ET\n" : "ET\n";
        content.Append(CultureInfo.InvariantCulture, $"1 0 {skew} -1 {Num(x)} {Num(baseline)} Tm ");
        if (glyphs.All(g => g.Kern == 0))
        {
            content.Append('<');
            foreach (ShapedGlyph glyph in glyphs)
            {
                content.Append(usage.Encode(glyph));
            }

            content.Append("> Tj ").Append(end);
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

        content.Append(">] TJ ").Append(end);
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
