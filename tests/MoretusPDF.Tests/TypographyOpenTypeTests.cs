using System.Buffers.Binary;
using MoretusPDF.Drawing;
using MoretusPDF.Fluent;
using MoretusPDF.Fonts;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace MoretusPDF.Tests;

public sealed class TypographyOpenTypeTests
{
    private const string Sample = "Typographie AVATAR 0123 éàçÉ «fi»";

    [Fact]
    public void CFF_font_is_embedded_as_CIDFontType0_with_an_OpenType_FontFile3()
    {
        byte[] pdf = Typography.Render(c => c.Text(Sample).FontFamily("Source Sans 3").FontSize(14));
        Assets.Save("typography-otf-cff.pdf", pdf);

        Assert.Equal(Sample, Pdf.PageTexts(pdf).Single());
        Assert.All(Typography.Glyphs(pdf), l => Assert.Equal("SourceSans3-Regular", l.FontName));

        Dictionary<int, string> objects = Typography.Objects(pdf);
        string cidFont = Assert.Single(objects.Values, d => d.Contains("/Subtype /CIDFontType0 ", StringComparison.Ordinal));
        Assert.DoesNotContain("/CIDToGIDMap", cidFont, StringComparison.Ordinal);
        Assert.DoesNotContain(objects.Values, d => d.Contains("/FontFile2", StringComparison.Ordinal));
        int program = Assert.Single(Typography.References(pdf, "/FontFile3"));
        Assert.Contains("/Subtype /OpenType", objects[program], StringComparison.Ordinal);
        Assert.Contains("/Encoding /Identity-H", string.Concat(objects.Values), StringComparison.Ordinal);
        Assert.Single(Typography.References(pdf, "/ToUnicode"));
    }

    [Fact]
    public void CFF_glyph_widths_in_the_PDF_are_the_font_advances()
    {
        const float Size = 40;
        OpenTypeFont source = Typography.Font("SourceSans3-Regular.otf");
        byte[] pdf = Typography.Render(c => c.Text("Wolf éà 7").FontFamily("Source Sans 3").FontSize(Size));

        IReadOnlyList<Letter> letters = Typography.Glyphs(pdf);
        Assert.Equal(7, letters.Count);
        Assert.All(letters, l =>
        {
            double advance = source.GetAdvance(source.GetGlyph(char.ConvertToUtf32(l.Value, 0))) * Size / source.UnitsPerEm;
            Assert.Equal(advance, l.EndBaseLine.X - l.StartBaseLine.X, 0.01);
        });
    }

    [Fact]
    public void Embedded_CFF_program_is_a_valid_standalone_OpenType_font()
    {
        OpenTypeFont source = Typography.Font("SourceSans3-Regular.otf");
        byte[] pdf = Typography.Render(c => c.Text(Sample).FontFamily("Source Sans 3"));
        byte[] program = Typography.Stream(pdf, Typography.References(pdf, "/FontFile3")[0]);

        Assert.Equal("OTTO"u8.ToArray(), program[..4]);
        Assert.Equal(0xB1B0AFBAu, Checksum(program)); // head.checkSumAdjustment makes the whole file sum to the magic.
        OpenTypeFont embedded = Assert.Single(OpenTypeFont.Load(program));
        Assert.True(embedded.IsCff);
        Assert.Equal(source.PostScriptName, embedded.PostScriptName);
        Assert.Equal(source.GlyphCount, embedded.GlyphCount);
        Assert.All(Sample.EnumerateRunes(), r => Assert.Equal(source.GetAdvance(source.GetGlyph(r.Value)), embedded.GetAdvance(embedded.GetGlyph(r.Value))));
        Assert.True(program.Length < Assets.Read("Fonts/SourceSans3-Regular.otf").Length, "layout tables are dropped");
    }

    [Fact]
    public void CFF_output_is_deterministic()
    {
        byte[] first = Typography.Render(c => c.Text(Sample).FontFamily("Source Sans 3"));
        byte[] second = Typography.Render(c => c.Text(Sample).FontFamily("Source Sans 3"));

        Assert.Equal(first, second);
    }

    [Fact]
    public void Collection_faces_are_all_parsed_in_file_order()
    {
        IReadOnlyList<OpenTypeFont> faces = OpenTypeFont.Load(Assets.Read("Fonts/Roboto-Collection.ttc"));

        Assert.Equal(["Roboto-Regular", "Roboto-Bold"], faces.Select(f => f.PostScriptName));
        Assert.Equal([400, 700], faces.Select(f => f.Weight));
        Assert.All(faces, f => Assert.Equal(363, f.GlyphCount));
        Assert.All(faces, f => Assert.True(f.HasKerning));
    }

    [Fact]
    public void Registering_a_collection_registers_every_face()
    {
        ResolvedFont regular = FontManager.Resolve([FontFixture.CollectionFamily], 400, italic: false).Primary;
        ResolvedFont bold = FontManager.Resolve([FontFixture.CollectionFamily], 700, italic: false).Primary;

        Assert.Equal(("Roboto-Regular", 363), (regular.Font.PostScriptName, regular.Font.GlyphCount));
        Assert.Equal(("Roboto-Bold", 363), (bold.Font.PostScriptName, bold.Font.GlyphCount));
        Assert.False(bold.SyntheticBold);
    }

    [Fact]
    public void Collection_faces_are_embedded_as_standalone_TrueType_subsets()
    {
        byte[] pdf = Typography.Render(c => c.Text(text =>
        {
            text.DefaultTextStyle(x => x.FontFamily(FontFixture.CollectionFamily));
            text.Span("Regular ");
            text.Span("Bold").Bold();
        }));
        Assets.Save("typography-ttc.pdf", pdf);

        Assert.Equal("Regular Bold", Pdf.PageTexts(pdf).Single());
        Assert.All(Pdf.Letters(pdf), l => Assert.Equal(TextRenderingMode.Fill, l.RenderingMode));
        // The TrueType subsets carry no cmap (the PDF maps codes to glyph ids), so read their maxp directly.
        List<(string Name, int Glyphs)> embedded = [];
        foreach (string descriptor in Typography.Objects(pdf).Values.Where(d => d.Contains("/FontFile2", StringComparison.Ordinal)))
        {
            string name = System.Text.RegularExpressions.Regex.Match(descriptor, @"/FontName /[A-Z]{6}\+([\w-]+)").Groups[1].Value;
            int program = int.Parse(System.Text.RegularExpressions.Regex.Match(descriptor, @"/FontFile2 (\d+) 0 R").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            embedded.Add((name, MaxpGlyphCount(Typography.Stream(pdf, program))));
        }

        Assert.Equal([("Roboto-Bold", 363), ("Roboto-Regular", 363)], embedded.Order());
    }

    private static int MaxpGlyphCount(byte[] font)
    {
        int count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        for (int i = 0; i < count; i++)
        {
            int record = 12 + (i * 16);
            if (font.AsSpan(record, 4).SequenceEqual("maxp"u8))
            {
                return BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan((int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 8)) + 4));
            }
        }

        return -1;
    }

    private static uint Checksum(byte[] data)
    {
        uint sum = 0;
        Span<byte> word = stackalloc byte[4];
        for (int i = 0; i < data.Length; i += 4)
        {
            word.Clear();
            data.AsSpan(i, Math.Min(4, data.Length - i)).CopyTo(word);
            sum += BinaryPrimitives.ReadUInt32BigEndian(word);
        }

        return sum;
    }
}
