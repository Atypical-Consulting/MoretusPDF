using MoretusPDF.Drawing;
using MoretusPDF.Fluent;
using MoretusPDF.Fonts;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace MoretusPDF.Tests;

public sealed class TypographyWeightTests
{
    /// <summary>Registered Roboto faces: Light 300, Regular 400, Medium 500, Bold 700, Black 900 (+ Italic 400).</summary>
    public static TheoryData<string, string, bool> Methods => new()
    {
        { nameof(TextStyleExtensions.Thin), "Roboto-Light", false },
        { nameof(TextStyleExtensions.ExtraLight), "Roboto-Light", false },
        { nameof(TextStyleExtensions.Light), "Roboto-Light", false },
        { nameof(TextStyleExtensions.NormalWeight), "Roboto-Regular", false },
        { nameof(TextStyleExtensions.Medium), "Roboto-Medium", false },
        { nameof(TextStyleExtensions.SemiBold), "Roboto-Bold", false },
        { nameof(TextStyleExtensions.Bold), "Roboto-Bold", false },
        { nameof(TextStyleExtensions.ExtraBold), "Roboto-Black", false },
        { nameof(TextStyleExtensions.Black), "Roboto-Black", false },
        { nameof(TextStyleExtensions.ExtraBlack), "Roboto-Black", false },
    };

    [Theory]
    [MemberData(nameof(Methods))]
    public void Span_weight_methods_pick_the_CSS_matching_face(string method, string face, bool synthetic)
    {
        byte[] pdf = Typography.Render(c => c.Text(text =>
        {
            TextSpanDescriptor span = text.Span("Weight");
            _ = method switch
            {
                "Thin" => span.Thin(),
                "ExtraLight" => span.ExtraLight(),
                "Light" => span.Light(),
                "NormalWeight" => span.NormalWeight(),
                "Medium" => span.Medium(),
                "SemiBold" => span.SemiBold(),
                "Bold" => span.Bold(),
                "ExtraBold" => span.ExtraBold(),
                "Black" => span.Black(),
                "ExtraBlack" => span.ExtraBlack(),
                _ => throw new ArgumentOutOfRangeException(nameof(method)),
            };
        }));
        Assets.Save($"typography-weight-{method}.pdf", pdf);

        Assert.Equal("Weight", Pdf.PageTexts(pdf).Single());
        Assert.All(Pdf.Letters(pdf), l =>
        {
            Assert.EndsWith("+" + face, l.FontName, StringComparison.Ordinal);
            Assert.Equal(synthetic ? TextRenderingMode.FillThenStroke : TextRenderingMode.Fill, l.RenderingMode);
        });
    }

    [Theory]
    [MemberData(nameof(Methods))]
    public void Text_style_weight_methods_match_the_span_methods(string method, string face, bool synthetic)
    {
        TextStyle style = method switch
        {
            "Thin" => TextStyle.Default.Thin(),
            "ExtraLight" => TextStyle.Default.ExtraLight(),
            "Light" => TextStyle.Default.Light(),
            "NormalWeight" => TextStyle.Default.NormalWeight(),
            "Medium" => TextStyle.Default.Medium(),
            "SemiBold" => TextStyle.Default.SemiBold(),
            "Bold" => TextStyle.Default.Bold(),
            "ExtraBold" => TextStyle.Default.ExtraBold(),
            "Black" => TextStyle.Default.Black(),
            "ExtraBlack" => TextStyle.Default.ExtraBlack(),
            _ => throw new ArgumentOutOfRangeException(nameof(method)),
        };

        byte[] pdf = Typography.Render(c => c.DefaultTextStyle(style).Text("Weight"));

        Assert.All(Pdf.Letters(pdf), l =>
        {
            Assert.EndsWith("+" + face, l.FontName, StringComparison.Ordinal);
            Assert.Equal(synthetic ? TextRenderingMode.FillThenStroke : TextRenderingMode.Fill, l.RenderingMode);
        });
    }

    /// <summary>CSS Fonts 4 §5.2 weight matching against the faces 300, 400, 500, 700 and 900.</summary>
    [Theory]
    [InlineData(100, 300)]
    [InlineData(250, 300)]
    [InlineData(300, 300)]
    [InlineData(350, 300)]
    [InlineData(399, 300)]
    [InlineData(400, 400)]
    [InlineData(450, 500)]
    [InlineData(500, 500)]
    [InlineData(550, 700)]
    [InlineData(600, 700)]
    [InlineData(800, 900)]
    [InlineData(950, 900)]
    [InlineData(1000, 900)]
    public void Weight_matching_follows_the_CSS_algorithm(int desired, int expected)
    {
        Assert.Equal(expected, FontManager.Resolve(["Roboto"], desired, italic: false).Primary.Font.Weight);
    }

    [Fact]
    public void Weight_matching_between_400_and_500_prefers_lighter_before_heavier_beyond_500()
    {
        // Faces 300 and 900 only: 450 looks up to 500 (none), then down (300) before going above 500.
        IReadOnlyList<OpenTypeFont> faces = [Typography.Font("Roboto-Light.ttf"), Typography.Font("Roboto-Black.ttf")];
        Assert.Equal(300, FontManager.Match(faces, 450, italic: false).Font.Weight);
        Assert.Equal(900, FontManager.Match(faces, 600, italic: false).Font.Weight);
        Assert.Equal(300, FontManager.Match(faces, 299, italic: false).Font.Weight);
    }

    [Fact]
    public void Synthetic_bold_only_when_600_or_more_is_requested_and_the_best_face_is_lighter()
    {
        // DejaVu Sans has a single 400 face.
        Assert.False(FontManager.Resolve(["DejaVu Sans"], 500, italic: false).Primary.SyntheticBold);
        Assert.True(FontManager.Resolve(["DejaVu Sans"], 600, italic: false).Primary.SyntheticBold);
        Assert.True(FontManager.Resolve(["DejaVu Sans"], 1000, italic: false).Primary.SyntheticBold);
        Assert.False(FontManager.Resolve(["Roboto"], 600, italic: false).Primary.SyntheticBold);

        byte[] pdf = Typography.Render(c => c.Text(text =>
        {
            text.Span("Medium ").FontFamily("DejaVu Sans").Medium();
            text.Span("SemiBold").FontFamily("DejaVu Sans").SemiBold();
        }));
        Assets.Save("typography-weight-synthetic.pdf", pdf);

        IReadOnlyList<Letter> letters = Typography.Glyphs(pdf);
        Assert.All(letters, l => Assert.EndsWith("+DejaVuSans", l.FontName, StringComparison.Ordinal));
        Assert.All(letters.Take(6), l => Assert.Equal(TextRenderingMode.Fill, l.RenderingMode));
        Assert.All(letters.Skip(6), l => Assert.Equal(TextRenderingMode.FillThenStroke, l.RenderingMode));
    }

    [Fact]
    public void Italic_faces_are_preferred_over_weight()
    {
        ResolvedFont boldItalic = FontManager.Resolve(["Roboto"], 700, italic: true).Primary;
        Assert.Equal("Roboto-Italic", boldItalic.Font.PostScriptName);
        Assert.True(boldItalic.SyntheticBold);
        Assert.False(boldItalic.SyntheticItalic);

        ResolvedFont lightItalic = FontManager.Resolve(["Roboto"], 300, italic: true).Primary;
        Assert.Equal("Roboto-Italic", lightItalic.Font.PostScriptName);
        Assert.False(lightItalic.SyntheticBold);

        ResolvedFont slanted = FontManager.Resolve(["DejaVu Sans"], 400, italic: true).Primary;
        Assert.True(slanted.SyntheticItalic);
    }

    [Fact]
    public void Paragraph_mixes_weights_and_inherits_from_default_style()
    {
        byte[] pdf = Typography.Render(c => c.DefaultTextStyle(x => x.Light()).Text(text =>
        {
            text.Span("L");
            text.Span("M").Medium();
            text.Span("B").Weight(FontWeight.Black);
            text.Span("R").Bold(false);
        }));

        IReadOnlyList<Letter> letters = Pdf.Letters(pdf);
        Assert.Equal(["Roboto-Light", "Roboto-Medium", "Roboto-Black", "Roboto-Regular"], letters.Select(l => l.FontName![7..]));
    }

    [Fact]
    public void Weights_have_QuestPDF_values_and_unknown_weights_are_rejected()
    {
        Assert.Equal([100, 200, 300, 400, 500, 600, 700, 800, 900, 1000], Enum.GetValues<FontWeight>().Select(w => (int)w));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextStyle.Default.Weight((FontWeight)450));
    }
}
