using System.Xml;
using MoretusPDF.Rendering;

namespace MoretusPDF.Svg;

/// <summary>
/// Reads an SVG document into an <see cref="SvgDrawing"/>. The XML reader is hardened (DTD skipped, no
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
        Dictionary<string, SvgNode> ids = new(StringComparer.Ordinal);
        SvgNode root = Load(svg, ids);
        if (root.Name != "svg" || !root.IsSvg)
        {
            throw new InvalidDataException($"SVG root element is <{root.Name}>, not <svg>.");
        }

        SvgStyleSheet.Apply(root);
        try
        {
            return Draw(root, ids);
        }
        catch (InvalidDataException error) when (!SvgNode.Blames(error))
        {
            throw root.Blame(error);
        }
    }

    /// <summary>Sizes the drawing from the root svg element and draws its content.</summary>
    private static SvgDrawing Draw(SvgNode root, Dictionary<string, SvgNode> ids)
    {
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
        SvgRenderer renderer = new(ids, vw, vh);
        renderer.Writer.Concatenate(ViewBoxTransform(root.Attribute("preserveAspectRatio"), (vx, vy, vw, vh), formWidth, formHeight));
        renderer.RenderRoot(root);
        return renderer.Writer.ToDrawing(formWidth, formHeight);
    }

    /// <summary>
    /// Maps the viewBox onto a width x height box, following preserveAspectRatio: none stretches;
    /// otherwise the scale is uniform (meet fits inside, slice covers) and aligned. With
    /// <paramref name="flipY"/> the box's y axis points up, as in PDF space.
    /// </summary>
    public static Affine ViewBoxTransform(string? preserveAspectRatio, (double X, double Y, double Width, double Height) viewBox, double width, double height, bool flipY = true)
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

        return flipY
            ? new Affine(scaleX, 0, 0, -scaleY, offsetX - (scaleX * viewBox.X), height - offsetY + (scaleY * viewBox.Y))
            : new Affine(scaleX, 0, 0, scaleY, offsetX - (scaleX * viewBox.X), offsetY - (scaleY * viewBox.Y));

        static double Align(string position, double free) => position switch
        {
            "Min" => 0,
            "Mid" => free / 2,
            "Max" => free,
            _ => throw new InvalidDataException($"SVG preserveAspectRatio alignment '{position}' is not valid."),
        };
    }

    /// <summary>
    /// Parses a transform list (matrix, translate, scale, rotate, skewX, skewY). The functions apply
    /// right to left: "translate(10) scale(2)" scales first.
    /// </summary>
    public static Affine ParseTransform(string text)
    {
        Affine result = Affine.Identity;
        ReadOnlySpan<char> span = text;
        int position = 0;
        SvgNumbers.SkipSeparators(span, ref position);
        while (position < span.Length)
        {
            int start = position;
            while (position < span.Length && char.IsAsciiLetter(span[position]))
            {
                position++;
            }

            string function = text[start..position];
            SvgNumbers.SkipSeparators(span, ref position);
            if (position >= span.Length || span[position] != '(')
            {
                throw InvalidTransform(text);
            }

            position++;
            List<double> arguments = [];
            SvgNumbers.SkipSeparators(span, ref position);
            while (position < span.Length && span[position] != ')')
            {
                if (!SvgNumbers.TryRead(span, ref position, out double value))
                {
                    throw InvalidTransform(text);
                }

                arguments.Add(value);
                SvgNumbers.SkipSeparators(span, ref position);
            }

            if (position >= span.Length)
            {
                throw InvalidTransform(text);
            }

            position++;
            result = Function(function, arguments, text).Then(result);
            SvgNumbers.SkipSeparators(span, ref position);
        }

        return result;
    }

    private static Affine Function(string function, List<double> a, string text)
    {
        switch (function, a.Count)
        {
            case ("matrix", 6):
                return new Affine(a[0], a[1], a[2], a[3], a[4], a[5]);
            case ("translate", 1 or 2):
                return new Affine(1, 0, 0, 1, a[0], a.Count == 2 ? a[1] : 0);
            case ("scale", 1 or 2):
                return new Affine(a[0], 0, 0, a.Count == 2 ? a[1] : a[0], 0, 0);
            case ("rotate", 1 or 3):
            {
                double angle = a[0] * Math.PI / 180;
                double cos = Math.Cos(angle);
                double sin = Math.Sin(angle);
                (double cx, double cy) = a.Count == 3 ? (a[1], a[2]) : (0, 0);

                // translate(cx, cy) rotate(angle) translate(-cx, -cy)
                return new Affine(cos, sin, -sin, cos, cx - (cos * cx) + (sin * cy), cy - (sin * cx) - (cos * cy));
            }

            case ("skewX", 1):
                return new Affine(1, 0, Math.Tan(a[0] * Math.PI / 180), 1, 0, 0);
            case ("skewY", 1):
                return new Affine(1, Math.Tan(a[0] * Math.PI / 180), 0, 1, 0, 0);
            default:
                throw InvalidTransform(text);
        }
    }

    private static InvalidDataException InvalidTransform(string text) => new($"SVG transform '{text}' is not valid.");

    /// <summary>Four viewBox numbers (x, y, width, height), the width and height positive.</summary>
    internal static (double, double, double, double) ViewBox(string text)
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

    internal static SvgNode Load(string svg, Dictionary<string, SvgNode> ids)
    {
        // A DOCTYPE (editors write the SVG 1.1 one) is skipped, never processed: its entities stay
        // undeclared, so a reference to one is an XML error, and nothing is ever fetched. Whitespace
        // is read, because it separates the words of a text element; elsewhere it is dropped below.
        XmlReaderSettings settings = new()
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            MaxCharactersInDocument = MaxCharacters,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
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
                        throw new InvalidDataException($"SVG elements are nested deeper than {MaxDepth} levels (at <{reader.LocalName}>).");
                    }

                    SvgNode node = Read(reader);
                    if (node.Attribute("id") is string id)
                    {
                        ids.TryAdd(id, node);
                    }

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
                else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace
                    && open.TryPeek(out SvgNode? holder) && holder.IsSvg && holder.Name is "text" or "tspan" or "a" or "textPath" or "style")
                {
                    // Character data counts only where it is drawn (text) or read (a style sheet).
                    holder.Children.Add(new SvgNode(SvgNode.TextName, isSvg: false) { Text = reader.Value });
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
                else if (reader.NamespaceURI == XmlNamespace && reader.LocalName == "space")
                {
                    node.Attributes["xml:space"] = reader.Value;
                }
            }
            while (reader.MoveToNextAttribute());

            reader.MoveToElement();
        }

        // Scripts and animation change what is drawn wherever they appear.
        if (isSvg && node.Name is "script" or "animate" or "animateMotion" or "animateTransform" or "animateColor" or "set")
        {
            throw new NotSupportedException($"SVG <{node.Name}> is not supported.");
        }

        return node;
    }

    /// <summary>The namespace of the xml: attributes (xml:space).</summary>
    public const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";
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

    // Marks an error that already names its element, so that the enclosing elements leave it be.
    private const string ElementKey = "MoretusPDF.Svg.Element";

    /// <summary>True when the error already names the element it was raised for.</summary>
    public static bool Blames(InvalidDataException error) => error.Data.Contains(ElementKey);

    /// <summary>The error, with this element named at the end of its message as (in &lt;name id="…"&gt;).</summary>
    public InvalidDataException Blame(InvalidDataException error)
    {
        string element = Attribute("id") is string id ? $"<{Name} id=\"{id}\">" : $"<{Name}>";
        InvalidDataException named = new($"{error.Message} (in {element})", error);
        named.Data[ElementKey] = element;
        return named;
    }

    /// <summary>The name of a node holding character data: it is in no namespace, so nothing draws it as an element.</summary>
    public const string TextName = "#text";

    /// <summary>The character data of a text node (<see cref="TextName"/>); null for an element.</summary>
    public string? Text { get; init; }

    /// <summary>The declarations the document's style sheets give this element, in cascade order; null when none matches it.</summary>
    public List<SvgDeclaration>? Sheet { get; set; }
}
