using MoretusPDF.Fluent;
using MoretusPDF.Fonts;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

public sealed class TypographyKerningTests
{
    public static TheoryData<string, string, bool> Fonts => new()
    {
        { "Roboto-Regular.ttf", "Roboto-Regular.kern.txt", false },
        { "Roboto-Black.ttf", "Roboto-Black.kern.txt", false },
        { "DejaVuSans.ttf", "DejaVuSans.kern.txt", false },
        { "DejaVuSans.ttf", "DejaVuSans-kern-table.kern.txt", true },
        { "SourceSans3-Regular.otf", "SourceSans3-Regular.kern.txt", false },
    };

    /// <summary>
    /// Every ordered pair of 158 Latin characters (about 25 000 pairs per font) must get exactly the
    /// adjustment HarfBuzz applies: covers GPOS pair formats 1 and 2, extension lookups, and the
    /// legacy 'kern' table (DejaVu with its GPOS hidden, as in make_oracle.py --hide-gpos).
    /// </summary>
    [Theory]
    [MemberData(nameof(Fonts))]
    public void Every_pair_matches_the_HarfBuzz_oracle(string file, string oracleFile, bool hideGpos)
    {
        byte[] data = Assets.Read($"Fonts/{file}");
        if (hideGpos)
        {
            RenameTable(data, "GPOS", "XPOS");
        }

        OpenTypeFont font = OpenTypeFont.Load(data)[0];
        Dictionary<(int Left, int Right), int> oracle = Typography.Oracle(oracleFile);
        int[] characters = [.. Typography.OracleCharacters().Where(font.HasGlyph)];
        List<string> mismatches = [];
        int kerned = 0;
        foreach (int left in characters)
        {
            foreach (int right in characters)
            {
                int expected = oracle.GetValueOrDefault((left, right));
                int actual = font.GetKerning(font.GetGlyph(left), font.GetGlyph(right));
                kerned += actual != 0 ? 1 : 0;
                if (actual != expected)
                {
                    mismatches.Add($"U+{left:X4} U+{right:X4}: expected {expected}, got {actual}");
                }
            }
        }

        Assert.True(font.HasKerning);
        Assert.Equal(oracle.Count, kerned);
        Assert.True(mismatches.Count == 0, string.Join('\n', mismatches.Take(20)));
    }

    [Fact]
    public void Font_without_kerning_data_kerns_nothing()
    {
        byte[] data = Assets.Read("Fonts/DejaVuSans.ttf");
        RenameTable(data, "GPOS", "XPOS");
        RenameTable(data, "kern", "xern");
        OpenTypeFont font = OpenTypeFont.Load(data)[0];

        Assert.False(font.HasKerning);
        Assert.Equal(0, font.GetKerning(font.GetGlyph('A'), font.GetGlyph('V')));
    }

    [Theory]
    [InlineData("AV", 'A', 'V', -87)]
    [InlineData("To", 'T', 'o', -99)]
    public void Pair_advance_shrinks_by_exactly_the_font_kerning(string pair, char left, char right, int kerning)
    {
        const float Size = 100;
        OpenTypeFont roboto = Typography.Font("Roboto-Regular.ttf");
        Assert.Equal(kerning, roboto.GetKerning(roboto.GetGlyph(left), roboto.GetGlyph(right)));

        byte[] pdf = Typography.Render(c => c.Text(pair).FontSize(Size));
        Assets.Save($"typography-kerning-{pair}.pdf", pdf);

        IReadOnlyList<Letter> letters = Pdf.Letters(pdf);
        Assert.Equal(pair, string.Concat(letters.Select(l => l.Value)));
        double distance = letters[1].StartBaseLine.X - letters[0].StartBaseLine.X;
        double unkerned = roboto.GetAdvance(roboto.GetGlyph(left)) * Size / roboto.UnitsPerEm;
        Assert.Equal(unkerned + (kerning * Size / roboto.UnitsPerEm), distance, 0.01);
        Assert.Equal(unkerned, letters[0].EndBaseLine.X - letters[0].StartBaseLine.X, 0.01);
    }

    [Fact]
    public void Kerning_is_written_as_TJ_adjustments_and_text_extraction_is_unchanged()
    {
        byte[] pdf = Typography.Render(c => c.Text("AVATAR To WAVE").FontSize(24));
        Assets.Save("typography-kerning-text.pdf", pdf);

        Assert.Equal("AVATAR To WAVE", Pdf.PageTexts(pdf).Single());
        string content = Typography.Content(pdf);
        Assert.Contains("] TJ", content, StringComparison.Ordinal);
        Assert.Contains("> 42.4805 <", content, StringComparison.Ordinal); // AV: 87 * 1000 / 2048
    }

    [Fact]
    public void Line_breaking_uses_kerned_widths()
    {
        const float Size = 20;
        const string Text = "AVAVAV AVAVAV";
        OpenTypeFont roboto = Typography.Font("Roboto-Regular.ttf");
        Dictionary<(int Left, int Right), int> oracle = Typography.Oracle("Roboto-Regular.kern.txt");
        int units = 0;
        int kerning = 0;
        for (int i = 0; i < Text.Length; i++)
        {
            units += roboto.GetAdvance(roboto.GetGlyph(Text[i]));
            if (i > 0 && Text[i] != ' ' && Text[i - 1] != ' ')
            {
                kerning += oracle[(Text[i - 1], Text[i])];
            }
        }

        double kerned = (units + kerning) * Size / roboto.UnitsPerEm;
        double unkerned = units * Size / roboto.UnitsPerEm;
        Assert.True(unkerned - kerned > 5, "the kerning must matter for this test to be meaningful");

        Assert.Equal(1, LineCount((float)kerned + 0.05f));
        Assert.Equal(2, LineCount((float)kerned - 0.05f));

        int LineCount(float width)
        {
            byte[] pdf = Typography.Render(c => c.Width(width).Text(Text).FontSize(Size));
            Assert.Equal("AVAVAVAVAVAV", string.Concat(Typography.Glyphs(pdf).Select(l => l.Value)));
            return Pdf.Letters(pdf).Select(l => Math.Round(l.StartBaseLine.Y, 2)).Distinct().Count();
        }
    }

    [Fact]
    public void Kerning_applies_to_CFF_fonts_through_extension_lookups()
    {
        const float Size = 100;
        OpenTypeFont source = Typography.Font("SourceSans3-Regular.otf");
        byte[] pdf = Typography.Render(c => c.Text("AV").FontFamily("Source Sans 3").FontSize(Size));

        IReadOnlyList<Letter> letters = Pdf.Letters(pdf);
        double expected = (source.GetAdvance(source.GetGlyph('A')) - 14) * Size / source.UnitsPerEm;
        Assert.Equal(expected, letters[1].StartBaseLine.X - letters[0].StartBaseLine.X, 0.01);
    }

    private static void RenameTable(byte[] font, string from, string to)
    {
        int count = (font[4] << 8) | font[5];
        for (int i = 0; i < count; i++)
        {
            int record = 12 + (i * 16);
            if (System.Text.Encoding.ASCII.GetString(font, record, 4) == from)
            {
                System.Text.Encoding.ASCII.GetBytes(to, 0, 4, font, record);
                return;
            }
        }

        Assert.Fail($"table {from} not found");
    }
}
