using MoretusPDF.Fluent;
using MoretusPDF.Fonts;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace MoretusPDF.Tests;

/// <summary>Adversarial checks of the text step of the typography track: each test demonstrates a defect.</summary>
public sealed class TypographyAdversarialRound1Tests
{
    private const string Url = "https://example.com/";

    [Fact]
    public void A_hyperlink_container_covers_its_content_not_all_the_space_its_parent_offers()
    {
        // QuestPDF semantics: the link area is the measured size of the content. Here the content is one
        // short line of text, yet the whole 460 x 360 content area of the page becomes clickable.
        byte[] pdf = Typography.Render(c => c.Hyperlink(Url).Text("Click"));
        Assets.Save("typography-adversarial-hyperlink-container-size.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        PdfRectangle link = Assert.Single(document.GetPage(1).GetHyperlinks()).Bounds;
        List<Letter> line = Assert.Single(TextLayout.Lines(pdf));
        double textRight = line[^1].EndBaseLine.X;

        Assert.True(link.Height < 20, $"link {TextLayout.Describe(link)} is {link.Height:0.##} pt tall for one 12 pt line");
        Assert.True(link.Right <= textRight + 1, $"link {TextLayout.Describe(link)} extends past the text, which ends at {textRight:0.##}");
    }

    [Fact]
    public void A_soft_hyphen_break_never_draws_its_hyphen_outside_the_available_width()
    {
        // The box is 1 pt wider than "Donau": the word part fits, the shown hyphen (about 3.3 pt) does not.
        byte[] probe = Typography.Render(c => c.Text("Donau"));
        List<Letter> donau = Assert.Single(TextLayout.Lines(probe));
        float width = (float)(donau[^1].EndBaseLine.X - donau[0].StartBaseLine.X) + 1;

        byte[] pdf = Typography.Render(c => c.Width(width).Text("Donau­dampf"));
        Assets.Save("typography-adversarial-soft-hyphen-overflow.pdf", pdf);

        double right = Typography.Margin + width;
        foreach (Letter letter in TextLayout.Lines(pdf).SelectMany(l => l))
        {
            Assert.True(letter.EndBaseLine.X <= right + 0.05, $"'{letter.Value}' ends at {letter.EndBaseLine.X:0.###}, past the {right:0.###} edge of the box");
        }
    }

    [Fact]
    public void The_underline_of_justified_text_is_continuous_across_the_widened_gaps()
    {
        // Normal spaces are underlined, but the extra width justification adds to each gap is not: the
        // underline of a justified line has a hole after every word.
        byte[] pdf = Typography.Render(c => c.Width(200).Text(t =>
        {
            t.Justify();
            t.Span("lorem ipsum dolor sit amet consectetur adipiscing elit sed do eiusmod tempor").Underline();
        }));
        Assets.Save("typography-adversarial-justify-underline.pdf", pdf);

        List<PdfRectangle> firstLine = [.. TextLayout.Fills(pdf)
            .Select(f => f.Box)
            .GroupBy(b => Math.Round(b.Top, 1))
            .OrderByDescending(g => g.Key)
            .First()
            .OrderBy(b => b.Left)];
        Assert.Equal(Typography.Margin, firstLine[0].Left, 0.05);
        Assert.Equal(Typography.Margin + 200, firstLine[^1].Right, 0.05);
        for (int i = 1; i < firstLine.Count; i++)
        {
            Assert.True(firstLine[i].Left <= firstLine[i - 1].Right + 0.05,
                $"hole in the underline between {firstLine[i - 1].Right:0.###} and {firstLine[i].Left:0.###}");
        }
    }

    [Fact]
    public void Kerning_still_applies_after_a_hyphen_where_the_line_does_not_break()
    {
        // DejaVu Sans kerns "-T" by -188 units (HarfBuzz oracle). The hyphen is a break opportunity, so the
        // layout shapes "Saint-" and "Tropez" apart and the pair loses its kerning, though both sit on one line.
        OpenTypeFont font = Typography.Font("DejaVuSans.ttf");
        int kern = Typography.Oracle("DejaVuSans.kern.txt")[('-', 'T')];
        Assert.Equal(-188, kern);

        byte[] pdf = Typography.Render(c => c.Text("Saint-Tropez").FontFamily("DejaVu Sans"));
        Assets.Save("typography-adversarial-kerning-after-hyphen.pdf", pdf);

        List<Letter> line = Assert.Single(TextLayout.Lines(pdf));
        int hyphen = line.FindIndex(l => l.Value == "-");
        Assert.Equal("T", line[hyphen + 1].Value);
        double expected = (font.GetAdvance(font.GetGlyph('-')) + kern) * 12.0 / font.UnitsPerEm;
        Assert.Equal(expected, line[hyphen + 1].StartBaseLine.X - line[hyphen].StartBaseLine.X, 0.01);
    }

    [Fact]
    public void The_underline_of_one_span_stays_straight_when_a_character_falls_back_to_another_font()
    {
        // "→" is not in Roboto and is drawn with DejaVu Sans, whose underline metrics differ: the underline
        // of this single span steps down and changes thickness under the arrow.
        byte[] pdf = Typography.Render(c => c.Text(t => t.Span("Bruxelles → Nice").Underline()));
        Assets.Save("typography-adversarial-fallback-underline.pdf", pdf);

        List<PdfRectangle> underlines = [.. TextLayout.Fills(pdf).Select(f => f.Box)];
        Assert.True(underlines.Count >= 1);
        Assert.All(underlines, u =>
        {
            Assert.Equal(underlines[0].Bottom, u.Bottom, 0.01);
            Assert.Equal(underlines[0].Top, u.Top, 0.01);
        });
    }
}
