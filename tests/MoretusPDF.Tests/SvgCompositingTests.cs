using System.Text;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using SkiaSharp;

namespace MoretusPDF.Tests;

/// <summary>Group opacity as a transparency group, and clipPath unions, checked on the rendered page.</summary>
public sealed class SvgCompositingTests
{
    private const string Open = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100">""";

    /// <summary>Draws the elements in a 100 x 100 viewBox at 1 pt per unit, at the content origin (20, 20).</summary>
    private static byte[] Draw(string elements, string name = "svg-compositing.pdf")
    {
        byte[] pdf = Placed.Page(content => content.Width(100).Svg(Open + elements + "</svg>"));
        Assets.Save(Assets.ForCase(name, elements), pdf);
        return pdf;
    }

    /// <summary>The rendered colour at a point of the viewBox.</summary>
    private static SKColor Pixel(SKBitmap page, double x, double y) =>
        page.GetPixel((int)((20 + x) * Visual.Dpi / 72.0), (int)((20 + y) * Visual.Dpi / 72.0));

    private static List<(string Dictionary, string Content)> Forms(byte[] pdf) =>
        [.. RawPdf.Streams(pdf)
            .Where(s => s.Dictionary.Contains("/Subtype /Form", StringComparison.Ordinal))
            .Select(s => (s.Dictionary, Encoding.ASCII.GetString(s.Data)))];

    [Fact]
    public void A_translucent_group_composites_its_overlapping_children_once()
    {
        byte[] pdf = Draw("""<g opacity="0.5" fill="red"><rect width="60" height="60"/><rect x="30" y="30" width="60" height="60"/></g>""", "svg-group-opacity.pdf");

        using SKBitmap page = Visual.Render(pdf, 0);
        SKColor single = Pixel(page, 15, 15);
        SKColor overlap = Pixel(page, 45, 45);
        Assert.Equal(single, overlap);
        Assert.Equal(255, single.Red);
        Assert.InRange((int)single.Green, 120, 135);
        Assert.Equal(SKColors.White, Pixel(page, 80, 10));
    }

    [Fact]
    public void A_translucent_group_is_a_transparency_group_form_painted_with_one_state()
    {
        byte[] pdf = Draw("""<g opacity="0.5"><rect width="10" height="10" fill-opacity="0.5" stroke="black" stroke-opacity="0.8"/></g>""");

        List<(string Dictionary, string Content)> forms = Forms(pdf);
        Assert.Equal(2, forms.Count);
        (string group, string groupContent) = Assert.Single(forms, f => f.Dictionary.Contains("/Group << /Type /Group /S /Transparency >>", StringComparison.Ordinal));
        (string drawing, string drawingContent) = Assert.Single(forms, f => !f.Dictionary.Contains("/Group", StringComparison.Ordinal));

        // The drawing paints the group once with the group's opacity; the shape keeps its own.
        // Both forms share one ExtGState dictionary.
        string file = Encoding.Latin1.GetString(pdf);
        Assert.Contains("/ca 0.5 /CA 0.5 >>", file, StringComparison.Ordinal);
        Assert.Contains("/ca 0.5 /CA 0.8 >>", file, StringComparison.Ordinal);
        Assert.Contains("/ExtGState ", group, StringComparison.Ordinal);
        Assert.Contains(" Do", drawingContent, StringComparison.Ordinal);
        Assert.Contains("/XObject", drawing, StringComparison.Ordinal);
        Assert.Contains("\nB\n", groupContent, StringComparison.Ordinal);
        Assert.DoesNotContain("\nB\n", drawingContent, StringComparison.Ordinal);
        Assert.Contains("/BBox", group, StringComparison.Ordinal);
        Placed.AssertBalancedGraphicsState(pdf);
    }

    [Fact]
    public void Nested_translucent_groups_nest_their_forms()
    {
        byte[] pdf = Draw("""<g opacity="0.5"><rect width="10" height="10"/><g opacity="0.4" transform="translate(20 0)"><rect width="10" height="10"/><rect x="5" width="10" height="10"/></g></g>""");

        List<(string Dictionary, string Content)> forms = Forms(pdf);
        Assert.Equal(3, forms.Count);
        Assert.Equal(2, forms.Count(f => f.Dictionary.Contains("/S /Transparency", StringComparison.Ordinal)));
        Placed.AssertBalancedGraphicsState(pdf);
    }

    [Theory]
    [InlineData("""<g opacity="1"><rect width="10" height="10"/></g>""")]
    [InlineData("""<g opacity="0"><rect width="10" height="10"/></g>""")]
    [InlineData("""<rect width="10" height="10" opacity="0.5"/>""")]
    public void Opaque_invisible_groups_and_single_shapes_need_no_group(string elements)
    {
        byte[] pdf = Draw(elements);
        Assert.Single(Forms(pdf));
    }

    [Fact]
    public void A_translucent_group_in_a_PDFA_document_stays_valid()
    {
        byte[] pdf = Document
            .Create(container => container.Page(page => page.Content().Width(50).Svg(
                Open + """<g opacity="0.5" fill="red"><rect width="60" height="60"/><rect x="30" y="30" width="60" height="60"/></g></svg>""")))
            .WithMetadata(new DocumentMetadata { Title = "SVG", CreationDate = DateTimeOffset.UnixEpoch, ModifiedDate = DateTimeOffset.UnixEpoch })
            .WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_2B })
            .GeneratePdf();
        Assets.Save("svg-pdfa-group-opacity.pdf", pdf);
        Assert.Contains("/Group << /Type /Group /S /Transparency /CS /DeviceRGB >>", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);

        // veraPDF last: without it, the check skips the test.
        Assert.Empty(PdfValidation.CheckPdfA(pdf, "2b"));
    }

    [Theory]
    [InlineData("""<path d="M10 10H60V60H10Z"/><path d="M40 40V90H90V40Z"/>""")]
    [InlineData("""<rect x="10" y="10" width="50" height="50"/><rect x="-90" y="40" width="50" height="50" transform="scale(-1 1)"/>""")]
    [InlineData("""<polygon points="10,10 60,10 60,60 10,60"/><polygon points="40,40 40,90 90,90 90,40"/>""")]
    public void Clip_children_winding_against_each_other_clip_to_their_exact_union(string children)
    {
        byte[] pdf = Draw($"""<clipPath id="c">{children}</clipPath><rect width="100" height="100" fill="blue" clip-path="url(#c)"/>""", "svg-clip-opposing.pdf");

        using SKBitmap page = Visual.Render(pdf, 0);
        Assert.Equal(SKColors.Blue, Pixel(page, 20, 20));
        Assert.Equal(SKColors.Blue, Pixel(page, 50, 50));
        Assert.Equal(SKColors.Blue, Pixel(page, 80, 80));
        Assert.Equal(SKColors.White, Pixel(page, 80, 20));
        Assert.Equal(SKColors.White, Pixel(page, 20, 80));
    }

    [Fact]
    public void An_even_odd_clip_child_keeps_its_own_rule_in_a_union()
    {
        // A donut (its hole cut by the even-odd rule) and a small square inside the hole.
        byte[] pdf = Draw(
            """<clipPath id="c"><path clip-rule="evenodd" d="M10 10H90V90H10Z M30 30H70V70H30Z"/><rect x="45" y="45" width="10" height="10"/></clipPath><rect width="100" height="100" fill="blue" clip-path="url(#c)"/>""",
            "svg-clip-evenodd-union.pdf");

        using SKBitmap page = Visual.Render(pdf, 0);
        Assert.Equal(SKColors.Blue, Pixel(page, 20, 20));
        Assert.Equal(SKColors.White, Pixel(page, 35, 35));
        Assert.Equal(SKColors.Blue, Pixel(page, 50, 50));
        Assert.Equal(SKColors.White, Pixel(page, 5, 5));
    }

    [Fact]
    public void A_union_clip_is_a_soft_mask_and_nested_clips_still_intersect()
    {
        byte[] pdf = Draw(
            """
            <clipPath id="outer"><rect width="50" height="100"/></clipPath>
            <clipPath id="c"><path d="M10 10H60V60H10Z"/><path d="M40 40V90H90V40Z"/></clipPath>
            <g clip-path="url(#outer)"><g opacity="0.5"><rect width="100" height="100" fill="blue" clip-path="url(#c)"/></g></g>
            """,
            "svg-clip-nested-mask.pdf");

        string file = Encoding.Latin1.GetString(pdf);
        Assert.Contains("/SMask << /Type /Mask /S /Alpha /G ", file, StringComparison.Ordinal);
        Placed.AssertBalancedGraphicsState(pdf);

        using SKBitmap page = Visual.Render(pdf, 0);
        SKColor inside = Pixel(page, 45, 45);
        Assert.Equal(255, inside.Blue);
        Assert.InRange((int)inside.Red, 120, 135);
        Assert.Equal(SKColors.White, Pixel(page, 55, 55));
        Assert.Equal(SKColors.White, Pixel(page, 80, 20));
    }

    [Fact]
    public void A_union_clip_in_a_PDFA_document_stays_valid()
    {
        byte[] pdf = Document
            .Create(container => container.Page(page => page.Content().Width(50).Svg(
                Open + """<clipPath id="c"><path d="M10 10H60V60H10Z"/><path d="M40 40V90H90V40Z"/></clipPath><rect width="100" height="100" fill="blue" clip-path="url(#c)"/></svg>""")))
            .WithMetadata(new DocumentMetadata { Title = "SVG", CreationDate = DateTimeOffset.UnixEpoch, ModifiedDate = DateTimeOffset.UnixEpoch })
            .WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_2B })
            .GeneratePdf();
        Assets.Save("svg-pdfa-clip-mask.pdf", pdf);
        Assert.Contains("/Group << /Type /Group /S /Transparency /CS /DeviceRGB >>", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);

        // veraPDF last: without it, the check skips the test.
        Assert.Empty(PdfValidation.CheckPdfA(pdf, "2b"));
    }

    [Fact]
    public void Group_opacity_matches_its_golden()
    {
        byte[] pdf = Placed.Page(content => content.Width(200).Svg(Open +
            """
            <rect x="5" y="5" width="90" height="20" fill="#2ca02c"/>
            <g opacity="0.6" fill="#1f77b4">
              <circle cx="35" cy="40" r="18"/>
              <circle cx="60" cy="40" r="18"/>
              <rect x="25" y="15" width="45" height="20" stroke="#d62728" stroke-width="3"/>
            </g>
            <g opacity="0.5">
              <rect x="10" y="65" width="40" height="25" fill="#ff7f0e" fill-opacity="0.5"/>
              <g opacity="0.8"><rect x="30" y="70" width="40" height="20" fill="#9467bd"/><rect x="45" y="60" width="20" height="35" fill="#8c564b"/></g>
            </g>
            <rect x="75" y="60" width="20" height="35" fill="black" opacity="0.3"/>
            </svg>
            """));
        Visual.AssertMatchesGolden("svg-opacity", pdf, 0);
    }

    [Fact]
    public void Drawings_differing_only_inside_a_group_stay_distinct()
    {
        const string Red = Open + """<g opacity="0.5"><rect width="100" height="100" fill="red"/></g></svg>""";
        const string Blue = Open + """<g opacity="0.5"><rect width="100" height="100" fill="blue"/></g></svg>""";
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Width(50).Svg(Red);
            column.Item().Width(50).Svg(Blue);
        }));
        Assets.Save("svg-group-distinct.pdf", pdf);

        Assert.Equal(4, Forms(pdf).Count);
        using SKBitmap page = Visual.Render(pdf, 0);
        Assert.Equal(255, Pixel(page, 25, 25).Red);
        Assert.Equal(255, Pixel(page, 25, 75).Blue);
        Assert.InRange((int)Pixel(page, 25, 75).Red, 120, 135);
    }

    [Fact]
    public void A_translucent_group_under_a_rotation_is_not_cut_by_its_bounding_box()
    {
        byte[] pdf = Draw("""<g transform="translate(50 50) rotate(45)"><g opacity="0.5"><rect x="-40" y="-10" width="80" height="20" fill="red"/></g></g>""", "svg-group-rotated.pdf");

        using SKBitmap page = Visual.Render(pdf, 0);
        foreach (SKColor end in (SKColor[])[Pixel(page, 25, 25), Pixel(page, 75, 75)])
        {
            Assert.Equal(255, end.Red);
            Assert.InRange((int)end.Green, 120, 135);
        }
    }

    [Fact]
    public void A_translucent_shape_through_a_union_clip_keeps_its_opacity_and_shares_the_mask()
    {
        byte[] pdf = Draw(
            """
            <clipPath id="c"><path d="M10 10H60V60H10Z"/><path d="M40 40V90H90V40Z"/></clipPath>
            <rect width="100" height="50" fill="blue" opacity="0.5" clip-path="url(#c)"/>
            <rect y="50" width="100" height="50" fill="blue" opacity="0.5" clip-path="url(#c)"/>
            """,
            "svg-clip-mask-translucent.pdf");

        Assert.Single(Forms(pdf), f => f.Content.EndsWith("f\n", StringComparison.Ordinal) && !f.Content.Contains(" Do", StringComparison.Ordinal) && !f.Content.Contains("rg", StringComparison.Ordinal));
        using SKBitmap page = Visual.Render(pdf, 0);
        foreach (SKColor inside in (SKColor[])[Pixel(page, 45, 45), Pixel(page, 55, 55)])
        {
            Assert.Equal(255, inside.Blue);
            Assert.InRange((int)inside.Red, 120, 135);
        }

        Assert.Equal(SKColors.White, Pixel(page, 80, 20));
    }

    [Fact]
    public void A_union_clip_under_a_singular_transform_still_clips()
    {
        byte[] pdf = Draw("""<clipPath id="c"><path d="M0 0H5V5Z"/><path d="M2 2H9V9Z"/></clipPath><path d="M0 0V50" stroke="black" transform="scale(0 1)" clip-path="url(#c)"/>""");

        (string _, string content) = Assert.Single(Forms(pdf));
        Assert.Contains("W n", content, StringComparison.Ordinal);
        Assert.DoesNotContain("/SMask", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
    }
}
