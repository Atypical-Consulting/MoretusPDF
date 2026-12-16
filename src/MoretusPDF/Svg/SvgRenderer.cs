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

    public SvgContentWriter Writer { get; } = new();

    public void RenderChildren(SvgNode parent, SvgStyle style)
    {
        foreach (SvgNode child in parent.Children)
        {
            Render(child, style);
        }
    }

    private void Render(SvgNode node, SvgStyle inherited)
    {
        if (!node.IsSvg || node.Name is "title" or "desc" or "metadata" or "defs")
        {
            return;
        }

        SvgStyle style = Compute(node, inherited, out bool displayed);
        if (!displayed)
        {
            return;
        }

        Affine? transform = node.Attribute("transform") is string text ? SvgParser.ParseTransform(text) : null;
        if (transform is Affine matrix)
        {
            Writer.Save();
            Writer.Concatenate(matrix);
        }

        switch (node.Name)
        {
            case "g" or "a":
                RenderChildren(node, style);
                break;
            case "path" or "rect" or "circle" or "ellipse" or "line" or "polyline" or "polygon":
                if (Geometry(node) is { Count: > 0 } path)
                {
                    Shape(path, style, fillable: node.Name != "line");
                }

                break;
            default:
                break;
        }

        if (transform is not null)
        {
            Writer.Restore();
        }
    }

    /// <summary>
    /// Applies the element's presentation attributes, then its inline style declarations (which win),
    /// over the inherited style. Opacity is not inherited in SVG: here a group's opacity is multiplied
    /// into every shape it contains.
    /// </summary>
    private SvgStyle Compute(SvgNode node, SvgStyle parent, out bool displayed)
    {
        SvgStyle style = parent;
        double opacity = 1;
        displayed = true;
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
                default:
                    break;
            }
        }

        return opacity < 1 ? style with { Opacity = style.Opacity * opacity } : style;
    }

    /// <summary>The element's presentation attributes, then its style attribute's declarations, in order.</summary>
    private static IEnumerable<(string Name, string Value)> Declarations(SvgNode node)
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
}
