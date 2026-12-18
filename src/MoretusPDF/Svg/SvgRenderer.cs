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

    /// <summary>The font-family list, in fallback order; null for the first registered family.</summary>
    public IReadOnlyList<string>? FontFamilies { get; init; }

    /// <summary>The font-size in user units (CSS medium is 16 px).</summary>
    public double FontSize { get; init; } = 16;

    /// <summary>The font-weight, 1 to 1000.</summary>
    public int FontWeight { get; init; } = 400;

    /// <summary>True for font-style italic or oblique.</summary>
    public bool FontItalic { get; init; }

    /// <summary>The text-anchor: 0 start, 1 middle, 2 end.</summary>
    public int TextAnchor { get; init; }

    /// <summary>The letter-spacing in user units, added after every character.</summary>
    public double LetterSpacing { get; init; }

    /// <summary>True under xml:space="preserve": spaces are kept, not collapsed.</summary>
    public bool PreserveSpace { get; init; }

    /// <summary>
    /// The text properties set to a value text cannot be drawn with, by property: the message, and
    /// whether the value is invalid (else unsupported). They throw only where text is drawn, so an
    /// SVG without text never fails over them; a later valid value of the property clears its entry.
    /// </summary>
    public System.Collections.Immutable.ImmutableSortedDictionary<string, (string Message, bool Invalid)>? TextProblems { get; init; }
}

/// <summary>Walks the element tree, resolving styles and transforms, and writes what it draws.</summary>
internal sealed partial class SvgRenderer(IReadOnlyDictionary<string, SvgNode> ids, double viewportWidth, double viewportHeight)
{
    private readonly double diagonal = Math.Sqrt(((viewportWidth * viewportWidth) + (viewportHeight * viewportHeight)) / 2);

    /// <summary>Most shapes one drawing may paint, use expansions included.</summary>
    public const int MaxShapes = 10_000;

    /// <summary>Most elements one drawing may visit, use expansions included (bounds uses of empty groups).</summary>
    public const int MaxVisits = 100_000;

    /// <summary>Most tiles one pattern fill or stroke may paint over the bounds of its shape.</summary>
    public const int MaxPatternTiles = 1_000_000;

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
        // Foreign (editor) elements, descriptions, definitions and style sheets are not drawn where
        // they stand; neither is a tspan outside a text element.
        if (!node.IsSvg || node.Name is "title" or "desc" or "metadata" or "defs" or "clipPath" or "symbol"
            or "linearGradient" or "radialGradient" or "pattern" or "filter" or "mask" or "marker" or "view" or "cursor"
            or "style" or "tspan")
        {
            return;
        }

        if (node.Name is not ("g" or "a" or "use" or "text" or "path" or "rect" or "circle" or "ellipse" or "line" or "polyline" or "polygon"))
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
        bool container = node.Name is "g" or "a" or "use" or "text";
        List<SvgSegment>? path = container ? null : Geometry(node);
        if (path is { Count: 0 })
        {
            path = null;
        }

        // A text element is a container: its runs of glyphs composite as one when it has an opacity.
        bool grouped = (path is not null || container) && BeginComposite(style, container: path is null, mask);
        SvgStyle inner = grouped ? style with { Opacity = 1 } : style;
        switch (node.Name)
        {
            case "g" or "a":
                RenderChildren(node, inner);
                break;
            case "use":
                Use(node, inner);
                break;
            case "text":
                Text(node, inner);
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

        if (child.Name == "text")
        {
            throw new NotSupportedException("SVG <text> inside a <clipPath> is not supported.");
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
    internal SvgStyle Compute(SvgNode node, SvgStyle parent, out bool displayed, out string? clipPath)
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
                    style = style with { Fill = SvgPaint.ParsePaint(value) };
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
                    style = style with { Stroke = SvgPaint.ParsePaint(value) };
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
                    style = ComputeText(style, name, value);
                    break;
            }
        }

        return opacity < 1 ? style with { Opacity = style.Opacity * opacity } : style;
    }

    /// <summary>
    /// The element's declarations in cascade order, the last one of a property winning: its
    /// presentation attributes, the style sheets' declarations, its style attribute's declarations,
    /// then the style sheets' !important ones and the style attribute's !important ones.
    /// </summary>
    internal static IEnumerable<(string Name, string Value)> Declarations(SvgNode node)
    {
        foreach ((string name, string value) in node.Attributes)
        {
            if (name != "style")
            {
                yield return (name, value);
            }
        }

        SvgDeclaration[] inline = node.Attribute("style") is string style ? SvgStyleSheet.Declarations(style) : [];
        foreach (bool important in (bool[])[false, true])
        {
            foreach (SvgDeclaration declaration in (IEnumerable<SvgDeclaration>?)node.Sheet ?? [])
            {
                if (declaration.Important == important)
                {
                    yield return (declaration.Name, declaration.Value);
                }
            }

            foreach (SvgDeclaration declaration in inline)
            {
                if (declaration.Important == important)
                {
                    yield return (declaration.Name, declaration.Value);
                }
            }
        }
    }

    /// <summary>
    /// Resolves a fill or stroke for one shape: a colour, a gradient or a pattern tile, or null when
    /// nothing is painted. A reference to no paint server paints its fallback, or nothing.
    /// </summary>
    private SvgBrush? Paint(SvgPaintValue paint, SvgStyle style, List<SvgSegment> path, bool stroke, ref (double Left, double Top, double Right, double Bottom)? bounds)
    {
        switch (paint.Kind)
        {
            case SvgPaintKind.Color:
                return new SvgBrush(paint.Color, paint.Color.Alpha);
            case SvgPaintKind.CurrentColor:
                return new SvgBrush(style.Color, style.Color.Alpha);
            case SvgPaintKind.Reference:
                if (paint.Reference is ['#', .. string id] && ids.TryGetValue(id, out SvgNode? server) && SvgPaintServers.IsServer(server))
                {
                    bounds ??= Bounds(path);
                    try
                    {
                        // A stroke reaches half its width past the geometry, times the miter limit at a
                        // join, or times the square root of 2 at the corner of a square cap.
                        return Server(server, style, bounds.Value, stroke ? style.StrokeWidth * Math.Max(Math.Sqrt(2), style.MiterLimit) / 2 : 0);
                    }
                    catch (InvalidDataException error) when (!SvgNode.Blames(error))
                    {
                        throw server.Blame(error);
                    }
                }

                return Paint(paint with { Kind = paint.Fallback, Reference = null }, style, path, stroke, ref bounds);
            default:
                return null;
        }
    }

    /// <summary>
    /// A gradient or pattern for a shape with the given bounding box; null when it paints nothing (no
    /// stops, an empty tile, or bounding box units on a box without width or height).
    /// </summary>
    private SvgBrush? Server(SvgNode server, SvgStyle style, (double Left, double Top, double Right, double Bottom) bounds, double reach)
    {
        double width = bounds.Right - bounds.Left;
        double height = bounds.Bottom - bounds.Top;
        if (server.Name == "pattern")
        {
            return Pattern(server, bounds.Left, bounds.Top, width, height, reach);
        }

        if (!gradients.TryGetValue((server, style.Color), out SvgGradient? gradient))
        {
            gradient = SvgPaintServers.Gradient(server, ids, style.Color, viewportWidth, viewportHeight);
            gradients.Add((server, style.Color), gradient);
        }

        if (gradient.Stops.Count == 0 || (gradient.BoundingBox && (width <= 0 || height <= 0)))
        {
            return null;
        }

        // One stop, a linear gradient of no length or a radial one of no radius paint the last colour.
        double[] coords = gradient.Coords;
        if (gradient.Stops.Count == 1 || (gradient.Radial ? coords[5] == 0 : coords[0] == coords[2] && coords[1] == coords[3]))
        {
            SvgGradientStop last = gradient.Stops[^1];
            return new SvgBrush(last.Color, last.Opacity);
        }

        // A reflected or repeated gradient has its stops laid out over the painted area (a stroke reaches past the geometry).
        Affine space = gradient.BoundingBox ? gradient.Transform.Then(new Affine(width, 0, 0, height, bounds.Left, bounds.Top)) : gradient.Transform;
        IReadOnlyList<SvgGradientStop> stops = gradient.Stops;
        if (SvgPaintServers.Spread(gradient, space, (bounds.Left - reach, bounds.Top - reach, bounds.Right + reach, bounds.Bottom + reach), SvgContentWriter.MaxStops) is (double[] spreadCoords, List<SvgGradientStop> spreadStops))
        {
            (coords, stops) = (spreadCoords, spreadStops);
        }

        SvgShading colours = new(gradient.Radial, coords, space, [.. stops.Select(stop => (stop.Offset, stop.Color))]);
        double opacity = stops[0].Opacity;
        if (stops.All(stop => stop.Opacity == opacity))
        {
            return new SvgBrush(default, opacity, colours);
        }

        // Opacities that vary are drawn as a grey gradient: the luminosity of a soft mask.
        SvgShading opacities = colours with { Stops = [.. stops.Select(stop => (stop.Offset, Grey(stop.Opacity)))] };
        return new SvgBrush(default, 1, colours, opacities);
    }

    /// <summary>
    /// A pattern for a shape with the given bounding box: its tile in user units, how the content
    /// fits in it, and where the tile sits (the tile's corner, then the patternTransform). Null for
    /// a tile without width or height.
    /// </summary>
    private SvgBrush? Pattern(SvgNode server, double left, double top, double width, double height, double reach)
    {
        if (!patterns.TryGetValue(server, out SvgPatternTile? pattern))
        {
            pattern = SvgPaintServers.Pattern(server, ids, viewportWidth, viewportHeight);
            patterns.Add(server, pattern);
        }

        (double x, double y, double tileWidth, double tileHeight) = pattern.BoundingBox
            ? (left + (pattern.X * width), top + (pattern.Y * height), pattern.Width * width, pattern.Height * height)
            : (pattern.X, pattern.Y, pattern.Width, pattern.Height);
        if (tileWidth <= 0 || tileHeight <= 0 || (pattern.ContentBoundingBox && pattern.ViewBox is null && (width <= 0 || height <= 0)))
        {
            return null;
        }

        // The viewer paints one tile per cell across the painted area, so the cells are counted before
        // anything is written: the painted area (a stroke reaches past the geometry) is taken into
        // tile space, where the cells are tileWidth x tileHeight. A tile too small to be written
        // (nine decimals) or a singular transformation paints nothing.
        Affine place = new Affine(1, 0, 0, 1, x, y).Then(pattern.Transform);
        double determinant = (place.A * place.D) - (place.B * place.C);
        if (tileWidth >= 5e-10 && tileHeight >= 5e-10 && determinant != 0 && !double.IsNaN(determinant))
        {
            double minU = double.PositiveInfinity, maxU = double.NegativeInfinity, minV = double.PositiveInfinity, maxV = double.NegativeInfinity;
            foreach ((double cornerX, double cornerY) in new[] { (left - reach, top - reach), (left + width + reach, top - reach), (left - reach, top + height + reach), (left + width + reach, top + height + reach) })
            {
                double u = ((place.D * (cornerX - place.E)) - (place.C * (cornerY - place.F))) / determinant;
                double v = ((place.A * (cornerY - place.F)) - (place.B * (cornerX - place.E))) / determinant;
                (minU, maxU, minV, maxV) = (Math.Min(minU, u), Math.Max(maxU, u), Math.Min(minV, v), Math.Max(maxV, v));
            }

            double tiles = Math.Max(1, Math.Ceiling((maxU - minU) / tileWidth)) * Math.Max(1, Math.Ceiling((maxV - minV) / tileHeight));
            if (!(tiles <= MaxPatternTiles))
            {
                throw new InvalidDataException($"SVG pattern would paint more than {MaxPatternTiles} tiles over the shape it fills or strokes; make its width and height larger.");
            }
        }

        Affine content = pattern.ViewBox is (double, double, double, double) viewBox
            ? SvgParser.ViewBoxTransform(pattern.PreserveAspectRatio, viewBox, tileWidth, tileHeight, flipY: false)
            : pattern.ContentBoundingBox ? new Affine(width, 0, 0, height, 0, 0) : Affine.Identity;
        SvgTileUse tile = new(server, pattern.Content, tileWidth, tileHeight, content, place);
        return new SvgBrush(default, 1, Tile: tile);
    }

    /// <summary>Draws a pattern's tile once per size and content fit, and returns it.</summary>
    private SvgTile Tile(SvgTileUse use)
    {
        (SvgNode, double, double, Affine) key = (use.Server, use.Width, use.Height, use.Content);
        if (tiles.TryGetValue(key, out SvgTile? tile))
        {
            return tile;
        }

        if (!active.Add(use.Server))
        {
            throw new InvalidDataException($"SVG <pattern> #{use.Server.Attribute("id")} paints with itself.");
        }

        // The content inherits from the pattern that holds it, not from the shape it paints.
        SvgStyle style = Compute(use.Children, SvgStyle.Initial, out _, out _) with { Opacity = 1 };
        Writer.BeginTile(use.Width, use.Height);
        if (use.Content != Affine.Identity)
        {
            Writer.Concatenate(use.Content);
        }

        RenderChildren(use.Children, style);
        tile = Writer.EndTile();
        active.Remove(use.Server);
        tiles.Add(key, tile);
        return tile;
    }

    private static SvgColor Grey(double level)
    {
        byte value = (byte)Math.Round(Math.Clamp(level, 0, 1) * 255);
        return new SvgColor(value, value, value, 1);
    }

    /// <summary>The exact bounding box of a path in user space, curves included; empty for a path without points.</summary>
    private static (double Left, double Top, double Right, double Bottom) Bounds(List<SvgSegment> path)
    {
        double left = double.PositiveInfinity, top = double.PositiveInfinity, right = double.NegativeInfinity, bottom = double.NegativeInfinity;
        double x = 0, y = 0, startX = 0, startY = 0;
        foreach (SvgSegment segment in path)
        {
            switch (segment.Kind)
            {
                case SvgSegmentKind.Close:
                    (x, y) = (startX, startY);
                    continue;
                case SvgSegmentKind.CubicTo:
                    Extend(Extremes(x, segment.X1, segment.X2, segment.X), ref left, ref right);
                    Extend(Extremes(y, segment.Y1, segment.Y2, segment.Y), ref top, ref bottom);
                    break;
                case SvgSegmentKind.MoveTo:
                    (startX, startY) = (segment.X, segment.Y);
                    break;
                default:
                    break;
            }

            (x, y) = (segment.X, segment.Y);
            Extend((x, x), ref left, ref right);
            Extend((y, y), ref top, ref bottom);
        }

        return left <= right ? (left, top, right, bottom) : (0, 0, 0, 0);
    }

    private static void Extend((double Low, double High) range, ref double low, ref double high)
    {
        low = Math.Min(low, range.Low);
        high = Math.Max(high, range.High);
    }

    /// <summary>The range one coordinate of a cubic Bézier covers, from its ends and the points where its derivative is zero.</summary>
    private static (double Low, double High) Extremes(double p0, double p1, double p2, double p3)
    {
        double low = Math.Min(p0, p3), high = Math.Max(p0, p3);
        double a = -p0 + (3 * p1) - (3 * p2) + p3, b = 2 * (p0 - (2 * p1) + p2), c = p1 - p0;
        double discriminant = (b * b) - (4 * a * c);
        Span<double> roots = [double.NaN, double.NaN];
        if (Math.Abs(a) < 1e-12)
        {
            roots[0] = b == 0 ? double.NaN : -c / b;
        }
        else if (discriminant >= 0)
        {
            double root = Math.Sqrt(discriminant);
            roots[0] = (-b + root) / (2 * a);
            roots[1] = (-b - root) / (2 * a);
        }

        foreach (double t in roots)
        {
            if (t is > 0 and < 1)
            {
                double u = 1 - t;
                double value = (u * u * u * p0) + (3 * u * u * t * p1) + (3 * u * t * t * p2) + (t * t * t * p3);
                low = Math.Min(low, value);
                high = Math.Max(high, value);
            }
        }

        return (low, high);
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

    /// <summary>
    /// Paints a shape's path, or, with <paramref name="text"/>, glyphs whose bounding box is
    /// <paramref name="path"/> (gradients and patterns in bounding box units fit it).
    /// </summary>
    private void Shape(List<SvgSegment> path, SvgStyle style, bool fillable, SvgTextShow? text = null)
    {
        if (!style.Visible)
        {
            return;
        }

        (double Left, double Top, double Right, double Bottom)? bounds = null;
        SvgBrush? fill = fillable ? Paint(style.Fill, style, path, false, ref bounds) : null;
        double fillAlpha = (fill?.Alpha ?? 0) * style.FillOpacity * style.Opacity;
        SvgBrush? stroke = style.StrokeWidth > 0 ? Paint(style.Stroke, style, path, true, ref bounds) : null;
        double strokeAlpha = (stroke?.Alpha ?? 0) * style.StrokeOpacity * style.Opacity;
        fill = fillAlpha > 0 ? fill : null;
        stroke = strokeAlpha > 0 ? stroke : null;
        if (fill is null && stroke is null)
        {
            return;
        }

        if (++shapes > MaxShapes)
        {
            throw new InvalidDataException($"SVG draws more than {MaxShapes} shapes.");
        }

        if (fill?.Opacities is null && stroke?.Opacities is null)
        {
            SvgInk? fillInk = fill is null ? null : Ink(fill);
            SvgInk? strokeInk = stroke is null ? null : Ink(stroke);
            if (fillInk is not null || strokeInk is not null)
            {
                Emit(path, text, fillInk, fillAlpha, style.FillEvenOdd, strokeInk is SvgInk ink ? Outline(ink, style) : null, strokeAlpha);
            }

            return;
        }

        // A gradient whose stops vary in opacity draws through a soft mask: fill and stroke apart.
        if (fill is not null)
        {
            Masked(path, text, fill, fillAlpha, style, stroking: false);
        }

        if (stroke is not null)
        {
            Masked(path, text, stroke, strokeAlpha, style, stroking: true);
        }
    }

    /// <summary>Writes a path, or the glyphs of <paramref name="text"/>, with a fill and/or a stroke.</summary>
    private void Emit(List<SvgSegment> path, SvgTextShow? text, SvgInk? fill, double fillAlpha, bool evenOdd, SvgStroke? stroke, double strokeAlpha)
    {
        if (text is null)
        {
            Writer.Draw(path, fill, fillAlpha, evenOdd, stroke, strokeAlpha);
        }
        else
        {
            Writer.DrawText(text, fill, fillAlpha, stroke, strokeAlpha);
        }
    }

    /// <summary>
    /// Fills or strokes a path with a brush whose opacities vary: they paint a luminosity soft mask
    /// (white where opaque), and the colours paint a group drawn through it.
    /// </summary>
    private void Masked(List<SvgSegment> path, SvgTextShow? text, SvgBrush brush, double alpha, SvgStyle style, bool stroking)
    {
        if (brush.Opacities is not SvgShading opacities)
        {
            Fill(path, text, brush, alpha, style, stroking);
            return;
        }

        // Under a singular transformation nothing would show.
        if (!Writer.BeginGroup())
        {
            return;
        }

        Fill(path, text, brush with { Shading = opacities, Opacities = null }, 1, style, stroking);
        string mask = Writer.EndMask();
        _ = Writer.BeginGroup();
        Fill(path, text, brush with { Opacities = null }, 1, style, stroking);
        Writer.EndGroup(alpha, mask);
    }

    /// <summary>Fills, or strokes, a path with one brush.</summary>
    private void Fill(List<SvgSegment> path, SvgTextShow? text, SvgBrush brush, double alpha, SvgStyle style, bool stroking)
    {
        if (Ink(brush) is not SvgInk ink)
        {
            return;
        }

        if (stroking)
        {
            Emit(path, text, null, 0, evenOdd: false, Outline(ink, style), alpha);
        }
        else
        {
            Emit(path, text, ink, alpha, style.FillEvenOdd, null, 0);
        }
    }

    /// <summary>
    /// Selects what a brush paints with: its colour, or a pattern written for it in the current
    /// form; null when the pattern would show nothing (a singular transformation, a tile too small).
    /// </summary>
    private SvgInk? Ink(SvgBrush brush)
    {
        if (brush.Shading is SvgShading shading)
        {
            return Writer.Shading(shading) is string name ? new SvgInk(default, name) : null;
        }

        if (brush.Tile is SvgTileUse tile)
        {
            return Writer.TilePattern(Tile(tile), tile.Space) is string name ? new SvgInk(default, name) : null;
        }

        return new SvgInk(brush.Color);
    }

    private static SvgStroke Outline(SvgInk ink, SvgStyle style) =>
        new(ink, SvgNumbers.Check(style.StrokeWidth, "stroke-width"), style.LineCap, style.LineJoin, style.MiterLimit, style.DashArray, style.DashOffset);

    // Gradients read so far, by element and current colour (a stop may be currentColor).
    private readonly Dictionary<(SvgNode Server, SvgColor Color), SvgGradient> gradients = [];

    /// <summary>
    /// A fill or stroke resolved for one shape: a colour, a gradient (<see cref="Shading"/>) or a
    /// pattern tile (<see cref="Tile"/>), with the opacity it carries. A gradient whose stops vary in
    /// opacity carries them as <see cref="Opacities"/>.
    /// </summary>
    private sealed record SvgBrush(SvgColor Color, double Alpha, SvgShading? Shading = null, SvgShading? Opacities = null, SvgTileUse? Tile = null);

    /// <summary>
    /// A pattern as one shape uses it: the pattern, the element whose children draw the tile, the
    /// tile's size in user units, the transformation fitting the content into the tile, and the one
    /// placing the tile in user space.
    /// </summary>
    private sealed record SvgTileUse(SvgNode Server, SvgNode Children, double Width, double Height, Affine Content, Affine Space);

    // Patterns read so far, and their tiles drawn so far, by pattern, size and content fit.
    private readonly Dictionary<SvgNode, SvgPatternTile> patterns = [];
    private readonly Dictionary<(SvgNode Server, double Width, double Height, Affine Content), SvgTile> tiles = [];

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
