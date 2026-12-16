using MoretusPDF.Svg;

namespace MoretusPDF.Infrastructure;

/// <summary>
/// An SVG document parsed once and reusable in any number of containers and documents, for example
/// a logo repeated on every page: <c>container.Svg(logo)</c>. It is drawn as PDF vectors, and within
/// one PDF identical drawings are written only once. Instances are immutable and safe to share
/// between threads.
/// </summary>
public sealed class SvgImage
{
    private SvgImage(SvgDrawing drawing) => Drawing = drawing;

    internal SvgDrawing Drawing { get; }

    /// <summary>Parses SVG markup.</summary>
    /// <exception cref="InvalidDataException">The markup is not a usable SVG document (malformed, no size, hostile).</exception>
    /// <exception cref="NotSupportedException">The document uses an SVG feature MoretusPDF does not draw; the message names it.</exception>
    public static SvgImage FromText(string svg) => new(SvgParser.Parse(svg));

    /// <summary>Loads and parses an SVG file.</summary>
    /// <exception cref="InvalidDataException">The file is not a usable SVG document (malformed, no size, hostile).</exception>
    /// <exception cref="NotSupportedException">The document uses an SVG feature MoretusPDF does not draw; the message names it.</exception>
    public static SvgImage FromFile(string filePath) => FromText(File.ReadAllText(filePath));
}
