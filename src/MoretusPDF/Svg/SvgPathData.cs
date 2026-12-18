namespace MoretusPDF.Svg;

internal enum SvgSegmentKind
{
    MoveTo,
    LineTo,
    CubicTo,
    Close,
}

/// <summary>One absolute path segment: (X1, Y1) and (X2, Y2) are the control points of a cubic, (X, Y) its end point.</summary>
internal readonly record struct SvgSegment(SvgSegmentKind Kind, double X1, double Y1, double X2, double Y2, double X, double Y)
{
    public static SvgSegment Move(double x, double y) => new(SvgSegmentKind.MoveTo, 0, 0, 0, 0, x, y);

    public static SvgSegment Line(double x, double y) => new(SvgSegmentKind.LineTo, 0, 0, 0, 0, x, y);

    public static SvgSegment Cubic(double x1, double y1, double x2, double y2, double x, double y) => new(SvgSegmentKind.CubicTo, x1, y1, x2, y2, x, y);

    public static SvgSegment Close { get; } = new(SvgSegmentKind.Close, 0, 0, 0, 0, 0, 0);
}

/// <summary>
/// Parses SVG path data into absolute move, line, cubic and close segments: quadratic curves are
/// raised to cubics and elliptical arcs are split into cubics of at most 90 degrees.
/// </summary>
internal static class SvgPathData
{
    /// <summary>The control-point distance of a quarter circle drawn as one cubic, for a unit radius.</summary>
    public const double Kappa = 0.5522847498307936;

    public static List<SvgSegment> Parse(string data)
    {
        List<SvgSegment> path = [];
        ReadOnlySpan<char> text = data;
        int position = 0;
        char command = '\0';
        double x = 0, y = 0, startX = 0, startY = 0;
        double controlX = 0, controlY = 0;
        char previous = '\0';
        bool closed = false;
        SvgNumbers.SkipSeparators(text, ref position);
        while (position < text.Length)
        {
            if (char.IsAsciiLetter(text[position]))
            {
                command = text[position++];
            }
            else if (command is '\0' or 'Z' or 'z')
            {
                throw Invalid(data, position);
            }
            else if (command is 'M' or 'm')
            {
                // Coordinates after a moveto are implicit linetos.
                command = command == 'M' ? 'L' : 'l';
            }

            if (path.Count == 0 && command is not ('M' or 'm'))
            {
                throw Invalid(data, position);
            }

            bool relative = char.IsAsciiLetterLower(command);
            double originX = relative ? x : 0;
            double originY = relative ? y : 0;
            char upper = char.ToUpperInvariant(command);
            if (closed && upper is not ('M' or 'Z'))
            {
                path.Add(SvgSegment.Move(x, y));
            }

            closed = false;
            switch (upper)
            {
                case 'M':
                    x = originX + Number(data, ref position);
                    y = originY + Number(data, ref position);
                    startX = x;
                    startY = y;
                    path.Add(SvgSegment.Move(x, y));
                    break;
                case 'L':
                    x = originX + Number(data, ref position);
                    y = originY + Number(data, ref position);
                    path.Add(SvgSegment.Line(x, y));
                    break;
                case 'H':
                    x = originX + Number(data, ref position);
                    path.Add(SvgSegment.Line(x, y));
                    break;
                case 'V':
                    y = originY + Number(data, ref position);
                    path.Add(SvgSegment.Line(x, y));
                    break;
                case 'C':
                case 'S':
                {
                    (double x1, double y1) = upper == 'C'
                        ? (originX + Number(data, ref position), originY + Number(data, ref position))
                        : previous is 'C' or 'S' ? ((2 * x) - controlX, (2 * y) - controlY) : (x, y);
                    controlX = originX + Number(data, ref position);
                    controlY = originY + Number(data, ref position);
                    x = originX + Number(data, ref position);
                    y = originY + Number(data, ref position);
                    path.Add(SvgSegment.Cubic(x1, y1, controlX, controlY, x, y));
                    break;
                }

                case 'Q':
                case 'T':
                {
                    (controlX, controlY) = upper == 'Q'
                        ? (originX + Number(data, ref position), originY + Number(data, ref position))
                        : previous is 'Q' or 'T' ? ((2 * x) - controlX, (2 * y) - controlY) : (x, y);
                    double endX = originX + Number(data, ref position);
                    double endY = originY + Number(data, ref position);
                    path.Add(SvgSegment.Cubic(
                        x + (2.0 / 3 * (controlX - x)),
                        y + (2.0 / 3 * (controlY - y)),
                        endX + (2.0 / 3 * (controlX - endX)),
                        endY + (2.0 / 3 * (controlY - endY)),
                        endX,
                        endY));
                    (x, y) = (endX, endY);
                    break;
                }

                case 'A':
                {
                    double radiusX = Number(data, ref position);
                    double radiusY = Number(data, ref position);
                    double rotation = Number(data, ref position);
                    bool large = Flag(data, ref position);
                    bool sweep = Flag(data, ref position);
                    double endX = originX + Number(data, ref position);
                    double endY = originY + Number(data, ref position);
                    Arc(path, x, y, radiusX, radiusY, rotation, large, sweep, endX, endY);
                    (x, y) = (endX, endY);
                    break;
                }

                case 'Z':
                    path.Add(SvgSegment.Close);
                    (x, y) = (startX, startY);
                    closed = true;
                    break;
                default:
                    throw Invalid(data, position - 1);
            }

            previous = upper;
            SvgNumbers.SkipSeparators(text, ref position);
        }

        return path;
    }

    /// <summary>Appends an elliptical arc from (x0, y0) to (x, y), as the SVG implementation notes define it (endpoint to centre parameterization).</summary>
    public static void Arc(List<SvgSegment> path, double x0, double y0, double radiusX, double radiusY, double rotation, bool large, bool sweep, double x, double y)
    {
        if (x0 == x && y0 == y)
        {
            return;
        }

        radiusX = Math.Abs(radiusX);
        radiusY = Math.Abs(radiusY);
        if (radiusX == 0 || radiusY == 0)
        {
            path.Add(SvgSegment.Line(x, y));
            return;
        }

        double phi = rotation * Math.PI / 180;
        double cos = Math.Cos(phi);
        double sin = Math.Sin(phi);
        double halfX = (x0 - x) / 2;
        double halfY = (y0 - y) / 2;
        double x1 = (cos * halfX) + (sin * halfY);
        double y1 = (-sin * halfX) + (cos * halfY);

        // Radii too small to reach the end point are scaled up just enough.
        double lambda = (x1 * x1 / (radiusX * radiusX)) + (y1 * y1 / (radiusY * radiusY));
        if (lambda > 1)
        {
            radiusX *= Math.Sqrt(lambda);
            radiusY *= Math.Sqrt(lambda);
        }

        double rx2 = radiusX * radiusX;
        double ry2 = radiusY * radiusY;
        double numerator = (rx2 * ry2) - (rx2 * y1 * y1) - (ry2 * x1 * x1);
        double denominator = (rx2 * y1 * y1) + (ry2 * x1 * x1);
        double coefficient = Math.Sqrt(Math.Max(0, numerator / denominator)) * (large == sweep ? -1 : 1);
        double centerX1 = coefficient * radiusX * y1 / radiusY;
        double centerY1 = coefficient * -radiusY * x1 / radiusX;
        double centerX = (cos * centerX1) - (sin * centerY1) + ((x0 + x) / 2);
        double centerY = (sin * centerX1) + (cos * centerY1) + ((y0 + y) / 2);

        double start = Angle(1, 0, (x1 - centerX1) / radiusX, (y1 - centerY1) / radiusY);
        double extent = Angle((x1 - centerX1) / radiusX, (y1 - centerY1) / radiusY, (-x1 - centerX1) / radiusX, (-y1 - centerY1) / radiusY);
        if (!sweep && extent > 0)
        {
            extent -= 2 * Math.PI;
        }
        else if (sweep && extent < 0)
        {
            extent += 2 * Math.PI;
        }

        int count = Math.Max(1, (int)Math.Ceiling((Math.Abs(extent) / (Math.PI / 2)) - 1e-9));
        double step = extent / count;
        double handle = 4.0 / 3 * Math.Tan(step / 4);
        for (int i = 0; i < count; i++)
        {
            double a1 = start + (i * step);
            double a2 = a1 + step;
            (double c1x, double c1y) = Map(Math.Cos(a1) - (handle * Math.Sin(a1)), Math.Sin(a1) + (handle * Math.Cos(a1)));
            (double c2x, double c2y) = Map(Math.Cos(a2) + (handle * Math.Sin(a2)), Math.Sin(a2) - (handle * Math.Cos(a2)));
            (double ex, double ey) = i == count - 1 ? (x, y) : Map(Math.Cos(a2), Math.Sin(a2));
            path.Add(SvgSegment.Cubic(c1x, c1y, c2x, c2y, ex, ey));
        }

        (double, double) Map(double unitX, double unitY) =>
            (centerX + (radiusX * unitX * cos) - (radiusY * unitY * sin), centerY + (radiusX * unitX * sin) + (radiusY * unitY * cos));

        static double Angle(double ux, double uy, double vx, double vy) => Math.Atan2((ux * vy) - (uy * vx), (ux * vx) + (uy * vy));
    }

    /// <summary>An ellipse as four cubics, starting at its rightmost point and turning like SVG (clockwise on screen).</summary>
    public static List<SvgSegment> Ellipse(double centerX, double centerY, double radiusX, double radiusY)
    {
        double kx = radiusX * Kappa;
        double ky = radiusY * Kappa;
        return
        [
            SvgSegment.Move(centerX + radiusX, centerY),
            SvgSegment.Cubic(centerX + radiusX, centerY + ky, centerX + kx, centerY + radiusY, centerX, centerY + radiusY),
            SvgSegment.Cubic(centerX - kx, centerY + radiusY, centerX - radiusX, centerY + ky, centerX - radiusX, centerY),
            SvgSegment.Cubic(centerX - radiusX, centerY - ky, centerX - kx, centerY - radiusY, centerX, centerY - radiusY),
            SvgSegment.Cubic(centerX + kx, centerY - radiusY, centerX + radiusX, centerY - ky, centerX + radiusX, centerY),
            SvgSegment.Close,
        ];
    }

    /// <summary>A rectangle, with elliptical corners of radii (rx, ry) when they are positive.</summary>
    public static List<SvgSegment> Rectangle(double x, double y, double width, double height, double rx, double ry)
    {
        if (rx <= 0 || ry <= 0)
        {
            return
            [
                SvgSegment.Move(x, y),
                SvgSegment.Line(x + width, y),
                SvgSegment.Line(x + width, y + height),
                SvgSegment.Line(x, y + height),
                SvgSegment.Close,
            ];
        }

        double kx = rx * Kappa;
        double ky = ry * Kappa;
        double right = x + width;
        double bottom = y + height;
        return
        [
            SvgSegment.Move(x + rx, y),
            SvgSegment.Line(right - rx, y),
            SvgSegment.Cubic(right - rx + kx, y, right, y + ry - ky, right, y + ry),
            SvgSegment.Line(right, bottom - ry),
            SvgSegment.Cubic(right, bottom - ry + ky, right - rx + kx, bottom, right - rx, bottom),
            SvgSegment.Line(x + rx, bottom),
            SvgSegment.Cubic(x + rx - kx, bottom, x, bottom - ry + ky, x, bottom - ry),
            SvgSegment.Line(x, y + ry),
            SvgSegment.Cubic(x, y + ry - ky, x + rx - kx, y, x + rx, y),
            SvgSegment.Close,
        ];
    }

    /// <summary>The points of a polyline or polygon, closed for a polygon.</summary>
    public static List<SvgSegment> Polyline(string points, bool close)
    {
        double[] values = SvgNumbers.ParseList(points, "points");
        if (values.Length % 2 != 0)
        {
            throw new InvalidDataException($"SVG points '{Snippet(points, 0)}' have an odd number of coordinates.");
        }

        List<SvgSegment> path = [];
        for (int i = 0; i < values.Length; i += 2)
        {
            path.Add(i == 0 ? SvgSegment.Move(values[i], values[i + 1]) : SvgSegment.Line(values[i], values[i + 1]));
        }

        if (close && path.Count > 0)
        {
            path.Add(SvgSegment.Close);
        }

        return path;
    }

    private static double Number(string data, ref int position)
    {
        SvgNumbers.SkipSeparators(data, ref position);
        return SvgNumbers.TryRead(data, ref position, out double value) ? value : throw Invalid(data, position);
    }

    private static bool Flag(string data, ref int position)
    {
        SvgNumbers.SkipSeparators(data, ref position);
        if (position < data.Length && data[position] is '0' or '1')
        {
            return data[position++] == '1';
        }

        throw Invalid(data, position);
    }

    private static InvalidDataException Invalid(string data, int position) =>
        new($"SVG path data '{Snippet(data, 0)}{(data.Length > 20 ? "…" : string.Empty)}' is not valid at character {position}: '{Snippet(data, position)}'.");

    private static string Snippet(string data, int position)
    {
        int start = Math.Clamp(position, 0, data.Length);
        return data.Substring(start, Math.Min(20, data.Length - start));
    }
}
