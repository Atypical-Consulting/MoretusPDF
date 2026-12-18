using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>Presentation attributes, inline styles, transforms, strokes and opacity.</summary>
public sealed class SvgStyleTests
{
    private const string Open = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100">""";

    /// <summary>Draws the elements in a 100 x 100 viewBox at 1 pt per unit, at the content origin (20, 20).</summary>
    private static byte[] Draw(string elements, string name = "svg-style.pdf")
    {
        byte[] pdf = Placed.Page(content => content.Width(100).Svg(Open + elements + "</svg>"));
        Assets.Save(Assets.ForCase(name, elements), pdf);
        return pdf;
    }

    private static PlacedRect Single(string elements) => Assert.Single(Placed.Rects(Draw(elements)));

    private static string FormDictionary(byte[] pdf) =>
        Assert.Single(RawPdf.Streams(pdf), s => s.Dictionary.Contains("/Subtype /Form", StringComparison.Ordinal)).Dictionary;

    private static void AssertBox(PlacedRect rect, double left, double top, double width, double height)
    {
        Assert.Equal(20 + left, rect.Left, 0.05);
        Assert.Equal(20 + top, rect.Top, 0.05);
        Assert.Equal(width, rect.Width, 0.05);
        Assert.Equal(height, rect.Height, 0.05);
    }

    [Theory]
    [InlineData("""<g fill="#00ff00"><rect width="10" height="10"/></g>""", "#00FF00")]
    [InlineData("""<g fill="red"><g><rect width="10" height="10"/></g></g>""", "#FF0000")]
    [InlineData("""<rect width="10" height="10" fill="red" style="fill: blue"/>""", "#0000FF")]
    [InlineData("""<g style="fill:#0000ff;stroke:none;"><rect width="10" height="10" fill="red"/></g>""", "#FF0000")]
    [InlineData("""<rect width="10" height="10" fill="rgb(255, 128, 0)"/>""", "#FF8000")]
    [InlineData("""<rect width="10" height="10" fill="rgb(100%,0%,50%)"/>""", "#FF0080")]
    [InlineData("""<rect width="10" height="10" fill="rgb(0 0 255 / 50%)"/>""", "#0000FF")]
    [InlineData("""<rect width="10" height="10" fill="hsl(120, 100%, 50%)"/>""", "#00FF00")]
    [InlineData("""<rect width="10" height="10" fill="#0F0"/>""", "#00FF00")]
    [InlineData("""<rect width="10" height="10" fill="DarkOrange"/>""", "#FF8C00")]
    [InlineData("""<g color="#123456"><rect width="10" height="10" fill="currentColor"/></g>""", "#123456")]
    [InlineData("""<g fill="currentColor" color="red"><rect width="10" height="10" color="blue"/></g>""", "#0000FF")]
    [InlineData("""<g fill="red"><rect width="10" height="10" fill="inherit"/></g>""", "#FF0000")]
    public void Fill_comes_from_the_attribute_the_style_or_the_parent(string elements, string color) =>
        Assert.Equal(color, Single(elements).Color);

    [Theory]
    [InlineData("""<rect x="10" y="10" width="20" height="10" transform="rotate(90 50 50)"/>""", 80, 10, 10, 20)]
    [InlineData("""<rect width="10" height="5" transform="translate(10,20) scale(2)"/>""", 10, 20, 20, 10)]
    [InlineData("""<rect width="10" height="5" transform="translate(10) scale(2 3)"/>""", 10, 0, 20, 15)]
    [InlineData("""<rect width="10" height="10" transform="matrix(1 0 0 1 5 5)"/>""", 5, 5, 10, 10)]
    [InlineData("""<rect width="10" height="10" transform="skewX(45)"/>""", 0, 0, 20, 10)]
    [InlineData("""<rect width="10" height="10" transform="skewY(45)"/>""", 0, 0, 10, 20)]
    [InlineData("""<g transform="translate(50 50)"><rect width="10" height="10" transform="rotate(180)"/></g>""", 40, 40, 10, 10)]
    [InlineData("""<g transform="scale(2)"><g transform="translate(5,5)"><rect width="10" height="10"/></g></g>""", 10, 10, 20, 20)]
    public void Transforms_compose_from_the_outside_in(string elements, double left, double top, double width, double height) =>
        AssertBox(Single(elements), left, top, width, height);

    [Theory]
    [InlineData("""<rect width="10" height="10" display="none"/>""")]
    [InlineData("""<g style="display:none"><rect width="10" height="10"/></g>""")]
    [InlineData("""<rect width="10" height="10" visibility="hidden"/>""")]
    [InlineData("""<rect width="10" height="10" fill="none"/>""")]
    [InlineData("""<rect width="10" height="10" fill="transparent"/>""")]
    [InlineData("""<rect width="10" height="10" fill-opacity="0"/>""")]
    [InlineData("""<rect width="10" height="10" fill="none" stroke="red" stroke-width="0"/>""")]
    [InlineData("""<rect width="10" height="10" fill="none" stroke="none"/>""")]
    public void Hidden_or_unpainted_shapes_draw_nothing(string elements)
    {
        byte[] pdf = Draw(elements);
        Assert.Empty(Placed.Rects(pdf));
        Assert.DoesNotContain(RawPdf.Streams(pdf), s => s.Dictionary.Contains("/Subtype /Form", StringComparison.Ordinal) && s.Data.Length > 60);
    }

    [Fact]
    public void The_root_svg_presentation_attributes_are_inherited()
    {
        byte[] pdf = Placed.Page(content => content.Width(100).Svg(
            """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100" fill="none" stroke="currentColor" color="#00ff00"><rect width="10" height="10"/><circle cx="50" cy="50" r="5" fill="blue"/></svg>"""));
        PlacedRect rect = Assert.Single(Placed.Rects(pdf));
        Assert.Equal("#0000FF", rect.Color);
        string form = System.Text.Encoding.ASCII.GetString(Assert.Single(RawPdf.Streams(pdf), s => s.Dictionary.Contains("/Subtype /Form", StringComparison.Ordinal)).Data);
        Assert.Contains("0 1 0 RG", form, StringComparison.Ordinal);
    }

    [Fact]
    public void A_visible_child_of_a_hidden_group_is_drawn()
    {
        PlacedRect rect = Single("""<g visibility="hidden"><rect width="10" height="10"/><rect x="20" width="5" height="5" visibility="visible"/></g>""");
        AssertBox(rect, 20, 0, 5, 5);
    }

    [Fact]
    public void Opacity_becomes_a_graphics_state_in_the_forms_own_resources()
    {
        byte[] pdf = Draw("""<rect width="10" height="10" opacity="0.5"/><rect x="20" width="10" height="10" fill="#ff000080"/><rect x="40" width="10" height="10"/>""");
        string form = FormDictionary(pdf);
        Assert.Contains("/ExtGState", form, StringComparison.Ordinal);
        Assert.Contains("/ca 0.5 ", form, StringComparison.Ordinal);
        Assert.Contains("/ca 0.502", form, StringComparison.Ordinal);
        Assert.Equal(3, Placed.Rects(pdf).Count);
        Placed.AssertBalancedGraphicsState(pdf);
    }

    [Fact]
    public void Group_opacity_paints_the_group_once_and_shapes_keep_their_own_opacity()
    {
        byte[] pdf = Draw("""<g opacity="0.5"><rect width="10" height="10" fill-opacity="0.5" stroke="black" stroke-opacity="0.8"/></g>""");
        string file = System.Text.Encoding.Latin1.GetString(pdf);
        Assert.Contains("/ca 0.5 /CA 0.5 >>", file, StringComparison.Ordinal);
        Assert.Contains("/ca 0.5 /CA 0.8 >>", file, StringComparison.Ordinal);
    }

    [Fact]
    public void Fill_and_stroke_on_one_shape_paint_both()
    {
        byte[] pdf = Draw("""<rect x="10" y="10" width="20" height="20" fill="yellow" stroke="#800000" stroke-width="4" stroke-linecap="square" stroke-miterlimit="8"/><line x2="50" stroke="red" stroke-linejoin="round"/>""");
        PlacedRect rect = Assert.Single(Placed.Rects(pdf));
        Assert.Equal("#FFFF00", rect.Color);
        string content = System.Text.Encoding.ASCII.GetString(Assert.Single(RawPdf.Streams(pdf), s => s.Dictionary.Contains("/Subtype /Form", StringComparison.Ordinal)).Data);
        Assert.Contains("4 w", content, StringComparison.Ordinal);
        Assert.Contains("2 J", content, StringComparison.Ordinal);
        Assert.Contains("1 j", content, StringComparison.Ordinal);
        Assert.Contains("8 M", content, StringComparison.Ordinal);
        Assert.Contains("\nB\n", content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("rotate(")]
    [InlineData("rotate(10")]
    [InlineData("spin(10)")]
    [InlineData("matrix(1 2 3)")]
    [InlineData("translate(1e7)")]
    public void Broken_transforms_throw_invalid_data(string transform) =>
        Assert.Throws<InvalidDataException>(() => Draw($"""<rect width="10" height="10" transform="{transform}"/>"""));

    [Theory]
    [InlineData("rgb(1,2)")]
    [InlineData("#12345")]
    [InlineData("notacolour")]
    public void Broken_colours_throw_invalid_data(string color) =>
        Assert.Throws<InvalidDataException>(() => Draw($"""<rect width="10" height="10" fill="{color}"/>"""));

    [Fact]
    public void An_even_odd_donut_matches_its_golden()
    {
        byte[] pdf = Placed.Page(content => content.Width(200).Svg(Open +
            """
            <path fill-rule="evenodd" fill="#2ca02c" d="M10 10h80v80h-80z M30 30h40v40h-40z"/>
            <g style="fill-rule:nonzero" fill="#9467bd"><path d="M10 92h80v6h-80z"/></g>
            </svg>
            """));
        Visual.AssertMatchesGolden("svg-evenodd", pdf, 0);
    }

    [Fact]
    public void Dashes_caps_and_joins_match_their_golden()
    {
        byte[] pdf = Placed.Page(content => content.Width(200).Svg(Open +
            """
            <g fill="none" stroke="#1f77b4" stroke-width="4">
              <line x1="10" y1="10" x2="90" y2="10" stroke-dasharray="4 2" stroke-linecap="round"/>
              <line x1="10" y1="25" x2="90" y2="25" stroke-dasharray="5,3,1" stroke-dashoffset="2"/>
              <line x1="10" y1="40" x2="90" y2="40" stroke-linecap="square"/>
              <polyline points="10,90 30,55 50,90" stroke-linejoin="round"/>
              <polyline points="55,90 70,55 85,90" stroke-linejoin="bevel" style="stroke: #d62728; stroke-width: 6"/>
            </g>
            </svg>
            """));
        Visual.AssertMatchesGolden("svg-dashes", pdf, 0);
    }

    [Fact]
    public void A_translucent_svg_in_a_PDFA_document_gets_a_transparency_group()
    {
        static byte[] Make(string shape) => Document
            .Create(container => container.Page(page => page.Content().Width(50).Svg(
                """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 10">""" + shape + "</svg>")))
            .WithMetadata(new DocumentMetadata { Title = "SVG", CreationDate = DateTimeOffset.UnixEpoch, ModifiedDate = DateTimeOffset.UnixEpoch })
            .WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_2B })
            .GeneratePdf();

        byte[] translucent = Make("""<rect width="10" height="10" fill="red" fill-opacity="0.5"/>""");
        byte[] opaque = Make("""<rect width="10" height="10" fill="red"/>""");
        Assets.Save("svg-pdfa-translucent.pdf", translucent);
        Assert.Contains("/Group << /Type /Group /S /Transparency /CS /DeviceRGB >>", System.Text.Encoding.Latin1.GetString(translucent), StringComparison.Ordinal);
        Assert.DoesNotContain("/Transparency", System.Text.Encoding.Latin1.GetString(opaque), StringComparison.Ordinal);

        // veraPDF last: without it, the check skips the test.
        Assert.Empty(PdfValidation.CheckPdfA(opaque, "2b"));
        Assert.Empty(PdfValidation.CheckPdfA(translucent, "2b"));
    }
}
