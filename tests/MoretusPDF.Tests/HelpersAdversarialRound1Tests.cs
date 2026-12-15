using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>Adversarial checks of the helpers track against QuestPDF 2024.x behaviour.</summary>
public sealed class HelpersAdversarialRound1Tests
{
    /// <summary>
    /// QuestPDF's <c>Color.FromHex</c> accepts the 4-digit "#ARGB" short form (observed on the published
    /// QuestPDF 2024.12.3 package: "#8F00" gives 0x88FF0000). MoretusPDF's Color rejects it with an ArgumentException.
    /// </summary>
    [Theory]
    [InlineData("#8F00")]
    [InlineData("8F00")]
    public void Color_from_hex_accepts_the_argb_short_form_like_questpdf(string hex)
    {
        Assert.Equal(Color.FromARGB(0x88, 0xFF, 0x00, 0x00), Color.FromHex(hex));
    }

    /// <summary>A ported Color variable initialised with "#ARGB" must paint its colour ("#F0A0" = opaque #00AA00).</summary>
    [Fact]
    public void Argb_short_form_color_variable_paints_through_the_pdf()
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            Color green = "#F0A0";
            page.Size(PageSizes.A6);
            page.Content().Text("Argb").FontFamily("Roboto").FontColor(green);
        })).GeneratePdf();
        Assets.Save("helpers-adversarial-argb-short.pdf", pdf);

        (double r, double g, double b) = Pdf.Letters(pdf)[0].Color.ToRGBValues();
        Assert.Equal((0x00, 0xAA, 0x00), ((int)Math.Round(r * 255), (int)Math.Round(g * 255), (int)Math.Round(b * 255)));
    }
}
