// Written the way QuestPDF 2026.x code is written (the renamed members), with MoretusPDF usings only.
using System.Security.Cryptography;
using MoretusPDF.Drawing;
using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

public sealed class HelpersPorting2026Tests
{
    private static byte[] Roboto => Assets.Read("Fonts/Roboto-Regular.ttf");

    private static byte[] RobotoText() => Document.Create(d => d.Page(p => p.Content().Text("Ab").FontFamily("Roboto"))).GeneratePdf();

    private static void AssertRobotoRegular(byte[] pdf) =>
        Assert.All(Pdf.Letters(pdf), l => Assert.EndsWith("+Roboto-Regular", l.FontName, StringComparison.Ordinal));

    [Fact]
    public void RegisterFontFromStream_registers_the_font()
    {
        using MemoryStream stream = new(Roboto);
        FontManager.RegisterFontFromStream(stream);
        AssertRobotoRegular(RobotoText());
    }

    [Fact]
    public void RegisterFontFromFile_registers_the_font()
    {
        FontManager.RegisterFontFromFile(Assets.Path("Fonts/Roboto-Regular.ttf"));
        AssertRobotoRegular(RobotoText());
    }

    [Fact]
    public void RegisterFontFromBinaryData_registers_the_font()
    {
        FontManager.RegisterFontFromBinaryData(Roboto);
        AssertRobotoRegular(RobotoText());
    }

    [Fact]
    public void The_new_font_registration_names_reject_what_RegisterFont_rejects()
    {
        byte[] garbage = [1, 2, 3];
        Exception? expected = Record.Exception(() => FontManager.RegisterFont(new MemoryStream(garbage)));
        Assert.NotNull(expected);
        Assert.Equal(expected.GetType(), Record.Exception(() => FontManager.RegisterFontFromStream(new MemoryStream(garbage)))?.GetType());
        Assert.Equal(expected.GetType(), Record.Exception(() => FontManager.RegisterFontFromBinaryData(garbage))?.GetType());

        Assert.Throws<ArgumentNullException>(() => FontManager.RegisterFontFromStream(null!));
        Assert.Throws<ArgumentNullException>(() => FontManager.RegisterFontFromBinaryData(null!));
        Assert.Throws<ArgumentNullException>(() => FontManager.RegisterFontFromFile(null!));
        Assert.Throws<ArgumentException>(() => FontManager.RegisterFontFromFile(""));
        Assert.Throws<FileNotFoundException>(() => FontManager.RegisterFontFromFile(Assets.Path("Fonts/missing.ttf")));
    }

    [Fact]
    public void A_document_written_with_QuestPDF_2026_names_renders_like_its_2024_twin()
    {
        byte[] modern = Render(
            c => c.OffsetX(5).OffsetY(3, Unit.Millimetre),
            c => c.RotateLayoutClockwise(),
            c => c.RotateLayoutCounterclockwise(),
            c => c.Border(1, Colors.Grey.Lighten1));
        byte[] classic = Render(
            c => c.TranslateX(5).TranslateY(3, Unit.Millimetre),
            c => c.RotateRight(),
            c => c.RotateLeft(),
            c => c.Border(1).BorderColor(Colors.Grey.Lighten1));

        Assert.Equal(SHA256.HashData(classic), SHA256.HashData(modern));
        PdfValidation.Validate(modern);
    }

    private static byte[] Render(Func<IContainer, IContainer> offset, Func<IContainer, IContainer> right, Func<IContainer, IContainer> left, Func<IContainer, IContainer> border) =>
        Document.Create(d => d.Page(p =>
        {
            p.DefaultTextStyle(x => x.FontFamily("Roboto"));
            p.Content().Column(c =>
            {
                c.Item().Element(offset).Text("Offset");
                c.Item().Element(right).Text("Right");
                c.Item().Element(left).Text("Left");
                c.Item().Element(border).Padding(4).Text("Border");
            });
        })).GeneratePdf();
}

[Collection(GlobalSettingsTests.Name)]
public sealed class HelpersPorting2026SettingsTests
{
    [Fact]
    public void ThrowOnMissingTextGlyphs_shares_its_state_with_the_2024_name_and_defaults_to_false()
    {
        Assert.False(Settings.ThrowOnMissingTextGlyphs);
        try
        {
            Settings.ThrowOnMissingTextGlyphs = true;
            Assert.True(Settings.CheckIfAllTextGlyphsAreAvailable);

            DocumentDrawingException error = Assert.Throws<DocumentDrawingException>(() =>
                Document.Create(d => d.Page(p => p.Content().Text("Reference \uE000 42").FontFamily("Roboto"))).GeneratePdf());
            Assert.NotNull(error);

            Settings.CheckIfAllTextGlyphsAreAvailable = false;
            Assert.False(Settings.ThrowOnMissingTextGlyphs);
        }
        finally
        {
            Settings.ThrowOnMissingTextGlyphs = false;
        }
    }

    [Fact]
    public void UseSystemFonts_and_EnableDetailedLayoutErrors_are_accepted_and_ignored()
    {
        byte[] Generate() => Document.Create(d => d.Page(p => p.Content().Text("Ab").FontFamily("Roboto"))).GeneratePdf();
        byte[] before = Generate();

        Settings.UseSystemFonts = true;
        Settings.EnableDetailedLayoutErrors = true;

        Assert.False(Settings.UseSystemFonts);
        Assert.False(Settings.EnableDetailedLayoutErrors);
        Assert.Equal(before, Generate());
    }
}
