using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>defs, use, symbol and clipPath.</summary>
public sealed class SvgReuseTests
{
    private const string Open = """<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" viewBox="0 0 100 100">""";

    /// <summary>Draws the elements in a 100 x 100 viewBox at 1 pt per unit, at the content origin (20, 20).</summary>
    private static List<PlacedRect> Draw(string elements)
    {
        byte[] pdf = Placed.Page(content => content.Width(100).Svg(Open + elements + "</svg>"));
        Assets.Save("svg-reuse.pdf", pdf);
        Placed.AssertBalancedGraphicsState(pdf);
        return Placed.Rects(pdf);
    }

    private static void AssertBox(PlacedRect rect, double left, double top, double width, double height)
    {
        Assert.Equal(20 + left, rect.Left, 0.05);
        Assert.Equal(20 + top, rect.Top, 0.05);
        Assert.Equal(width, rect.Width, 0.05);
        Assert.Equal(height, rect.Height, 0.05);
    }

    [Fact]
    public void A_defs_circle_used_three_times_draws_three_circles()
    {
        List<PlacedRect> rects = Draw(
            """
            <defs><circle id="c" cx="10" cy="10" r="5"/></defs>
            <use href="#c"/><use href="#c" x="20"/><use xlink:href="#c" x="40" y="10"/>
            """);
        Assert.Equal(3, rects.Count);
        AssertBox(rects[0], 5, 5, 10, 10);
        AssertBox(rects[1], 25, 5, 10, 10);
        AssertBox(rects[2], 45, 15, 10, 10);
    }

    [Fact]
    public void A_used_group_composes_its_transform_with_the_use_transform_and_position()
    {
        PlacedRect rect = Assert.Single(Draw(
            """
            <defs><g id="g" transform="scale(2)"><rect width="5" height="5"/></g></defs>
            <use href="#g" transform="translate(10 10)" x="5"/>
            """));
        AssertBox(rect, 15, 10, 10, 10);
    }

    [Fact]
    public void A_used_element_inherits_from_the_use_but_keeps_its_own_style()
    {
        List<PlacedRect> rects = Draw(
            """
            <defs><circle id="plain" cx="10" cy="10" r="5"/><circle id="green" cx="10" cy="10" r="5" fill="#00ff00"/></defs>
            <use href="#plain" fill="red"/><use href="#green" x="20" fill="red"/>
            """);
        Assert.Equal(["#FF0000", "#00FF00"], rects.Select(r => r.Color));
    }

    [Fact]
    public void A_symbol_with_a_viewBox_is_scaled_to_the_use_size()
    {
        PlacedRect rect = Assert.Single(Draw(
            """
            <symbol id="s" viewBox="0 0 10 10"><rect width="10" height="10"/></symbol>
            <use href="#s" x="10" y="10" width="20" height="20"/>
            """));
        AssertBox(rect, 10, 10, 20, 20);
    }

    [Theory]
    [InlineData("""<defs><rect width="10" height="10"/></defs>""")]
    [InlineData("""<clipPath id="c"><rect width="10" height="10"/></clipPath>""")]
    [InlineData("""<symbol id="s"><rect width="10" height="10"/></symbol>""")]
    [InlineData("""<use/>""")]
    public void Definitions_are_not_drawn_by_themselves(string elements) => Assert.Empty(Draw(elements));

    [Theory]
    [InlineData("""<use href="other.svg#a"/>""", "other.svg#a")]
    [InlineData("""<use href="http://example.com/a.svg#a"/>""", "http://example.com")]
    [InlineData("""<use href="#missing"/>""", "#missing")]
    [InlineData("""<g id="a"><use href="#a"/></g>""", "cycle")]
    [InlineData("""<defs><g id="a"><use href="#b"/></g><g id="b"><use href="#a"/></g></defs><use href="#a"/>""", "cycle")]
    [InlineData("""<rect width="10" height="10" clip-path="url(#missing)"/>""", "#missing")]
    [InlineData("""<circle id="c" r="5"/><rect width="10" height="10" clip-path="url(#c)"/>""", "<circle>")]
    public void Broken_references_throw_invalid_data(string elements, string message)
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(Open + elements + "</svg>"));
        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Object_bounding_box_clip_units_are_not_supported()
    {
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => SvgImage.FromText(Open +
            """<clipPath id="c" clipPathUnits="objectBoundingBox"><rect width="1" height="1"/></clipPath><rect width="10" height="10" clip-path="url(#c)"/></svg>"""));
        Assert.Contains("clipPathUnits", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_clip_path_matches_its_golden()
    {
        byte[] pdf = Placed.Page(content => content.Width(200).Svg(Open +
            """
            <defs>
              <clipPath id="round"><circle cx="50" cy="50" r="40"/></clipPath>
              <clipPath id="bars" transform="translate(0 70)"><rect width="100" height="8"/><rect y="12" width="100" height="8" transform="skewX(-30)"/></clipPath>
            </defs>
            <rect width="100" height="100" fill="#ff7f0e" clip-path="url(#round)"/>
            <g clip-path="url(#bars)"><rect width="100" height="100" fill="#1f77b4" opacity="0.8"/></g>
            <rect x="5" y="5" width="30" height="30" fill="#2ca02c" transform="rotate(10)" style="clip-path: url(#round)"/>
            </svg>
            """));
        Visual.AssertMatchesGolden("svg-clip", pdf, 0);
    }
}
