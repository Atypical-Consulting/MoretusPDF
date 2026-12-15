using System.Reflection;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

/// <summary>
/// The signature mismatches listed by the helpers track in docs/porting-from-questpdf.md, fixed
/// after the merge: QuestPDF code that uses named arguments compiles unchanged, and the call still
/// does what it says, read back from the PDF.
/// </summary>
public sealed class IntegrationParityTests
{
    [Fact]
    public void QuestPDF_named_arguments_compile_and_take_effect()
    {
        using MemoryStream logo = new(Assets.Read("Images/logo-rgba.png"));
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().LineHorizontal(thickness: 4).LineColor(Colors.Red.Medium);
            column.Item().Height(30).LineVertical(thickness: 3).LineColor(Colors.Blue.Medium);
            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(width: 60);
                    columns.RelativeColumn(width: 3);
                    columns.RelativeColumn();
                });
                table.Cell().Text("C1");
                table.Cell().Text("C2");
                table.Cell().Text("C3");
            });
            column.Item().Text(text =>
            {
                text.Span("Red").FontColor(color: Colors.Red.Medium).LineHeight(factor: 3);
                text.Span(" page ");
                text.CurrentPageNumber().Format(number => $"#{number}");
            });
            column.Item().Width(40).Image(fileStream: logo);
        }));
        Assets.Save("integration-parity-named-arguments.pdf", pdf);

        List<PlacedRect> rects = Placed.Rects(pdf);
        PlacedRect horizontal = Assert.Single(rects, r => r.Color == Colors.Red.Medium);
        Assert.Equal(4, horizontal.Height, 0.02);
        Assert.Equal(260, horizontal.Width, 0.02);
        PlacedRect vertical = Assert.Single(rects, r => r.Color == Colors.Blue.Medium);
        Assert.Equal(3, vertical.Width, 0.02);

        // Column widths: 60 constant, then 200 shared 3 : 1.
        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal(20, words.Single("C1").Left, 0.05);
        Assert.Equal(80, words.Single("C2").Left, 0.05);
        Assert.Equal(230, words.Single("C3").Left, 0.05);
        Assert.Equal("#1", words.Single("#1").Text);

        using PdfDocument document = PdfDocument.Open(pdf);
        Page page = document.GetPage(1);
        Letter red = page.Letters.First(l => l.Value == "R");
        Assert.Equal((0xF4 / 255.0, 0x43 / 255.0, 0x36 / 255.0), red.Color.ToRGBValues(), new RgbComparer());

        // LineHeight(factor: 3) makes the line three font sizes tall: "Red" sits well below the table.
        Assert.True(words.Single("C1").Baseline - words.Single("Red").Baseline < -20);
        Assert.Single(page.GetImages());
    }

    [Theory]
    [InlineData(typeof(ElementExtensions), nameof(ElementExtensions.LineHorizontal), "thickness")]
    [InlineData(typeof(ElementExtensions), nameof(ElementExtensions.LineVertical), "thickness")]
    [InlineData(typeof(TableColumnsDefinitionDescriptor), nameof(TableColumnsDefinitionDescriptor.RelativeColumn), "width")]
    [InlineData(typeof(TableColumnsDefinitionDescriptor), nameof(TableColumnsDefinitionDescriptor.ConstantColumn), "width")]
    [InlineData(typeof(TextStyleExtensions), nameof(TextStyleExtensions.LineHeight), "factor")]
    [InlineData(typeof(TextStyleExtensions), nameof(TextStyleExtensions.FontColor), "color")]
    [InlineData(typeof(TextSpanDescriptorExtensions), nameof(TextSpanDescriptorExtensions.LineHeight), "factor")]
    [InlineData(typeof(TextSpanDescriptorExtensions), nameof(TextSpanDescriptorExtensions.FontColor), "color")]
    public void Parameters_have_the_QuestPDF_names(Type type, string method, string parameter)
    {
        ArgumentNullException.ThrowIfNull(type);
        MethodInfo[] overloads = [.. type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance).Where(m => m.Name == method)];
        Assert.NotEmpty(overloads);
        Assert.All(overloads, m => Assert.Contains(parameter, m.GetParameters().Select(p => p.Name)));
    }

    [Fact]
    public void Image_from_a_stream_names_its_parameter_fileStream()
    {
        MethodInfo image = typeof(ElementExtensions).GetMethod(nameof(ElementExtensions.Image), [typeof(IContainer), typeof(Stream)])!;
        Assert.Equal("fileStream", image.GetParameters()[1].Name);
    }

    private sealed class RgbComparer : IEqualityComparer<(double, double, double)>
    {
        public bool Equals((double, double, double) x, (double, double, double) y) =>
            Math.Abs(x.Item1 - y.Item1) < 0.005 && Math.Abs(x.Item2 - y.Item2) < 0.005 && Math.Abs(x.Item3 - y.Item3) < 0.005;

        public int GetHashCode((double, double, double) obj) => 0;
    }
}
