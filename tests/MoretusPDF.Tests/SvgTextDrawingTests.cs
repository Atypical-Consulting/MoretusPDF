using System.Text;
using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

/// <summary>SVG text drawn through MoretusPDF's fonts: placement, paint, encoding and PDF/A.</summary>
public sealed class SvgTextDrawingTests
{
    private const string Open = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100">""";

    /// <summary>Draws the elements in a 100 x 100 viewBox at 1 pt per unit, at the content origin (20, 20) of a 300 x 400 page.</summary>
    private static byte[] Draw(string elements, string name = "svg-text.pdf")
    {
        byte[] pdf = Placed.Page(content => content.Width(100).Svg(Open + elements + "</svg>"));
        Assets.Save(Assets.ForCase(name, elements), pdf);
        Placed.AssertBalancedGraphicsState(pdf);
        return pdf;
    }

    private static string Text(byte[] pdf) => Encoding.Latin1.GetString(pdf);

    private static string Contents(byte[] pdf) => string.Join("\n", RawPdf.Streams(pdf).Select(s => Encoding.Latin1.GetString(s.Data)));

    private static int CountOf(string text, string value)
    {
        int count = 0;
        for (int at = text.IndexOf(value, StringComparison.Ordinal); at >= 0; at = text.IndexOf(value, at + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    [Fact]
    public void Text_is_drawn_with_the_registered_font_where_the_svg_places_it()
    {
        byte[] pdf = Draw("""<text x="10" y="50" font-size="20" fill="#ff0000">Hi</text>""");

        IReadOnlyList<Letter> letters = Pdf.Letters(pdf);
        Assert.Equal("Hi", string.Concat(letters.Select(letter => letter.Value)));
        Letter h = letters[0];
        Assert.EndsWith("+Roboto-Regular", h.FontName, StringComparison.Ordinal);
        Assert.Equal(30, h.StartBaseLine.X, 0.05);
        Assert.Equal(400 - 70, h.StartBaseLine.Y, 0.05);
        Assert.Equal(20, h.PointSize, 0.05);
        Assert.Equal((1d, 0d, 0d), h.Color.ToRGBValues());
        Assert.True(letters[1].StartBaseLine.X > h.EndBaseLine.X - 0.05);
    }

    [Fact]
    public void A_middle_anchor_centres_the_text_on_its_x()
    {
        byte[] pdf = Draw("""<text x="50" y="50" text-anchor="middle">Centred</text>""");

        IReadOnlyList<Letter> letters = Pdf.Letters(pdf);
        double left = letters[0].StartBaseLine.X - 20;
        double right = letters[^1].EndBaseLine.X - 20;
        Assert.Equal(50, (left + right) / 2, 0.1);
    }

    [Fact]
    public void Text_placement_follows_use_offsets_and_the_view_box_scale()
    {
        byte[] used = Draw("""<defs><text id="t" x="5" y="20">Hi</text></defs><use href="#t" x="30" y="10"/>""");
        Letter h = Pdf.Letters(used)[0];
        Assert.Equal(20 + 35, h.StartBaseLine.X, 0.05);
        Assert.Equal(400 - (20 + 30), h.StartBaseLine.Y, 0.05);

        byte[] scaled = Placed.Page(content => content.Width(100).Svg("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 50 50"><text x="5" y="25" font-size="10">A</text></svg>"""));
        Assets.Save("svg-text-scaled.pdf", scaled);
        Letter a = Pdf.Letters(scaled)[0];
        Assert.Equal(20, a.PointSize, 0.05);
        Assert.Equal(20 + 10, a.StartBaseLine.X, 0.05);
        Assert.Equal(400 - (20 + 50), a.StartBaseLine.Y, 0.05);
    }

    [Fact]
    public void Rotated_text_turns_with_its_transform()
    {
        Letter a = Pdf.Letters(Draw("""<text x="50" y="50" transform="rotate(90 50 50)">AAA</text>"""))[^1];

        // Rotated by 90 degrees clockwise on the page (y down), so the baseline runs down the page.
        Assert.Equal(70, a.StartBaseLine.X, 0.05);
        Assert.True(a.StartBaseLine.Y < 400 - 70 - 1);
    }

    [Fact]
    public void Text_matches_its_golden()
    {
        byte[] pdf = Placed.Page(content => content.Width(200).Svg("""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 200 100">
            <style>
              .title { font-size: 22px; font-weight: bold; fill: #1f77b4 }
              text.note { font-size: 11px; fill: #555 }
              #warm { fill: url(#sunset) }
            </style>
            <linearGradient id="sunset"><stop offset="0" stop-color="#ff7f0e"/><stop offset="1" stop-color="#d62728"/></linearGradient>
            <line x1="100" y1="0" x2="100" y2="100" stroke="#ddd"/>
            <text x="100" y="28" text-anchor="middle" class="title">Moretus <tspan font-style="italic" fill="#2ca02c">SVG</tspan></text>
            <text x="100" y="52" text-anchor="end" class="note">end anchored</text>
            <text x="100" y="52" class="note" dx="4">start anchored</text>
            <text id="warm" x="10" y="85" font-size="26" stroke="#333" stroke-width="0.6" letter-spacing="2">Gradient</text>
            <text x="150" y="85" font-size="12" font-family="DejaVu Sans">&#x2603; x<tspan dy="-5" font-size="8">2</tspan></text>
            </svg>
            """));
        Visual.AssertMatchesGolden("svg-text", pdf, 0);
    }

    [Fact]
    public void Too_much_text_throws_invalid_data_naming_the_limit()
    {
        // The limit counts characters across the whole drawing: 50 000 + 50 001 is one over.
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(Open + $"<text>{new string('a', 50_000)}</text><text>{new string('b', 50_001)}</text></svg>"));
        Assert.Contains("100000 characters", error.Message, StringComparison.Ordinal);

        // Exactly at the limit is still drawn.
        Assert.NotNull(SvgImage.FromText(Open + $"<text>{new string('a', 50_000)}</text><text>{new string('b', 50_000)}</text></svg>"));
    }

    [Fact]
    public void Text_extracts_as_its_characters_through_fallback_fonts()
    {
        byte[] pdf = Draw("""<text x="5" y="50" font-size="8">Ünïcode&#xA0;☃ fi</text>""");

        Assert.Equal("Ünïcode ☃ fi", string.Concat(Pdf.Letters(pdf).Select(letter => letter.Value)));
        Assert.Contains(Pdf.Letters(pdf), letter => letter.FontName is string font && font.EndsWith("+DejaVuSans", StringComparison.Ordinal));
    }

    [Fact]
    public void Text_in_a_drawing_shares_the_document_font_with_body_text()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Text("Hello");
            column.Item().Width(100).Svg(Open + """<text y="20">Hello</text></svg>""");
            column.Item().Width(100).Svg(Open + """<text y="20">Hello</text></svg>""");
        }));
        Assets.Save("svg-text-shared-font.pdf", pdf);

        Assert.Equal(1, CountOf(Text(pdf), "/Subtype /Type0"));
        Assert.Equal(1, CountOf(Text(pdf), "/Subtype /Form"));
        Assert.Equal(["Hello", "Hello", "Hello"], Placed.Words(pdf).Select(word => word.Text));
    }

    [Fact]
    public void Drawings_that_differ_only_in_their_words_are_written_apart()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Width(100).Svg(Open + """<text y="20">Hello</text></svg>""");
            column.Item().Width(100).Svg(Open + """<text y="20">World</text></svg>""");
        }));
        Assets.Save("svg-text-two-drawings.pdf", pdf);

        Assert.Equal(2, CountOf(Text(pdf), "/Subtype /Form"));
        Assert.Equal(["Hello", "World"], Placed.Words(pdf).Select(word => word.Text));
    }

    [Fact]
    public void Text_out_of_range_is_invalid_data()
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(Open + """<text x="1e300" y="10">A</text></svg>"""));
        Assert.Contains("out of range", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""<g font-weight="initial" style="font-size: 1zz"><rect width="10" height="10"/></g>""")]
    [InlineData("""<g style="letter-spacing: 1vw; font-size: 1q"><rect width="10" height="10"/></g>""")]
    public void Invalid_text_properties_on_elements_without_text_do_not_fail(string elements) =>
        Assert.NotNull(SvgImage.FromText(Open + elements + "</svg>"));

    [Theory]
    [InlineData("""<g font-weight="heavy"><text>A</text></g>""", "heavy")]
    [InlineData("""<g text-decoration="underline" baseline-shift="super"><text baseline-shift="baseline">Hi</text></g>""", "text-decoration")]
    [InlineData("""<text style="shape-inside: url(#r); white-space: pre">A</text>""", "shape-inside")]
    [InlineData("""<text inline-size="200">A</text>""", "inline-size")]
    public void Text_problems_inherited_from_any_ancestor_throw_where_text_is_drawn(string elements, string property)
    {
        Exception error = Assert.ThrowsAny<Exception>(() => SvgImage.FromText(Open + elements + "</svg>"));
        Assert.True(error is NotSupportedException or InvalidDataException, error.GetType().Name);
        Assert.Contains(property, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""<text y="50" stroke="blue">A</text>""", "2 Tr")]
    [InlineData("""<text y="50" fill="none" stroke="blue" stroke-width="0.5">A</text>""", "1 Tr")]
    [InlineData("""<text y="50" letter-spacing="3">AB</text>""", "3 Tc")]
    [InlineData("""<text y="50" fill-opacity="0.5">A</text>""", "gs")]
    public void Fill_stroke_spacing_and_opacity_set_the_text_state(string elements, string operators)
    {
        string content = Contents(Draw(elements));
        Assert.Contains(operators, content, StringComparison.Ordinal);
        Assert.Contains("BT", content, StringComparison.Ordinal);
    }

    [Fact]
    public void Gradients_and_patterns_paint_text_like_shapes()
    {
        byte[] pdf = Draw("""
            <linearGradient id="g"><stop stop-color="red"/><stop offset="1" stop-color="blue"/></linearGradient>
            <pattern id="p" width="4" height="4" patternUnits="userSpaceOnUse"><rect width="2" height="2" fill="green"/></pattern>
            <text x="5" y="40" font-size="30" fill="url(#g)" stroke="url(#p)">Ab</text>
            """);

        string content = Contents(pdf);
        Assert.Contains("/Pattern cs", content, StringComparison.Ordinal);
        Assert.Contains("/Pattern CS", content, StringComparison.Ordinal);
        Assert.Contains("2 Tr", content, StringComparison.Ordinal);
        Assert.Equal(1, CountOf(Text(pdf), "/PatternType 2"));
        Assert.Equal(1, CountOf(Text(pdf), "/PatternType 1"));
        Assert.Equal("Ab", string.Concat(Pdf.Letters(pdf).Select(letter => letter.Value)));
    }

    [Fact]
    public void A_gradient_in_bounding_box_units_fits_the_whole_text_element()
    {
        string content = Contents(Draw("""
            <linearGradient id="g"><stop stop-color="red"/><stop offset="1" stop-color="blue"/></linearGradient>
            <text x="10" y="50" fill="url(#g)">A<tspan font-size="20">B</tspan></text>
            """));

        // Both pieces paint with one gradient over one box: one shading pattern.
        Assert.Equal(2, CountOf(content, "/Pattern cs /Pa1 scn"));
        Assert.DoesNotContain("/Pa2", content, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_painted_by_a_gradient_whose_opacity_varies_draws_through_a_soft_mask()
    {
        byte[] pdf = Draw("""
            <linearGradient id="g"><stop stop-color="red"/><stop offset="1" stop-color="blue" stop-opacity="0.2"/></linearGradient>
            <text x="5" y="50" font-size="30" fill="url(#g)">Fade</text>
            """, "svg-text-mask.pdf");

        Assert.Contains("/S /Luminosity", Text(pdf), StringComparison.Ordinal);
        Assert.Equal(2, CountOf(Contents(pdf), "BT"));

        // The mask's content shows text too, so its form names the font.
        Assert.Contains(RawPdf.Streams(pdf), stream => stream.Dictionary.Contains("/CS /DeviceRGB", StringComparison.Ordinal) && stream.Dictionary.Contains("/Font <<", StringComparison.Ordinal));
    }

    [Fact]
    public void Text_in_a_pattern_tile_and_in_a_translucent_group_names_its_font()
    {
        byte[] pdf = Draw("""
            <pattern id="p" width="10" height="10" patternUnits="userSpaceOnUse"><text y="8" font-size="8">x</text></pattern>
            <rect width="50" height="50" fill="url(#p)"/>
            <g opacity="0.5"><text y="80">Group</text></g>
            """, "svg-text-forms.pdf");

        Assert.Equal(2, CountOf(Contents(pdf), "/T1 "));
        Assert.Contains("Group", string.Concat(Pdf.Letters(pdf).Select(letter => letter.Value)), StringComparison.Ordinal);
    }

    [Fact]
    public void A_style_the_registered_faces_lack_is_synthesised_like_body_text()
    {
        string content = Contents(Draw("""<text y="50" font-family="DejaVu Sans" font-weight="bold" font-style="italic">A</text>"""));

        Assert.Contains("2 Tr", content, StringComparison.Ordinal);
        Assert.Contains("1 0 0.2 -1", content, StringComparison.Ordinal);
    }

    [Fact]
    public void Hidden_and_undisplayed_text_draws_nothing()
    {
        byte[] pdf = Draw("""<text y="50" visibility="hidden">A</text><text y="50" display="none">B</text><text y="50"><tspan display="none">C</tspan>D</text><g><tspan>E</tspan></g>""");

        Assert.Equal("D", string.Concat(Pdf.Letters(pdf).Select(letter => letter.Value)));
    }

    [Fact]
    public void Text_inside_a_clip_path_throws_not_supported()
    {
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => SvgImage.FromText(
            Open + """<clipPath id="c"><text y="10">A</text></clipPath><rect width="10" height="10" clip-path="url(#c)"/></svg>"""));
        Assert.Contains("<text>", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PDFA_refuses_a_character_no_registered_font_has_as_the_text_engine_does()
    {
        Document Build(PDFA_Conformance conformance) => Document
            .Create(container => container.Page(page => page.Content().Width(50).Svg(Open + """<text y="50">&#xE000;</text></svg>""")))
            .WithSettings(new DocumentSettings { PDFA_Conformance = conformance });

        DocumentDrawingException error = Assert.Throws<DocumentDrawingException>(() => Build(PDFA_Conformance.PDFA_2B).GeneratePdf());
        Assert.Contains(".notdef", error.Message, StringComparison.Ordinal);
        Assert.NotEmpty(Build(PDFA_Conformance.None).GeneratePdf());
    }

    [Fact]
    public void Text_in_a_PDFA_document_stays_valid()
    {
        byte[] pdf = Document
            .Create(container => container.Page(page => page.Content().Width(100).Svg(
                Open + """<linearGradient id="g"><stop stop-color="red"/><stop offset="1" stop-color="blue" stop-opacity="0.2"/></linearGradient><text x="5" y="50" font-size="20" fill="url(#g)" stroke="black" stroke-width="0.3">PDF/A</text></svg>""")))
            .WithMetadata(new DocumentMetadata { Title = "SVG text", CreationDate = DateTimeOffset.UnixEpoch, ModifiedDate = DateTimeOffset.UnixEpoch })
            .WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_2B })
            .GeneratePdf();
        Assets.Save("svg-pdfa-text.pdf", pdf);

        // veraPDF last: without it, the check skips the test.
        Assert.Empty(PdfValidation.CheckPdfA(pdf, "2b"));
    }
}

/// <summary>SVG text under <see cref="Settings.CheckIfAllTextGlyphsAreAvailable"/>, which is process-wide.</summary>
[Collection(GlobalSettingsTests.Name)]
public sealed class SvgTextGlyphCheckTests
{
    [Fact]
    public void A_character_no_font_has_throws_when_glyphs_are_checked()
    {
        Settings.CheckIfAllTextGlyphsAreAvailable = true;
        try
        {
            DocumentDrawingException error = Assert.Throws<DocumentDrawingException>(() => SvgImage.FromText(
                """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 10"><text>&#xE000;</text></svg>"""));
            Assert.Contains("U+E000", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            Settings.CheckIfAllTextGlyphsAreAvailable = false;
        }
    }
}
