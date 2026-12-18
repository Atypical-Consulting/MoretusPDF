using System.Text;
using MoretusPDF.Svg;

namespace MoretusPDF.Tests;

/// <summary>SVG text and tspan: characters, whitespace, positions, anchors and fonts.</summary>
public sealed class SvgTextTests
{
    private const string Open = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100">""";

    /// <summary>Lays out the first text element of a 100 x 100 drawing.</summary>
    private static List<SvgPlacedText> Layout(string elements)
    {
        Dictionary<string, SvgNode> ids = new(StringComparer.Ordinal);
        SvgNode root = SvgParser.Load(Open + elements + "</svg>", ids);
        SvgNode text = root.Children.First(child => child.Name == "text");
        SvgRenderer renderer = new(ids, 100, 100);
        SvgStyle style = renderer.Compute(text, renderer.Compute(root, SvgStyle.Initial, out _, out _), out _, out _);
        return renderer.Layout(text, style);
    }

    private static string Characters(SvgPlacedText placed)
    {
        StringBuilder text = new();
        foreach (Drawing.ShapedGlyph glyph in placed.Piece.Glyphs)
        {
            text.Append(char.ConvertFromUtf32(glyph.CodePoint));
        }

        return text.ToString();
    }

    [Fact]
    public void Spaces_collapse_and_the_ends_are_trimmed()
    {
        SvgPlacedText placed = Assert.Single(Layout("""
            <text x="10" y="20">  Hello
              world  </text>
            """));
        Assert.Equal("Hello world", Characters(placed));
        Assert.Equal(10, placed.X, 0.001);
        Assert.Equal(20, placed.Y, 0.001);
    }

    [Fact]
    public void Spaces_collapse_across_tspans()
    {
        List<SvgPlacedText> placed = Layout("""<text>A <tspan fill="red"> B </tspan> C</text>""");
        Assert.Equal(["A ", "B ", "C"], placed.Select(Characters));
    }

    [Fact]
    public void Xml_space_preserve_keeps_every_space()
    {
        SvgPlacedText placed = Assert.Single(Layout("""<text xml:space="preserve"> a  b </text>"""));
        Assert.Equal(" a  b ", Characters(placed));
    }

    [Fact]
    public void A_tspan_continues_where_the_text_before_it_ends()
    {
        List<SvgPlacedText> placed = Layout("""<text x="10" y="30">AB<tspan fill="red">C</tspan>D</text>""");
        Assert.Equal(["AB", "C", "D"], placed.Select(Characters));
        Assert.Equal(10, placed[0].X, 0.001);
        Assert.Equal(placed[0].X + placed[0].Piece.Width, placed[1].X, 0.001);
        Assert.Equal(placed[1].X + placed[1].Piece.Width, placed[2].X, 0.001);
        Assert.All(placed, piece => Assert.Equal(30, piece.Y, 0.001));
    }

    [Fact]
    public void Absolute_and_relative_tspan_positions_move_the_text_position()
    {
        List<SvgPlacedText> placed = Layout("""<text x="10" y="30">A<tspan x="50" y="60">B</tspan><tspan dx="5" dy="-10">C</tspan></text>""");
        Assert.Equal(50, placed[1].X, 0.001);
        Assert.Equal(60, placed[1].Y, 0.001);
        Assert.Equal(50 + placed[1].Piece.Width + 5, placed[2].X, 0.001);
        Assert.Equal(50, placed[2].Y, 0.001);
    }

    [Fact]
    public void Position_lists_place_each_character()
    {
        List<SvgPlacedText> placed = Layout("""<text x="0 10 20" y="5" dy="0 1">abcd</text>""");
        Assert.Equal(["a", "b", "cd"], placed.Select(Characters));
        Assert.Equal(new double[] { 0, 10, 20 }, placed.Select(piece => piece.X));
        Assert.Equal(new double[] { 5, 6, 6 }, placed.Select(piece => piece.Y));
    }

    [Fact]
    public void A_tspan_list_overrides_the_text_list_for_its_own_characters()
    {
        List<SvgPlacedText> placed = Layout("""<text x="0 10 20 30">a<tspan x="50">bc</tspan>d</text>""");
        Assert.Equal(new double[] { 0, 50, 20, 30 }, placed.Select(piece => piece.X));
    }

    [Theory]
    [InlineData("start", 0)]
    [InlineData("middle", 0.5)]
    [InlineData("end", 1)]
    public void Text_anchor_shifts_each_chunk_by_its_advance(string anchor, double fraction)
    {
        List<SvgPlacedText> placed = Layout($"""<text x="50" y="10" text-anchor="{anchor}">Ab<tspan fill="red">cd</tspan><tspan x="20" y="40">e</tspan></text>""");
        double advance = placed[0].Piece.Width + placed[1].Piece.Width;
        Assert.Equal(50 - (fraction * advance), placed[0].X, 0.001);
        Assert.Equal(placed[0].X + placed[0].Piece.Width, placed[1].X, 0.001);
        Assert.Equal(20 - (fraction * placed[2].Piece.Width), placed[2].X, 0.001);
    }

    [Fact]
    public void Font_properties_choose_the_registered_face_and_size()
    {
        List<SvgPlacedText> placed = Layout("""
            <text font-family="'DejaVu Sans', serif" font-size="20">a<tspan font-family="Roboto" font-weight="bold">b</tspan><tspan font-family="Roboto" font-style="italic" font-size="1.5em">c</tspan><tspan style="font-size: 10pt">d</tspan></text>
            """);
        Assert.Equal("DejaVu Sans", placed[0].Piece.Font.Font.FamilyName);
        Assert.Equal(20, placed[0].Piece.Style.Size, 0.001);
        Assert.Equal(700, placed[1].Piece.Font.Font.Weight);
        Assert.True(placed[2].Piece.Font.Font.Italic);
        Assert.Equal(30, placed[2].Piece.Style.Size, 0.001);
        Assert.Equal(10 / 0.75, placed[3].Piece.Style.Size, 0.001);
    }

    [Fact]
    public void Rem_is_relative_to_the_initial_16_unit_size()
    {
        SvgPlacedText placed = Assert.Single(Layout("""<text font-size="40"><tspan font-size="1.5rem">a</tspan></text>"""));
        Assert.Equal(24, placed.Piece.Style.Size, 0.001);
    }

    [Fact]
    public void Text_without_a_family_uses_the_first_registered_family_and_16_units()
    {
        SvgPlacedText placed = Assert.Single(Layout("""<text>a</text>"""));
        Assert.Equal("Roboto", placed.Piece.Font.Font.FamilyName);
        Assert.Equal(16, placed.Piece.Style.Size, 0.001);
    }

    [Fact]
    public void Kerning_and_letter_spacing_come_from_the_text_engine()
    {
        SvgPlacedText plain = Assert.Single(Layout("""<text>AV</text>"""));
        Assert.NotEqual(0, plain.Piece.Glyphs[1].Kern);
        SvgPlacedText spaced = Assert.Single(Layout("""<text letter-spacing="2">AV</text>"""));
        Assert.Equal(plain.Piece.Width + 4, spaced.Piece.Width, 0.001);
    }

    [Fact]
    public void A_character_no_font_has_falls_back_to_a_registered_font_that_has_it()
    {
        List<SvgPlacedText> placed = Layout("""<text font-family="Roboto">a&#x2603;</text>""");
        Assert.Equal("Roboto", placed[0].Piece.Font.Font.FamilyName);
        Assert.Equal("DejaVu Sans", placed[1].Piece.Font.Font.FamilyName);
        Assert.Equal(placed[0].X + placed[0].Piece.Width, placed[1].X, 0.001);
    }

    [Theory]
    [InlineData("""<text><textPath href="#p">a</textPath></text>""", "<textPath>")]
    [InlineData("""<text rotate="10">a</text>""", "rotate")]
    [InlineData("""<text><tspan textLength="20">a</tspan></text>""", "textLength")]
    [InlineData("""<text text-decoration="underline">a</text>""", "text-decoration=\"underline\"")]
    [InlineData("""<text style="font: 12px serif">a</text>""", "font=")]
    [InlineData("""<text dominant-baseline="middle">a</text>""", "dominant-baseline")]
    [InlineData("""<text><rect width="1" height="1"/></text>""", "<rect>")]
    public void Unsupported_text_features_throw_not_supported_naming_them(string elements, string feature)
    {
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => Layout(elements));
        Assert.Contains(feature, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_supported_value_cancels_an_inherited_unsupported_one()
    {
        SvgPlacedText placed = Assert.Single(Layout("""<text text-decoration="underline"><tspan text-decoration="none">a</tspan></text>"""));
        Assert.Equal("a", Characters(placed));
    }

    [Fact]
    public void An_invalid_font_weight_names_the_tspan()
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Layout("""<text><tspan id="t" font-weight="heavy">a</tspan></text>"""));
        Assert.Contains("heavy", error.Message, StringComparison.Ordinal);
        Assert.Contains("(in <tspan id=\"t\">)", error.Message, StringComparison.Ordinal);
    }
}
