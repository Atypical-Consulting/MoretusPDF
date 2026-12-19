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
internal sealed record FieldAppearance(float Width, float Height, byte[] Content)
{
    /// <summary>The stream dictionary entries, each preceded by a space; <paramref name="resources"/> is a dictionary or a reference.</summary>
    public string Entries(string resources) =>
        string.Create(CultureInfo.InvariantCulture, $" /Type /XObject /Subtype /Form /BBox [0 0 {Num(Width)} {Num(Height)}] /Resources {resources}");

    /// <summary>Writes the Form XObject and returns its object number.</summary>
    public int Write(IPdfObjectSink sink, string resources)
    {
        ArgumentNullException.ThrowIfNull(sink);
        return sink.AddStream(Entries(resources), Content);
    }

    /// <summary>A key equal for two appearances with the same box and content, to write each distinct one once.</summary>
    public string Key => string.Create(CultureInfo.InvariantCulture, $"{Num(Width)} {Num(Height)} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Content))}");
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
    /// The appearance of a list box: its options, one per line from the top.
    /// </summary>
    public static FieldAppearance Options(DocumentResources resources, ResolvedStyle style, float fontSize, float width, float height, IReadOnlyList<string> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return Text(resources, style, fontSize, width, height, string.Join('\n', options.Select(o => o.ReplaceLineEndings(" "))), FieldAlignment.Left, multiline: true);
    }

    /// <summary>An appearance that draws nothing (a placeholder state).</summary>
    public static FieldAppearance Empty(float width, float height) => new(width, height, []);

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
