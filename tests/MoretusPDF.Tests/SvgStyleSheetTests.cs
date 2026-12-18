using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>SVG style elements: the selector subset, the cascade and what is refused.</summary>
public sealed class SvgStyleSheetTests
{
    private const string Open = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100">""";

    private static byte[] Draw(string elements)
    {
        byte[] pdf = Placed.Page(content => content.Width(100).Svg(Open + elements + "</svg>"));
        Assets.Save(Assets.ForCase("svg-style-sheet.pdf", elements), pdf);
        return pdf;
    }

    private static string Color(string elements) => Assert.Single(Placed.Rects(Draw(elements))).Color;

    [Theory]
    [InlineData("rect { fill: red }", """class="a" id="r" """, "#FF0000")]
    [InlineData(".a { fill: blue }", """class="a" """, "#0000FF")]
    [InlineData(".b { fill: blue }", """class="a  b" """, "#0000FF")]
    [InlineData("#r { fill: lime }", """id="r" """, "#00FF00")]
    [InlineData("rect.a#r { fill: lime }", """class="a" id="r" """, "#00FF00")]
    [InlineData(".a.b { fill: lime }", """class="b a" """, "#00FF00")]
    [InlineData("circle, rect { fill: lime }", "", "#00FF00")]
    [InlineData("circle { fill: lime } .x { fill: red }", """class="a" """, "#000000")]
    public void Element_class_and_id_selectors_style_the_elements_they_match(string sheet, string attributes, string color) =>
        Assert.Equal(color, Color($"""<style>{sheet}</style><rect {attributes}width="10" height="10"/>"""));

    [Theory]
    [InlineData(".a { fill: blue }", """fill="red" """, "#0000FF")]
    [InlineData(".a { fill: blue }", """style="fill: lime" """, "#00FF00")]
    [InlineData(".a { fill: blue !important }", """style="fill: lime" """, "#0000FF")]
    [InlineData(".a { fill: blue !important }", """style="fill: lime ! important" """, "#00FF00")]
    [InlineData("#r { fill: lime } .a { fill: blue } rect { fill: red }", "", "#00FF00")]
    [InlineData("rect.a { fill: lime } .a { fill: blue }", "", "#00FF00")]
    [InlineData(".a { fill: blue } .a { fill: lime }", "", "#00FF00")]
    [InlineData(".a { fill: blue !important } #r { fill: lime }", "", "#0000FF")]
    [InlineData(".a { fill: blue; fill: lime }", "", "#00FF00")]
    public void The_cascade_orders_attributes_specificity_source_order_inline_style_and_important(string sheet, string attributes, string color) =>
        Assert.Equal(color, Color($"""<style>{sheet}</style><rect class="a" id="r" {attributes}width="10" height="10"/>"""));

    [Fact]
    public void A_sheet_anywhere_applies_to_the_whole_document_and_inherits()
    {
        Assert.Equal("#0000FF", Color("""<g class="g"><rect width="10" height="10"/></g><defs><style>.g { fill: blue }</style></defs>"""));
    }

    [Theory]
    [InlineData(".g { fill: blue }", "#0000FF")]
    [InlineData("rect { fill: red } .g { fill: blue }", "#FF0000")]
    [InlineData(".g { fill: blue !important } rect { fill: red }", "#FF0000")]
    public void A_rule_on_the_element_beats_what_it_inherits_from_a_matched_parent(string sheet, string color) =>
        Assert.Equal(color, Color($"""<style>{sheet}</style><g class="g"><rect width="10" height="10"/></g>"""));

    [Fact]
    public void Comments_cdata_and_html_comment_tokens_are_read_as_css()
    {
        Assert.Equal("#0000FF", Color("""
            <style type="text/css"><![CDATA[
              <!-- /* a { fill: red } */ .a { fill : blue ; } -->
            ]]></style>
            <rect class="a" width="10" height="10"/>
            """));
    }

    [Fact]
    public void A_sheet_styles_gradient_stops_and_text()
    {
        byte[] pdf = Draw("""
            <style>.s { stop-color: lime } text { font-size: 20px; fill: #0000ff } .big { font-size: 30px }</style>
            <linearGradient id="g"><stop class="s"/></linearGradient>
            <rect width="10" height="10" fill="url(#g)"/>
            <text y="50">A<tspan class="big">B</tspan></text>
            """);

        IReadOnlyList<UglyToad.PdfPig.Content.Letter> letters = Pdf.Letters(pdf);
        Assert.Equal(20, letters[0].PointSize, 0.05);
        Assert.Equal(30, letters[1].PointSize, 0.05);
        Assert.Equal((0d, 0d, 1d), letters[0].Color.ToRGBValues());
        Assert.Equal("#00FF00", Assert.Single(Placed.Rects(pdf)).Color);
    }

    [Theory]
    [InlineData("g rect { fill: red }", "g rect")]
    [InlineData("g > rect { fill: red }", "g > rect")]
    [InlineData("rect + rect { fill: red }", "rect + rect")]
    [InlineData("rect ~ rect { fill: red }", "rect ~ rect")]
    [InlineData("[fill] { fill: red }", "[fill]")]
    [InlineData("rect:first-child { fill: red }", "rect:first-child")]
    [InlineData("* { fill: red }", "*")]
    [InlineData(".a, a:hover { fill: red }", "a:hover")]
    [InlineData("@media print { rect { fill: red } }", "@media")]
    [InlineData("@import url(more.css);", "@import")]
    [InlineData("@font-face { font-family: x }", "@font-face")]
    [InlineData("rect. { fill: red }", "rect.")]
    [InlineData(".a# { fill: red }", ".a#")]
    [InlineData("text { dx: 5 }", "dx")]
    public void Unsupported_selectors_and_at_rules_throw_not_supported_naming_them(string sheet, string feature)
    {
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => SvgImage.FromText(Open + $"<style>{sheet}</style></svg>"));
        Assert.Contains(feature, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""<style type="text/xsl">x</style>""", "text/xsl")]
    [InlineData("""<style media="print">rect { fill: red }</style>""", "print")]
    [InlineData("""<style>rect { width: 50px }</style><rect width="10" height="10"/>""", "width")]
    public void Unsupported_sheet_types_media_and_geometry_properties_throw_not_supported_naming_them(string elements, string feature)
    {
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => SvgImage.FromText(Open + elements + "</svg>"));
        Assert.Contains(feature, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(".a { fill: red", "{")]
    [InlineData(".a fill: red }", "}")]
    [InlineData(".a { b { fill: red } }", "{")]
    public void A_malformed_sheet_throws_invalid_data_naming_the_style_element(string sheet, string part)
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(Open + $"""<style id="s">{sheet}</style></svg>"""));
        Assert.Contains(part, error.Message, StringComparison.Ordinal);
        Assert.Contains("(in <style id=\"s\">)", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_style_element_in_a_pattern_does_not_hide_the_tile_it_inherits()
    {
        byte[] pdf = Draw("""
            <pattern id="p1" width="10" height="10" patternUnits="userSpaceOnUse"><rect width="10" height="10" fill="lime"/></pattern>
            <pattern id="p2" href="#p1"><style>.a { fill: red }</style></pattern>
            <rect width="10" height="10" fill="url(#p2)"/>
            """);

        // The tile is p1's lime square, not p2's empty content.
        using SkiaSharp.SKBitmap page = Visual.Render(pdf, 0);
        SkiaSharp.SKColor pixel = page.GetPixel((int)(25 * Visual.Dpi / 72.0), (int)(25 * Visual.Dpi / 72.0));
        Assert.Equal((0, 255, 0), (pixel.Red, pixel.Green, pixel.Blue));
    }

    [Fact]
    public void Too_many_selectors_throw_invalid_data()
    {
        string rules = string.Concat(Enumerable.Range(0, 10_001).Select(index => $".c{index} {{ fill: red }} "));
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(Open + $"<style>{rules}</style></svg>"));
        Assert.Contains("10000 selectors", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_sheet_with_too_many_matches_throws_invalid_data()
    {
        string rules = string.Concat(Enumerable.Repeat(".a { fill: red } ", 2_000));
        string rects = string.Concat(Enumerable.Repeat("""<rect class="a" width="1" height="1"/>""", 1_000));
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(Open + $"<style>{rules}</style><g>{rects}</g></svg>"));
        Assert.Contains("style sheet", error.Message, StringComparison.Ordinal);
    }
}
