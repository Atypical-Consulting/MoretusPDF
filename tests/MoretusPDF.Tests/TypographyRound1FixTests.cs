using System.Diagnostics.CodeAnalysis;
using MoretusPDF.Fluent;
using MoretusPDF.Fonts;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace MoretusPDF.Tests;

/// <summary>Companion checks of the round 1 fixes: kerning across break opportunities, soft hyphen cuts, link size.</summary>
public sealed class TypographyRound1FixTests
{
    private const string Url = "https://example.com/";

    [Fact]
    public void The_measured_width_includes_the_kerning_after_a_hyphen()
    {
        // Right alignment places the line from its measured width: if the measurement missed the "-T" kern the
        // drawn text would stop 1.1 pt short of the right edge.
        byte[] pdf = Typography.Render(c => c.Text("Saint-Tropez").FontFamily("DejaVu Sans").AlignRight());
        Assets.Save("typography-round1-kerned-hyphen-right-aligned.pdf", pdf);

        List<Letter> line = Assert.Single(TextLayout.Lines(pdf));
        Assert.Equal("Saint-Tropez", TextLayout.Text(line));
        Assert.Equal(TextLayout.Right, line[^1].EndBaseLine.X, 0.01);
    }

    [Theory]
    [InlineData(0x00AD)]
    [InlineData(0x200B)]
    public void Kerning_applies_across_an_invisible_break_opportunity_not_taken(int separator)
    {
        string text = $"A{(char)separator}V";
        OpenTypeFont font = Typography.Font("DejaVuSans.ttf");
        int kern = Typography.Oracle("DejaVuSans.kern.txt")[('A', 'V')];
        Assert.Equal(-131, kern);

        byte[] pdf = Typography.Render(c => c.Text(text).FontFamily("DejaVu Sans"));
        Assets.Save($"typography-round1-kerned-across-U{separator:X4}.pdf", pdf);

        List<Letter> line = Assert.Single(TextLayout.Lines(pdf));
        Assert.Equal("AV", TextLayout.Text(line));
        double expected = (font.GetAdvance(font.GetGlyph('A')) + kern) * 12.0 / font.UnitsPerEm;
        Assert.Equal(expected, line[1].StartBaseLine.X - line[0].StartBaseLine.X, 0.01);
    }

    [Fact]
    [SuppressMessage("Globalization", "CA1307", Justification = "EndsWith(char) is ordinal.")]
    public void A_word_that_fits_only_without_its_soft_hyphen_is_cut_between_glyphs_and_keeps_all_its_letters()
    {
        byte[] probe = Typography.Render(c => c.Text("Donau"));
        List<Letter> donau = Assert.Single(TextLayout.Lines(probe));
        float width = (float)(donau[^1].EndBaseLine.X - donau[0].StartBaseLine.X) + 1;

        byte[] pdf = Typography.Render(c => c.Width(width).Text("Donau\u00ADdampf"));
        Assets.Save("typography-round1-soft-hyphen-cut.pdf", pdf);

        List<string> lines = [.. TextLayout.Lines(pdf).Select(TextLayout.Text)];
        Assert.Equal("Donaudampf", string.Concat(lines).Replace("-", string.Empty, StringComparison.Ordinal));

        // The hyphen is shown only where the line breaks at the soft hyphen, after the final "u" of "Donau".
        Assert.Equal(1, lines.Count(l => l.EndsWith('-')));
        Assert.EndsWith("u-", lines.Single(l => l.EndsWith('-')), StringComparison.Ordinal);
    }

    [Fact]
    public void A_hyperlink_container_in_a_column_item_is_as_wide_as_its_text()
    {
        byte[] pdf = Typography.Render(c => c.Column(column =>
        {
            column.Item().Text("Before");
            column.Item().Hyperlink(Url).Text("Site");
            column.Item().Text("After");
        }));
        Assets.Save("typography-round1-hyperlink-column-item.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        PdfRectangle link = Assert.Single(document.GetPage(1).GetHyperlinks()).Bounds;
        List<List<Letter>> lines = TextLayout.Lines(pdf);
        Assert.Equal(["Before", "Site", "After"], lines.Select(TextLayout.Text));
        Assert.Equal(Typography.Margin, link.Left, 0.01);
        Assert.Equal(lines[1][^1].EndBaseLine.X, link.Right, 0.01);

        // Vertically the link stays between the neighbouring lines.
        Assert.True(link.Top < lines[0][0].StartBaseLine.Y, $"link {TextLayout.Describe(link)} overlaps the line above");
        Assert.True(link.Bottom > lines[2][0].BoundingBox.Top, $"link {TextLayout.Describe(link)} overlaps the line below");
        Assert.All(lines[1], l => TextLayout.Inside(l.BoundingBox, link));
    }
}
