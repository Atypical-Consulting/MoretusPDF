using MoretusPDF.Rendering;
using MoretusPDF.Svg;

namespace MoretusPDF.Tests;

/// <summary>Gradients and patterns as fill and stroke: their definitions, read through href chains.</summary>
public sealed class SvgPaintServerTests
{
    private const string Open = """<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" viewBox="0 0 100 100">""";

    private static Dictionary<string, SvgNode> Definitions(string elements)
    {
        Dictionary<string, SvgNode> ids = new(StringComparer.Ordinal);
        _ = SvgParser.Load(Open + elements + "</svg>", ids);
        return ids;
    }

    private static SvgGradient Gradient(string elements, string id = "g", double viewportWidth = 100, double viewportHeight = 100)
    {
        Dictionary<string, SvgNode> ids = Definitions(elements);
        return SvgPaintServers.Gradient(ids[id], ids, SvgColor.Black, viewportWidth, viewportHeight);
    }

    [Fact]
    public void A_linear_gradient_reads_its_defaults_and_stops()
    {
        SvgGradient gradient = Gradient(
            """
            <linearGradient id="g">
              <stop offset="0" stop-color="red"/>
              <stop offset="50%" style="stop-color: #00ff00; stop-opacity: 0.5"/>
              <stop offset="1" stop-color="rgba(0, 0, 255, 0.5)" stop-opacity="0.5"/>
            </linearGradient>
            """);

        Assert.False(gradient.Radial);
        Assert.True(gradient.BoundingBox);
        Assert.Equal(Affine.Identity, gradient.Transform);
        Assert.Equal([0, 0, 1, 0], gradient.Coords);
        Assert.Equal(
            [new(0, new SvgColor(255, 0, 0, 1), 1), new(0.5, new SvgColor(0, 255, 0, 1), 0.5), new(1, new SvgColor(0, 0, 255, 1), 0.25)],
            gradient.Stops);
    }

    [Fact]
    public void Stop_offsets_are_clamped_and_never_go_back()
    {
        SvgGradient gradient = Gradient(
            """<linearGradient id="g"><stop offset="-1"/><stop offset="0.6"/><stop offset="0.4"/><stop offset="150%"/></linearGradient>""");

        Assert.Equal([0, 0.6, 0.6, 1], gradient.Stops.Select(stop => stop.Offset));
    }

    [Fact]
    public void A_user_space_radial_gradient_resolves_percentages_against_the_viewport()
    {
        SvgGradient gradient = Gradient(
            """<radialGradient id="g" gradientUnits="userSpaceOnUse" cx="50%" cy="25%" r="10%" gradientTransform="translate(5 0)"><stop/></radialGradient>""",
            viewportWidth: 200,
            viewportHeight: 100);

        Assert.True(gradient.Radial);
        Assert.False(gradient.BoundingBox);
        Assert.Equal(new Affine(1, 0, 0, 1, 5, 0), gradient.Transform);

        // The focal point defaults to the centre, the focal radius to 0; r is a share of the viewport diagonal.
        double diagonal = Math.Sqrt(((200 * 200) + (100 * 100)) / 2.0);
        Assert.Equal([100, 25, 0, 100, 25, diagonal / 10], gradient.Coords);
    }

    [Fact]
    public void A_gradient_inherits_unset_attributes_and_stops_through_its_href_chain()
    {
        const string Base = """
            <linearGradient id="base" gradientUnits="userSpaceOnUse" x1="10" x2="90" gradientTransform="scale(2)">
              <stop offset="0" stop-color="red"/><stop offset="1" stop-color="blue"/>
            </linearGradient>
            """;

        SvgGradient linear = Gradient(Base + """<linearGradient id="g" xlink:href="#middle" x1="20"/><linearGradient id="middle" href="#base" y2="5"/>""");
        Assert.False(linear.BoundingBox);
        Assert.Equal(new Affine(2, 0, 0, 2, 0, 0), linear.Transform);
        Assert.Equal([20, 0, 90, 5], linear.Coords);
        Assert.Equal(2, linear.Stops.Count);

        // A radial gradient takes the stops and units of a linear one, but not its coordinates.
        SvgGradient radial = Gradient(Base + """<radialGradient id="g" href="#base" r="5"/>""");
        Assert.Equal([50, 50, 0, 50, 50, 5], radial.Coords);
        Assert.Equal(2, radial.Stops.Count);

        // Own stops win over inherited ones.
        SvgGradient own = Gradient(Base + """<linearGradient id="g" href="#base"><stop stop-color="lime"/></linearGradient>""");
        Assert.Equal(new SvgColor(0, 255, 0, 1), Assert.Single(own.Stops).Color);
    }

    [Fact]
    public void A_pattern_reads_its_tile_and_takes_its_content_through_its_href_chain()
    {
        Dictionary<string, SvgNode> ids = Definitions(
            """
            <pattern id="base" width="0.25" height="50%" viewBox="0 0 10 10" preserveAspectRatio="none"><rect width="5" height="5"/></pattern>
            <pattern id="p" href="#base" x="0.1" patternTransform="rotate(45)" patternContentUnits="objectBoundingBox"/>
            """);

        SvgPatternTile tile = SvgPaintServers.Pattern(ids["p"], ids, 100, 100);

        Assert.Same(ids["base"], tile.Content);
        Assert.True(tile.BoundingBox);
        Assert.True(tile.ContentBoundingBox);
        Assert.Equal((0.1, 0, 0.25, 0.5), (tile.X, tile.Y, tile.Width, tile.Height));
        Assert.Equal((0, 0, 10, 10), tile.ViewBox);
        Assert.Equal("none", tile.PreserveAspectRatio);
        Assert.Equal(Math.Sqrt(0.5), tile.Transform.A, 9);
    }

    [Fact]
    public void A_user_space_pattern_resolves_its_tile_in_user_units()
    {
        Dictionary<string, SvgNode> ids = Definitions("""<pattern id="p" patternUnits="userSpaceOnUse" x="5" width="20" height="10%"><rect width="5" height="5"/></pattern>""");

        SvgPatternTile tile = SvgPaintServers.Pattern(ids["p"], ids, 100, 200);

        Assert.False(tile.BoundingBox);
        Assert.False(tile.ContentBoundingBox);
        Assert.Equal((5, 0, 20, 20), (tile.X, tile.Y, tile.Width, tile.Height));
        Assert.Null(tile.ViewBox);
    }

    [Theory]
    [InlineData("""<linearGradient id="g" href="#h"/><linearGradient id="h" href="#g"/>""", "#g")]
    [InlineData("""<pattern id="g" width="1" height="1" href="#g"/>""", "#g")]
    [InlineData("""<radialGradient id="g" r="-1"/>""", "-1")]
    [InlineData("""<pattern id="g" width="-1" height="1"/>""", "-1")]
    [InlineData("""<linearGradient id="g" x1="wide"/>""", "wide")]
    public void A_broken_paint_server_is_invalid_data(string elements, string detail)
    {
        Dictionary<string, SvgNode> ids = Definitions(elements);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() =>
            ids["g"].Name == "pattern"
                ? SvgPaintServers.Pattern(ids["g"], ids, 100, 100)
                : SvgPaintServers.Gradient(ids["g"], ids, SvgColor.Black, 100, 100));
        Assert.Contains(detail, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("reflect")]
    [InlineData("repeat")]
    public void A_spread_method_other_than_pad_is_not_supported(string spread)
    {
        NotSupportedException error = Assert.Throws<NotSupportedException>(() =>
            Gradient($"""<linearGradient id="g" spreadMethod="{spread}"><stop/></linearGradient>"""));
        Assert.Contains($"spreadMethod=\"{spread}\"", error.Message, StringComparison.Ordinal);
    }
}
