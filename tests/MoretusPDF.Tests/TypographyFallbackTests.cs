using MoretusPDF.Drawing;
using MoretusPDF.Fluent;
using MoretusPDF.Fonts;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

public sealed class TypographyFallbackTests
{
    private const string Route = "Bruxelles → Nice";

    [Fact]
    public void Test_fonts_have_the_coverage_the_fallback_tests_rely_on()
    {
        Assert.False(Typography.Font("Roboto-Regular.ttf").HasGlyph('→'));
        Assert.True(Typography.Font("DejaVuSans.ttf").HasGlyph('→'));
        Assert.True(Typography.Font("SourceSans3-Regular.otf").HasGlyph('→'));
        foreach (string file in new[] { "Roboto-Regular.ttf", "DejaVuSans.ttf", "SourceSans3-Regular.otf" })
        {
            Assert.False(Typography.Font(file).HasGlyph('漢'));
        }
    }

    [Fact]
    public void Arrow_missing_from_Roboto_is_drawn_with_the_listed_fallback_family()
    {
        byte[] pdf = Typography.Render(c => c.Text(Route).FontFamily("Roboto", "DejaVu Sans").FontSize(18));
        Assets.Save("typography-fallback-arrow.pdf", pdf);

        Assert.Equal(Route, Pdf.PageTexts(pdf).Single());
        IReadOnlyList<Letter> glyphs = Typography.Glyphs(pdf);
        Letter arrow = Assert.Single(glyphs, l => l.Value == "→");
        Assert.EndsWith("+DejaVuSans", arrow.FontName, StringComparison.Ordinal);
        Assert.All(glyphs.Where(l => l.Value != "→"), l => Assert.EndsWith("+Roboto-Regular", l.FontName, StringComparison.Ordinal));
    }

    [Fact]
    public void Style_level_family_list_applies_to_spans_too()
    {
        byte[] pdf = Typography.Render(c => c
            .DefaultTextStyle(TextStyle.Default.FontFamily("Roboto", "DejaVu Sans"))
            .Text(text =>
            {
                text.Span("Bruxelles ");
                text.Span("→").FontSize(20);
                text.Span(" Nice");
            }));

        Assert.Equal(Route, Pdf.PageTexts(pdf).Single());
        Assert.EndsWith("+DejaVuSans", Typography.Glyphs(pdf).Single(l => l.Value == "→").FontName, StringComparison.Ordinal);
    }

    [Fact]
    public void Listed_order_wins_over_registration_order()
    {
        byte[] pdf = Typography.Render(c => c.Text(Route).FontFamily("Roboto", "Source Sans 3"));

        Assert.Equal(Route, Pdf.PageTexts(pdf).Single());
        Assert.Equal("SourceSans3-Regular", Typography.Glyphs(pdf).Single(l => l.Value == "→").FontName);
    }

    [Fact]
    public void Unlisted_glyphs_come_from_the_registered_fonts_in_registration_order()
    {
        // Only Roboto is requested: DejaVu Sans is registered before Source Sans 3, so it provides the arrow.
        byte[] pdf = Typography.Render(c => c.Text(Route).FontFamily("Roboto"));

        Assert.Equal(Route, Pdf.PageTexts(pdf).Single());
        Assert.EndsWith("+DejaVuSans", Typography.Glyphs(pdf).Single(l => l.Value == "→").FontName, StringComparison.Ordinal);
    }

    [Fact]
    public void First_registered_listed_family_is_the_primary_font()
    {
        byte[] pdf = Typography.Render(c => c.Text("Nice").FontFamily("Not Registered", "DejaVu Sans", "Roboto"));

        Assert.All(Typography.Glyphs(pdf), l => Assert.EndsWith("+DejaVuSans", l.FontName, StringComparison.Ordinal));
    }

    [Fact]
    public void Character_no_font_has_is_the_notdef_glyph_of_the_primary_font()
    {
        byte[] pdf = Typography.Render(c => c.Text("A漢B").FontFamily("Roboto", "DejaVu Sans"));
        Assets.Save("typography-fallback-notdef.pdf", pdf);

        IReadOnlyList<Letter> letters = Pdf.Letters(pdf);
        Assert.Equal(3, letters.Count);
        Assert.All(letters, l => Assert.EndsWith("+Roboto-Regular", l.FontName, StringComparison.Ordinal));
        OpenTypeFont roboto = Typography.Font("Roboto-Regular.ttf");
        string expected = $"<{roboto.GetGlyph('A'):X4}0000{roboto.GetGlyph('B'):X4}> Tj";
        Assert.Contains(expected, Typography.Content(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void Font_change_inside_a_word_keeps_measured_and_drawn_widths_identical()
    {
        // Right alignment places the line from its measured width: the drawn end must land on the margin.
        const float Width = 400;
        byte[] pdf = Typography.Render(c => c.Text("AVA→VA→→To").FontFamily("Roboto", "DejaVu Sans").FontSize(30).AlignRight(), Width);

        IReadOnlyList<Letter> letters = Pdf.Letters(pdf);
        Assert.Equal(10, letters.Count);
        Assert.Equal(Width - Typography.Margin, letters[^1].EndBaseLine.X, 0.01);
        for (int i = 1; i < letters.Count; i++)
        {
            Assert.True(letters[i].StartBaseLine.X > letters[i - 1].StartBaseLine.X);
        }
    }

    [Fact]
    public void Fallback_text_wraps_and_extracts_in_order()
    {
        string text = string.Join(' ', Enumerable.Range(1, 40).Select(i => $"Gare{i}→Ville{i}"));
        byte[] pdf = Typography.Render(c => c.Text(text).FontFamily("Roboto", "DejaVu Sans").FontSize(11), 300, 600);
        Assets.Save("typography-fallback-wrap.pdf", pdf);

        IReadOnlyList<Letter> letters = Pdf.Letters(pdf);
        Assert.True(letters.Select(l => Math.Round(l.StartBaseLine.Y, 2)).Distinct().Count() > 3);
        Assert.All(letters, l => Assert.InRange(l.EndBaseLine.X, Typography.Margin - 0.01, 300 - Typography.Margin + 0.01));
        Assert.Equal(text.Replace(" ", string.Empty, StringComparison.Ordinal), string.Concat(Typography.Glyphs(pdf).Select(l => l.Value)));
    }

    [Fact]
    public void Fallback_output_is_deterministic()
    {
        byte[] first = Typography.Render(c => c.Text(Route + " 漢").FontFamily("Roboto", "Source Sans 3", "DejaVu Sans"));
        byte[] second = Typography.Render(c => c.Text(Route + " 漢").FontFamily("Roboto", "Source Sans 3", "DejaVu Sans"));

        Assert.Equal(first, second);
    }

    [Fact]
    public void Font_family_arguments_are_validated()
    {
        Assert.Throws<ArgumentException>(() => TextStyle.Default.FontFamily());
        Assert.Throws<ArgumentNullException>(() => TextStyle.Default.FontFamily(null!));
        Assert.Throws<ArgumentException>(() => TextStyle.Default.FontFamily("Roboto", " "));
    }

    [Fact]
    public void Resolution_builds_the_chain_listed_first_then_registered_order()
    {
        FontSet fonts = FontManager.Resolve(["source sans 3", "Roboto"], 400, italic: false);

        Assert.Equal("SourceSans3-Regular", fonts.Primary.Font.PostScriptName);
        Assert.Equal("SourceSans3-Regular", fonts.For('→').Font.PostScriptName);
        Assert.Equal("SourceSans3-Regular", fonts.For('漢').Font.PostScriptName);
        Assert.Equal("Roboto-Regular", FontManager.Resolve(null, 400, italic: false).Primary.Font.PostScriptName);
        Assert.Equal("DejaVuSans", FontManager.Resolve(null, 400, italic: false).For('→').Font.PostScriptName);
    }
}
