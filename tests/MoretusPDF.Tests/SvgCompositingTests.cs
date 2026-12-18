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
        Assets.Save(name, pdf);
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
}
