using System.Text;
using MoretusPDF.Rendering;
using static MoretusPDF.Pdf.PdfFormat;

namespace MoretusPDF.Svg;

/// <summary>
/// Writes the operators of an SVG drawing's content stream. It tracks the current transformation
/// (from user space to the form's space, in points) so that every coordinate written can be
/// checked against <see cref="SvgNumbers.Limit"/> where it actually lands.
/// </summary>
internal sealed class SvgContentWriter
{
    private readonly StringBuilder content = new();
    private readonly SortedDictionary<string, SvgAlpha> alphas = new(StringComparer.Ordinal);
    private readonly Stack<Affine> saved = new();

    /// <summary>The current transformation matrix, from user space to the form's space.</summary>
    public Affine Transform { get; private set; } = Affine.Identity;

    public void Save()
    {
        saved.Push(Transform);
        content.Append("q\n");
    }

    public void Restore()
    {
        Transform = saved.Pop();
        content.Append("Q\n");
    }

    public void Concatenate(Affine matrix)
    {
        foreach (double value in (double[])[matrix.A, matrix.B, matrix.C, matrix.D, matrix.E, matrix.F])
        {
            _ = SvgNumbers.Check(value, "transform");
        }

        Transform = matrix.Then(Transform);
        Numbers(matrix.A, matrix.B, matrix.C, matrix.D, matrix.E, matrix.F);
        content.Append("cm\n");
    }

    public void MoveTo(double x, double y) => Point(x, y, "m\n");

    public void LineTo(double x, double y) => Point(x, y, "l\n");

    public void ClosePath() => content.Append("h\n");

    /// <summary>Fills the current path with a colour and an opacity (0 to 1).</summary>
    public void Fill(SvgColor color, double opacity, bool evenOdd)
    {
        Alpha(opacity, 1);
        Color(color, "rg\n");
        content.Append(evenOdd ? "f*\n" : "f\n");
    }

    public SvgDrawing ToDrawing(float width, float height) =>
        new(width, height, Encoding.ASCII.GetBytes(content.ToString()), [.. alphas.Values]);

    private void Alpha(double fill, double stroke)
    {
        SvgAlpha alpha = new(ToByte(fill), ToByte(stroke));
        if (alpha is not { Fill: 255, Stroke: 255 })
        {
            alphas.TryAdd(alpha.Name, alpha);
            content.Append('/').Append(alpha.Name).Append(" gs\n");
        }

        static byte ToByte(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
    }

    private void Color(SvgColor color, string operatorName)
    {
        Numbers(color.R / 255.0, color.G / 255.0, color.B / 255.0);
        content.Append(operatorName);
    }

    private void Point(double x, double y, string operatorName)
    {
        (double formX, double formY) = Transform.Apply(x, y);
        if (!(Math.Abs(formX) <= SvgNumbers.Limit && Math.Abs(formY) <= SvgNumbers.Limit))
        {
            throw new InvalidDataException("SVG coordinates are out of range.");
        }

        Numbers(x, y);
        content.Append(operatorName);
    }

    private void Numbers(params ReadOnlySpan<double> values)
    {
        foreach (double value in values)
        {
            AppendNum(content, value);
            content.Append(' ');
        }
    }
}
