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
internal sealed record SvgGradient(bool Radial, bool BoundingBox, Affine Transform, double[] Coords, IReadOnlyList<SvgGradientStop> Stops, SvgSpreadMethod Spread = SvgSpreadMethod.Pad);

/// <summary>How a gradient paints past its ends: pad holds the end colours, reflect mirrors the stops back and forth, repeat starts them over.</summary>
internal enum SvgSpreadMethod
{
    Pad,
    Reflect,
    Repeat,
}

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
        string? spreadMethod = Attribute(chain, "spreadMethod")?.Trim();
        SvgSpreadMethod spread = spreadMethod switch
        {
            null or "pad" => SvgSpreadMethod.Pad,
            "reflect" => SvgSpreadMethod.Reflect,
            "repeat" => SvgSpreadMethod.Repeat,
            _ => throw new NotSupportedException($"SVG spreadMethod=\"{spreadMethod}\" is not supported; only pad, reflect and repeat are."),
        };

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

        return new SvgGradient(server.Name == "radialGradient", box, transform, coords, stops, spread);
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

    /// <summary>
    /// A reflected or repeated gradient as a shading can draw it. A PDF shading only pads, so the stops
    /// are laid out period after period over the range of the gradient's parameter t (0 at the start
    /// point or focal circle, 1 at the end point or end circle) that the painted area reaches, and the
    /// geometry is stretched to that range. Null when the gradient pads, when its space is singular
    /// (nothing shows) or when its two circles coincide; the gradient is then drawn as written.
    /// </summary>
    /// <param name="gradient">A gradient with at least two stops and some length or radius.</param>
    /// <param name="space">The map from gradient space to user space.</param>
    /// <param name="area">The painted area in user space (the shape's bounds, widened by a stroke's reach).</param>
    /// <param name="maxStops">Most stops the laid-out periods may hold.</param>
    public static (double[] Coords, List<SvgGradientStop> Stops)? Spread(SvgGradient gradient, Affine space, (double Left, double Top, double Right, double Bottom) area, int maxStops)
    {
        if (gradient.Spread == SvgSpreadMethod.Pad || SvgContentWriter.Inverse(space) is not Affine inverse)
        {
            return null;
        }

        (double X, double Y)[] corners =
        [
            inverse.Apply(area.Left, area.Top),
            inverse.Apply(area.Right, area.Top),
            inverse.Apply(area.Left, area.Bottom),
            inverse.Apply(area.Right, area.Bottom),
        ];
        double[] c = gradient.Coords;
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        if (!gradient.Radial)
        {
            // t is the projection on the gradient vector, so its extremes over the area are at corners.
            double dx = c[2] - c[0], dy = c[3] - c[1], length = (dx * dx) + (dy * dy);
            foreach ((double x, double y) in corners)
            {
                double t = (((x - c[0]) * dx) + ((y - c[1]) * dy)) / length;
                (low, high) = (Math.Min(low, t), Math.Max(high, t));
            }

            (low, high) = (Math.Floor(low), Math.Ceiling(high));
            return Laid(gradient, low, high, maxStops) is List<SvgGradientStop> stops
                ? ([c[0] + (low * dx), c[1] + (low * dy), c[0] + (high * dx), c[1] + (high * dy)], stops)
                : null;
        }

        // The circle of t has its centre at f + t (c - f) and the radius fr + t (r - fr); a point takes the
        // largest t whose circle passes through it, among circles of radius 0 or more.
        double fx = c[0], fy = c[1], fr = c[2], dcx = c[3] - c[0], dcy = c[4] - c[1], dr = c[5] - c[2];
        double centres = Math.Sqrt((dcx * dcx) + (dcy * dcy));
        if (dr == 0 && centres == 0)
        {
            return null;
        }

        if (Math.Abs(dr) >= centres)
        {
            // Nested circles: each lies within the next (growing) or the one before (shrinking), so the
            // area lies within the circle of its extreme t, and that circle passes through a corner. A
            // corner no circle passes through (behind a focal point on the end circle) has no bound.
            (low, high) = dr > 0 ? (-fr / dr, double.NegativeInfinity) : (double.PositiveInfinity, fr / -dr);
            foreach ((double x, double y) in corners)
            {
                double t = Through(x - fx, y - fy, fr, dcx, dcy, dr);
                (low, high) = dr > 0 ? (low, Math.Max(high, t)) : (Math.Min(low, t), high);
            }

            // The other end is the first circle whose disc reaches the area, not the circle of radius 0.
            (low, high) = dr > 0 ? (Reach(low, high, corners, c), high) : (low, Reach(high, low, corners, c));
        }
        else
        {
            // A cone: from |q - t dc| = fr + t dr, the triangle inequality bounds t on both sides by the
            // area's farthest point from the focal point.
            double far = corners.Max(corner => Math.Sqrt(((corner.X - fx) * (corner.X - fx)) + ((corner.Y - fy) * (corner.Y - fy))));
            (low, high) = (-(far + fr) / (centres + dr), (far + fr) / (centres - dr));
        }

        // Whole periods, but never a circle of negative radius: the shading starts or ends there.
        (low, high) = (Math.Floor(low), Math.Ceiling(high));
        if (dr > 0)
        {
            low = Math.Max(low, -fr / dr);
        }
        else if (dr < 0)
        {
            high = Math.Min(high, fr / -dr);
        }

        return Laid(gradient, low, high, maxStops) is List<SvgGradientStop> laid
            ? ([fx + (low * dcx), fy + (low * dcy), Math.Max(0, fr + (low * dr)), fx + (high * dcx), fy + (high * dcy), Math.Max(0, fr + (high * dr))], laid)
            : null;
    }

    /// <summary>
    /// The largest t whose circle passes through the point q (relative to the focal point) with a radius of
    /// 0 or more, or NaN when none does: |q - t dc| = fr + t dr, a quadratic in t solved the stable way.
    /// </summary>
    private static double Through(double qx, double qy, double fr, double dcx, double dcy, double dr)
    {
        double a = (dcx * dcx) + (dcy * dcy) - (dr * dr);
        double b = -2 * ((qx * dcx) + (qy * dcy) + (fr * dr));
        double c = (qx * qx) + (qy * qy) - (fr * fr);

        // Never negative for nested circles: one that rounds below 0 (a point at the centre of the circle of radius 0) is 0.
        double root = Math.Sqrt(Math.Max(0, (b * b) - (4 * a * c)));
        double q = -(b + (b < 0 ? -root : root)) / 2;
        double best = double.NaN;
        foreach (double t in new[] { q / a, c / q })
        {
            if (double.IsFinite(t) && fr + (t * dr) >= 0 && !(t <= best))
            {
                best = t;
            }
        }

        return best;
    }

    /// <summary>
    /// For nested circles, the t nearest <paramref name="from"/> whose disc reaches the area, given that the
    /// disc of <paramref name="to"/> covers it: the discs only grow (or only shrink) from one to the other,
    /// so a fixed number of halvings finds it, deterministically, erring towards <paramref name="to"/>.
    /// </summary>
    private static double Reach(double from, double to, (double X, double Y)[] area, double[] coords)
    {
        bool Touches(double t)
        {
            double x = coords[0] + (t * (coords[3] - coords[0])), y = coords[1] + (t * (coords[4] - coords[1]));
            return Distance(x, y, area) <= coords[2] + (t * (coords[5] - coords[2]));
        }

        if (Touches(from))
        {
            return from;
        }

        for (int step = 0; step < 64; step++)
        {
            double middle = (from + to) / 2;
            (from, to) = Touches(middle) ? (from, middle) : (middle, to);
        }

        return to;
    }

    /// <summary>The distance from a point to the area, a parallelogram given by its corners in the order top left, top right, bottom left, bottom right; 0 inside.</summary>
    private static double Distance(double x, double y, (double X, double Y)[] area)
    {
        int[] around = [0, 1, 3, 2];
        double nearest = double.PositiveInfinity;
        int side = 0;
        bool inside = true;
        for (int index = 0; index < 4; index++)
        {
            (double ax, double ay) = area[around[index]];
            (double bx, double by) = area[around[(index + 1) % 4]];
            double ex = bx - ax, ey = by - ay, length = (ex * ex) + (ey * ey);
            int turn = Math.Sign((ex * (y - ay)) - (ey * (x - ax)));
            if (turn != 0)
            {
                inside &= side == 0 || turn == side;
                side = turn;
            }

            double f = length > 0 ? Math.Clamp((((x - ax) * ex) + ((y - ay) * ey)) / length, 0, 1) : 0;
            double dx = x - (ax + (f * ex)), dy = y - (ay + (f * ey));
            nearest = Math.Min(nearest, Math.Sqrt((dx * dx) + (dy * dy)));
        }

        return inside ? 0 : nearest;
    }

    /// <summary>
    /// The stops laid out over t from <paramref name="low"/> to <paramref name="high"/> as offsets from 0 to
    /// 1: one period per whole t, mirrored on odd periods under reflect, cut where the range starts or ends
    /// within a period. Null for an empty range; too many stops are invalid data.
    /// </summary>
    private static List<SvgGradientStop>? Laid(SvgGradient gradient, double low, double high, int maxStops)
    {
        // One period from offset 0 to 1: its end colours pad out to the ends of the period.
        List<SvgGradientStop> period = [.. gradient.Stops];
        if (period[0].Offset > 0)
        {
            period.Insert(0, period[0] with { Offset = 0 });
        }

        if (period[^1].Offset < 1)
        {
            period.Add(period[^1] with { Offset = 1 });
        }

        double first = Math.Floor(low);
        if (!((Math.Ceiling(high) - first) * period.Count <= maxStops))
        {
            string name = gradient.Spread == SvgSpreadMethod.Reflect ? "reflect" : "repeat";
            throw new InvalidDataException($"SVG gradient spreadMethod=\"{name}\" would paint more than {maxStops} stops over the shape it fills or strokes; make the gradient longer.");
        }

        if (!(high > low))
        {
            return null;
        }

        // Counted from the first period, so that a t far from 0 keeps its precision.
        double start = low - first, end = high - first, span = end - start;
        bool odd = Math.Abs(first % 2) == 1;
        List<SvgGradientStop> stops = [];
        for (int k = 0; k < end; k++)
        {
            bool mirrored = gradient.Spread == SvgSpreadMethod.Reflect && (k % 2 == 1) != odd;
            if (k < start)
            {
                stops.Add(At(period, mirrored ? 1 - (start - k) : start - k) with { Offset = 0 });
            }

            for (int index = 0; index < period.Count; index++)
            {
                SvgGradientStop stop = period[mirrored ? period.Count - 1 - index : index];
                double t = k + (mirrored ? 1 - stop.Offset : stop.Offset);
                if (t >= start && t <= end)
                {
                    stops.Add(stop with { Offset = (t - start) / span });
                }
            }

            if (k + 1 > end)
            {
                stops.Add(At(period, mirrored ? 1 - (end - k) : end - k) with { Offset = 1 });
            }
        }

        return stops;
    }

    /// <summary>The colour and opacity of a period (stops from offset 0 to 1) at an offset, joined linearly between stops.</summary>
    private static SvgGradientStop At(List<SvgGradientStop> period, double offset)
    {
        int index = 0;
        while (index < period.Count - 2 && period[index + 1].Offset < offset)
        {
            index++;
        }

        SvgGradientStop from = period[index], to = period[index + 1];
        double f = to.Offset > from.Offset ? Math.Clamp((offset - from.Offset) / (to.Offset - from.Offset), 0, 1) : 1;
        static byte Mix(byte a, byte b, double f) => (byte)Math.Round(a + ((b - a) * f), MidpointRounding.AwayFromZero);
        SvgColor colour = new(Mix(from.Color.R, to.Color.R, f), Mix(from.Color.G, to.Color.G, f), Mix(from.Color.B, to.Color.B, f), from.Color.Alpha);
        return new SvgGradientStop(offset, colour, from.Opacity + ((to.Opacity - from.Opacity) * f));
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
