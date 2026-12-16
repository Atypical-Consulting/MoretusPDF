using System.Text;
using MoretusPDF.Rendering;
using static MoretusPDF.Pdf.PdfFormat;

namespace MoretusPDF.Svg;

/// <summary>How a shape's outline is stroked: colour, width, cap (0 butt, 1 round, 2 square), join (0 miter, 1 round, 2 bevel), miter limit and dashes.</summary>
internal sealed record SvgStroke(SvgColor Color, double Width, int Cap, int Join, double MiterLimit, double[]? Dashes, double DashOffset);

/// <summary>
/// Writes the operators of an SVG drawing's content stream. It tracks the current transformation
/// (from user space to the form's space, in points) so that every coordinate written can be
/// checked against <see cref="SvgNumbers.Limit"/> where it actually lands.
/// </summary>
internal sealed class SvgContentWriter
{
    private readonly StringBuilder content = new();
    private readonly Dictionary<(double Fill, double Stroke), SvgAlpha> alphas = [];
    private readonly Stack<Affine> saved = new();
    private long segmentCount;

    /// <summary>Most path segments one drawing may write, use expansions included.</summary>
    public const int MaxSegments = 1_000_000;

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

        // Matrix entries keep more digits than coordinates: a scale like 0.0028 (a large viewBox)
        // or 1/2048 (font units) rounded to 4 decimals would change the size by percents.
        foreach (double value in (double[])[matrix.A, matrix.B, matrix.C, matrix.D, matrix.E, matrix.F])
        {
            content.Append(Precise(value)).Append(' ');
        }

        content.Append("cm\n");
    }

    /// <summary>A number with up to 9 decimals, never written as -0.</summary>
    public static string Precise(double value)
    {
        string text = value.ToString("0.#########", System.Globalization.CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }

    /// <summary>
    /// Fills and/or strokes a path. Opacities are 0 to 1; a shape that sets a graphics state is
    /// wrapped in q/Q so that nothing leaks to the next one.
    /// </summary>
    public void Draw(IReadOnlyList<SvgSegment> path, SvgColor? fill, double fillAlpha, bool evenOdd, SvgStroke? stroke, double strokeAlpha)
    {
        double fillOpacity = fill is null ? 1 : Math.Round(Math.Clamp(fillAlpha, 0, 1), 4);
        double strokeOpacity = stroke is null ? 1 : Math.Round(Math.Clamp(strokeAlpha, 0, 1), 4);
        bool scoped = stroke is not null || fillOpacity < 1 || strokeOpacity < 1;
        if (scoped)
        {
            content.Append("q\n");
        }

        if (fillOpacity < 1 || strokeOpacity < 1)
        {
            if (!alphas.TryGetValue((fillOpacity, strokeOpacity), out SvgAlpha alpha))
            {
                alpha = new SvgAlpha($"Gs{alphas.Count + 1}", fillOpacity, strokeOpacity);
                alphas.Add((fillOpacity, strokeOpacity), alpha);
            }

            content.Append('/').Append(alpha.Name).Append(" gs\n");
        }

        if (fill is SvgColor fillColor)
        {
            Color(fillColor, "rg\n");
        }

        if (stroke is not null)
        {
            Color(stroke.Color, "RG\n");
            Numbers(stroke.Width);
            content.Append("w\n");
            if (stroke.Cap != 0)
            {
                content.Append(stroke.Cap == 1 ? "1 J\n" : "2 J\n");
            }

            if (stroke.Join != 0)
            {
                content.Append(stroke.Join == 1 ? "1 j\n" : "2 j\n");
            }
            else
            {
                Numbers(stroke.MiterLimit);
                content.Append("M\n");
            }

            if (stroke.Dashes is double[] dashes)
            {
                content.Append('[');
                foreach (double dash in dashes)
                {
                    AppendNum(content, SvgNumbers.Check(dash, "stroke-dasharray"));
                    content.Append(' ');
                }

                content.Append("] ");
                Numbers(SvgNumbers.Check(stroke.DashOffset, "stroke-dashoffset"));
                content.Append("d\n");
            }
        }

        Path(path);
        content.Append((fill is not null, stroke is not null, evenOdd) switch
        {
            (true, true, true) => "B*\n",
            (true, true, false) => "B\n",
            (true, false, true) => "f*\n",
            (true, false, false) => "f\n",
            _ => "S\n",
        });

        if (scoped)
        {
            content.Append("Q\n");
        }
    }

    /// <summary>Intersects the clipping region with the path (W n, or W* n for the even-odd rule).</summary>
    public void Clip(IReadOnlyList<SvgSegment> path, bool evenOdd)
    {
        Path(path);
        content.Append(evenOdd ? "W* n\n" : "W n\n");
    }

    /// <summary>Appends the path's segments (m, l, c, h).</summary>
    public void Path(IReadOnlyList<SvgSegment> segments)
    {
        segmentCount += segments.Count;
        if (segmentCount > MaxSegments)
        {
            throw new InvalidDataException($"SVG paths have more than {MaxSegments} segments.");
        }

        foreach (SvgSegment segment in segments)
        {
            switch (segment.Kind)
            {
                case SvgSegmentKind.MoveTo:
                    Point(segment.X, segment.Y, "m\n");
                    break;
                case SvgSegmentKind.LineTo:
                    Point(segment.X, segment.Y, "l\n");
                    break;
                case SvgSegmentKind.CubicTo:
                    Point(segment.X1, segment.Y1, string.Empty);
                    Point(segment.X2, segment.Y2, string.Empty);
                    Point(segment.X, segment.Y, "c\n");
                    break;
                default:
                    content.Append("h\n");
                    break;
            }
        }
    }

    public SvgDrawing ToDrawing(float width, float height) =>
        new(width, height, Encoding.ASCII.GetBytes(content.ToString()), [.. alphas.Values]);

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
