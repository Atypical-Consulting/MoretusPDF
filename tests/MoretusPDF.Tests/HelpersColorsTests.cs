using System.Reflection;
using System.Text.RegularExpressions;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using MoretusPDF.Rendering;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

/// <summary>The Material Design (2014) palette exposed as <see cref="Colors"/>, with QuestPDF's shade names.</summary>
public sealed partial class HelpersColorsTests
{
    private static readonly string[] MainShades =
        ["Lighten5", "Lighten4", "Lighten3", "Lighten2", "Lighten1", "Medium", "Darken1", "Darken2", "Darken3", "Darken4"];

    private static readonly string[] AccentShades = ["Accent1", "Accent2", "Accent3", "Accent4"];

    private static readonly string[] Palettes =
    [
        "Red", "Pink", "Purple", "DeepPurple", "Indigo", "Blue", "LightBlue", "Cyan", "Teal", "Green",
        "LightGreen", "Lime", "Yellow", "Amber", "Orange", "DeepOrange", "Brown", "Grey", "BlueGrey",
    ];

    private static readonly string[] WithoutAccents = ["Brown", "Grey", "BlueGrey"];

    /// <summary>Spot checks against Google's published Material palette (50…900, A100…A700).</summary>
    [Theory]
    [InlineData(Colors.Red.Medium, "#F44336")]
    [InlineData(Colors.Red.Lighten4, "#FFCDD2")]
    [InlineData(Colors.Red.Darken2, "#D32F2F")]
    [InlineData(Colors.Pink.Accent2, "#FF4081")]
    [InlineData(Colors.Purple.Darken4, "#4A148C")]
    [InlineData(Colors.DeepPurple.Accent3, "#651FFF")]
    [InlineData(Colors.Indigo.Medium, "#3F51B5")]
    [InlineData(Colors.Indigo.Accent2, "#536DFE")]
    [InlineData(Colors.Blue.Lighten5, "#E3F2FD")]
    [InlineData(Colors.Blue.Medium, "#2196F3")]
    [InlineData(Colors.Blue.Darken2, "#1976D2")]
    [InlineData(Colors.Blue.Darken4, "#0D47A1")]
    [InlineData(Colors.LightBlue.Accent4, "#0091EA")]
    [InlineData(Colors.Cyan.Darken2, "#0097A7")]
    [InlineData(Colors.Teal.Accent1, "#A7FFEB")]
    [InlineData(Colors.Green.Medium, "#4CAF50")]
    [InlineData(Colors.Green.Darken2, "#388E3C")]
    [InlineData(Colors.LightGreen.Medium, "#8BC34A")]
    [InlineData(Colors.Lime.Accent2, "#EEFF41")]
    [InlineData(Colors.Yellow.Medium, "#FFEB3B")]
    [InlineData(Colors.Amber.Accent3, "#FFC400")]
    [InlineData(Colors.Orange.Medium, "#FF9800")]
    [InlineData(Colors.DeepOrange.Accent4, "#DD2C00")]
    [InlineData(Colors.Brown.Medium, "#795548")]
    [InlineData(Colors.Grey.Lighten5, "#FAFAFA")]
    [InlineData(Colors.Grey.Lighten1, "#BDBDBD")]
    [InlineData(Colors.Grey.Medium, "#9E9E9E")]
    [InlineData(Colors.Grey.Darken4, "#212121")]
    [InlineData(Colors.BlueGrey.Medium, "#607D8B")]
    [InlineData(Colors.BlueGrey.Darken4, "#263238")]
    [InlineData(Colors.Black, "#000000")]
    [InlineData(Colors.White, "#FFFFFF")]
    [InlineData(Colors.Transparent, "#00000000")]
    public void Known_material_values(string actual, string expected) => Assert.Equal(expected, actual);

    [Fact]
    public void Palette_has_every_material_hue_with_questpdf_shade_names()
    {
        Assert.Equal(Palettes.Order(StringComparer.Ordinal), typeof(Colors).GetNestedTypes().Select(t => t.Name).Order(StringComparer.Ordinal));
        foreach (Type palette in typeof(Colors).GetNestedTypes())
        {
            IEnumerable<string> expected = WithoutAccents.Contains(palette.Name) ? MainShades : MainShades.Concat(AccentShades);
            Assert.Equal(expected.Order(StringComparer.Ordinal), Constants(palette).Select(c => c.Name).Order(StringComparer.Ordinal));
        }

        Assert.Equal((16 * 14) + (3 * 10) + 3, AllConstants().Count);
    }

    [Fact]
    public void Every_constant_parses_and_is_upper_case_hex()
    {
        foreach ((string name, string value) in AllConstants())
        {
            Assert.Matches(HexPattern(), value);
            PdfColor parsed = PdfColor.Parse(value);
            Color color = Color.FromHex(value);
            Assert.Equal((parsed.A, parsed.R, parsed.G, parsed.B), (color.Alpha, color.Red, color.Green, color.Blue));
            Assert.Equal(name == "Transparent" ? 0 : 255, parsed.A);
            Assert.Equal(value, color.ToString());
        }
    }

    [Fact]
    public void Shades_get_darker_from_lighten5_to_darken4()
    {
        foreach (Type palette in typeof(Colors).GetNestedTypes())
        {
            double[] luminance = [.. MainShades.Select(shade => Luminance((string)palette.GetField(shade)!.GetValue(null)!))];
            for (int i = 1; i < luminance.Length; i++)
            {
                Assert.True(luminance[i] < luminance[i - 1], $"{palette.Name}.{MainShades[i]} is not darker than {MainShades[i - 1]}");
            }
        }
    }

    /// <summary>End-to-end: every opaque constant used as a font colour comes out of the PDF with the same RGB.</summary>
    [Fact]
    public void Every_opaque_constant_renders_its_exact_rgb()
    {
        List<(string Name, string Value)> opaque = [.. AllConstants().Where(c => c.Name != "Transparent")];
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(20);
            page.DefaultTextStyle(x => x.FontFamily("Roboto").FontSize(10));
            page.Content().Text(text =>
            {
                foreach ((string _, string value) in opaque)
                {
                    text.Span("X").FontColor(value);
                }
            });
        })).GeneratePdf();
        Assets.Save("helpers-colors-palette.pdf", pdf);

        IReadOnlyList<Letter> letters = [.. Pdf.Letters(pdf).Where(l => l.Value == "X")];
        Assert.Equal(opaque.Count, letters.Count);
        for (int i = 0; i < opaque.Count; i++)
        {
            PdfColor expected = PdfColor.Parse(opaque[i].Value);
            (double r, double g, double b) = letters[i].Color.ToRGBValues();
            Assert.True(
                (expected.R, expected.G, expected.B) == (To255(r), To255(g), To255(b)),
                $"{opaque[i].Name} {opaque[i].Value} rendered as {To255(r)},{To255(g)},{To255(b)}");
        }
    }

    private static int To255(double channel) => (int)Math.Round(channel * 255);

    private static double Luminance(string hex)
    {
        PdfColor c = PdfColor.Parse(hex);
        return (0.2126 * c.R) + (0.7152 * c.G) + (0.0722 * c.B);
    }

    private static IEnumerable<FieldInfo> Constants(Type type) =>
        type.GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral && f.FieldType == typeof(string));

    private static List<(string Name, string Value)> AllConstants() =>
    [
        .. Constants(typeof(Colors)).Select(f => (f.Name, (string)f.GetRawConstantValue()!)),
        .. typeof(Colors).GetNestedTypes().OrderBy(t => t.Name, StringComparer.Ordinal)
            .SelectMany(t => Constants(t).OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => ($"{t.Name}.{f.Name}", (string)f.GetRawConstantValue()!))),
    ];

    [GeneratedRegex("^#([0-9A-F]{6}|[0-9A-F]{8})$")]
    private static partial Regex HexPattern();
}
