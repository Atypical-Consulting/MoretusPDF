using System.Text;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using MoretusPDF.Rendering;
using MoretusPDF.Svg;
using SkiaSharp;

namespace MoretusPDF.Tests;

/// <summary>Gradients and patterns as fill and stroke: their definitions, read through href chains.</summary>
public sealed class SvgPaintServerTests
{
    private const string Open = """<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" viewBox="0 0 100 100">""";

    /// <summary>Draws the elements in a 100 x 100 viewBox at 1 pt per unit, at the content origin (20, 20).</summary>
    private static byte[] Draw(string elements, string name = "svg-paint.pdf")
    {
        byte[] pdf = Placed.Page(content => content.Width(100).Svg(Open + elements + "</svg>"));
        Assets.Save(Assets.ForCase(name, elements), pdf);
        Placed.AssertBalancedGraphicsState(pdf);
        return pdf;
    }

    /// <summary>The rendered colour at a point of the viewBox.</summary>
    private static SKColor Pixel(SKBitmap page, double x, double y) =>
        page.GetPixel((int)((20 + x) * Visual.Dpi / 72.0), (int)((20 + y) * Visual.Dpi / 72.0));

    private static string Text(byte[] pdf) => Encoding.Latin1.GetString(pdf);

    /// <summary>The decoded content streams of the file, joined.</summary>
    private static string Contents(byte[] pdf) => string.Join("\n", RawPdf.Streams(pdf).Select(s => Encoding.Latin1.GetString(s.Data)));

    private const string RedToBlue = """<linearGradient id="g"><stop offset="0" stop-color="red"/><stop offset="1" stop-color="blue"/></linearGradient>""";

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

    [Fact]
    public void A_spread_method_other_than_pad_reflect_or_repeat_is_not_supported()
    {
        NotSupportedException error = Assert.Throws<NotSupportedException>(() =>
            Gradient("""<linearGradient id="g" spreadMethod="mirror"><stop/></linearGradient>"""));
        Assert.Contains("spreadMethod=\"mirror\"", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_gradient_reads_its_spread_method_through_its_href_chain()
    {
        Assert.Equal(SvgSpreadMethod.Pad, Gradient(RedToBlue).Spread);
        Assert.Equal(SvgSpreadMethod.Reflect, Gradient("""<linearGradient id="g" spreadMethod=" reflect "/>""").Spread);
        Assert.Equal(SvgSpreadMethod.Repeat, Gradient("""<radialGradient id="g" href="#base"/><linearGradient id="base" spreadMethod="repeat"/>""").Spread);
    }

    [Theory]
    [InlineData("reflect", true)]
    [InlineData("repeat", false)]
    public void A_linear_gradient_spread_repeats_its_stops_across_the_shape(string spread, bool mirrored)
    {
        byte[] pdf = Draw(
            $"""<linearGradient id="g" gradientUnits="userSpaceOnUse" x2="25" spreadMethod="{spread}"><stop offset="0" stop-color="red"/><stop offset="1" stop-color="blue"/></linearGradient><rect width="100" height="100" fill="url(#g)"/>""",
            $"svg-linear-{spread}.pdf");

        Assert.Contains("/ShadingType 2", Text(pdf), StringComparison.Ordinal);
        using SKBitmap page = Visual.Render(pdf, 0);

        // Each 25-unit period runs red to blue; reflect runs every other one blue to red.
        for (int period = 0; period < 4; period++)
        {
            bool reversed = mirrored && period % 2 == 1;
            SKColor start = Pixel(page, (period * 25) + 2, 50), end = Pixel(page, (period * 25) + 23, 50);
            Assert.True(reversed ? IsBlue(start) && IsRed(end) : IsRed(start) && IsBlue(end), $"period {period}: {start} then {end}");
        }
    }

    [Theory]
    [InlineData("reflect", true)]
    [InlineData("repeat", false)]
    public void A_radial_gradient_spread_repeats_its_stops_out_to_the_shape_edges(string spread, bool mirrored)
    {
        byte[] pdf = Draw(
            $"""<radialGradient id="g" gradientUnits="userSpaceOnUse" cx="50" cy="50" r="20" spreadMethod="{spread}"><stop offset="0" stop-color="red"/><stop offset="1" stop-color="blue"/></radialGradient><rect width="100" height="100" fill="url(#g)"/>""",
            $"svg-radial-{spread}.pdf");

        Assert.Contains("/ShadingType 3", Text(pdf), StringComparison.Ordinal);
        using SKBitmap page = Visual.Render(pdf, 0);

        // Rings of 20 units: red at the centre to blue at 20, then repeated or mirrored out to the corners
        // (22 units out is 0.1 into the second ring, 38 is 0.9 into it, a corner is 0.39 into the fourth).
        Assert.True(IsRed(Pixel(page, 51, 50)) && IsBlue(Pixel(page, 68, 50)), "first ring");
        SKColor start = Pixel(page, 72, 50), end = Pixel(page, 50, 88);
        Assert.True(mirrored ? IsBlue(start) && IsRed(end) : IsRed(start) && IsBlue(end), $"second ring: {start} then {end}");
        SKColor corner = Pixel(page, 2, 2);
        Assert.True(mirrored ? corner.Blue > corner.Red : corner.Red > corner.Blue, $"corner {corner}");
    }

    private static bool IsRed(SKColor color) => color.Red > 200 && color.Blue < 60;

    private static bool IsBlue(SKColor color) => color.Blue > 200 && color.Red < 60;

    [Fact]
    public void A_linear_gradient_fill_paints_an_axial_shading_across_the_bounding_box()
    {
        byte[] pdf = Draw(RedToBlue + """<rect x="50" width="50" height="100" fill="url(#g)"/>""", "svg-linear-gradient.pdf");

        Assert.Contains("/PatternType 2", Text(pdf), StringComparison.Ordinal);
        Assert.Contains("/ShadingType 2", Text(pdf), StringComparison.Ordinal);
        Assert.Contains("/Extend [true true]", Text(pdf), StringComparison.Ordinal);
        Assert.Contains("/Pattern cs /Pa1 scn", Contents(pdf), StringComparison.Ordinal);
        Assert.DoesNotContain("/SMask", Text(pdf), StringComparison.Ordinal);

        using SKBitmap page = Visual.Render(pdf, 0);
        SKColor left = Pixel(page, 52, 50), middle = Pixel(page, 75, 50), right = Pixel(page, 98, 50);
        Assert.True(left.Red > 230 && left.Blue < 30, $"left {left}");
        Assert.True(right.Blue > 230 && right.Red < 30, $"right {right}");
        Assert.InRange((int)middle.Red, 100, 155);
        Assert.InRange((int)middle.Blue, 100, 155);
        Assert.Equal(SKColors.White, Pixel(page, 25, 50));
    }

    [Fact]
    public void A_radial_gradient_paints_a_radial_shading()
    {
        byte[] pdf = Draw(
            """<radialGradient id="g"><stop offset="0" stop-color="white"/><stop offset="1" stop-color="black"/></radialGradient><circle cx="50" cy="50" r="40" fill="url(#g)"/>""",
            "svg-radial-gradient.pdf");

        Assert.Contains("/ShadingType 3", Text(pdf), StringComparison.Ordinal);
        using SKBitmap page = Visual.Render(pdf, 0);
        Assert.True(Pixel(page, 50, 50).Red > 230);
        Assert.True(Pixel(page, 50, 12).Red < 40);
        Assert.InRange((int)Pixel(page, 70, 50).Red, 100, 155);
    }

    [Fact]
    public void A_gradient_stroke_selects_the_pattern_for_stroking()
    {
        byte[] pdf = Draw(RedToBlue + """<rect x="10" y="10" width="80" height="80" fill="none" stroke="url(#g)" stroke-width="10"/>""");

        Assert.Contains("/Pattern CS /Pa1 SCN", Contents(pdf), StringComparison.Ordinal);
        using SKBitmap page = Visual.Render(pdf, 0);
        Assert.True(Pixel(page, 10, 50).Red > 200);
        Assert.True(Pixel(page, 90, 50).Blue > 200);
        Assert.Equal(SKColors.White, Pixel(page, 50, 50));
    }

    [Fact]
    public void Several_stops_stitch_their_colours_and_a_repeated_offset_is_a_hard_edge()
    {
        byte[] pdf = Draw(
            """
            <linearGradient id="g" gradientUnits="userSpaceOnUse" x1="0" x2="100">
              <stop offset="0.2" stop-color="red"/><stop offset="0.5" stop-color="red"/><stop offset="0.5" stop-color="lime"/><stop offset="1" stop-color="blue"/>
            </linearGradient>
            <rect width="100" height="100" fill="url(#g)"/>
            """,
            "svg-gradient-stops.pdf");

        Assert.Contains("/FunctionType 3", Text(pdf), StringComparison.Ordinal);
        using SKBitmap page = Visual.Render(pdf, 0);
        Assert.Equal((255, 0, 0), Rgb(Pixel(page, 5, 50)));
        Assert.Equal((255, 0, 0), Rgb(Pixel(page, 48, 50)));
        Assert.True(Pixel(page, 52, 50).Green > 230 && Pixel(page, 52, 50).Red < 20);
        Assert.True(Pixel(page, 99, 50).Blue > 230);
    }

    [Fact]
    public void Varying_stop_opacity_draws_through_a_luminosity_soft_mask()
    {
        byte[] pdf = Draw(
            """<linearGradient id="g"><stop offset="0" stop-color="blue"/><stop offset="1" stop-color="blue" stop-opacity="0"/></linearGradient><rect width="100" height="100" fill="url(#g)"/>""",
            "svg-gradient-opacity.pdf");

        Assert.Contains("/S /Luminosity", Text(pdf), StringComparison.Ordinal);
        Assert.Contains("/S /Transparency /CS /DeviceRGB", Text(pdf), StringComparison.Ordinal);
        using SKBitmap page = Visual.Render(pdf, 0);
        Assert.True(Pixel(page, 2, 50).Blue > 230 && Pixel(page, 2, 50).Red < 30);
        Assert.InRange((int)Pixel(page, 50, 50).Red, 100, 155);
        Assert.True(Pixel(page, 98, 50).Red > 240);
    }

    [Fact]
    public void Uniform_stop_opacity_is_a_plain_opacity_without_a_mask()
    {
        byte[] pdf = Draw("""<linearGradient id="g"><stop stop-color="red" stop-opacity="0.5"/><stop offset="1" stop-color="blue" stop-opacity="0.5"/></linearGradient><rect width="100" height="100" fill="url(#g)"/>""");

        Assert.Contains("/ca 0.5 /CA 1 >>", Text(pdf), StringComparison.Ordinal);
        Assert.DoesNotContain("/SMask", Text(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void A_gradient_inside_a_translucent_group_is_placed_in_the_group_space()
    {
        byte[] pdf = Draw(RedToBlue + """<g opacity="0.999" transform="translate(50 0)"><rect width="50" height="100" fill="url(#g)"/></g>""");

        Assert.Contains("/Group << /Type /Group /S /Transparency >>", Text(pdf), StringComparison.Ordinal);
        using SKBitmap page = Visual.Render(pdf, 0);
        Assert.True(Pixel(page, 52, 50).Red > 225, $"{Pixel(page, 52, 50)}");
        Assert.True(Pixel(page, 98, 50).Blue > 225, $"{Pixel(page, 98, 50)}");
        Assert.Equal(SKColors.White, Pixel(page, 25, 50));
    }

    [Theory]
    [InlineData("""<linearGradient id="g"><stop stop-color="lime"/></linearGradient>""")]
    [InlineData("""<linearGradient id="g" x2="0"><stop stop-color="red"/><stop offset="1" stop-color="lime"/></linearGradient>""")]
    [InlineData("""<radialGradient id="g" r="0"><stop stop-color="red"/><stop offset="1" stop-color="lime"/></radialGradient>""")]
    public void A_single_stop_or_a_degenerate_gradient_paints_its_last_colour(string gradient)
    {
        byte[] pdf = Draw(gradient + """<rect width="100" height="100" fill="url(#g)"/>""");

        Assert.DoesNotContain("/Pattern", Text(pdf), StringComparison.Ordinal);
        Assert.Contains("0 1 0 rg", Contents(pdf), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""<linearGradient id="g"/><rect width="100" height="100" fill="url(#g)"/>""")]
    [InlineData(RedToBlue + """<path d="M0 50H100" fill="none" stroke="url(#g)" stroke-width="10"/>""")]
    [InlineData(RedToBlue + """<rect width="100" height="100" transform="scale(0)" fill="url(#g)"/>""")]
    [InlineData("""<linearGradient id="g" gradientTransform="matrix(0 0 0 0 0 0)"><stop stop-color="red"/><stop offset="1" stop-color="blue"/></linearGradient><rect width="100" height="100" fill="url(#g)"/>""")]
    [InlineData("""<pattern id="p" patternUnits="userSpaceOnUse" width="10" height="10" patternTransform="scale(0 1)"><rect width="5" height="5" fill="red"/></pattern><rect width="100" height="100" fill="url(#p)"/>""")]
    public void No_stops_or_an_empty_bounding_box_paint_nothing(string elements)
    {
        byte[] pdf = Draw(elements);

        Assert.DoesNotContain("/Pattern", Text(pdf), StringComparison.Ordinal);
        Assert.DoesNotContain(" re\n", Contents(pdf), StringComparison.Ordinal);
        Assert.DoesNotContain("\nf\n", Contents(pdf), StringComparison.Ordinal);
        Assert.DoesNotContain("\nS\n", Contents(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void Shapes_painting_one_gradient_in_one_box_share_its_pattern()
    {
        byte[] pdf = Draw(RedToBlue + """<rect width="50" height="50" fill="url(#g)"/><rect width="50" height="50" fill="url(#g)"/><rect y="50" width="10" height="10" fill="url(#g)"/>""");

        Assert.Equal(2, CountOf(Text(pdf), "/PatternType 2"));
    }

    [Fact]
    public void A_gradient_with_a_soft_mask_in_a_PDFA_document_stays_valid()
    {
        byte[] pdf = Document
            .Create(container => container.Page(page => page.Content().Width(50).Svg(
                Open + """<linearGradient id="g"><stop stop-color="red"/><stop offset="1" stop-color="blue" stop-opacity="0.2"/></linearGradient><rect width="100" height="100" fill="url(#g)" stroke="url(#g)"/></svg>""")))
            .WithMetadata(new DocumentMetadata { Title = "SVG", CreationDate = DateTimeOffset.UnixEpoch, ModifiedDate = DateTimeOffset.UnixEpoch })
            .WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_2B })
            .GeneratePdf();
        Assets.Save("svg-pdfa-gradient.pdf", pdf);
        Assert.Contains("/Group << /Type /Group /S /Transparency /CS /DeviceRGB >>", Text(pdf), StringComparison.Ordinal);

        // veraPDF last: without it, the check skips the test.
        Assert.Empty(PdfValidation.CheckPdfA(pdf, "2b"));
    }

    private const string Checker = """<pattern id="p" patternUnits="userSpaceOnUse" width="20" height="20"><rect width="10" height="10" fill="red"/></pattern>""";

    [Fact]
    public void A_pattern_fill_repeats_its_tile_as_a_tiling_pattern()
    {
        byte[] pdf = Draw(Checker + """<rect width="100" height="100" fill="url(#p)"/>""", "svg-pattern.pdf");

        Assert.Contains("/PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 20 20] /XStep 20 /YStep 20", Text(pdf), StringComparison.Ordinal);
        using SKBitmap page = Visual.Render(pdf, 0);
        foreach ((double x, double y) in (ReadOnlySpan<(double, double)>)[(5, 5), (25, 5), (5, 25), (85, 85)])
        {
            Assert.Equal((255, 0, 0), Rgb(Pixel(page, x, y)));
        }

        foreach ((double x, double y) in (ReadOnlySpan<(double, double)>)[(15, 5), (5, 15), (15, 15), (95, 95)])
        {
            Assert.Equal((255, 255, 255), Rgb(Pixel(page, x, y)));
        }
    }

    [Fact]
    public void A_pattern_tile_is_placed_by_its_offset_and_its_transform()
    {
        byte[] pdf = Draw(
            """<pattern id="p" patternUnits="userSpaceOnUse" x="5" width="20" height="20" patternTransform="translate(0 5)"><rect width="10" height="10" fill="red"/></pattern><rect width="100" height="100" fill="url(#p)"/>""");

        using SKBitmap page = Visual.Render(pdf, 0);
        Assert.Equal((255, 0, 0), Rgb(Pixel(page, 7, 7)));
        Assert.Equal((255, 0, 0), Rgb(Pixel(page, 27, 27)));
        Assert.Equal((255, 255, 255), Rgb(Pixel(page, 3, 7)));
        Assert.Equal((255, 255, 255), Rgb(Pixel(page, 7, 3)));
    }

    [Fact]
    public void A_bounding_box_pattern_fits_its_tile_and_content_to_the_shape()
    {
        // Two tiles across the right half; the content, in bounding box units, fills each tile's left half.
        byte[] pdf = Draw(
            """<pattern id="p" width="0.5" height="1" patternContentUnits="objectBoundingBox"><rect width="0.25" height="1" fill="blue"/></pattern><rect x="50" width="50" height="100" fill="url(#p)"/>""");

        using SKBitmap page = Visual.Render(pdf, 0);
        Assert.Equal((0, 0, 255), Rgb(Pixel(page, 55, 50)));
        Assert.Equal((255, 255, 255), Rgb(Pixel(page, 70, 50)));
        Assert.Equal((0, 0, 255), Rgb(Pixel(page, 80, 50)));
        Assert.Equal((255, 255, 255), Rgb(Pixel(page, 95, 50)));
        Assert.Equal((255, 255, 255), Rgb(Pixel(page, 25, 50)));
    }

    [Fact]
    public void A_pattern_view_box_scales_its_content_into_the_tile()
    {
        byte[] pdf = Draw(
            """<pattern id="p" patternUnits="userSpaceOnUse" width="50" height="50" viewBox="0 0 2 2"><rect width="1" height="1" fill="lime"/></pattern><rect width="100" height="100" fill="url(#p)"/>""");

        using SKBitmap page = Visual.Render(pdf, 0);
        Assert.Equal((0, 255, 0), Rgb(Pixel(page, 20, 20)));
        Assert.Equal((255, 255, 255), Rgb(Pixel(page, 30, 20)));
        Assert.Equal((0, 255, 0), Rgb(Pixel(page, 70, 70)));
    }

    [Fact]
    public void A_pattern_stroke_and_a_tile_with_a_gradient_and_a_translucent_group_draw()
    {
        byte[] pdf = Draw(
            RedToBlue +
            """
            <pattern id="p" patternUnits="userSpaceOnUse" width="50" height="50">
              <rect width="50" height="25" fill="url(#g)"/>
              <g opacity="0.5" fill="black"><rect y="25" width="30" height="25"/><rect x="10" y="25" width="30" height="25"/></g>
            </pattern>
            <rect width="100" height="100" fill="url(#p)"/>
            """,
            "svg-pattern-content.pdf");

        Assert.Contains("/PatternType 2", Text(pdf), StringComparison.Ordinal);
        Assert.Contains("/S /Transparency", Text(pdf), StringComparison.Ordinal);
        using SKBitmap page = Visual.Render(pdf, 0);
        Assert.True(Pixel(page, 2, 10).Red > 220 && Pixel(page, 2, 10).Blue < 40, $"{Pixel(page, 2, 10)}");
        Assert.True(Pixel(page, 48, 10).Blue > 220 && Pixel(page, 48, 10).Red < 40, $"{Pixel(page, 48, 10)}");
        Assert.True(Pixel(page, 52, 10).Red > 220, $"{Pixel(page, 52, 10)}");

        // The group composites once: where its two rectangles overlap it is as grey as where one is.
        Assert.Equal(Rgb(Pixel(page, 5, 40)), Rgb(Pixel(page, 20, 40)));
        Assert.InRange((int)Pixel(page, 20, 40).Red, 115, 140);
        Assert.Equal((255, 255, 255), Rgb(Pixel(page, 45, 40)));

        byte[] stroked = Draw(Checker + """<rect x="10" y="10" width="80" height="80" fill="none" stroke="url(#p)" stroke-width="10"/>""");
        Assert.Contains("/Pattern CS /Pa1 SCN", Contents(stroked), StringComparison.Ordinal);
        using SKBitmap outline = Visual.Render(stroked, 0);
        Assert.Equal((255, 0, 0), Rgb(Pixel(outline, 7, 47)));
        Assert.Equal((255, 255, 255), Rgb(Pixel(outline, 47, 47)));
    }

    [Theory]
    [InlineData("""<pattern id="p" width="0" height="1"><rect width="1" height="1"/></pattern>""")]
    [InlineData("""<pattern id="p" patternUnits="userSpaceOnUse" width="10"><rect width="1" height="1"/></pattern>""")]
    [InlineData("""<pattern id="p" patternUnits="userSpaceOnUse" width="0.0000000001" height="10"><rect width="1" height="1"/></pattern>""")]
    public void An_empty_pattern_tile_paints_nothing(string pattern)
    {
        byte[] pdf = Draw(pattern + """<rect width="100" height="100" fill="url(#p)"/>""");

        Assert.DoesNotContain("/Pattern", Text(pdf), StringComparison.Ordinal);
        Assert.DoesNotContain("\nf\n", Contents(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void A_pattern_that_paints_with_itself_is_invalid_data()
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(
            Open + """<pattern id="p" patternUnits="userSpaceOnUse" width="10" height="10"><rect width="5" height="5" fill="url(#p)"/></pattern><rect width="100" height="100" fill="url(#p)"/></svg>"""));

        Assert.Contains("#p", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""<pattern id="p" patternUnits="userSpaceOnUse" width="0.01" height="0.01"><rect width="0.005" height="0.005"/></pattern><rect width="100" height="100" fill="url(#p)"/>""")]
    [InlineData("""<pattern id="p" patternUnits="userSpaceOnUse" width="0.01" height="0.01"><rect width="0.005" height="0.005"/></pattern><rect width="100" height="100" fill="none" stroke="url(#p)"/>""")]
    [InlineData("""<pattern id="p" width="0.00001" height="0.00001"><rect width="1" height="1"/></pattern><rect width="100" height="100" fill="url(#p)"/>""")]
    [InlineData("""<pattern id="p" patternUnits="userSpaceOnUse" width="10" height="10" patternTransform="scale(0.001)"><rect width="5" height="5"/></pattern><rect width="100" height="100" fill="url(#p)"/>""")]
    [InlineData("""<pattern id="p" patternUnits="userSpaceOnUse" width="0.01" height="0.01" patternTransform="skewX(89.99)"><rect width="0.005" height="0.005"/></pattern><rect width="100" height="100" fill="url(#p)"/>""")]
    [InlineData("""<pattern id="p" patternUnits="userSpaceOnUse" width="0.01" height="0.01"><rect width="0.005" height="0.005"/></pattern><line x2="100" y1="50" y2="50" stroke-width="1000" stroke="url(#p)"/>""")]
    public void A_pattern_with_too_many_tiles_over_its_painted_bounds_is_invalid_data(string elements)
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(Open + elements + "</svg>"));

        Assert.Contains("1000000 tiles", error.Message, StringComparison.Ordinal);
        Assert.Contains("<pattern", error.Message, StringComparison.Ordinal);
        Assert.Contains("id=\"p\"", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pattern_with_too_many_tiles_over_text_is_invalid_data()
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(
            Open + """<pattern id="p" patternUnits="userSpaceOnUse" width="0.001" height="0.001"><rect width="0.0005" height="0.0005"/></pattern><text x="0" y="50" font-size="40" fill="url(#p)">Hi</text></svg>"""));

        Assert.Contains("1000000 tiles", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pattern_with_many_tiles_within_the_limit_still_paints()
    {
        // 800 x 800 tiles, under the limit.
        byte[] pdf = Draw("""<pattern id="p" patternUnits="userSpaceOnUse" width="0.125" height="0.125"><rect width="0.05" height="0.05"/></pattern><rect width="100" height="100" fill="url(#p)"/>""");

        Assert.Equal(1, CountOf(Text(pdf), "/PatternType 1"));
    }

    [Fact]
    public void A_pattern_in_a_PDFA_document_stays_valid()
    {
        byte[] pdf = Document
            .Create(container => container.Page(page => page.Content().Width(50).Svg(
                Open + Checker + """<rect width="100" height="100" fill="url(#p)" stroke="url(#p)"/></svg>""")))
            .WithMetadata(new DocumentMetadata { Title = "SVG", CreationDate = DateTimeOffset.UnixEpoch, ModifiedDate = DateTimeOffset.UnixEpoch })
            .WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_2B })
            .GeneratePdf();
        Assets.Save("svg-pdfa-pattern.pdf", pdf);

        // veraPDF last: without it, the check skips the test.
        Assert.Empty(PdfValidation.CheckPdfA(pdf, "2b"));
    }

    [Theory]
    [InlineData("""fill="url(#missing)" """, null)]
    [InlineData("""fill="url(#missing) red" """, "1 0 0 rg")]
    [InlineData("""fill="url(#clip) currentColor" color="lime" """, "0 1 0 rg")]
    [InlineData("""fill="url(other.svg#g) blue" """, "0 0 1 rg")]
    [InlineData("""fill="url(#missing) none" """, null)]
    [InlineData("""style="fill: url('#missing') #00f" """, "0 0 1 rg")]
    public void A_reference_to_no_paint_server_paints_its_fallback_or_nothing(string paint, string? colour)
    {
        byte[] pdf = Draw($"""<clipPath id="clip"><rect width="5" height="5"/></clipPath><rect width="100" height="100" {paint}/>""");

        Assert.DoesNotContain("/Pattern", Text(pdf), StringComparison.Ordinal);
        if (colour is null)
        {
            Assert.DoesNotContain("\nf\n", Contents(pdf), StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains(colour, Contents(pdf), StringComparison.Ordinal);
            Assert.Contains("\nf\n", Contents(pdf), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_fallback_is_not_used_when_the_reference_resolves()
    {
        byte[] pdf = Draw(RedToBlue + """<rect width="100" height="100" fill="url(#g) lime"/>""");

        Assert.Contains("/PatternType 2", Text(pdf), StringComparison.Ordinal);
        Assert.DoesNotContain("0 1 0 rg", Contents(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void A_paint_naming_two_references_is_invalid_data()
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(
            Open + """<rect id="r" width="10" height="10" fill="url(#a) url(#b)"/></svg>"""));

        Assert.Contains("url(#a) url(#b)", error.Message, StringComparison.Ordinal);
        Assert.Contains("<rect id=\"r\">", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_broken_gradient_names_itself_in_the_error()
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(
            Open + """<linearGradient id="g"><stop offset="half"/></linearGradient><rect width="10" height="10" fill="url(#g)"/></svg>"""));

        Assert.Contains("half", error.Message, StringComparison.Ordinal);
        Assert.Contains("<stop>", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Gradients_and_patterns_match_their_golden()
    {
        byte[] pdf = Placed.Page(content => content.Width(200).Svg(Open +
            """
            <defs>
              <linearGradient id="sunset" x2="0" y2="1">
                <stop offset="0" stop-color="#1f77b4"/><stop offset="0.6" stop-color="#ff7f0e"/><stop offset="1" stop-color="#d62728"/>
              </linearGradient>
              <radialGradient id="glow" fx="0.35" fy="0.35">
                <stop offset="0" stop-color="white"/><stop offset="1" stop-color="#2ca02c"/>
              </radialGradient>
              <linearGradient id="fade" gradientTransform="rotate(45 0.5 0.5)">
                <stop offset="0" stop-color="#9467bd"/><stop offset="1" stop-color="#9467bd" stop-opacity="0"/>
              </linearGradient>
              <pattern id="dots" patternUnits="userSpaceOnUse" width="8" height="8">
                <circle cx="4" cy="4" r="2" fill="#8c564b"/>
              </pattern>
            </defs>
            <rect x="5" y="5" width="40" height="40" fill="url(#sunset)"/>
            <circle cx="75" cy="25" r="20" fill="url(#glow)"/>
            <rect x="5" y="55" width="40" height="40" fill="url(#dots)" stroke="url(#sunset)" stroke-width="3"/>
            <rect x="55" y="55" width="40" height="40" fill="url(#fade)"/>
            </svg>
            """));
        Visual.AssertMatchesGolden("svg-paint", pdf, 0);
    }

    [Fact]
    public void A_gradient_reused_by_many_shapes_counts_its_stops_once()
    {
        string stops = string.Concat(Enumerable.Range(0, 1_000).Select(index => $"""<stop offset="{index / 1000.0:0.###}" stop-color="{(index % 2 == 0 ? "red" : "blue")}"/>"""));
        string rects = string.Concat(Enumerable.Range(0, 200).Select(index => $"""<rect x="{index % 100}" width="1" height="1" fill="url(#g)"/>"""));

        byte[] pdf = Draw($"""<linearGradient id="g" gradientUnits="userSpaceOnUse" x2="100">{stops}</linearGradient>{rects}""");

        Assert.Equal(1, CountOf(Text(pdf), "/PatternType 2"));
    }

    [Fact]
    public void Too_many_gradient_stops_or_patterns_are_invalid_data()
    {
        string stops = string.Concat(Enumerable.Range(0, 1_000).Select(index => $"""<stop offset="{index / 1000.0:0.###}" stop-color="red"/>"""));
        string sized = string.Concat(Enumerable.Range(1, 101).Select(index => $"""<rect width="{index}" height="1" fill="url(#g)"/>"""));
        InvalidDataException manyStops = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(
            Open + $"""<linearGradient id="g">{stops}<stop offset="1" stop-color="blue"/></linearGradient>{sized}</svg>"""));
        Assert.Contains("100000 stops", manyStops.Message, StringComparison.Ordinal);

        string twoEach = string.Concat(Enumerable.Range(1, 5_001).Select(index => $"""<rect width="{index}" height="1" fill="url(#g)" stroke="url(#h)"/>"""));
        InvalidDataException manyPatterns = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(
            Open + RedToBlue + """<linearGradient id="h" href="#g" x2="0" y2="1"/>""" + twoEach + "</svg>"));
        Assert.Contains("patterns", manyPatterns.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Drawings_differing_only_in_their_paint_are_written_apart()
    {
        static string Rect(string colour) =>
            Open + $"""<linearGradient id="g"><stop stop-color="{colour}"/><stop offset="1" stop-color="white"/></linearGradient><rect width="100" height="100" fill="url(#g)"/></svg>""";
        static string Tiled(string colour) =>
            Open + $"""<pattern id="p" patternUnits="userSpaceOnUse" width="10" height="10"><rect width="5" height="5" fill="{colour}"/></pattern><rect width="100" height="100" fill="url(#p)"/></svg>""";

        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Width(50).Svg(Rect("red"));
            column.Item().Width(50).Svg(Rect("lime"));
            column.Item().Width(50).Svg(Tiled("red"));
            column.Item().Width(50).Svg(Tiled("lime"));
        }));

        Assert.Equal(4, CountOf(Text(pdf), "/Subtype /Form"));
    }

    [Fact]
    public void Shapes_of_two_sizes_get_a_bounding_box_pattern_tile_each()
    {
        byte[] pdf = Draw(
            """<pattern id="p" width="0.5" height="1"><rect width="10" height="100" fill="blue"/></pattern><rect width="40" height="40" fill="url(#p)"/><rect x="50" width="50" height="40" fill="url(#p)"/>""");

        Assert.Equal(2, CountOf(Text(pdf), "/PatternType 1"));
        using SKBitmap page = Visual.Render(pdf, 0);
        Assert.Equal((0, 0, 255), Rgb(Pixel(page, 5, 20)));
        Assert.Equal((255, 255, 255), Rgb(Pixel(page, 15, 20)));
        Assert.Equal((0, 0, 255), Rgb(Pixel(page, 25, 20)));
        Assert.Equal((0, 0, 255), Rgb(Pixel(page, 55, 20)));
        Assert.Equal((255, 255, 255), Rgb(Pixel(page, 72, 20)));
        Assert.Equal((0, 0, 255), Rgb(Pixel(page, 80, 20)));
    }

    [Fact]
    public void A_soft_mask_in_tiles_of_two_sizes_covers_each_tile()
    {
        byte[] pdf = Draw(
            """
            <clipPath id="c"><path d="M0 0H1000V500H0Z"/><path d="M0 400H1000V1000H0Z"/></clipPath>
            <pattern id="p" width="0.5" height="0.5"><rect width="1000" height="1000" fill="red" clip-path="url(#c)"/></pattern>
            <rect width="20" height="20" fill="url(#p)"/>
            <rect y="40" width="60" height="60" fill="url(#p)"/>
            """);

        Assert.Contains("/SMask", Text(pdf), StringComparison.Ordinal);
        using SKBitmap page = Visual.Render(pdf, 0);
        Assert.Equal((255, 0, 0), Rgb(Pixel(page, 5, 5)));
        Assert.Equal((255, 0, 0), Rgb(Pixel(page, 25, 65)));
        Assert.Equal((255, 0, 0), Rgb(Pixel(page, 55, 95)));
    }

    [Fact]
    public void A_stroke_whose_stop_opacity_varies_paints_only_the_outline()
    {
        byte[] pdf = Draw(
            """<linearGradient id="fade"><stop stop-color="blue"/><stop offset="1" stop-color="blue" stop-opacity="0"/></linearGradient><rect x="20" y="20" width="60" height="60" fill="none" stroke="url(#fade)" stroke-width="10"/>""");

        Assert.Contains("/S /Luminosity", Text(pdf), StringComparison.Ordinal);
        using SKBitmap page = Visual.Render(pdf, 0);
        SKColor outline = Pixel(page, 18, 50);
        Assert.True(outline.Blue > 200 && outline.Red < 80, $"{outline}");
        Assert.Equal((255, 255, 255), Rgb(Pixel(page, 50, 50)));
        Assert.Equal((255, 255, 255), Rgb(Pixel(page, 5, 50)));
    }

    private static (int, int, int) Rgb(SKColor color) => (color.Red, color.Green, color.Blue);

    private static int CountOf(string text, string value)
    {
        int count = 0;
        for (int index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    [Fact]
    public void Reflected_and_repeated_gradients_match_their_golden()
    {
        byte[] pdf = Placed.Page(content => content.Width(200).Svg(Open +
            """
            <defs>
              <linearGradient id="mirror" x2="0.25" spreadMethod="reflect">
                <stop offset="0" stop-color="#1f77b4"/><stop offset="1" stop-color="#ff7f0e"/>
              </linearGradient>
              <linearGradient id="stripes" x2="0.2" y2="0.2" spreadMethod="repeat">
                <stop offset="0.2" stop-color="#2ca02c"/><stop offset="0.5" stop-color="white"/><stop offset="0.5" stop-color="#d62728"/>
              </linearGradient>
              <radialGradient id="rings" r="0.2" fx="0.6" fy="0.4" spreadMethod="reflect">
                <stop offset="0" stop-color="white"/><stop offset="1" stop-color="#9467bd"/>
              </radialGradient>
              <radialGradient id="targets" gradientUnits="userSpaceOnUse" cx="75" cy="75" r="9" fr="3" spreadMethod="repeat">
                <stop offset="0" stop-color="#8c564b"/><stop offset="1" stop-color="#e377c2" stop-opacity="0.2"/>
              </radialGradient>
            </defs>
            <rect x="5" y="5" width="40" height="40" fill="url(#mirror)"/>
            <rect x="55" y="5" width="40" height="40" fill="url(#stripes)"/>
            <rect x="5" y="55" width="40" height="40" fill="url(#rings)"/>
            <circle cx="75" cy="75" r="20" fill="none" stroke="url(#targets)" stroke-width="8"/>
            </svg>
            """));
        Visual.AssertMatchesGolden("svg-spread", pdf, 0);
    }

    private const string RedBlueStops = """<stop offset="0" stop-color="red"/><stop offset="1" stop-color="blue"/>""";

    [Theory]
    [InlineData("""<linearGradient id="g" gradientUnits="userSpaceOnUse" x2="0.001" spreadMethod="repeat">""" + RedBlueStops + """</linearGradient><rect width="100" height="100" fill="url(#g)"/>""", "repeat")]
    [InlineData("""<radialGradient id="g" gradientUnits="userSpaceOnUse" cx="50" cy="50" r="0.001" spreadMethod="reflect">""" + RedBlueStops + """</radialGradient><rect width="100" height="100" fill="url(#g)"/>""", "reflect")]
    [InlineData("""<linearGradient id="g" gradientUnits="userSpaceOnUse" spreadMethod="reflect" x2="1">""" + RedBlueStops + """</linearGradient><line x2="100" y1="50" y2="50" stroke-width="1000000" stroke="url(#g)"/>""", "reflect")]
    [InlineData("""<radialGradient id="g" gradientUnits="userSpaceOnUse" cx="50" cy="50" r="20" fx="70" spreadMethod="repeat">""" + RedBlueStops + """</radialGradient><rect width="100" height="100" fill="url(#g)"/>""", "repeat")]
    public void A_spread_gradient_with_too_many_stops_over_its_painted_bounds_is_invalid_data(string elements, string spread)
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(Open + elements + "</svg>"));

        Assert.Contains($"spreadMethod=\"{spread}\"", error.Message, StringComparison.Ordinal);
        Assert.Contains("100000 stops", error.Message, StringComparison.Ordinal);
        Assert.Contains("Gradient", error.Message, StringComparison.Ordinal);
        Assert.Contains("id=\"g\"", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_spread_gradient_within_the_limit_lays_out_every_period()
    {
        // 10 000 periods of two stops, under the limit: one stitched function of a segment per period.
        byte[] pdf = Draw($"""<linearGradient id="g" gradientUnits="userSpaceOnUse" x2="0.01" spreadMethod="reflect">{RedBlueStops}</linearGradient><rect width="100" height="100" fill="url(#g)"/>""");

        Assert.Equal(1, CountOf(Text(pdf), "/PatternType 2"));
        Assert.Equal(10_000, CountOf(Text(pdf), "/FunctionType 2"));
    }

    [Fact]
    public void A_spread_gradient_with_a_soft_mask_in_a_PDFA_document_stays_valid()
    {
        byte[] pdf = Document
            .Create(container => container.Page(page => page.Content().Width(50).Svg(Open +
                """
                <linearGradient id="g" x2="0.3" spreadMethod="reflect"><stop stop-color="red"/><stop offset="1" stop-color="blue" stop-opacity="0.3"/></linearGradient>
                <radialGradient id="r" r="0.2" fr="0.05" spreadMethod="repeat"><stop stop-color="white"/><stop offset="1" stop-color="green"/></radialGradient>
                <rect width="100" height="50" fill="url(#g)"/><rect y="50" width="100" height="50" fill="url(#r)"/></svg>
                """)))
            .WithMetadata(new DocumentMetadata { Title = "SVG", CreationDate = DateTimeOffset.UnixEpoch, ModifiedDate = DateTimeOffset.UnixEpoch })
            .WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_2B })
            .GeneratePdf();
        Assets.Save("svg-pdfa-spread.pdf", pdf);

        // veraPDF last: without it, the check skips the test.
        Assert.Empty(PdfValidation.CheckPdfA(pdf, "2b"));
    }

    [Fact]
    public void A_reflected_gradient_mirrors_the_periods_before_its_start_too()
    {
        // t runs from -5 to 5 over the shape, so the first period laid out is an odd one.
        byte[] pdf = Draw($"""<linearGradient id="g" gradientUnits="userSpaceOnUse" x1="50" x2="60" spreadMethod="reflect">{RedBlueStops}</linearGradient><rect width="100" height="100" fill="url(#g)"/>""");

        using SKBitmap page = Visual.Render(pdf, 0);
        Assert.True(IsBlue(Pixel(page, 41, 50)) && IsRed(Pixel(page, 49, 50)), "the period before the start runs blue to red");
        Assert.True(IsRed(Pixel(page, 51, 50)) && IsBlue(Pixel(page, 59, 50)), "the first period runs red to blue");
    }

    [Fact]
    public void A_repeated_radial_gradient_with_its_focal_circle_outside_paints_a_cone()
    {
        // Focal circle (90, 50) r 5, end circle (50, 50) r 10: a cone. On the axis, x = 70 lies on the circle of
        // t = 5/7 and x = 45 on the circle of t = 10/7, which repeat paints as t = 3/7.
        byte[] pdf = Draw($"""<radialGradient id="g" gradientUnits="userSpaceOnUse" cx="50" cy="50" r="10" fx="90" fr="5" spreadMethod="repeat">{RedBlueStops}</radialGradient><rect width="100" height="100" fill="url(#g)"/>""");

        using SKBitmap page = Visual.Render(pdf, 0);
        SKColor near = Pixel(page, 70, 50), far = Pixel(page, 45, 50);
        Assert.True(near.Blue > near.Red, $"t = 5/7: {near}");
        Assert.True(far.Red > far.Blue, $"t = 10/7: {far}");
    }

    [Fact]
    public void A_reflected_radial_gradient_that_shrinks_ends_at_its_circle_of_no_radius()
    {
        // Radius 20 at t = 0 down to 5 at t = 1 and 0 at t = 4/3, the centre: red at 20 units out, blue at 5
        // and at 35 (t = -1, mirrored), and two thirds of the way to blue at the centre (t = 4/3, mirrored).
        byte[] pdf = Draw($"""<radialGradient id="g" gradientUnits="userSpaceOnUse" cx="50" cy="50" r="5" fr="20" spreadMethod="reflect">{RedBlueStops}</radialGradient><rect width="100" height="100" fill="url(#g)"/>""");

        using SKBitmap page = Visual.Render(pdf, 0);
        Assert.True(IsRed(Pixel(page, 70, 50)), $"20 units out: {Pixel(page, 70, 50)}");
        Assert.True(IsBlue(Pixel(page, 85, 50)), $"35 units out: {Pixel(page, 85, 50)}");
        SKColor centre = Pixel(page, 50, 50);
        Assert.True(centre.Blue > centre.Red, $"centre {centre}");
    }

    [Fact]
    public void A_spread_radial_gradient_lays_out_only_the_periods_its_shape_reaches()
    {
        // The circles grow by 0.001 per period from radius 10, so the circle of radius 0 is 10 000 periods in;
        // the thin rectangle 50 to 54 units away reaches only about 4 000 of them.
        byte[] pdf = Draw($"""<radialGradient id="g" gradientUnits="userSpaceOnUse" cx="0" cy="50" r="10.001" fr="10" spreadMethod="repeat">{RedBlueStops}</radialGradient><rect x="50" y="49.9" width="4" height="0.2" fill="url(#g)"/>""");

        Assert.InRange(CountOf(Text(pdf), "/FunctionType 2"), 3_990, 4_010);
    }

    [Fact]
    public void A_spread_radial_gradient_centred_on_a_corner_of_its_shape_paints()
    {
        // The corner at the centre of the circles rounds its equation just below zero.
        byte[] pdf = Draw($"""<radialGradient id="g" cx="0" cy="0" r="0.5" fr="0.2" spreadMethod="repeat">{RedBlueStops}</radialGradient><rect width="100" height="100" fill="url(#g)"/>""");

        Assert.Equal(1, CountOf(Text(pdf), "/ShadingType 3"));
    }

    [Fact]
    public void A_spread_gradient_covers_the_square_cap_of_a_diagonal_stroke()
    {
        // The cap's corner at (15.9, 30) lies past the line's bounds widened by half the stroke width; t = 1.7
        // there, which repeat paints closer to blue than to red.
        byte[] pdf = Draw($"""<linearGradient id="g" gradientUnits="userSpaceOnUse" x2="10" spreadMethod="repeat">{RedBlueStops}</linearGradient><line x1="30" y1="30" x2="70" y2="70" stroke-width="20" stroke-linecap="square" stroke-miterlimit="1" stroke="url(#g)"/>""");

        using SKBitmap page = Visual.Render(pdf, 0);
        SKColor cap = Pixel(page, 17, 30);
        Assert.True(cap.Blue > cap.Red, $"cap corner {cap}");
    }
}
