using System.Globalization;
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
    private StringBuilder content = new();

    // The groups the current content paints, the content of the groups still open, and the nested
    // forms written so far, inner ones first.
    private List<string> invoked = [];
    private readonly Stack<(StringBuilder Content, List<string> Invoked, Affine Inverse)> open = new();
    private readonly List<(string Name, bool IsMask, Affine Inverse, byte[] Content, List<string> Forms)> forms = [];
    private readonly Dictionary<(double Fill, double Stroke, string? Mask), SvgAlpha> alphas = [];
    private readonly Stack<Affine> saved = new();
    private long segmentCount;

    /// <summary>Most path segments one drawing may write, use expansions included.</summary>
    public const int MaxSegments = 1_000_000;

    /// <summary>Most nested forms (transparency groups and clip masks) one drawing may write.</summary>
    public const int MaxForms = 10_000;

    // The soft masks written so far, by content and user space, so that elements sharing a clipPath share its mask.
    private readonly Dictionary<(string Content, Affine Inverse), string> masks = [];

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
            content.Append('/').Append(State(fillOpacity, strokeOpacity, null).Name).Append(" gs\n");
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
        new(width, height, Encoding.ASCII.GetBytes(content.ToString()), [.. alphas.Values], [.. forms.Select(form => Bounded(form, width, height))], invoked);

    /// <summary>
    /// Starts a transparency group: what is written until <see cref="EndGroup"/> goes to a form that
    /// is painted as one. Returns false, and starts nothing, when the current transformation is
    /// singular, so that nothing drawn in it would show.
    /// </summary>
    public bool BeginGroup()
    {
        if (Inverse(Transform) is not Affine inverse)
        {
            return false;
        }

        CountForm();
        open.Push((content, invoked, inverse));
        content = new StringBuilder();
        invoked = [];
        return true;
    }

    /// <summary>Ends the group and paints it with an opacity (0 to 1) and, unless null, a soft mask from <see cref="Mask"/>.</summary>
    public void EndGroup(double opacity, string? mask)
    {
        (StringBuilder outer, List<string> outerInvoked, Affine inverse) = open.Pop();
        string name = $"Fm{forms.Count + 1}";
        forms.Add((name, false, inverse, Encoding.ASCII.GetBytes(content.ToString()), invoked));
        content = outer;
        invoked = outerInvoked;
        invoked.Add(name);

        double alpha = Math.Round(Math.Clamp(opacity, 0, 1), 4);
        content.Append("q\n/").Append(State(alpha, alpha, mask).Name).Append(" gs\n/").Append(name).Append(" Do\nQ\n");
    }

    /// <summary>
    /// Writes an alpha soft mask, opaque inside the union of the outlines (each filled with its own
    /// rule, so overlaps never cancel), and returns its name; null when the current transformation
    /// is singular.
    /// </summary>
    public string? Mask(IReadOnlyList<(IReadOnlyList<SvgSegment> Path, bool EvenOdd)> outlines)
    {
        if (Inverse(Transform) is not Affine inverse)
        {
            return null;
        }

        StringBuilder outer = content;
        content = new StringBuilder();
        foreach ((IReadOnlyList<SvgSegment> path, bool evenOdd) in outlines)
        {
            Path(path);
            content.Append(evenOdd ? "f*\n" : "f\n");
        }

        string text = content.ToString();
        content = outer;

        // Elements clipped by one clipPath in one user space share its mask.
        if (masks.TryGetValue((text, inverse), out string? shared))
        {
            return shared;
        }

        CountForm();
        string name = $"Mk{forms.Count + 1}";
        forms.Add((name, true, inverse, Encoding.ASCII.GetBytes(text), []));
        masks.Add((text, inverse), name);
        return name;
    }

    private void CountForm()
    {
        if (forms.Count + open.Count >= MaxForms)
        {
            throw new InvalidDataException($"SVG needs more than {MaxForms} transparency groups and clip masks.");
        }
    }

    private SvgAlpha State(double fill, double stroke, string? mask)
    {
        if (!alphas.TryGetValue((fill, stroke, mask), out SvgAlpha alpha))
        {
            alpha = new SvgAlpha($"Gs{alphas.Count + 1}", fill, stroke, mask);
            alphas.Add((fill, stroke, mask), alpha);
        }

        return alpha;
    }

    /// <summary>The inverse of a matrix, or null when it is singular or does not invert to finite numbers.</summary>
    private static Affine? Inverse(Affine m)
    {
        double determinant = (m.A * m.D) - (m.B * m.C);
        if (determinant == 0 || !double.IsFinite(determinant))
        {
            return null;
        }

        Affine inverse = new(
            m.D / determinant,
            -m.B / determinant,
            -m.C / determinant,
            m.A / determinant,
            ((m.C * m.F) - (m.D * m.E)) / determinant,
            ((m.B * m.E) - (m.A * m.F)) / determinant);
        return double.IsFinite(inverse.A) && double.IsFinite(inverse.B) && double.IsFinite(inverse.C)
            && double.IsFinite(inverse.D) && double.IsFinite(inverse.E) && double.IsFinite(inverse.F)
            ? inverse
            : null;
    }

    /// <summary>A nested form with its bounding box: the drawing's box, mapped back into the user space where the form is painted.</summary>
    private static SvgForm Bounded((string Name, bool IsMask, Affine Inverse, byte[] Content, List<string> Forms) form, float width, float height)
    {
        double left = double.PositiveInfinity, bottom = double.PositiveInfinity, right = double.NegativeInfinity, top = double.NegativeInfinity;
        foreach ((double x, double y) in (ReadOnlySpan<(double, double)>)[(0, 0), (width, 0), (0, height), (width, height)])
        {
            (double userX, double userY) = form.Inverse.Apply(x, y);
            left = Math.Min(left, userX);
            bottom = Math.Min(bottom, userY);
            right = Math.Max(right, userX);
            top = Math.Max(top, userY);
        }

        return new SvgForm(form.Name, form.IsMask, left, bottom, right, top, form.Content, form.Forms);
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
            throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"SVG coordinates ({x}, {y}) are out of range."));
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
