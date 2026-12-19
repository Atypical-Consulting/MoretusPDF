using System.Globalization;
using System.Text;
using MoretusPDF.Drawing;
using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Elements;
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

    /// <summary>Appends exactly <see cref="Operands"/> to a content stream, without building the string.</summary>
    public void AppendOperands(StringBuilder builder)
    {
        AppendNum(builder, R / 255.0);
        builder.Append(' ');
        AppendNum(builder, G / 255.0);
        builder.Append(' ');
        AppendNum(builder, B / 255.0);
    }
}

/// <summary>A clickable area of a page, in PDF user space (origin bottom-left), opening an external URL.</summary>
internal readonly record struct LinkAnnotation(float Left, float Bottom, float Right, float Top, string? Url, string? Section);

/// <summary>A PDF affine matrix [a b c d e f]: a point (x, y) maps to (a x + c y + e, b x + d y + f).</summary>
internal readonly record struct Affine(double A, double B, double C, double D, double E, double F)
{
    public static Affine Identity { get; } = new(1, 0, 0, 1, 0, 0);

    public (double X, double Y) Apply(double x, double y) => ((A * x) + (C * y) + E, (B * x) + (D * y) + F);

    /// <summary>This matrix followed by <paramref name="outer"/> (the PDF <c>cm</c> concatenation M × CTM).</summary>
    public Affine Then(Affine outer) => new(
        (A * outer.A) + (B * outer.C),
        (A * outer.B) + (B * outer.D),
        (C * outer.A) + (D * outer.C),
        (C * outer.B) + (D * outer.D),
        (E * outer.A) + (F * outer.C) + outer.E,
        (E * outer.B) + (F * outer.D) + outer.F);
}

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
    private readonly Stack<Affine> saved = new();
    private Affine transform = Affine.Identity;

    public Canvas(DocumentResources resources, float pageHeight)
    {
        this.resources = resources;
        this.pageHeight = pageHeight;
        content.Append(CultureInfo.InvariantCulture, $"1 0 0 -1 0 {Num(pageHeight)} cm\n");
    }

    /// <summary>Link areas of this page, in drawing order.</summary>
    public List<LinkAnnotation> Links { get; } = [];

    /// <summary>Form field widgets of this page, in drawing order.</summary>
    public List<FieldWidget> Widgets { get; } = [];

    public void Translate(float x, float y)
    {
        if (x != 0 || y != 0)
        {
            Concatenate(1, 0, 0, 1, x, y);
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

    public void Scale(float factor) => Concatenate(factor, 0, 0, factor, 0, 0);

    /// <summary>Concatenates an affine matrix to the current one (PDF <c>cm</c>); wrap it in <see cref="Save"/>/<see cref="Restore"/>.</summary>
    public void Transform(double a, double b, double c, double d, double e, double f) => Concatenate(a, b, c, d, e, f);

    /// <summary>
    /// Makes a rectangle (current coordinates) a link to <paramref name="url"/>. Under a rotation the
    /// link is the page-aligned box around the rotated rectangle (a PDF link /Rect is axis-aligned).
    /// </summary>
    public void AddLink(float x, float y, float width, float height, string url) => AddArea(x, y, width, height, url, null);

    /// <summary>Makes a rectangle (current coordinates) a link to the named section.</summary>
    public void AddSectionLink(float x, float y, float width, float height, string section) => AddArea(x, y, width, height, null, section);

    /// <summary>
    /// Places a form field widget over a rectangle (current coordinates). A widget /Rect is
    /// axis-aligned and its appearance is not transformed, so the current transformation must be a
    /// translation plus a uniform positive scale; the scale also scales the font size.
    /// </summary>
    /// <exception cref="DocumentDrawingException">The field is drawn rotated, flipped, skewed or scaled unevenly.</exception>
    public void AddWidget(float x, float y, float width, float height, FieldDefinition definition, ResolvedStyle style)
    {
        const double Tolerance = 1e-9;
        double scale = transform.A;
        if (scale <= 0 || Math.Abs(transform.B) > Tolerance || Math.Abs(transform.C) > Tolerance || Math.Abs(transform.D - scale) > Tolerance * scale)
        {
            throw new DocumentDrawingException($"Form field '{definition.Name}' is drawn rotated, flipped, skewed or scaled unevenly: a widget is an upright rectangle, so only a translation and a uniform scale may apply to a field.");
        }

        if (width <= 0 || height <= 0)
        {
            return;
        }

        (double left, double top) = transform.Apply(x, y);
        (double right, double bottom) = transform.Apply(x + width, y + height);
        Widgets.Add(new FieldWidget((float)left, pageHeight - (float)bottom, (float)right, pageHeight - (float)top, definition, style, (float)(style.NominalSize * scale)));
    }

    /// <summary>A point in current coordinates, as page user space (origin bottom-left, y up).</summary>
    public (float X, float Y) ToPage(float x, float y)
    {
        (double px, double py) = transform.Apply(x, y);
        return ((float)px, pageHeight - (float)py);
    }

    private void AddArea(float x, float y, float width, float height, string? url, string? section)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        (double X, double Y)[] corners = [transform.Apply(x, y), transform.Apply(x + width, y), transform.Apply(x, y + height), transform.Apply(x + width, y + height)];
        float left = (float)corners.Min(p => p.X);
        float right = (float)corners.Max(p => p.X);
        float top = (float)corners.Min(p => p.Y);
        float bottom = (float)corners.Max(p => p.Y);
        Links.Add(new LinkAnnotation(left, pageHeight - bottom, right, pageHeight - top, url, section));
    }

    /// <summary>
    /// Writes a <c>cm</c> and tracks it with the values as written (4 decimals), so link areas match
    /// the drawn content exactly.
    /// </summary>
    private void Concatenate(double a, double b, double c, double d, double e, double f)
    {
        Affine matrix = new(Math.Round(a, 4), Math.Round(b, 4), Math.Round(c, 4), Math.Round(d, 4), Math.Round(e, 4), Math.Round(f, 4));
        transform = matrix.Then(transform);
        content.Append(CultureInfo.InvariantCulture, $"{Num(a)} {Num(b)} {Num(c)} {Num(d)} {Num(e)} {Num(f)} cm\n");
    }

    public void FillRectangle(float x, float y, float width, float height, PdfColor color)
    {
        if (!color.IsTransparent && width > 0 && height > 0)
        {
            (string open, string close) = Opacity(color);
            content.Append(open);
            color.AppendOperands(content);
            content.Append(" rg ");
            AppendNum(content, x);
            content.Append(' ');
            AppendNum(content, y);
            content.Append(' ');
            AppendNum(content, width);
            content.Append(' ');
            AppendNum(content, height);
            content.Append(" re f").Append(close).Append('\n');
        }
    }

    /// <summary>Operators that wrap a partially transparent paint in its own graphics state (nothing when opaque).</summary>
    private (string Open, string Close) Opacity(PdfColor color)
    {
        if (color.A == 255)
        {
            return (string.Empty, string.Empty);
        }

        UsesTransparency = true;
        return ($"q /{resources.Opacity(color.A)} gs ", " Q");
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
        (string open, string close) = Opacity(color);
        content.Append(open).Append("BT /").Append(usage.Name).Append(' ');
        AppendNum(content, size);
        content.Append(" Tf ");
        color.AppendOperands(content);
        content.Append(" rg ");
        if (font.SyntheticBold)
        {
            color.AppendOperands(content);
            content.Append(" RG ");
            AppendNum(content, size * 0.03);
            content.Append(" w 2 Tr ");
        }

        if (letterSpacing != 0)
        {
            AppendNum(content, letterSpacing);
            content.Append(" Tc ");
        }

        content.Append("1 0 ").Append(skew).Append(" -1 ");
        AppendNum(content, x);
        content.Append(' ');
        AppendNum(content, baseline);
        content.Append(" Tm ");
        bool kerned = false;
        for (int i = 0; i < glyphs.Count; i++)
        {
            if (glyphs[i].Kern != 0)
            {
                kerned = true;
                break;
            }
        }

        if (!kerned)
        {
            content.Append('<');
            foreach (ShapedGlyph glyph in glyphs)
            {
                usage.Encode(glyph, content);
            }

            content.Append("> Tj ");
            EndText(letterSpacing, close);
            return;
        }

        content.Append("[<");
        double toThousandths = 1000.0 / font.Font.UnitsPerEm;
        for (int i = 0; i < glyphs.Count; i++)
        {
            if (glyphs[i].Kern != 0 && i > 0)
            {
                content.Append("> ");
                AppendNum(content, -glyphs[i].Kern * toThousandths);
                content.Append(" <");
            }

            usage.Encode(glyphs[i], content);
        }

        content.Append(">] TJ ");
        EndText(letterSpacing, close);
    }

    // Tc belongs to the graphics state, which outlives the text object: reset it before ET.
    private void EndText(float letterSpacing, string close) =>
        content.Append(letterSpacing != 0 ? "0 Tc ET" : "ET").Append(close).Append('\n');

    public void DrawImage(ImageData image, float x, float y, float width, float height)
    {
        string name = resources.Image(image);
        UsesTransparency |= image.SoftMask is not null;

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

    /// <summary>Draws an SVG drawing (a Form XObject written once per document) stretched to the given box.</summary>
    public void DrawSvg(Svg.SvgDrawing drawing, float x, float y, float width, float height)
    {
        string name = resources.Svg(drawing);
        UsesTransparency |= drawing.Alphas.Count > 0;

        // The scale keeps 9 decimals: a large drawing in a small box has a factor far below 1.
        string scaleX = Svg.SvgContentWriter.Precise((double)width / drawing.Width);
        string scaleY = Svg.SvgContentWriter.Precise(-(double)height / drawing.Height);
        content.Append(CultureInfo.InvariantCulture, $"q {scaleX} 0 0 {scaleY} {Num(x)} {Num(y + height)} cm /{name} Do Q\n");
    }

    public byte[] ToBytes()
    {
        // The content is ASCII, so one byte per character: encode the chunks straight into the result.
        byte[] bytes = new byte[content.Length];
        int offset = 0;
        foreach (ReadOnlyMemory<char> chunk in content.GetChunks())
        {
            offset += Encoding.ASCII.GetBytes(chunk.Span, bytes.AsSpan(offset));
        }

        return offset == bytes.Length ? bytes : bytes[..offset];
    }

    /// <summary>True once the page paints with partial opacity or a soft-masked image: PDF/A pages then declare a transparency group.</summary>
    public bool UsesTransparency { get; private set; }
}
