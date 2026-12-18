using MoretusPDF.Rendering;

namespace MoretusPDF.Svg;

/// <summary>One colour stop of a gradient: its offset (0 to 1), its opaque colour and the opacity it carries (stop-opacity times the colour's own alpha).</summary>
internal readonly record struct SvgGradientStop(double Offset, SvgColor Color, double Opacity);

/// <summary>
/// A linear or radial gradient, read through its href chain. <see cref="Coords"/> are x1 y1 x2 y2
/// (linear) or fx fy fr cx cy r (radial), in gradient space: <see cref="Transform"/> (the
/// gradientTransform) maps them to the bounding box units when <see cref="BoundingBox"/> is true,
/// to user space otherwise.
/// </summary>
internal sealed record SvgGradient(bool Radial, bool BoundingBox, Affine Transform, double[] Coords, IReadOnlyList<SvgGradientStop> Stops);

/// <summary>
/// A pattern, read through its href chain: the element whose children draw a tile, the tile's
/// rectangle (in bounding box units when <see cref="BoundingBox"/> is true, user units otherwise),
/// the patternTransform, and how the content is fitted into the tile (a viewBox, else bounding box
/// units when <see cref="ContentBoundingBox"/> is true, else user units).
/// </summary>
internal sealed record SvgPatternTile(
    SvgNode Content,
    bool BoundingBox,
    bool ContentBoundingBox,
    double X,
    double Y,
    double Width,
    double Height,
    Affine Transform,
    (double X, double Y, double Width, double Height)? ViewBox,
    string? PreserveAspectRatio);

/// <summary>Reads linearGradient, radialGradient and pattern elements (the paint servers fill and stroke may reference).</summary>
internal static class SvgPaintServers
{
    /// <summary>Most elements an href chain of paint servers may join.</summary>
    public const int MaxChain = 64;

    /// <summary>True for an element fill or stroke may paint with.</summary>
    public static bool IsServer(SvgNode node) => node.IsSvg && node.Name is "linearGradient" or "radialGradient" or "pattern";

    /// <summary>A gradient's geometry and stops. A currentColor stop takes <paramref name="currentColor"/>; user-space percentages are of the viewport.</summary>
    public static SvgGradient Gradient(SvgNode server, IReadOnlyDictionary<string, SvgNode> ids, SvgColor currentColor, double viewportWidth, double viewportHeight)
    {
        List<SvgNode> chain = Chain(server, ids);
        if (Attribute(chain, "spreadMethod")?.Trim() is string spread && spread != "pad")
        {
            throw new NotSupportedException($"SVG spreadMethod=\"{spread}\" is not supported; only pad is.");
        }

        bool box = Attribute(chain, "gradientUnits")?.Trim() != "userSpaceOnUse";
        Affine transform = Attribute(chain, "gradientTransform") is string text ? SvgParser.ParseTransform(text) : Affine.Identity;
        double diagonal = Math.Sqrt(((viewportWidth * viewportWidth) + (viewportHeight * viewportHeight)) / 2);
        double[] coords;
        if (server.Name == "radialGradient")
        {
            double cx = Length(chain, "cx", "50%", box ? 1 : viewportWidth);
            double cy = Length(chain, "cy", "50%", box ? 1 : viewportHeight);
            double r = Length(chain, "r", "50%", box ? 1 : diagonal);
            double fr = Length(chain, "fr", "0", box ? 1 : diagonal);
            if (r < 0 || fr < 0)
            {
                throw new InvalidDataException(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"SVG gradient radius {(r < 0 ? r : fr)} is negative."));
            }

            double fx = Attribute(chain, "fx") is null ? cx : Length(chain, "fx", "0", box ? 1 : viewportWidth);
            double fy = Attribute(chain, "fy") is null ? cy : Length(chain, "fy", "0", box ? 1 : viewportHeight);
            coords = [fx, fy, fr, cx, cy, r];
        }
        else
        {
            coords =
            [
                Length(chain, "x1", "0", box ? 1 : viewportWidth),
                Length(chain, "y1", "0", box ? 1 : viewportHeight),
                Length(chain, "x2", "100%", box ? 1 : viewportWidth),
                Length(chain, "y2", "0", box ? 1 : viewportHeight),
            ];
        }

        // The stops of the first gradient in the chain that has any.
        List<SvgGradientStop> stops = [];
        foreach (SvgNode node in chain)
        {
            foreach (SvgNode child in node.Children)
            {
                if (child.IsSvg && child.Name == "stop")
                {
                    try
                    {
                        stops.Add(Stop(child, currentColor, stops));
                    }
                    catch (InvalidDataException error) when (!SvgNode.Blames(error))
                    {
                        throw child.Blame(error);
                    }
                }
            }

            if (stops.Count > 0)
            {
                break;
            }
        }

        return new SvgGradient(server.Name == "radialGradient", box, transform, coords, stops);
    }

    /// <summary>A pattern's tile and content. User-space percentages are of the viewport.</summary>
    public static SvgPatternTile Pattern(SvgNode server, IReadOnlyDictionary<string, SvgNode> ids, double viewportWidth, double viewportHeight)
    {
        List<SvgNode> chain = Chain(server, ids);
        bool box = Attribute(chain, "patternUnits")?.Trim() != "userSpaceOnUse";
        bool contentBox = Attribute(chain, "patternContentUnits")?.Trim() == "objectBoundingBox";
        double x = Length(chain, "x", "0", box ? 1 : viewportWidth);
        double y = Length(chain, "y", "0", box ? 1 : viewportHeight);
        double width = Length(chain, "width", "0", box ? 1 : viewportWidth);
        double height = Length(chain, "height", "0", box ? 1 : viewportHeight);
        if (width < 0 || height < 0)
        {
            throw new InvalidDataException(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"SVG pattern {(width < 0 ? "width" : "height")} {(width < 0 ? width : height)} is negative."));
        }

        Affine transform = Attribute(chain, "patternTransform") is string text ? SvgParser.ParseTransform(text) : Affine.Identity;
        (double, double, double, double)? viewBox = Attribute(chain, "viewBox") is string box4 ? SvgParser.ViewBox(box4) : null;

        // The content of the first pattern in the chain that has any.
        SvgNode content = chain.FirstOrDefault(node => node.Children.Any(child => child.IsSvg && child.Name is not ("title" or "desc" or "metadata" or "style"))) ?? server;
        return new SvgPatternTile(content, box, contentBox, x, y, width, height, transform, viewBox, Attribute(chain, "preserveAspectRatio"));
    }

    /// <summary>The server, then the servers of the same family its href chain names (gradients reference gradients, patterns patterns).</summary>
    private static List<SvgNode> Chain(SvgNode server, IReadOnlyDictionary<string, SvgNode> ids)
    {
        bool pattern = server.Name == "pattern";
        List<SvgNode> chain = [server];
        SvgNode current = server;
        while ((current.Attribute("href") ?? current.Attribute("xlink:href"))?.Trim() is ['#', .. string id]
            && ids.TryGetValue(id, out SvgNode? next)
            && next.IsSvg
            && (pattern ? next.Name == "pattern" : next.Name is "linearGradient" or "radialGradient"))
        {
            if (chain.Contains(next))
            {
                throw new InvalidDataException($"SVG <{server.Name}> href chain loops back to #{id}.");
            }

            if (chain.Count == MaxChain)
            {
                throw new InvalidDataException($"SVG <{server.Name}> href chain is longer than {MaxChain} elements.");
            }

            chain.Add(next);
            current = next;
        }

        return chain;
    }

    /// <summary>The first value the chain gives an attribute.</summary>
    private static string? Attribute(List<SvgNode> chain, string name)
    {
        foreach (SvgNode node in chain)
        {
            if (node.Attribute(name) is string value)
            {
                return value;
            }
        }

        return null;
    }

    private static double Length(List<SvgNode> chain, string name, string fallback, double percentBase) =>
        SvgPaint.ParseLength(Attribute(chain, name) ?? fallback, percentBase);

    /// <summary>A stop: its offset never goes below the one before it.</summary>
    private static SvgGradientStop Stop(SvgNode stop, SvgColor currentColor, List<SvgGradientStop> previous)
    {
        double offset = 0;
        SvgColor color = SvgColor.Black;
        double opacity = 1;
        foreach ((string name, string raw) in SvgRenderer.Declarations(stop))
        {
            string value = raw.Trim();
            switch (name)
            {
                case "offset":
                    offset = SvgPaint.ParseOpacity(value);
                    break;
                case "stop-color" when value != "inherit":
                    color = value is "currentColor" or "currentcolor" ? currentColor : SvgPaint.ParseColor(value);
                    break;
                case "stop-opacity" when value != "inherit":
                    opacity = SvgPaint.ParseOpacity(value);
                    break;
                default:
                    break;
            }
        }

        if (previous.Count > 0)
        {
            offset = Math.Max(offset, previous[^1].Offset);
        }

        return new SvgGradientStop(offset, color with { Alpha = 1 }, opacity * color.Alpha);
    }
}

/// <summary>What a fill or stroke paints with: a solid colour, or the pattern (a gradient or a tile) named <see cref="Pattern"/>.</summary>
internal readonly record struct SvgInk(SvgColor Color, string? Pattern = null);

/// <summary>
/// A gradient ready to write as a shading: axial (<see cref="Coords"/> x0 y0 x1 y1) or radial
/// (x0 y0 r0 x1 y1 r1), in a space <see cref="Space"/> maps to user space, with its colour stops in
/// offset order (their opacity is drawn apart).
/// </summary>
internal sealed record SvgShading(bool Radial, double[] Coords, Affine Space, IReadOnlyList<(double Offset, SvgColor Color)> Stops);

/// <summary>
/// A pattern resource of an SVG drawing: a shading pattern (no <see cref="Content"/>), or a tiling
/// pattern whose content paints the groups named in <see cref="Forms"/>. <see cref="Dictionary"/>
/// holds its dictionary entries, resources aside.
/// </summary>
internal sealed record SvgPattern(string Name, string Dictionary, byte[]? Content, IReadOnlyList<string> Forms);

/// <summary>A pattern tile drawn once: its size, its content, and the groups that content paints.</summary>
internal sealed record SvgTile(double Width, double Height, byte[] Content, List<string> Forms);
