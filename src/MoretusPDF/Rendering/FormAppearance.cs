using System.Globalization;
using System.Text;
using MoretusPDF.Elements;
using MoretusPDF.Pdf;
using static MoretusPDF.Pdf.PdfFormat;

namespace MoretusPDF.Rendering;

/// <summary>
/// The content of a widget appearance: a Form XObject the size of the widget (<c>/BBox [0 0 w h]</c>),
/// in form space (origin bottom-left). Its fonts and graphics states are those of the resources it was
/// drawn with, so its <c>/Resources</c> must be the dictionary those resources are written to.
/// </summary>
internal sealed record FieldAppearance(float Width, float Height, byte[] Content, int Rotation = 0)
{
    /// <summary>
    /// The form matrix (<c>/Matrix</c>) that turns the content by <see cref="Rotation"/> degrees counterclockwise (0, 90,
    /// 180 or 270, a widget's <c>/MK /R</c>) and keeps the turned box at the origin. For 90 and 270 the content is drawn
    /// in a box whose width is the widget's height.
    /// </summary>
    public double[] Matrix => Rotation switch
    {
        90 => [0, 1, -1, 0, Height, 0],
        180 => [-1, 0, 0, -1, Width, Height],
        270 => [0, -1, 1, 0, 0, Width],
        _ => [1, 0, 0, 1, 0, 0],
    };

    /// <summary>The stream dictionary entries, each preceded by a space; <paramref name="resources"/> is a dictionary or a reference.</summary>
    public string Entries(string resources) =>
        string.Create(CultureInfo.InvariantCulture, $" /Type /XObject /Subtype /Form /BBox [0 0 {Num(Width)} {Num(Height)}]{(Rotation == 0 ? string.Empty : $" /Matrix [{string.Join(' ', Matrix.Select(Num))}]")} /Resources {resources}");

    /// <summary>Writes the Form XObject and returns its object number.</summary>
    public int Write(IPdfObjectSink sink, string resources)
    {
        ArgumentNullException.ThrowIfNull(sink);
        return sink.AddStream(Entries(resources), Content);
    }

    /// <summary>A key equal for two appearances with the same box, rotation and content, to write each distinct one once.</summary>
    public string Key => string.Create(CultureInfo.InvariantCulture, $"{Num(Width)} {Num(Height)} {Rotation} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Content))}");
}

/// <summary>
/// Draws the normal appearance of text and choice fields with the text engine: Type0 fonts with
/// fallback and kerning, registered in the given <see cref="DocumentResources"/>, so any character
/// a registered font has prints exactly. The text is marked as variable text
/// (<c>/Tx BMC q … Q EMC</c>) and clipped to the box inset by 1 pt. A single line is vertically
/// centred, 2 pt from the side given by its alignment (<c>/Q</c>); several lines are laid out by
/// <see cref="TextElement"/> at the field width, 2 pt inside every edge. Nothing here needs a
/// document: form filling draws with the same calls into resources written in an incremental update.
/// </summary>
internal static class FormAppearance
{
    /// <summary>The space between the field edge and its text.</summary>
    public const float Padding = 2;

    /// <summary>The bar behind the selected option of a list box (the light blue viewers use).</summary>
    private static readonly PdfColor Highlight = new(153, 193, 218, 255);

    /// <summary>
    /// The appearance of a text field or of a combo box showing <paramref name="value"/>.
    /// </summary>
    /// <param name="resources">Where the fonts are registered; they must be written after this call.</param>
    /// <param name="style">The field's resolved style: its fonts and colour.</param>
    /// <param name="fontSize">The size to draw at (already multiplied by any uniform scale).</param>
    /// <param name="width">The widget width.</param>
    /// <param name="height">The widget height.</param>
    /// <param name="value">The text; <see langword="null"/> or empty draws an empty field.</param>
    /// <param name="alignment">The quadding (<c>/Q</c>).</param>
    /// <param name="multiline">True to wrap the text into lines; false to draw one line (line breaks become spaces).</param>
    public static FieldAppearance Text(DocumentResources resources, ResolvedStyle style, float fontSize, float width, float height, string? value, FieldAlignment alignment, bool multiline)
    {
        ArgumentNullException.ThrowIfNull(style);
        Canvas canvas = new(resources, height);
        ResolvedStyle sized = Sized(style, fontSize);
        if (!string.IsNullOrEmpty(value))
        {
            if (multiline)
            {
                DrawLines(resources, canvas, sized, width, height, value, alignment);
            }
            else
            {
                DrawLine(canvas, sized, width, height, value.ReplaceLineEndings(" "), alignment);
            }
        }

        return Wrap(canvas, width, height);
    }

    /// <summary>
    /// The appearance of a list box: from <paramref name="topIndex"/>, as many options as fit whole, one per line from the top
    /// (at least one), the option at <paramref name="selected"/> (-1 for none) on a highlight bar.
    /// </summary>
    public static FieldAppearance Options(DocumentResources resources, ResolvedStyle style, float fontSize, float width, float height, IReadOnlyList<string> options, int selected, int topIndex)
    {
        ArgumentNullException.ThrowIfNull(options);
        Canvas canvas = new(resources, height);
        ResolvedStyle sized = Sized(style, fontSize);
        int end = Math.Min(options.Count, topIndex + VisibleOptions(sized, height));
        float top = Padding;
        for (int i = topIndex; i < end; i++)
        {
            if (i == selected)
            {
                canvas.FillRectangle(1, top, Math.Max(0, width - 2), sized.LineHeight, Highlight);
            }

            DrawRun(canvas, sized, Padding, top + sized.Ascent, options[i].ReplaceLineEndings(" "));
            top += sized.LineHeight;
        }

        return Wrap(canvas, width, height);
    }

    /// <summary>
    /// The first option a list box shows (/TI): 0, or the first that keeps <paramref name="selected"/> on the last visible line.
    /// </summary>
    public static int TopIndex(ResolvedStyle style, float fontSize, float height, int selected) =>
        Math.Max(0, selected - VisibleOptions(Sized(style, fontSize), height) + 1);

    /// <summary>The number of whole lines a list box of this height shows, at least one.</summary>
    private static int VisibleOptions(ResolvedStyle sized, float height) =>
        Math.Max(1, (int)Math.Floor(((height - (2 * Padding)) / sized.LineHeight) + 0.001));

    /// <summary>
    /// The appearance of a check box in one state: a 1 pt border in <paramref name="color"/> and, when <paramref name="on"/>,
    /// a stroked check mark in the centred square. Vector paths only, so no font (no ZapfDingbats) is needed.
    /// </summary>
    public static FieldAppearance CheckBox(float width, float height, PdfColor color, bool on)
    {
        StringBuilder content = new();
        content.Append(CultureInfo.InvariantCulture, $"q\n{color.Operands} RG\n1 w\n0.5 0.5 {Num(Math.Max(0, width - 1))} {Num(Math.Max(0, height - 1))} re\nS\nQ\n");
        if (on)
        {
            float side = Math.Min(width, height);
            float left = (width - side) / 2;
            float bottom = (height - side) / 2;
            string Point(double x, double y) => $"{Num(left + (x * side))} {Num(bottom + (y * side))}";
            content.Append(CultureInfo.InvariantCulture, $"q\n{color.Operands} RG\n{Num(side * 0.12)} w\n1 J\n1 j\n{Point(0.22, 0.52)} m\n{Point(0.42, 0.3)} l\n{Point(0.78, 0.74)} l\nS\nQ\n");
        }

        return new FieldAppearance(width, height, Encoding.ASCII.GetBytes(content.ToString()));
    }

    /// <summary>
    /// The appearance of a radio button in one state: a 1 pt circle in <paramref name="color"/> and, when <paramref name="on"/>,
    /// a filled dot at its centre. Vector paths only, so no font is needed.
    /// </summary>
    public static FieldAppearance RadioButton(float width, float height, PdfColor color, bool on)
    {
        float centreX = width / 2;
        float centreY = height / 2;
        float radius = Math.Max(0, (Math.Min(width, height) / 2) - 0.5f);
        StringBuilder content = new();
        content.Append(CultureInfo.InvariantCulture, $"q\n{color.Operands} RG\n1 w\n");
        Circle(content, centreX, centreY, radius);
        content.Append("S\nQ\n");
        if (on)
        {
            content.Append(CultureInfo.InvariantCulture, $"q\n{color.Operands} rg\n");
            Circle(content, centreX, centreY, radius * 0.45f);
            content.Append("f\nQ\n");
        }

        return new FieldAppearance(width, height, Encoding.ASCII.GetBytes(content.ToString()));
    }

    /// <summary>
    /// The appearance of an empty signature field: a 0.5 pt border in <paramref name="color"/> just inside the box, and
    /// nothing else (no font, no text). Signing replaces it with the appearance of the signature.
    /// </summary>
    public static FieldAppearance Signature(float width, float height, PdfColor color)
    {
        string content = string.Create(CultureInfo.InvariantCulture, $"q\n{color.Operands} RG\n0.5 w\n0.25 0.25 {Num(Math.Max(0, width - 0.5))} {Num(Math.Max(0, height - 0.5))} re\nS\nQ\n");
        return new FieldAppearance(width, height, Encoding.ASCII.GetBytes(content));
    }

    /// <summary>
    /// The appearance of a signed signature field: the 0.5 pt border of <see cref="Signature"/> in the text colour, then
    /// <paramref name="lines"/>, one per line from the top, 2 pt inside every edge, at the largest size from 10 pt down to
    /// 4 pt (in steps of 0.5 pt) at which every line fits, clipped to the box inset by 1 pt. The fonts are registered in
    /// <paramref name="resources"/>, which the appearance's <c>/Resources</c> must be written from.
    /// </summary>
    public static FieldAppearance SignedSignature(DocumentResources resources, ResolvedStyle style, float width, float height, IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(style);
        ArgumentNullException.ThrowIfNull(lines);
        ResolvedStyle sized = Sized(style, 4);
        for (int step = 0; step <= 12; step++)
        {
            ResolvedStyle candidate = Sized(style, 10 - (step * 0.5f));
            if (lines.Count * candidate.LineHeight <= height - (2 * Padding)
                && lines.All(line => candidate.Shape(line).Sum(piece => piece.Width) <= width - (2 * Padding)))
            {
                sized = candidate;
                break;
            }
        }

        Canvas canvas = new(resources, height);
        float top = Padding;
        foreach (string line in lines)
        {
            DrawRun(canvas, sized, Padding, top + sized.Ascent, line.ReplaceLineEndings(" "));
            top += sized.LineHeight;
        }

        byte[] drawing = canvas.ToBytes();
        string open = string.Create(
            CultureInfo.InvariantCulture,
            $"q\n{sized.Color.Operands} RG\n0.5 w\n0.25 0.25 {Num(Math.Max(0, width - 0.5))} {Num(Math.Max(0, height - 0.5))} re\nS\nQ\nq\n1 1 {Num(Math.Max(0, width - 2))} {Num(Math.Max(0, height - 2))} re W n\n");
        const string Close = "Q\n";
        byte[] content = new byte[open.Length + drawing.Length + Close.Length];
        Encoding.ASCII.GetBytes(open, content);
        drawing.CopyTo(content, open.Length);
        Encoding.ASCII.GetBytes(Close, content.AsSpan(open.Length + drawing.Length));
        return new FieldAppearance(width, height, content);
    }

    /// <summary>Appends a closed circle path made of four Bézier arcs.</summary>
    private static void Circle(StringBuilder content, float x, float y, float r)
    {
        double k = r * 0.5523;
        content.Append(CultureInfo.InvariantCulture, $"{Num(x + r)} {Num(y)} m\n");
        content.Append(CultureInfo.InvariantCulture, $"{Num(x + r)} {Num(y + k)} {Num(x + k)} {Num(y + r)} {Num(x)} {Num(y + r)} c\n");
        content.Append(CultureInfo.InvariantCulture, $"{Num(x - k)} {Num(y + r)} {Num(x - r)} {Num(y + k)} {Num(x - r)} {Num(y)} c\n");
        content.Append(CultureInfo.InvariantCulture, $"{Num(x - r)} {Num(y - k)} {Num(x - k)} {Num(y - r)} {Num(x)} {Num(y - r)} c\n");
        content.Append(CultureInfo.InvariantCulture, $"{Num(x + k)} {Num(y - r)} {Num(x + r)} {Num(y - k)} {Num(x + r)} {Num(y)} c\nh\n");
    }

    /// <summary>The style at the drawing size. A new instance: a copy would keep the space and hyphen shaped at the old size.</summary>
    private static ResolvedStyle Sized(ResolvedStyle style, float fontSize) =>
        new(style.Fonts, fontSize, style.Color, style.LineHeightFactor);

    private static void DrawLine(Canvas canvas, ResolvedStyle style, float width, float height, string text, FieldAlignment alignment)
    {
        Piece[] pieces = style.Shape(text);
        float textWidth = pieces.Sum(piece => piece.Width);
        float x = alignment switch
        {
            FieldAlignment.Center => (width - textWidth) / 2,
            FieldAlignment.Right => width - Padding - textWidth,
            _ => Padding,
        };
        float baseline = ((height - (style.Ascent + style.Descent)) / 2) + style.Ascent;
        DrawPieces(canvas, pieces, x, baseline);
    }

    /// <summary>Draws one line of text from <paramref name="x"/> on <paramref name="baseline"/> (canvas space, from the top).</summary>
    private static void DrawRun(Canvas canvas, ResolvedStyle style, float x, float baseline, string text) =>
        DrawPieces(canvas, style.Shape(text), x, baseline);

    private static void DrawPieces(Canvas canvas, Piece[] pieces, float x, float baseline)
    {
        foreach (Piece piece in pieces)
        {
            canvas.DrawText(piece.Font, piece.Style.Size, piece.Style.Color, x, baseline, piece.Glyphs, piece.Style.LetterSpacing);
            x += piece.Width;
        }
    }

    private static void DrawLines(DocumentResources resources, Canvas canvas, ResolvedStyle style, float width, float height, string text, FieldAlignment alignment)
    {
        TextElement element = new()
        {
            Alignment = alignment switch
            {
                FieldAlignment.Center => 0.5f,
                FieldAlignment.Right => 1,
                _ => 0,
            },
        };
        element.Spans.Add(new TextSpan { Text = text, Resolved = style });
        RenderContext context = new(resources) { Canvas = canvas };
        canvas.Translate(Padding, Padding);
        element.Draw(context, new Size(Math.Max(0, width - (2 * Padding)), Math.Max(0, height - (2 * Padding))));
    }

    /// <summary>Marks the drawing as variable text and clips it to the box inset by 1 pt.</summary>
    private static FieldAppearance Wrap(Canvas canvas, float width, float height)
    {
        byte[] drawing = canvas.ToBytes();
        string open = string.Create(CultureInfo.InvariantCulture, $"/Tx BMC\nq\n1 1 {Num(Math.Max(0, width - 2))} {Num(Math.Max(0, height - 2))} re W n\n");
        const string Close = "Q\nEMC\n";
        byte[] content = new byte[open.Length + drawing.Length + Close.Length];
        Encoding.ASCII.GetBytes(open, content);
        drawing.CopyTo(content, open.Length);
        Encoding.ASCII.GetBytes(Close, content.AsSpan(open.Length + drawing.Length));
        return new FieldAppearance(width, height, content);
    }
}
