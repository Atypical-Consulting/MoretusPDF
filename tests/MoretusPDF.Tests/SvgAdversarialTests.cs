using System.Diagnostics;
using System.Globalization;
using System.Text;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>Hostile SVG fails fast with InvalidDataException; unsupported features fail with NotSupportedException naming them.</summary>
public sealed class SvgAdversarialTests
{
    private const string Open = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100">""";

    private static string Nested(int depth) =>
        Open + string.Concat(Enumerable.Repeat("<g>", depth)) + "<rect width=\"1\" height=\"1\"/>" + string.Concat(Enumerable.Repeat("</g>", depth)) + "</svg>";

    /// <summary>Five levels of ten uses each: 100 000 expansions of the innermost element.</summary>
    private static string Exponential(string leaf)
    {
        StringBuilder svg = new(Open + "<defs>" + leaf);
        string previous = "l0";
        for (int level = 1; level <= 5; level++)
        {
            svg.Append(CultureInfo.InvariantCulture, $"<g id=\"l{level}\">");
            for (int i = 0; i < 10; i++)
            {
                svg.Append(CultureInfo.InvariantCulture, $"<use href=\"#{previous}\"/>");
            }

            svg.Append("</g>");
            previous = string.Create(CultureInfo.InvariantCulture, $"l{level}");
        }

        return svg.Append("</defs><use href=\"#l5\"/></svg>").ToString();
    }

    /// <summary>A chain of distinct uses, each referencing the next: deep recursion without a cycle.</summary>
    private static string UseChain(int length)
    {
        StringBuilder svg = new(Open + "<defs>");
        for (int i = 1; i < length; i++)
        {
            svg.Append(CultureInfo.InvariantCulture, $"<use id=\"u{i}\" href=\"#u{i + 1}\"/>");
        }

        return svg.Append(CultureInfo.InvariantCulture, $"<rect id=\"u{length}\" width=\"1\" height=\"1\"/></defs><use href=\"#u1\"/></svg>").ToString();
    }

    public static TheoryData<string, string> Hostile => new()
    {
        {
            """
            <?xml version="1.0"?>
            <!DOCTYPE svg [<!ENTITY a "aaaaaaaaaa"><!ENTITY b "&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;"><!ENTITY c "&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;"><!ENTITY d "&c;&c;&c;&c;&c;&c;&c;&c;&c;&c;"><!ENTITY e "&d;&d;&d;&d;&d;&d;&d;&d;&d;&d;"><!ENTITY f "&e;&e;&e;&e;&e;&e;&e;&e;&e;&e;"><!ENTITY g "&f;&f;&f;&f;&f;&f;&f;&f;&f;&f;"><!ENTITY h "&g;&g;&g;&g;&g;&g;&g;&g;&g;&g;"><!ENTITY i "&h;&h;&h;&h;&h;&h;&h;&h;&h;&h;">]>
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1 1"><desc>&i;</desc></svg>
            """,
            "XML"
        },
        {
            """
            <!DOCTYPE svg [<!ENTITY secret SYSTEM "file:///etc/passwd">]>
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1 1"><desc>&secret;</desc></svg>
            """,
            "XML"
        },
        { Nested(300), "256" },
        { Exponential("""<rect id="l0" width="1" height="1"/>"""), "10000 shapes" },
        { Exponential("""<g id="l0"/>"""), "elements" },
        { Open + """<path d="M 0 0 L NaN 0"/></svg>""", "path data" },
        { Open + """<path d="M 0 0 L 1e300 0"/></svg>""", "1e300" },
        { Open + """<path d="M 0 0 L 10 0" transform="scale(1000000)"/></svg>""", "out of range" },
        { Open + """<rect width="1e9" height="1"/></svg>""", "out of range" },
        { Open + """<rect width="10" height="10" stroke="red" stroke-width="1e8"/></svg>""", "out of range" },
        { UseChain(50_000), "nest deeper" },
        { Open + """<use href="http://example.com/a.svg#a"/></svg>""", "http://example.com" },
        { Open + """<defs><g id="a"><use href="#b"/></g><g id="b"><use href="#a"/></g></defs><use href="#a"/></svg>""", "cycle" },
        { Open + """<g><rect width="10" height="10"></g></svg>""", "XML" },
        { Open + """<rect width="10""", "XML" },
        { Open + string.Concat(Enumerable.Repeat("""<g opacity="0.5"/>""", 10_001)) + "</svg>", "10000 transparency groups" },
    };

    [Theory]
    [InlineData("""<path id="p" d="M0 0 L5"/>""", "<path id=\"p\">", "L5")]
    [InlineData("""<rect width="10" height="abc"/>""", "<rect>", "abc")]
    [InlineData("""<rect width="10" height="10" fill="#12345"/>""", "<rect>", "#12345")]
    [InlineData("""<g id="outer"><circle r="5" transform="rotate("/></g>""", "<circle>", "rotate(")]
    [InlineData("""<polygon points="1 2 3"/>""", "<polygon>", "1 2 3")]
    [InlineData("""<rect width="10" height="10" stroke="red" stroke-dasharray="1e300"/>""", "<rect>", "1e300")]
    [InlineData("""<g transform="scale(1000)"><rect id="big" width="5000" height="10"/></g>""", "<rect id=\"big\">", "5000")]
    [InlineData("""<clipPath id="c"><rect id="k" width="x" height="5"/></clipPath><rect width="10" height="10" clip-path="url(#c)"/>""", "<rect id=\"k\">", "'x'")]
    [InlineData("""<clipPath id="c" transform="skewX("><rect width="5" height="5"/></clipPath><rect width="10" height="10" clip-path="url(#c)"/>""", "<clipPath id=\"c\">", "skewX(")]
    [InlineData("""<symbol id="s" viewBox="0 0 -1 1"/><use href="#s"/>""", "<symbol id=\"s\">", "0 0 -1 1")]
    [InlineData("""<rect width="10" height="10" clip-path="url(#missing)"/>""", "<rect>", "#missing")]
    public void Invalid_data_names_the_element_and_the_offending_value(string elements, string element, string value)
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(Open + elements + "</svg>"));
        Assert.Contains($"(in {element})", error.Message, StringComparison.Ordinal);
        Assert.Contains(value, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("<g id=\"outer\">", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 0 10"/>""", "0 0 0 10")]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" width="10" height="-1"/>""", "-1")]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 10" preserveAspectRatio="bogus"/>""", "bogus")]
    public void Invalid_data_on_the_root_names_the_svg_element(string svg, string value)
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(svg));
        Assert.Contains("(in <svg>)", error.Message, StringComparison.Ordinal);
        Assert.Contains(value, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Hostile))]
    public void Hostile_input_throws_invalid_data_within_a_second(string svg, string message)
    {
        Stopwatch watch = Stopwatch.StartNew();
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(svg));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"took {watch.Elapsed}");
        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""<text x="10" y="10">Hello</text>""", "<text>")]
    [InlineData("""<g><tspan>Hello</tspan></g>""", "<tspan>")]
    [InlineData("""<image href="logo.png" width="10" height="10"/>""", "<image>")]
    [InlineData("""<foreignObject width="10" height="10"/>""", "<foreignObject>")]
    [InlineData("""<switch><rect width="10" height="10"/></switch>""", "<switch>")]
    [InlineData("""<svg width="10" height="10"/>""", "<svg>")]
    [InlineData("""<blink/>""", "<blink>")]
    [InlineData("""<linearGradient id="g"/><rect width="10" height="10" fill="url(#g)"/>""", "<linearGradient>")]
    [InlineData("""<defs><radialGradient id="g"/></defs><rect width="10" height="10" style="stroke: url(#g) red"/>""", "<radialGradient>")]
    [InlineData("""<pattern id="p"/><rect width="10" height="10" fill="url(#p)"/>""", "<pattern>")]
    [InlineData("""<filter id="f"/><rect width="10" height="10" filter="url(#f)"/>""", "filter")]
    [InlineData("""<mask id="m"/><rect width="10" height="10" mask="url(#m)"/>""", "mask")]
    [InlineData("""<marker id="m"/><path d="M0 0L10 10" marker-end="url(#m)"/>""", "marker-end")]
    [InlineData("""<style>rect { fill: red }</style><rect class="x" width="10" height="10"/>""", "<style>")]
    [InlineData("""<rect width="10" height="10"><animate attributeName="x" to="5"/></rect>""", "<animate>")]
    [InlineData("""<script>alert(1)</script>""", "<script>")]
    public void Unsupported_features_throw_not_supported_naming_them(string elements, string feature)
    {
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => SvgImage.FromText(Open + elements + "</svg>"));
        Assert.Contains(feature, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Icon_set_markup_with_a_doctype_and_classes_draws()
    {
        const string Icon = """
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE svg PUBLIC "-//W3C//DTD SVG 1.1//EN" "http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd">
            <svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" fill="currentColor" class="bi bi-square" viewBox="0 0 16 16"><path class="part" d="M0 0h16v16H0z"/></svg>
            """;
        byte[] pdf = Placed.Page(content => content.Width(32).Svg(Icon));
        Assets.Save("svg-icon-doctype.pdf", pdf);

        PlacedRect rect = Assert.Single(Placed.Rects(pdf));
        Assert.Equal(32, rect.Width, 0.01);
        Assert.Equal("#000000", rect.Color);
    }

    [Fact]
    public void Overlapping_clip_children_clip_to_their_union_even_with_an_even_odd_rule()
    {
        byte[] pdf = Placed.Page(content => content.Width(100).Svg(Open +
            """<clipPath id="c"><circle cx="40" cy="50" r="30" clip-rule="evenodd"/><circle cx="60" cy="50" r="30" clip-rule="evenodd"/></clipPath><rect width="100" height="100" clip-path="url(#c)"/></svg>"""));
        Assets.Save("svg-clip-union.pdf", pdf);

        string form = Encoding.ASCII.GetString(Assert.Single(RawPdf.Streams(pdf), s => s.Dictionary.Contains("/Subtype /Form", StringComparison.Ordinal)).Data);
        Assert.Contains("W n", form, StringComparison.Ordinal);
        Assert.DoesNotContain("W* n", form, StringComparison.Ordinal);
    }

    [Fact]
    public void Non_rendering_and_editor_content_is_ignored()
    {
        byte[] pdf = Placed.Page(content => content.Width(100).Svg(
            """
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:inkscape="http://www.inkscape.org/namespaces/inkscape"
                 xmlns:sodipodi="http://sodipodi.sourceforge.net/DTD/sodipodi-0.dtd" xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"
                 viewBox="0 0 100 100" inkscape:version="1.3">
              <title>Logo</title>
              <desc>A square</desc>
              <metadata><rdf:RDF><rdf:Description about="x"/></rdf:RDF></metadata>
              <sodipodi:namedview pagecolor="#ffffff"><inkscape:grid/></sodipodi:namedview>
              <linearGradient id="unused"/>
              <g inkscape:label="Layer 1" inkscape:groupmode="layer"><rect width="10" height="10" fill="red" sodipodi:nodetypes="cccc"/></g>
            </svg>
            """));
        Assets.Save("svg-editor.pdf", pdf);

        Assert.Equal("#FF0000", Assert.Single(Placed.Rects(pdf)).Color);
    }

    [Fact]
    public void Image_rejects_svg_and_points_to_svg()
    {
        byte[] svg = Encoding.UTF8.GetBytes(Open + "</svg>");
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => Placed.Page(content => content.Image(svg)));
        Assert.Contains("Svg(", error.Message, StringComparison.Ordinal);
    }
}
