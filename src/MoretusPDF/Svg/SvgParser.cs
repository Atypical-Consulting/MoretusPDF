using System.Xml;
using MoretusPDF.Rendering;

namespace MoretusPDF.Svg;

/// <summary>
/// Reads an SVG document into an <see cref="SvgDrawing"/>. The XML reader is hardened (no DTD, no
/// resolver, bounded size and depth), so hostile input fails with <see cref="InvalidDataException"/>.
/// </summary>
internal static class SvgParser
{
    public const string Namespace = "http://www.w3.org/2000/svg";
    public const string XLinkNamespace = "http://www.w3.org/1999/xlink";
    public const int MaxDepth = 256;
    public const long MaxCharacters = 16L * 1024 * 1024;

    public static SvgDrawing Parse(string svg)
    {
        ArgumentNullException.ThrowIfNull(svg);
        SvgNode root = Load(svg);
        if (root.Name != "svg" || !root.IsSvg)
        {
            throw new InvalidDataException($"SVG root element is <{root.Name}>, not <svg>.");
        }

        (double x, double y, double width, double height)? viewBox = root.Attribute("viewBox") is string box ? ViewBox(box) : null;
        double? width = Size(root, "width", viewBox?.width);
        double? height = Size(root, "height", viewBox?.height);
        if (viewBox is null)
        {
            viewBox = width is double w && height is double h
                ? (0, 0, w, h)
                : throw new InvalidDataException("SVG has no size: give the root <svg> a viewBox, or a width and a height.");
        }

        (double vx, double vy, double vw, double vh) = viewBox.Value;
        width ??= height is double knownHeight ? knownHeight * vw / vh : vw;
        height ??= width.Value * vh / vw;

        float formWidth = (float)(width.Value * SvgPaint.PointsPerPixel);
        float formHeight = (float)(height.Value * SvgPaint.PointsPerPixel);
        SvgRenderer renderer = new(vw, vh);
        renderer.Writer.Concatenate(ViewBoxTransform(root.Attribute("preserveAspectRatio"), (vx, vy, vw, vh), formWidth, formHeight));
        renderer.RenderChildren(root, SvgStyle.Initial);
        return renderer.Writer.ToDrawing(formWidth, formHeight);
    }

    /// <summary>
    /// Maps the viewBox (y down) onto a width x height box (y up), following preserveAspectRatio:
    /// none stretches; otherwise the scale is uniform (meet fits inside, slice covers) and aligned.
    /// </summary>
    public static Affine ViewBoxTransform(string? preserveAspectRatio, (double X, double Y, double Width, double Height) viewBox, double width, double height)
    {
        string[] words = (preserveAspectRatio ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string align = words.Length > 0 ? words[0] : "xMidYMid";
        bool slice = words.Length > 1 && words[1] == "slice";
        double scaleX = width / viewBox.Width;
        double scaleY = height / viewBox.Height;
        double offsetX = 0;
        double offsetY = 0;
        if (align != "none")
        {
            if (align is not ['x', _, _, _, 'Y', _, _, _])
            {
                throw new InvalidDataException($"SVG preserveAspectRatio '{preserveAspectRatio}' is not valid.");
            }

            double scale = slice ? Math.Max(scaleX, scaleY) : Math.Min(scaleX, scaleY);
            scaleX = scale;
            scaleY = scale;
            offsetX = Align(align[1..4], width - (viewBox.Width * scale));
            offsetY = Align(align[5..8], height - (viewBox.Height * scale));
        }

        return new Affine(scaleX, 0, 0, -scaleY, offsetX - (scaleX * viewBox.X), height - offsetY + (scaleY * viewBox.Y));

        static double Align(string position, double free) => position switch
        {
            "Min" => 0,
            "Mid" => free / 2,
            "Max" => free,
            _ => throw new InvalidDataException($"SVG preserveAspectRatio alignment '{position}' is not valid."),
        };
    }

    private static (double, double, double, double) ViewBox(string text)
    {
        double[] values = SvgNumbers.ParseList(text, "viewBox");
        return values.Length == 4 && values[2] > 0 && values[3] > 0
            ? (values[0], values[1], values[2], values[3])
            : throw new InvalidDataException($"SVG viewBox '{text}' must be four numbers with a positive width and height.");
    }

    private static double? Size(SvgNode root, string name, double? viewBoxSize)
    {
        if (root.Attribute(name) is not string text || (text.Trim() is [.., '%'] && viewBoxSize is null))
        {
            return null;
        }

        double size = SvgPaint.ParseLength(text, viewBoxSize ?? 0);
        return size > 0 ? size : throw new InvalidDataException($"SVG {name} '{text}' must be positive.");
    }

    private static SvgNode Load(string svg)
    {
        XmlReaderSettings settings = new()
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxCharacters,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
        };

        try
        {
            using StringReader text = new(svg);
            using XmlReader reader = XmlReader.Create(text, settings);
            Stack<SvgNode> open = new();
            SvgNode? root = null;
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.EndElement)
                {
                    open.Pop();
                }
                else if (reader.NodeType == XmlNodeType.Element)
                {
                    if (open.Count >= MaxDepth)
                    {
                        throw new InvalidDataException($"SVG elements are nested deeper than {MaxDepth} levels.");
                    }

                    SvgNode node = Read(reader);
                    if (open.TryPeek(out SvgNode? parent))
                    {
                        parent.Children.Add(node);
                    }
                    else
                    {
                        root = node;
                    }

                    if (!reader.IsEmptyElement)
                    {
                        open.Push(node);
                    }
                }
            }

            return root ?? throw new InvalidDataException("SVG document has no root element.");
        }
        catch (XmlException error)
        {
            throw new InvalidDataException($"SVG is not well-formed XML: {error.Message}", error);
        }
    }

    private static SvgNode Read(XmlReader reader)
    {
        bool isSvg = reader.NamespaceURI is "" or Namespace;
        SvgNode node = new(reader.LocalName, isSvg);
        if (reader.MoveToFirstAttribute())
        {
            do
            {
                if (reader.NamespaceURI.Length == 0)
                {
                    node.Attributes[reader.LocalName] = reader.Value;
                }
                else if (reader.NamespaceURI == XLinkNamespace && reader.LocalName == "href")
                {
                    node.Attributes["xlink:href"] = reader.Value;
                }
            }
            while (reader.MoveToNextAttribute());

            reader.MoveToElement();
        }

        return node;
    }
}

/// <summary>An element of the SVG document: its local name, its plain attributes and its child elements.</summary>
internal sealed class SvgNode(string name, bool isSvg)
{
    public string Name { get; } = name;

    /// <summary>True when the element is in the SVG namespace (or in none); editor namespaces are false.</summary>
    public bool IsSvg { get; } = isSvg;

    public Dictionary<string, string> Attributes { get; } = new(StringComparer.Ordinal);

    public List<SvgNode> Children { get; } = [];

    public string? Attribute(string attribute) => Attributes.GetValueOrDefault(attribute);
}

/// <summary>The inherited presentation properties at a point of the tree.</summary>
internal sealed record SvgStyle(SvgPaintValue Fill)
{
    public static SvgStyle Initial { get; } = new(new SvgPaintValue(SvgPaintKind.Color, SvgColor.Black));
}

/// <summary>Walks the element tree and writes what it draws.</summary>
internal sealed class SvgRenderer(double viewportWidth, double viewportHeight)
{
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
        if (!node.IsSvg)
        {
            return;
        }

        SvgStyle style = node.Attribute("fill") is string fill ? inherited with { Fill = SvgPaint.ParsePaint(fill) } : inherited;
        switch (node.Name)
        {
            case "g":
                RenderChildren(node, style);
                break;
            case "path" or "rect" or "circle" or "ellipse" or "line" or "polyline" or "polygon":
                if (Geometry(node) is { Count: > 0 } path)
                {
                    Shape(path, style);
                }

                break;
            default:
                break;
        }
    }

    /// <summary>The outline of a basic shape or path in user space; null or empty when it draws nothing.</summary>
    private List<SvgSegment>? Geometry(SvgNode node)
    {
        double diagonal = Math.Sqrt(((viewportWidth * viewportWidth) + (viewportHeight * viewportHeight)) / 2);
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

    private void Shape(List<SvgSegment> path, SvgStyle style)
    {
        if (style.Fill.Kind != SvgPaintKind.Color)
        {
            return;
        }

        Writer.Path(path);
        Writer.Fill(style.Fill.Color, style.Fill.Color.Alpha, evenOdd: false);
    }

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
