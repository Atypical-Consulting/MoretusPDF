using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>Path data and the basic shapes, read back as the filled paths' bounding boxes.</summary>
public sealed class SvgPathTests
{
    /// <summary>Draws the element in a 100 x 100 viewBox at 1 pt per unit, at the content origin (20, 20).</summary>
    private static List<PlacedRect> Draw(string element, string viewBox = "0 0 100 100")
    {
        string svg = $"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="{viewBox}">{element}</svg>""";
        float width = float.Parse(viewBox.Split(' ')[2], System.Globalization.CultureInfo.InvariantCulture);
        byte[] pdf = Placed.Page(content => content.Width(width).Svg(svg));
        Assets.Save("svg-path.pdf", pdf);
        return Placed.Rects(pdf);
    }

    [Theory]
    [InlineData("""<circle cx="50" cy="50" r="10"/>""", 40, 40, 20, 20)]
    [InlineData("""<ellipse cx="50" cy="50" rx="40" ry="20"/>""", 10, 30, 80, 40)]
    [InlineData("""<ellipse cx="50" cy="50" rx="30"/>""", 20, 20, 60, 60)]
    [InlineData("""<polygon points="10,10 90,10 50,90"/>""", 10, 10, 80, 80)]
    [InlineData("""<polyline points="10 20, 60 20 60 70"/>""", 10, 20, 50, 50)]
    [InlineData("""<rect x="10" y="20" width="30" height="40" rx="5"/>""", 10, 20, 30, 40)]
    [InlineData("""<rect x="10" y="20" width="30" height="40" ry="50"/>""", 10, 20, 30, 40)]
    [InlineData("""<rect x="10%" y="20%" width="30%" height="40%"/>""", 10, 20, 30, 40)]
    [InlineData("""<circle cx="50" cy="50" r="10%"/>""", 40, 40, 20, 20)]
    [InlineData("""<path d="M 10 50 A 40 40 0 0 1 90 50 Z"/>""", 10, 10, 80, 40)]
    [InlineData("""<path d="M 10 50 A 1 1 0 0 0 90 50 Z"/>""", 10, 50, 80, 40)]
    [InlineData("""<path d="M 10 50 A 40 40 0 1 1 10 50.001 Z"/>""", 10, 10, 80, 80)]
    [InlineData("""<path d="M 10 50 A 0 40 0 0 1 90 90 L 10 90 Z"/>""", 10, 50, 80, 40)]
    public void Each_shape_lands_on_its_hand_computed_box(string element, double left, double top, double width, double height)
    {
        PlacedRect rect = Assert.Single(Draw(element));
        Assert.Equal("#000000", rect.Color);
        Assert.Equal(20 + left, rect.Left, 0.05);
        Assert.Equal(20 + top, rect.Top, 0.05);
        Assert.Equal(width, rect.Width, 0.05);
        Assert.Equal(height, rect.Height, 0.05);
    }

    [Theory]
    [InlineData("M0,0L100,0,100,50,0,50z")]
    [InlineData("M0 0 100 0 100 50 0 50Z")]
    [InlineData("m0 0h100v50h-100z")]
    [InlineData("M0-0H1e2V5e1H.0z")]
    [InlineData("M0 0q50 0 100 0v50H0z")]
    [InlineData("M0 0C0 0 100 0 100 0s0 50 0 50T0 50z")]
    [InlineData("M0 0 H 100 V 50 H 0 Z M 10 10 h 10 v 10 z")]
    public void Path_grammar_variants_draw_the_same_rectangle(string data)
    {
        PlacedRect rect = Assert.Single(Draw($"""<path d="{data}"/>""", "0 0 100 50"));
        Assert.Equal(20, rect.Left, 0.05);
        Assert.Equal(20, rect.Top, 0.05);
        Assert.Equal(100, rect.Width, 0.05);
        Assert.Equal(50, rect.Height, 0.05);
    }

    [Theory]
    [InlineData("""<circle r="0"/>""")]
    [InlineData("""<circle r="-5"/>""")]
    [InlineData("""<rect width="0" height="10"/>""")]
    [InlineData("""<ellipse cx="5" cy="5"/>""")]
    [InlineData("""<path/>""")]
    [InlineData("""<polygon/>""")]
    [InlineData("""<path d=""/>""")]
    public void Shapes_without_area_draw_nothing(string element) => Assert.Empty(Draw(element));

    [Theory]
    [InlineData("M 0 0 L")]
    [InlineData("L 10 10")]
    [InlineData("10 10")]
    [InlineData("M 0 0 X 1 1")]
    [InlineData("M 0 0 A 1 1 0 2 0 5 5")]
    [InlineData("M 0 0 Z 5 5")]
    [InlineData("M 0 0 L 1e999 0")]
    public void Broken_path_data_throws_invalid_data(string data)
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() =>
            SvgImage.FromText($"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 10"><path d="{data}"/></svg>"""));
        Assert.Contains("SVG", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_odd_number_of_points_throws_invalid_data() =>
        Assert.Throws<InvalidDataException>(() =>
            SvgImage.FromText("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 10"><polygon points="0,0 10"/></svg>"""));

    [Fact]
    public void Every_path_command_matches_its_golden()
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(240, 240);
            page.Margin(20);
            page.Content().Svg(Assets.Path("svg/all-commands.svg"));
        })).GeneratePdf();

        Visual.AssertMatchesGolden("svg-all-commands", pdf, 0);
    }
}
