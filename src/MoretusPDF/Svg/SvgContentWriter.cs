using System.Globalization;
using System.Text;
using MoretusPDF.Fonts;
using MoretusPDF.Rendering;
using static MoretusPDF.Pdf.PdfFormat;

namespace MoretusPDF.Svg;

/// <summary>How a shape's outline is stroked: colour or pattern, width, cap (0 butt, 1 round, 2 square), join (0 miter, 1 round, 2 bevel), miter limit and dashes.</summary>
internal sealed record SvgStroke(SvgInk Ink, double Width, int Cap, int Join, double MiterLimit, double[]? Dashes, double DashOffset);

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
    private readonly List<Nested> forms = [];

    // The patterns written so far, and their names by dictionary and content, so that shapes painting
    // one gradient in one box share it.
    private readonly List<SvgPattern> patterns = [];
    // Patterns by dictionary and tile; a tile is matched by reference, as the renderer draws each tile once.
    private readonly Dictionary<(string Dictionary, byte[]? Tile), string> patternNames = [];

    // The transformation and tile box to restore when a tile ends; the box of the tile being drawn
    // (null outside tiles, where the drawing's box bounds the nested forms).
    private readonly Stack<(Affine Transform, (double Width, double Height)? Box)> tiles = new();
    private (double Width, double Height)? tileBox;
    private long stopCount;

    /// <summary>Most gradient stops one drawing may write.</summary>
    public const int MaxStops = 100_000;

    private readonly Dictionary<(double Fill, double Stroke, string? Mask), SvgAlpha> alphas = [];
    private readonly Stack<Affine> saved = new();
    private long segmentCount;

    /// <summary>Most path segments one drawing may write, use expansions included.</summary>
    public const int MaxSegments = 1_000_000;

    /// <summary>Most nested forms (transparency groups and soft masks), pattern tiles and patterns one drawing may write.</summary>
    public const int MaxForms = 10_000;

    // The soft masks written so far, by content, user space and tile box (which bounds the mask in a tile),
    // so that elements sharing a clipPath share its mask.
    private readonly Dictionary<(string Content, Affine Inverse, (double Width, double Height)? Box), string> masks = [];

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
    public void Draw(IReadOnlyList<SvgSegment> path, SvgInk? fill, double fillAlpha, bool evenOdd, SvgStroke? stroke, double strokeAlpha)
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

        if (fill is SvgInk fillInk)
        {
            Ink(fillInk, stroking: false);
        }

        if (stroke is not null)
        {
            Stroking(stroke);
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

    /// <summary>Selects the stroke's colour or pattern, width, cap, join, miter limit and dashes.</summary>
    private void Stroking(SvgStroke stroke)
    {
        Ink(stroke.Ink, stroking: true);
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

    /// <summary>
    /// Fills and/or strokes glyphs (text rendering mode 0, 1 or 2) on a baseline starting at the
    /// text's position, in user space where y grows downwards. The glyph codes depend on the document,
    /// so the TJ array is a marker until <see cref="SvgDrawing.Show"/> writes it. The text state is
    /// set inside q/Q so that nothing leaks to the next shape.
    /// </summary>
    public void DrawText(SvgTextShow text, SvgInk? fill, double fillAlpha, SvgStroke? stroke, double strokeAlpha)
    {
        (double formX, double formY) = Transform.Apply(text.X, text.Y);
        if (!(Math.Abs(formX) <= SvgNumbers.Limit && Math.Abs(formY) <= SvgNumbers.Limit))
        {
            throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"SVG text position ({text.X}, {text.Y}) is out of range."));
        }

        // Synthetic bold, as the text engine draws it: the glyphs are also stroked with their fill.
        bool embolden = text.Font.SyntheticBold && stroke is null && fill is not null;
        double fillOpacity = fill is null ? 1 : Math.Round(Math.Clamp(fillAlpha, 0, 1), 4);
        double strokeOpacity = stroke is not null ? Math.Round(Math.Clamp(strokeAlpha, 0, 1), 4) : embolden ? fillOpacity : 1;
        content.Append("q\n");
        if (fillOpacity < 1 || strokeOpacity < 1)
        {
            content.Append('/').Append(State(fillOpacity, strokeOpacity, null).Name).Append(" gs\n");
        }

        if (fill is SvgInk fillInk)
        {
            Ink(fillInk, stroking: false);
            if (embolden)
            {
                Ink(fillInk, stroking: true);
                Numbers(text.Size * 0.03);
                content.Append("w\n");
            }
        }

        if (stroke is not null)
        {
            Stroking(stroke);
        }

        int font = fonts.IndexOf(text.Font.Font);
        if (font < 0)
        {
            font = fonts.Count;
            fonts.Add(text.Font.Font);
        }

        content.Append(CultureInfo.InvariantCulture, $"BT\n/T{font + 1} ");
        Numbers(SvgNumbers.Check(text.Size, "font-size"));
        content.Append("Tf\n");
        if (fill is null || stroke is not null || embolden)
        {
            content.Append(fill is null ? "1 Tr\n" : "2 Tr\n");
        }

        if (text.LetterSpacing != 0)
        {
            Numbers(SvgNumbers.Check(text.LetterSpacing, "letter-spacing"));
            content.Append("Tc\n");
        }

        content.Append(text.Font.SyntheticItalic ? "1 0 0.2 -1 " : "1 0 0 -1 ");
        Numbers(text.X, text.Y);
        content.Append(CultureInfo.InvariantCulture, $"Tm\n[{(char)SvgDrawing.RunMarker}{runs.Count}{(char)SvgDrawing.RunMarker}] TJ\nET\nQ\n");
        runs.Add(new SvgGlyphRun(font, text.Glyphs));
    }

    // The fonts and glyph runs of the text drawn so far.
    private readonly List<OpenTypeFont> fonts = [];
    private readonly List<SvgGlyphRun> runs = [];

    /// <summary>Selects the colour or pattern a fill (rg, scn) or a stroke (RG, SCN) paints with.</summary>
    private void Ink(SvgInk ink, bool stroking)
    {
        if (ink.Pattern is string pattern)
        {
            content.Append(stroking ? "/Pattern CS /" : "/Pattern cs /").Append(pattern).Append(stroking ? " SCN\n" : " scn\n");
        }
        else
        {
            Color(ink.Color, stroking ? "RG\n" : "rg\n");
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
        new(width, height, Encoding.ASCII.GetBytes(content.ToString()), [.. alphas.Values], [.. forms.Select(form => Bounded(form, width, height))], invoked, patterns, fonts, runs);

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
        forms.Add(new Nested(name, IsMask: false, Luminosity: false, inverse, Encoding.ASCII.GetBytes(content.ToString()), invoked, tileBox));
        content = outer;
        invoked = outerInvoked;
        invoked.Add(name);

        double alpha = Math.Round(Math.Clamp(opacity, 0, 1), 4);
        content.Append("q\n/").Append(State(alpha, alpha, mask).Name).Append(" gs\n/").Append(name).Append(" Do\nQ\n");
    }

    /// <summary>
    /// Ends what <see cref="BeginGroup"/> started as a luminosity soft mask instead of a group, and
    /// returns its name: a group painted through it shows where the mask's content is white, and
    /// not where it is black or unpainted.
    /// </summary>
    public string EndMask()
    {
        (StringBuilder outer, List<string> outerInvoked, Affine inverse) = open.Pop();
        string name = $"Mk{forms.Count + 1}";
        forms.Add(new Nested(name, IsMask: true, Luminosity: true, inverse, Encoding.ASCII.GetBytes(content.ToString()), invoked, tileBox));
        content = outer;
        invoked = outerInvoked;
        return name;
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
        if (masks.TryGetValue((text, inverse, tileBox), out string? shared))
        {
            return shared;
        }

        CountForm();
        string name = $"Mk{forms.Count + 1}";
        forms.Add(new Nested(name, IsMask: true, Luminosity: false, inverse, Encoding.ASCII.GetBytes(text), [], tileBox));
        masks.Add((text, inverse, tileBox), name);
        return name;
    }

    private void CountForm()
    {
        if (forms.Count + open.Count + patterns.Count >= MaxForms)
        {
            throw new InvalidDataException($"SVG needs more than {MaxForms} transparency groups, soft masks and patterns.");
        }
    }

    /// <summary>
    /// Writes a gradient as a shading pattern and returns its name, or null under a singular
    /// transformation, where nothing would show. Its matrix maps the gradient's space to the space
    /// of the form (or tile) being drawn, which is where PDF places a pattern.
    /// </summary>
    public string? Shading(SvgShading shading)
    {
        Affine matrix = shading.Space.Then(Transform).Then(FrameInverse);
        if (Inverse(matrix) is null)
        {
            return null;
        }

        StringBuilder text = new(" /Type /Pattern /PatternType 2 /Matrix ");
        AppendMatrix(text, matrix);
        text.Append(" /Shading << /ShadingType ").Append(shading.Radial ? '3' : '2').Append(" /ColorSpace /DeviceRGB /Coords [");
        for (int index = 0; index < shading.Coords.Length; index++)
        {
            text.Append(index == 0 ? string.Empty : " ").Append(Precise(SvgNumbers.Check(shading.Coords[index], "gradient")));
        }

        text.Append("] /Function ");
        AppendFunction(text, shading.Stops);
        text.Append(" /Extend [true true] >>");
        return Pattern(text.ToString(), null, [], shading.Stops.Count);
    }

    // The inverse of the transformation the innermost open form (or tile) is painted under: it maps
    // the drawing's space, or the tile's, back to that form's own space.
    private Affine FrameInverse => open.Count > 0 ? open.Peek().Inverse : Affine.Identity;

    /// <summary>
    /// Registers a pattern, or finds the identical one written before, and returns its name. A tile
    /// is matched by the tile drawn, not by its content, so a pattern used by many shapes is not
    /// compared byte by byte each time. Only a new pattern counts its <paramref name="stops"/>.
    /// </summary>
    private string Pattern(string dictionary, byte[]? tile, List<string> tileForms, int stops = 0)
    {
        if (patternNames.TryGetValue((dictionary, tile), out string? shared))
        {
            return shared;
        }

        stopCount += stops;
        if (stopCount > MaxStops)
        {
            throw new InvalidDataException($"SVG gradients have more than {MaxStops} stops.");
        }

        CountForm();
        string name = $"Pa{patterns.Count + 1}";
        patterns.Add(new SvgPattern(name, dictionary, tile, tileForms));
        patternNames.Add((dictionary, tile), name);
        return name;
    }

    private static void AppendMatrix(StringBuilder text, Affine matrix)
    {
        text.Append('[');
        foreach (double value in (ReadOnlySpan<double>)[matrix.A, matrix.B, matrix.C, matrix.D, matrix.E, matrix.F])
        {
            text.Append(text[^1] == '[' ? string.Empty : " ").Append(Precise(SvgNumbers.Check(value, "pattern matrix")));
        }

        text.Append(']');
    }

    /// <summary>
    /// The colour function of a gradient over 0 to 1: the first and last colours pad out to the ends,
    /// stops in between are joined linearly, and two stops at one offset make a hard edge.
    /// </summary>
    private static void AppendFunction(StringBuilder text, IReadOnlyList<(double Offset, SvgColor Color)> stops)
    {
        List<(double Offset, SvgColor Color)> points = [.. stops.Select(stop => (Math.Round(Math.Clamp(stop.Offset, 0, 1), 9), stop.Color))];
        if (points[0].Offset > 0)
        {
            points.Insert(0, (0, points[0].Color));
        }

        if (points[^1].Offset < 1)
        {
            points.Add((1, points[^1].Color));
        }

        // A segment between two stops at one offset paints nothing: leaving it out makes the edge.
        List<int> segments = [.. Enumerable.Range(0, points.Count - 1).Where(index => points[index + 1].Offset > points[index].Offset)];
        if (segments.Count == 1)
        {
            AppendExponential(text, points[segments[0]].Color, points[segments[0] + 1].Color);
            return;
        }

        text.Append("<< /FunctionType 3 /Domain [0 1] /Functions [");
        foreach (int index in segments)
        {
            AppendExponential(text, points[index].Color, points[index + 1].Color);
        }

        text.Append("] /Bounds [");
        for (int segment = 1; segment < segments.Count; segment++)
        {
            text.Append(segment == 1 ? string.Empty : " ").Append(Precise(points[segments[segment]].Offset));
        }

        text.Append("] /Encode [");
        for (int segment = 0; segment < segments.Count; segment++)
        {
            text.Append(segment == 0 ? "0 1" : " 0 1");
        }

        text.Append("] >>");
    }

    private static void AppendExponential(StringBuilder text, SvgColor from, SvgColor to)
    {
        text.Append("<< /FunctionType 2 /Domain [0 1] /C0 [");
        AppendComponents(text, from);
        text.Append("] /C1 [");
        AppendComponents(text, to);
        text.Append("] /N 1 >>");
    }

    private static void AppendComponents(StringBuilder text, SvgColor color)
    {
        AppendNum(text, color.R / 255.0);
        text.Append(' ');
        AppendNum(text, color.G / 255.0);
        text.Append(' ');
        AppendNum(text, color.B / 255.0);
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

    /// <summary>
    /// A nested form with its bounding box: the box of the drawing (or of the tile it is drawn in),
    /// mapped back into the user space where the form is painted.
    /// </summary>
    private static SvgForm Bounded(Nested form, float width, float height)
    {
        (double boxWidth, double boxHeight) = form.Box ?? (width, height);
        double left = double.PositiveInfinity, bottom = double.PositiveInfinity, right = double.NegativeInfinity, top = double.NegativeInfinity;
        foreach ((double x, double y) in (ReadOnlySpan<(double, double)>)[(0, 0), (boxWidth, 0), (0, boxHeight), (boxWidth, boxHeight)])
        {
            (double userX, double userY) = form.Inverse.Apply(x, y);
            left = Math.Min(left, userX);
            bottom = Math.Min(bottom, userY);
            right = Math.Max(right, userX);
            top = Math.Max(top, userY);
        }

        return new SvgForm(form.Name, form.IsMask, left, bottom, right, top, form.Content, form.Forms, form.Luminosity);
    }

    /// <summary>A form in the making: its name and kind, the inverse of the transformation it is painted under, its content, the groups it paints, and the tile box it is drawn in.</summary>
    private sealed record Nested(string Name, bool IsMask, bool Luminosity, Affine Inverse, byte[] Content, List<string> Forms, (double Width, double Height)? Box);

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

    /// <summary>
    /// Starts a pattern tile of the given size: what is written until <see cref="EndTile"/> goes to
    /// the tile's content, in a space of its own with the tile's corner at the origin.
    /// </summary>
    public void BeginTile(double width, double height)
    {
        CountForm();
        open.Push((content, invoked, Affine.Identity));
        tiles.Push((Transform, tileBox));
        content = new StringBuilder();
        invoked = [];
        Transform = Affine.Identity;
        tileBox = (width, height);
    }

    /// <summary>Ends the tile and returns it, ready to paint with <see cref="TilePattern"/>.</summary>
    public SvgTile EndTile()
    {
        (StringBuilder outer, List<string> outerInvoked, _) = open.Pop();
        (double width, double height) = tileBox ?? (0, 0);
        SvgTile tile = new(width, height, Encoding.ASCII.GetBytes(content.ToString()), invoked);
        (Transform, tileBox) = tiles.Pop();
        content = outer;
        invoked = outerInvoked;
        return tile;
    }

    /// <summary>
    /// Writes a tiling pattern repeating a tile, placed by <paramref name="space"/> (from the
    /// tile's space to user space), and returns its name; null for a tile too small to write or
    /// under a singular transformation, where nothing would show.
    /// </summary>
    public string? TilePattern(SvgTile tile, Affine space)
    {
        string width = Precise(SvgNumbers.Check(tile.Width, "pattern width"));
        string height = Precise(SvgNumbers.Check(tile.Height, "pattern height"));
        Affine matrix = space.Then(Transform).Then(FrameInverse);
        if (width == "0" || height == "0" || Inverse(matrix) is null)
        {
            return null;
        }

        StringBuilder text = new($" /Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 {width} {height}] /XStep {width} /YStep {height} /Matrix ");
        AppendMatrix(text, matrix);
        return Pattern(text.ToString(), tile.Content, tile.Forms);
    }
}
