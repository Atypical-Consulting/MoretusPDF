using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>
/// Adversarial checks, round 2: whitespace around hex colours. The published QuestPDF 2024.12.3 package trims
/// surrounding whitespace ("#F00 " is opaque red) and rejects malformed lengths ("FFFFF " throws). MoretusPDF's
/// PdfColor.Parse lets uint.TryParse(HexNumber) swallow the whitespace AFTER the 3/4-digit expansion and the
/// length check, so a short form with a stray space or newline becomes alpha 0 (invisible), and a 5- or 7-digit
/// value padded with a space is silently accepted as another colour.
/// </summary>
public sealed class HelpersAdversarialRound2Tests
{
    /// <summary>QuestPDF 2024.12.3 results observed at runtime in the scratchpad probe.</summary>
    [Theory]
    [InlineData("#F00 ", 0xFFFF0000u)]
    [InlineData(" F00", 0xFFFF0000u)]
    [InlineData("F00\n", 0xFFFF0000u)]
    [InlineData("\tFFF", 0xFFFFFFFFu)]
    [InlineData("#F44336\n", 0xFFF44336u)]
    [InlineData(" #F44336", 0xFFF44336u)]
    public void Color_from_hex_trims_surrounding_whitespace_like_questpdf(string hex, uint expected)
    {
        Assert.Equal(expected, Color.FromHex(hex).Hex);
    }

    /// <summary>QuestPDF 2024.12.3 throws for these; MoretusPDF silently returns a different colour.</summary>
    [Theory]
    [InlineData("FFFFF ")]
    [InlineData(" 12345")]
    [InlineData("1234567 ")]
    public void Color_from_hex_rejects_malformed_lengths_padded_with_whitespace(string hex)
    {
        Assert.Throws<ArgumentException>(() => Color.FromHex(hex));
    }

    /// <summary>A colour read from configuration with a trailing space must still paint; today the text vanishes.</summary>
    [Fact]
    public void Short_hex_colour_with_trailing_space_paints_the_text()
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A6);
            page.Content().Text("Visible").FontFamily("Roboto").FontColor("#F00 ");
        })).GeneratePdf();
        Assets.Save("helpers-adversarial-hex-whitespace.pdf", pdf);

        UglyToad.PdfPig.Content.Letter letter = Assert.Single(Pdf.Letters(pdf), l => l.Value == "V");
        (double r, double g, double b) = letter.Color.ToRGBValues();
        Assert.Equal((255, 0, 0), ((int)Math.Round(r * 255), (int)Math.Round(g * 255), (int)Math.Round(b * 255)));
    }
}
