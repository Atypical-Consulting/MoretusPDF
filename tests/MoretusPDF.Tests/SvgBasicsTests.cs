using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>Svg() draws SVG as vectors in a Form XObject, sized like an image and written once per document.</summary>
public sealed class SvgBasicsTests
{
    private const string RedRectangle =
        """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 50"><rect width="100" height="50" fill="#ff0000"/></svg>""";

    /// <summary>A 2:1 drawing: a blue rectangle covering the whole 200 x 100 viewBox.</summary>
    private const string Wide =
        """<svg xmlns="http://www.w3.org/2000/svg" width="200" height="100"><rect width="200" height="100" fill="blue"/></svg>""";

    [Fact]
    public void A_rectangle_fills_the_column_width_at_the_container_origin()
    {
        byte[] pdf = Placed.Page(content => content.Width(200).Svg(RedRectangle).FitWidth());
        Assets.Save("svg-rectangle.pdf", pdf);

        PlacedRect rect = Assert.Single(Placed.Rects(pdf));
        Assert.Equal("#FF0000", rect.Color);
        Assert.Equal(20, rect.Left, 0.01);
        Assert.Equal(20, rect.Top, 0.01);
        Assert.Equal(200, rect.Width, 0.01);
        Assert.Equal(100, rect.Height, 0.01);
        Placed.AssertBalancedGraphicsState(pdf);
    }

    [Theory]
    [InlineData("width", 300, 0, 300, 150)]
    [InlineData("height", 300, 100, 200, 100)]
    [InlineData("area", 300, 100, 200, 100)]
    [InlineData("area", 100, 300, 100, 50)]
    public void Each_fit_keeps_the_aspect_ratio(string fit, float width, float height, double expectedWidth, double expectedHeight)
    {
        byte[] pdf = Placed.Page(
            content =>
            {
                IContainer box = content.Width(width);
                if (height > 0)
                {
                    box = box.Height(height);
                }

                SvgImageDescriptor svg = box.Svg(Wide);
                _ = fit switch
                {
                    "width" => svg.FitWidth(),
                    "height" => svg.FitHeight(),
                    _ => svg.FitArea(),
                };
            },
            page => page.Size(400, 400));
        Assets.Save($"svg-fit-{fit}-{width}x{height}.pdf", pdf);

        PlacedRect rect = Assert.Single(Placed.Rects(pdf));
        Assert.Equal("#0000FF", rect.Color);
        Assert.Equal(expectedWidth, rect.Width, 0.01);
        Assert.Equal(expectedHeight, rect.Height, 0.01);
        Assert.Equal(20, rect.Left, 0.01);
        Assert.Equal(20, rect.Top, 0.01);
    }

    [Fact]
    public void The_default_fit_is_the_width()
    {
        byte[] pdf = Placed.Page(content => content.Width(150).Svg(Wide));
        Assets.Save("svg-default-fit.pdf", pdf);

        PlacedRect rect = Assert.Single(Placed.Rects(pdf));
        Assert.Equal(150, rect.Width, 0.01);
        Assert.Equal(75, rect.Height, 0.01);
    }

    [Fact]
    public void A_drawing_too_tall_for_the_rest_of_the_page_moves_to_the_next_page()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Height(300);
            column.Item().Svg(Wide);
        }));
        Assets.Save("svg-wrap.pdf", pdf);

        PlacedRect rect = Assert.Single(Placed.Rects(pdf));
        Assert.Equal(2, rect.Page);
        Assert.Equal(20, rect.Top, 0.01);
        Assert.Equal(260, rect.Width, 0.01);
        Assert.Equal(130, rect.Height, 0.01);
    }

    [Fact]
    public void Two_different_drawings_in_one_document_each_draw_their_own_content()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Width(100).Svg(RedRectangle);
            column.Item().Width(100).Svg(Wide);
        }));
        Assets.Save("svg-two-drawings.pdf", pdf);

        List<PlacedRect> rects = [.. Placed.Rects(pdf).OrderBy(r => r.Top)];
        Assert.Equal(["#FF0000", "#0000FF"], rects.Select(r => r.Color));
        Assert.Equal(20, rects[0].Top, 0.01);
        Assert.Equal(70, rects[1].Top, 0.01);
        Assert.Equal(2, RawPdf.Streams(pdf).Count(s => s.Dictionary.Contains("/Subtype /Form", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_large_view_box_in_a_small_box_keeps_its_exact_size()
    {
        const string Sheet = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 210000 297000" width="210mm" height="297mm"><rect width="210000" height="297000" fill="red"/></svg>""";
        byte[] pdf = Placed.Page(content => content.Width(10).Svg(Sheet));
        Assets.Save("svg-small-scale.pdf", pdf);

        PlacedRect rect = Assert.Single(Placed.Rects(pdf));
        Assert.Equal(10, rect.Width, 0.001);
        Assert.Equal(10 * 297.0 / 210, rect.Height, 0.001);
    }

    [Fact]
    public void A_shared_drawing_in_a_header_on_50_pages_is_one_form_xobject()
    {
        SvgImage logo = SvgImage.FromText(RedRectangle);
        SvgImage sameContent = SvgImage.FromText(RedRectangle);

        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(300, 400);
            page.Margin(20);
            page.Header().Height(30).Svg(logo).FitArea();
            page.Content().Column(column =>
            {
                column.Item().Width(40).Svg(sameContent);
                for (int i = 0; i < 50; i++)
                {
                    column.Item().Text($"Page {i + 1}");
                    if (i < 49)
                    {
                        column.Item().PageBreak();
                    }
                }
            });
        })).GeneratePdf();
        Assets.Save("svg-shared.pdf", pdf);

        Assert.Equal(50, Placed.PageCount(pdf));
        Assert.Equal(1, RawPdf.Streams(pdf).Count(s => s.Dictionary.Contains("/Subtype /Form", StringComparison.Ordinal)));
        List<PlacedRect> red = [.. Placed.Rects(pdf).Where(r => r.Color == "#FF0000")];
        Assert.Equal(Enumerable.Range(1, 50), red.Where(r => r.Width > 50).Select(r => r.Page));
        Assert.Single(red, r => r.Width < 50);
    }

    [Fact]
    public void A_path_and_the_same_markup_draw_the_same_rectangle()
    {
        string path = Path.Combine(Path.GetTempPath(), $"moretus-svg-{Environment.ProcessId}-{Guid.NewGuid():N}.svg");
        File.WriteAllText(path, RedRectangle);
        try
        {
            byte[] fromPath = Placed.Page(content => content.Width(200).Svg(path));
            byte[] fromMarkup = Placed.Page(content => content.Width(200).Svg("  \n" + RedRectangle));
            byte[] fromImage = Placed.Page(content => content.Width(200).Svg(SvgImage.FromFile(path)));
            Assets.Save("svg-from-path.pdf", fromPath);

            Assert.Equal(Placed.Rects(fromMarkup), Placed.Rects(fromPath));
            Assert.Equal(Placed.Rects(fromMarkup), Placed.Rects(fromImage));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Identical_documents_produce_identical_bytes()
    {
        static byte[] Make() => Document.Create(container => container.Page(page => page.Content().Svg(RedRectangle)))
            .WithMetadata(new DocumentMetadata { CreationDate = DateTimeOffset.UnixEpoch, ModifiedDate = DateTimeOffset.UnixEpoch })
            .GeneratePdf();

        byte[] first = Make();
        Assets.Save("svg-deterministic.pdf", first);
        Assert.Equal(first, Make());
    }

    [Theory]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg"><rect width="1" height="1"/></svg>""", "no size")]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 0 10"/>""", "viewBox")]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" width="10" height="-1"/>""", "height")]
    [InlineData("""<html><svg viewBox="0 0 1 1"/></html>""", "<html>")]
    [InlineData("""<svg viewBox="0 0 1 1"><rect""", "XML")]
    public void Unusable_documents_throw_invalid_data(string svg, string message)
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SvgImage.FromText(svg));
        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_files_and_null_arguments_are_rejected()
    {
        Assert.Throws<FileNotFoundException>(() => SvgImage.FromFile(Path.Combine(Path.GetTempPath(), "moretus-missing.svg")));
        Assert.Throws<ArgumentNullException>(() => SvgImage.FromText(null!));
        Assert.Throws<ArgumentNullException>(() => Placed.Page(content => content.Svg((SvgImage)null!)));
        Assert.Throws<ArgumentNullException>(() => Placed.Page(content => content.Svg((string)null!)));
    }
}
