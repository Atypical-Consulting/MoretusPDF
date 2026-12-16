using System.Text;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;

namespace MoretusPDF.Tests;

/// <summary>QuestPDF source-compatibility shims: Settings, LicenseType, Color, DocumentSettings, metadata dates, GeneratePdf(path).</summary>
[Collection(GlobalSettingsTests.Name)]
public sealed class HelpersParityTests
{
    private static readonly DateTimeOffset Noon = new(2026, 3, 14, 12, 0, 0, TimeSpan.FromHours(1));

    [Fact]
    public void Settings_accept_values_and_keep_no_other_global_state()
    {
        Settings.License = LicenseType.Community;
        Settings.EnableDebugging = true;
        Settings.EnableCaching = true;
        Settings.UseEnvironmentFonts = true;

        Assert.Null(Settings.License);
        Assert.False(Settings.EnableDebugging);
        Assert.False(Settings.EnableCaching);
        Assert.False(Settings.UseEnvironmentFonts);

        // CheckIfAllTextGlyphsAreAvailable works as in QuestPDF (see ReviewApiTests) and is off by default.
        Assert.False(Settings.CheckIfAllTextGlyphsAreAvailable);
        Settings.CheckIfAllTextGlyphsAreAvailable = true;
        try
        {
            Assert.True(Settings.CheckIfAllTextGlyphsAreAvailable);
        }
        finally
        {
            Settings.CheckIfAllTextGlyphsAreAvailable = false;
        }

        // Besides the font registry, that switch is the only static mutable state.
        Assert.Single(typeof(Settings).GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public));
    }

    [Fact]
    public void Color_converts_to_and_from_strings_and_packed_values()
    {
        Color red = Colors.Red.Medium;
        Assert.Equal((255, 0xF4, 0x43, 0x36), (red.Alpha, red.Red, red.Green, red.Blue));
        Assert.Equal(0xFFF44336u, red.Hex);
        Assert.Equal("#F44336", (string)red);
        Assert.Equal(red, Color.FromRGB(0xF4, 0x43, 0x36));
        Assert.Equal(red, (Color)0xFFF44336u);
        Assert.Equal(0xFFF44336u, (uint)red);

        Color translucent = red.WithAlpha(0x80);
        Assert.Equal("#80F44336", translucent.ToString());
        Assert.Equal(translucent, Color.FromARGB(0x80, 0xF4, 0x43, 0x36));
        Assert.Equal(translucent, Color.FromHex("#80F44336"));
        Assert.Equal(Color.FromHex("#FFAA00"), Color.FromHex("FA0"));
        Assert.Equal("#00000000", ((Color)Colors.Transparent).ToString());

        Assert.Throws<ArgumentException>(() => Color.FromHex("#12345"));
        Assert.Throws<ArgumentException>(() => Color.FromHex("#GGGGGG"));
    }

    /// <summary>A <see cref="Color"/> variable can be passed where MoretusPDF expects a colour string.</summary>
    [Fact]
    public void Color_variables_paint_through_the_string_api()
    {
        Color accent = Color.FromRGB(0x12, 0x34, 0x56);
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Content().Background(Colors.Grey.Lighten3).Text("Accent").FontFamily("Roboto").FontColor(accent);
        })).GeneratePdf();
        Assets.Save("helpers-color-variable.pdf", pdf);

        UglyToad.PdfPig.Content.Letter letter = Pdf.Letters(pdf)[0];
        (double r, double g, double b) = letter.Color.ToRGBValues();
        Assert.Equal((0x12, 0x34, 0x56), ((int)Math.Round(r * 255), (int)Math.Round(g * 255), (int)Math.Round(b * 255)));
    }

    [Fact]
    public void Document_settings_round_trip_and_do_not_change_the_output()
    {
        DocumentSettings settings = new();
        Document document = Document.Create(container => container.Page(page => page.Content().Text("x").FontFamily("Roboto")));
        byte[] before = document.GeneratePdf();

        Assert.NotNull(document.GetSettings());
        Assert.Same(document, document.WithSettings(settings));
        Assert.Same(settings, document.GetSettings());
        Assert.NotSame(DocumentSettings.Default, DocumentSettings.Default);
        Assert.Throws<ArgumentNullException>(() => document.WithSettings(null!));
        Assert.Equal(before, document.GeneratePdf());

        // IDocument implementations that do not override GetSettings/GetMetadata get the defaults.
        IDocument minimal = new MinimalDocument();
        Assert.NotNull(minimal.GetSettings());
        Assert.NotNull(minimal.GetMetadata());
    }

    [Fact]
    public void Explicit_creation_and_modification_dates_are_written()
    {
        DateTimeOffset modified = Noon.AddDays(1);
        byte[] pdf = Make(new DocumentMetadata { CreationDate = Noon, ModifiedDate = modified });
        Assets.Save("helpers-metadata-dates.pdf", pdf);

        string raw = Encoding.Latin1.GetString(pdf);
        Assert.Contains("/CreationDate (D:20260314120000+01'00')", raw, StringComparison.Ordinal);
        Assert.Contains("/ModDate (D:20260315120000+01'00')", raw, StringComparison.Ordinal);
        using PdfDocument document = PdfDocument.Open(pdf);
        Assert.Equal("D:20260314120000+01'00'", document.Information.CreationDate);
        Assert.Equal("D:20260315120000+01'00'", document.Information.ModifiedDate);
    }

    [Fact]
    public void Explicit_dates_win_over_the_time_provider_and_modification_defaults_to_creation()
    {
        FixedClock clock = new(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero));
        string raw = Encoding.Latin1.GetString(Make(new DocumentMetadata { CreationDate = Noon, TimeProvider = clock }));
        Assert.Contains("/CreationDate (D:20260314120000+01'00') /ModDate (D:20260314120000+01'00')", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("D:2030", raw, StringComparison.Ordinal);

        string fromClock = Encoding.Latin1.GetString(Make(new DocumentMetadata { TimeProvider = clock }));
        Assert.Contains("/CreationDate (D:20300101000000+00'00') /ModDate (D:20300101000000+00'00')", fromClock, StringComparison.Ordinal);

        string modifiedOnly = Encoding.Latin1.GetString(Make(new DocumentMetadata { ModifiedDate = Noon }));
        Assert.DoesNotContain("/CreationDate", modifiedOnly, StringComparison.Ordinal);
        Assert.Contains("/ModDate (D:20260314120000+01'00')", modifiedOnly, StringComparison.Ordinal);

        string none = Encoding.Latin1.GetString(Make(DocumentMetadata.Default));
        Assert.DoesNotContain("/CreationDate", none, StringComparison.Ordinal);
        Assert.DoesNotContain("/ModDate", none, StringComparison.Ordinal);
    }

    [Fact]
    public void Same_explicit_dates_give_identical_bytes()
    {
        Assert.Equal(
            Make(new DocumentMetadata { Title = "T", CreationDate = Noon }),
            Make(new DocumentMetadata { Title = "T", CreationDate = Noon }));
    }

    [Fact]
    public void Generate_pdf_to_a_file_path_writes_the_same_bytes()
    {
        Document document = Document.Create(container => container.Page(page => page.Content().Text("file").FontFamily("Roboto")));
        string directory = Path.Combine(Path.GetTempPath(), "MoretusPDF.Tests");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "helpers-generate-to-path.pdf");

        document.GeneratePdf(path);

        Assert.Equal(document.GeneratePdf(), File.ReadAllBytes(path));
        Assert.Throws<ArgumentException>(() => document.GeneratePdf(string.Empty));
    }

    private static byte[] Make(DocumentMetadata metadata) =>
        Document.Create(container => container.Page(page => page.Content().Text("dated").FontFamily("Roboto")))
            .WithMetadata(metadata)
            .GeneratePdf();

    private sealed class MinimalDocument : IDocument
    {
        public void Compose(IDocumentContainer container) => container.Page(page => page.Content().Text("minimal"));
    }
}
