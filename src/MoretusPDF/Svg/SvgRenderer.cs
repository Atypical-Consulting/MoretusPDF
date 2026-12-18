using MoretusPDF.Rendering;

namespace MoretusPDF.Svg;

/// <summary>The presentation properties in effect at an element, after inheritance.</summary>
internal sealed record SvgStyle(
    SvgPaintValue Fill,
    double FillOpacity,
    bool FillEvenOdd,
    SvgPaintValue Stroke,
    double StrokeOpacity,
    double StrokeWidth,
    int LineCap,
    int LineJoin,
    double MiterLimit,
    double[]? DashArray,
    double DashOffset,
    SvgColor Color,
    bool Visible,
    double Opacity,
    bool ClipEvenOdd)
{
    public static SvgStyle Initial { get; } = new(
        new SvgPaintValue(SvgPaintKind.Color, SvgColor.Black),
        FillOpacity: 1,
        FillEvenOdd: false,
        SvgPaintValue.None,
        StrokeOpacity: 1,
        StrokeWidth: 1,
        LineCap: 0,
        LineJoin: 0,
        MiterLimit: 4,
        DashArray: null,
        DashOffset: 0,
        SvgColor.Black,
        Visible: true,
        Opacity: 1,
        ClipEvenOdd: false);
}

/// <summary>Walks the element tree, resolving styles and transforms, and writes what it draws.</summary>
internal sealed class SvgRenderer(IReadOnlyDictionary<string, SvgNode> ids, double viewportWidth, double viewportHeight)
{
    private readonly double diagonal = Math.Sqrt(((viewportWidth * viewportWidth) + (viewportHeight * viewportHeight)) / 2);

    /// <summary>Most shapes one drawing may paint, use expansions included.</summary>
    public const int MaxShapes = 10_000;

    /// <summary>Most elements one drawing may visit, use expansions included (bounds uses of empty groups).</summary>
    public const int MaxVisits = 100_000;

    // The elements being expanded by a use, to reject reference cycles.
    private readonly HashSet<SvgNode> active = [];
    private int visits;
    private int shapes;

    public SvgContentWriter Writer { get; } = new();

    public void RenderChildren(SvgNode parent, SvgStyle style)
    {
        foreach (SvgNode child in parent.Children)
        {
            Render(child, style);
        }
    }

    /// <summary>Draws the root svg element's content with the root's own presentation attributes applied.</summary>
    public void RenderRoot(SvgNode root)
    {
        SvgStyle style = Compute(root, SvgStyle.Initial, out bool displayed, out string? clipPath);
        if (clipPath is not null)
        {
            throw new NotSupportedException("SVG clip-path on the root <svg> is not supported.");
        }

        if (displayed)
        {
            bool grouped = BeginComposite(style, container: true, mask: null);
            RenderChildren(root, grouped ? style with { Opacity = 1 } : style);
            EndComposite(grouped, style, mask: null);
        }
    }

    /// <summary>
    /// Starts a transparency group when an element's content must composite as a whole: a container
    /// with an opacity between 0 and 1, or any element clipped by a soft mask. When it returns true,
    /// the content draws with an opacity of 1 and <see cref="EndComposite"/> paints the group with
    /// the element's opacity; otherwise the content draws directly, and a shape multiplies its
    /// opacity into its fill and stroke.
    /// </summary>
    private bool BeginComposite(SvgStyle style, bool container, string? mask) =>
        ((container && style.Opacity is > 0 and < 1) || mask is not null) && Writer.BeginGroup();

    private void EndComposite(bool grouped, SvgStyle style, string? mask)
    {
        if (grouped)
        {
            Writer.EndGroup(style.Opacity, mask);
        }
    }

    private void Render(SvgNode node, SvgStyle inherited)
    {
        if (++visits > MaxVisits)
        {
            throw new InvalidDataException($"SVG expands to more than {MaxVisits} elements.");
        }

        // A chain of uses nests deeper than the XML does: bound it before the stack runs out.
        if (++depth > MaxNesting)
        {
            throw new InvalidDataException($"SVG elements and <use> references nest deeper than {MaxNesting} levels.");
        }

        try
        {
            RenderElement(node, inherited);
        }
        catch (InvalidDataException error) when (!SvgNode.Blames(error))
        {
            throw node.Blame(error);
        }

        depth--;
    }

    private void RenderElement(SvgNode node, SvgStyle inherited)
    {
        // Foreign (editor) elements, descriptions and definitions are not drawn where they stand.
        if (!node.IsSvg || node.Name is "title" or "desc" or "metadata" or "defs" or "clipPath" or "symbol"
            or "linearGradient" or "radialGradient" or "pattern" or "filter" or "mask" or "marker" or "view" or "cursor")
        {
            return;
        }

        if (node.Name is not ("g" or "a" or "use" or "path" or "rect" or "circle" or "ellipse" or "line" or "polyline" or "polygon"))
        {
            throw new NotSupportedException($"SVG <{node.Name}> is not supported.");
        }

        SvgStyle style = Compute(node, inherited, out bool displayed, out string? clipPath);
        if (!displayed)
        {
            return;
        }

        Affine? transform = node.Attribute("transform") is string text ? SvgParser.ParseTransform(text) : null;
        bool scoped = transform is not null || clipPath is not null;
        if (scoped)
        {
            Writer.Save();
        }

        if (transform is Affine matrix)
        {
            Writer.Concatenate(matrix);
        }

        string? mask = clipPath is not null ? Clip(clipPath) : null;
        List<SvgSegment>? path = node.Name is "g" or "a" or "use" ? null : Geometry(node);
        if (path is { Count: 0 })
        {
            path = null;
        }

        bool grouped = (path is not null || node.Name is "g" or "a" or "use")
            && BeginComposite(style, container: path is null, mask);
        SvgStyle inner = grouped ? style with { Opacity = 1 } : style;
        switch (node.Name)
        {
            case "g" or "a":
                RenderChildren(node, inner);
                break;
            case "use":
                Use(node, inner);
                break;
            default:
                if (path is not null)
                {
                    Shape(path, inner, fillable: node.Name != "line");
                }

                break;
        }

        EndComposite(grouped, style, mask);

        if (scoped)
        {
            Writer.Restore();
        }
    }

    /// <summary>Draws the element a use references (a local #id only), moved by x and y; a symbol is fitted to width and height.</summary>
    private void Use(SvgNode use, SvgStyle style)
    {
        SvgNode? target = Reference(use.Attribute("href") ?? use.Attribute("xlink:href"), "<use>");
        if (target is null)
        {
            return;
        }

        if (!active.Add(target))
        {
            throw new InvalidDataException($"SVG <use> elements form a reference cycle through #{target.Attribute("id")}.");
        }

        double x = Length(use, "x", viewportWidth);
        double y = Length(use, "y", viewportHeight);
        Writer.Save();
        if (x != 0 || y != 0)
        {
            Writer.Concatenate(new Affine(1, 0, 0, 1, x, y));
        }

        if (target.Name == "symbol")
        {
            // A symbol is not rendered as an element of its own: name it in its errors here.
            try
            {
                Symbol(target, use, style);
            }
            catch (InvalidDataException error) when (!SvgNode.Blames(error))
            {
                throw target.Blame(error);
            }
        }
        else
        {
            Render(target, style);
        }

        Writer.Restore();
        active.Remove(target);
    }

    /// <summary>A symbol's content, fitted by its viewBox into the use's width and height (100% by default) and clipped to that box.</summary>
    private void Symbol(SvgNode symbol, SvgNode use, SvgStyle inherited)
    {
        SvgStyle style = Compute(symbol, inherited, out bool displayed, out _);
        if (!displayed)
        {
            return;
        }

        if (symbol.Attribute("viewBox") is string viewBox)
        {
            double[] box = SvgNumbers.ParseList(viewBox, "viewBox");
            if (box.Length != 4 || box[2] <= 0 || box[3] <= 0)
            {
                throw new InvalidDataException($"SVG viewBox '{viewBox}' must be four numbers with a positive width and height.");
            }

            double width = use.Attribute("width") is string w ? SvgPaint.ParseLength(w, viewportWidth) : viewportWidth;
            double height = use.Attribute("height") is string h ? SvgPaint.ParseLength(h, viewportHeight) : viewportHeight;
            if (width <= 0 || height <= 0)
            {
                return;
            }

            Writer.Clip(SvgPathData.Rectangle(0, 0, width, height, 0, 0), evenOdd: false);
            Writer.Concatenate(SvgParser.ViewBoxTransform(symbol.Attribute("preserveAspectRatio"), (box[0], box[1], box[2], box[3]), width, height, flipY: false));
        }

        bool grouped = BeginComposite(style, container: true, mask: null);
        RenderChildren(symbol, grouped ? style with { Opacity = 1 } : style);
        EndComposite(grouped, style, mask: null);
    }

    /// <summary>
    /// Clips to a clipPath (user space units only): the union of its shapes. One outline, or basic
    /// shapes that all wind the same way, intersect the clipping region directly (W n) and this
    /// returns null. Otherwise outlines could cancel where they overlap under one fill rule, so the
    /// union becomes an alpha soft mask, each outline filled with its own rule; this returns the
    /// mask's name, for the element's content to be drawn as a group through it.
    /// </summary>
    private string? Clip(string reference)
    {
        string id = reference.StartsWith("url(", StringComparison.Ordinal) && reference is [.., ')']
            ? reference[4..^1].Trim().Trim('"', '\'')
            : throw new InvalidDataException($"SVG clip-path '{reference}' is not a url(#id) reference.");
        SvgNode clipPath = Reference(id, "clip-path")!;
        if (clipPath.Name != "clipPath")
        {
            throw new InvalidDataException($"SVG clip-path {id} references a <{clipPath.Name}>, not a <clipPath>.");
        }

        try
        {
            return ClipTo(clipPath);
        }
        catch (InvalidDataException error) when (!SvgNode.Blames(error))
        {
            throw clipPath.Blame(error);
        }
    }

    private string? ClipTo(SvgNode clipPath)
    {
        if (clipPath.Attribute("clipPathUnits") is string units && units.Trim() != "userSpaceOnUse")
        {
            throw new NotSupportedException($"SVG clipPathUnits=\"{units}\" is not supported; use userSpaceOnUse.");
        }

        Affine outer = clipPath.Attribute("transform") is string text ? SvgParser.ParseTransform(text) : Affine.Identity;
        SvgStyle clipStyle = Compute(clipPath, SvgStyle.Initial, out _, out string? nested);
        if (nested is not null)
        {
            throw new NotSupportedException("SVG clip-path on a <clipPath> is not supported.");
        }

        List<(IReadOnlyList<SvgSegment> Path, bool EvenOdd)> outlines = [];
        bool sameWinding = true;
        int orientation = 0;
        foreach (SvgNode child in clipPath.Children)
        {
            if (!child.IsSvg || child.Name is "title" or "desc" or "metadata")
            {
                continue;
            }

            if (child.Name is not ("path" or "rect" or "circle" or "ellipse" or "line" or "polyline" or "polygon"))
            {
                throw new NotSupportedException($"SVG <{child.Name}> inside a <clipPath> is not supported.");
            }

            try
            {
                sameWinding &= AddOutline(child, clipStyle, outer, outlines, ref orientation);
            }
            catch (InvalidDataException error) when (!SvgNode.Blames(error))
            {
                throw child.Blame(error);
            }
        }

        // A mask is null under a singular transformation, where nothing shows: the joined clip below
        // then still keeps the element clipped.
        if (outlines.Count > 1 && !sameWinding && Writer.Mask(outlines) is string mask)
        {
            return mask;
        }

        // An empty clipPath clips everything away. Joined outlines that wind the same way take the
        // nonzero rule, so their overlaps stay inside.
        List<SvgSegment> region = [.. outlines.SelectMany(outline => outline.Path)];
        Writer.Clip(region.Count > 0 ? region : SvgPathData.Rectangle(0, 0, 0, 0, 0, 0), outlines is [{ EvenOdd: true }]);
        return null;
    }

    /// <summary>
    /// Adds a clipPath child's outline, in the clipPath's user space, and tells whether it keeps the
    /// outlines winding one way: rectangles and ellipses are written with one winding, which a
    /// mirroring transform reverses; a line encloses nothing; paths, polylines and polygons wind any way.
    /// </summary>
    private bool AddOutline(SvgNode child, SvgStyle clipStyle, Affine outer, List<(IReadOnlyList<SvgSegment> Path, bool EvenOdd)> outlines, ref int orientation)
    {
        SvgStyle style = Compute(child, clipStyle, out bool displayed, out string? childClip);
        if (childClip is not null)
        {
            throw new NotSupportedException("SVG clip-path inside a <clipPath> is not supported.");
        }

        if (!displayed || !style.Visible || Geometry(child) is not { Count: > 0 } path)
        {
            return true;
        }

        Affine matrix = child.Attribute("transform") is string own ? SvgParser.ParseTransform(own).Then(outer) : outer;
        outlines.Add(([.. path.Select(segment => Transformed(segment, matrix))], style.ClipEvenOdd));
        if (child.Name == "line")
        {
            return true;
        }

        if (child.Name is not ("rect" or "circle" or "ellipse"))
        {
            return false;
        }

        int sign = Math.Sign((matrix.A * matrix.D) - (matrix.B * matrix.C));
        bool same = sign != 0 && (orientation == 0 || orientation == sign);
        orientation = sign;
        return same;
    }

    private static SvgSegment Transformed(SvgSegment segment, Affine matrix)
    {
        (double x1, double y1) = matrix.Apply(segment.X1, segment.Y1);
        (double x2, double y2) = matrix.Apply(segment.X2, segment.Y2);
        (double x, double y) = matrix.Apply(segment.X, segment.Y);
        return segment with { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, X = x, Y = y };
    }

    /// <summary>The element a local reference (#id) names; null when there is no reference.</summary>
    private SvgNode? Reference(string? href, string owner)
    {
        if (href is null)
        {
            return null;
        }

        string reference = href.Trim();
        if (reference is not ['#', .. string id])
        {
            throw new InvalidDataException($"SVG {owner} references '{reference}': only local references (#id) are allowed.");
        }

        return ids.TryGetValue(id, out SvgNode? target)
            ? target
            : throw new InvalidDataException($"SVG {owner} references #{id}, which does not exist.");
    }

    /// <summary>
    /// Applies the element's presentation attributes, then its inline style declarations (which win),
    /// over the inherited style. Opacity is not inherited in SVG: the style carries the element's own
    /// opacity, times that of the containers above it drawn without a group of their own (see BeginComposite).
    /// </summary>
    private SvgStyle Compute(SvgNode node, SvgStyle parent, out bool displayed, out string? clipPath)
    {
        SvgStyle style = parent;
        double opacity = 1;
        displayed = true;
        clipPath = null;
        foreach ((string name, string raw) in Declarations(node))
        {
            string value = raw.Trim();
            if (value == "inherit")
            {
                continue;
            }

            switch (name)
            {
                case "fill":
                    style = style with { Fill = Paint(name, value) };
                    break;
                case "fill-opacity":
                    style = style with { FillOpacity = SvgPaint.ParseOpacity(value) };
                    break;
                case "fill-rule":
                    style = style with { FillEvenOdd = value == "evenodd" };
                    break;
                case "clip-rule":
                    style = style with { ClipEvenOdd = value == "evenodd" };
                    break;
                case "stroke":
                    style = style with { Stroke = Paint(name, value) };
                    break;
                case "stroke-opacity":
                    style = style with { StrokeOpacity = SvgPaint.ParseOpacity(value) };
                    break;
                case "stroke-width":
                    double width = SvgPaint.ParseLength(value, diagonal);
                    style = width >= 0 ? style with { StrokeWidth = width } : style;
                    break;
                case "stroke-linecap":
                    style = style with { LineCap = value switch { "round" => 1, "square" => 2, _ => 0 } };
                    break;
                case "stroke-linejoin":
                    style = style with { LineJoin = value switch { "round" => 1, "bevel" => 2, _ => 0 } };
                    break;
                case "stroke-miterlimit":
                    double limit = SvgNumbers.ParseList(value, name) is [double miter] ? miter : 0;
                    style = limit >= 1 ? style with { MiterLimit = limit } : style;
                    break;
                case "stroke-dasharray":
                    style = style with { DashArray = Dashes(value) };
                    break;
                case "stroke-dashoffset":
                    style = style with { DashOffset = SvgPaint.ParseLength(value, diagonal) };
                    break;
                case "color":
                    style = style with { Color = SvgPaint.ParseColor(value) };
                    break;
                case "visibility":
                    style = style with { Visible = value == "visible" };
                    break;
                case "opacity":
                    opacity = SvgPaint.ParseOpacity(value);
                    break;
                case "display":
                    displayed = value != "none";
                    break;
                case "clip-path":
                    clipPath = value == "none" ? null : value;
                    break;
                case "filter" or "mask" or "marker" or "marker-start" or "marker-mid" or "marker-end":
                    if (value != "none")
                    {
                        throw new NotSupportedException($"SVG {name} is not supported ({name}=\"{value}\").");
                    }

                    break;
                default:
                    break;
            }
        }

        return opacity < 1 ? style with { Opacity = style.Opacity * opacity } : style;
    }
    /// <summary>The element's presentation attributes, then its style attribute's declarations, in order.</summary>
    internal static IEnumerable<(string Name, string Value)> Declarations(SvgNode node)
    {
        foreach ((string name, string value) in node.Attributes)
        {
            if (name != "style")
            {
                yield return (name, value);
            }
        }

        if (node.Attribute("style") is string style)
        {
            foreach (string declaration in style.Split(';'))
            {
                int colon = declaration.IndexOf(':', StringComparison.Ordinal);
                if (colon > 0)
                {
                    yield return (declaration[..colon].Trim(), declaration[(colon + 1)..].Replace("!important", string.Empty, StringComparison.Ordinal));
                }
            }
        }
    }

    private SvgPaintValue Paint(string property, string value)
    {
        SvgPaintValue paint = SvgPaint.ParsePaint(value);
        if (paint.Kind == SvgPaintKind.Reference)
        {
            string target = paint.Reference is ['#', .. string id] && ids.TryGetValue(id, out SvgNode? server) ? $"<{server.Name}>" : "url()";
            throw new NotSupportedException($"SVG {target} paint is not supported ({property}=\"{value}\"); use a solid colour.");
        }

        return paint;
    }

    private double[]? Dashes(string value)
    {
        if (value == "none")
        {
            return null;
        }

        double[] dashes = [.. value.Split([',', ' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Select(v => SvgPaint.ParseLength(v, diagonal))];

        // A negative length makes the list invalid, and an all-zero list draws a solid line.
        return dashes.Length == 0 || dashes.Any(d => d < 0) || dashes.Sum() <= 0 ? null
            : dashes.Length % 2 == 1 ? [.. dashes, .. dashes]
            : dashes;
    }

    /// <summary>The outline of a basic shape or path in user space; null or empty when it draws nothing.</summary>
    private List<SvgSegment>? Geometry(SvgNode node)
    {
        switch (node.Name)
        {
            case "path":
                return node.Attribute("d") is string data ? SvgPathData.Parse(data) : null;
            case "rect":
            {
                double width = Length(node, "width", viewportWidth);
                double height = Length(node, "height", viewportHeight);
                if (width <= 0 || height <= 0)
                {
                    return null;
                }

                // A missing or negative radius takes the other one; both are capped at half the side.
                double? rx = OptionalLength(node, "rx", viewportWidth);
                double? ry = OptionalLength(node, "ry", viewportHeight);
                double radiusX = Math.Min(rx ?? ry ?? 0, width / 2);
                double radiusY = Math.Min(ry ?? rx ?? 0, height / 2);
                return SvgPathData.Rectangle(Length(node, "x", viewportWidth), Length(node, "y", viewportHeight), width, height, radiusX, radiusY);
            }

            case "circle":
            {
                double radius = Length(node, "r", diagonal);
                return radius > 0 ? SvgPathData.Ellipse(Length(node, "cx", viewportWidth), Length(node, "cy", viewportHeight), radius, radius) : null;
            }

            case "ellipse":
            {
                double? rx = OptionalLength(node, "rx", viewportWidth);
                double? ry = OptionalLength(node, "ry", viewportHeight);
                double radiusX = rx ?? ry ?? 0;
                double radiusY = ry ?? rx ?? 0;
                return radiusX > 0 && radiusY > 0
                    ? SvgPathData.Ellipse(Length(node, "cx", viewportWidth), Length(node, "cy", viewportHeight), radiusX, radiusY)
                    : null;
            }

            case "line":
                return
                [
                    SvgSegment.Move(Length(node, "x1", viewportWidth), Length(node, "y1", viewportHeight)),
                    SvgSegment.Line(Length(node, "x2", viewportWidth), Length(node, "y2", viewportHeight)),
                ];
            default:
                return node.Attribute("points") is string points ? SvgPathData.Polyline(points, close: node.Name == "polygon") : null;
        }
    }

    private void Shape(List<SvgSegment> path, SvgStyle style, bool fillable)
    {
        if (!style.Visible)
        {
            return;
        }

        SvgColor? fill = fillable ? Resolve(style.Fill, style) : null;
        double fillAlpha = (fill?.Alpha ?? 0) * style.FillOpacity * style.Opacity;
        SvgColor? stroke = style.StrokeWidth > 0 ? Resolve(style.Stroke, style) : null;
        double strokeAlpha = (stroke?.Alpha ?? 0) * style.StrokeOpacity * style.Opacity;
        SvgStroke? outline = stroke is SvgColor color && strokeAlpha > 0
            ? new SvgStroke(color, SvgNumbers.Check(style.StrokeWidth, "stroke-width"), style.LineCap, style.LineJoin, style.MiterLimit, style.DashArray, style.DashOffset)
            : null;
        if (fillAlpha > 0 || outline is not null)
        {
            if (++shapes > MaxShapes)
            {
                throw new InvalidDataException($"SVG draws more than {MaxShapes} shapes.");
            }

            Writer.Draw(path, fillAlpha > 0 ? fill : null, fillAlpha, style.FillEvenOdd, outline, strokeAlpha);
        }
    }

    private static SvgColor? Resolve(SvgPaintValue paint, SvgStyle style) => paint.Kind switch
    {
        SvgPaintKind.Color => paint.Color,
        SvgPaintKind.CurrentColor => style.Color,
        _ => null,
    };

    private static double Length(SvgNode node, string name, double percentBase) => OptionalLength(node, name, percentBase) ?? 0;

    private static double? OptionalLength(SvgNode node, string name, double percentBase)
    {
        if (node.Attribute(name) is not string value)
        {
            return null;
        }

        double length = SvgPaint.ParseLength(value, percentBase);
        return name is "x" or "y" or "cx" or "cy" or "x1" or "y1" or "x2" or "y2" || length >= 0 ? length : null;
    }

    /// <summary>Elements and use references nested inside one another, at most.</summary>
    public const int MaxNesting = 512;

    private int depth;
}
