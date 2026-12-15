using MoretusPDF.Drawing;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

/// <summary>
/// Review of the consumer's hard guarantees (determinism, concurrency, extractable text) across the
/// market-ready features. Every test here fails on feat/market-ready at d300d63.
/// </summary>
public sealed class ReviewGuaranteesTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 10, 0, 0, TimeSpan.Zero);

    // ---- (3) Extractable text -------------------------------------------------------------------

    /// <summary>
    /// French typography puts a no-break space before ':' and '€'. In Source Sans 3 (the CFF font of
    /// the suite) U+00A0 and U+0020 share one glyph, and the ToUnicode map keeps only the first code
    /// point seen per glyph (<c>FontUsage.Encode</c> does <c>glyphs.TryAdd(glyph.Id, codePoint)</c>),
    /// so every ordinary space of the document extracts as U+00A0 and "prix normal" cannot be found.
    /// </summary>
    [Fact]
    public void A_no_break_space_does_not_turn_every_space_of_the_font_into_a_no_break_space()
    {
        const string text = "Prix : 12,50 € au lieu du prix normal";
        byte[] pdf = Render(c => c.Text(text).FontFamily("Source Sans 3"));
        Assets.Save("review-guarantees-nbsp-sourcesans.pdf", pdf);

        string extracted = Assert.Single(Pdf.PageTexts(pdf));
        Assert.Contains("prix normal", extracted, StringComparison.Ordinal);
        Assert.Equal(text, extracted);
    }

    /// <summary>
    /// Same cause, other characters a French or scientific text mixes: the non-breaking hyphen
    /// U+2011 shares the hyphen-minus glyph, the micro sign U+00B5 shares the Greek mu glyph. The
    /// character that comes first in the document wins for every later occurrence.
    /// </summary>
    [Theory]
    [InlineData("Jean‑Pierre et Marie-Claire", "Marie-Claire")]
    [InlineData("10 µm puis μ = 3", "μ = 3")]
    public void Characters_sharing_one_glyph_each_extract_as_themselves(string text, string expectedFragment)
    {
        byte[] pdf = Render(c => c.Text(text).FontFamily("Source Sans 3"));
        Assets.Save($"review-guarantees-shared-glyph-{(int)text[^1]:X4}.pdf", pdf);

        string extracted = Assert.Single(Pdf.PageTexts(pdf));
        Assert.Contains(expectedFragment, extracted, StringComparison.Ordinal);
    }

    /// <summary>The same with a TrueType font (CIDFontType2): in Roboto the ohm sign U+2126 and the Greek capital omega U+03A9 share one glyph.</summary>
    [Fact]
    public void Characters_sharing_one_TrueType_glyph_each_extract_as_themselves()
    {
        const string text = "R = 5 \u2126, \u03A9 = 5 \u2126";
        byte[] pdf = Render(c => c.Text(text).FontFamily("Roboto"));
        Assets.Save("review-guarantees-shared-glyph-truetype.pdf", pdf);

        Assert.Equal(text, Assert.Single(Pdf.PageTexts(pdf)));
    }

    // ---- (1) Determinism regardless of the order other code registers fonts ---------------------

    /// <summary>
    /// <c>FontManager.Resolve</c> groups families case-insensitively (the first spelling registered
    /// wins) but then collects faces with an ordinal <c>f.Family == family</c>. When other code
    /// registers the same family under another casing first, the faces registered under the
    /// application's spelling become unreachable: a Bold request gets a light face (synthetic bold)
    /// in one registration order and the real Bold face in the other.
    /// </summary>
    [Fact]
    public void The_face_chosen_for_a_family_does_not_depend_on_the_registration_order_of_case_variants()
    {
        // Order A: other code registers a light face as "ReviewCaseOrderA" before the app registers Bold as "REVIEWCASEORDERA".
        RegisterAs("ReviewCaseOrderA", "Roboto-Light.ttf");
        RegisterAs("REVIEWCASEORDERA", "Roboto-Bold.ttf");

        // Order B: the same two registrations, the other way round.
        RegisterAs("REVIEWCASEORDERB", "Roboto-Bold.ttf");
        RegisterAs("ReviewCaseOrderB", "Roboto-Light.ttf");

        string fontA = BoldFontName("REVIEWCASEORDERA");
        string fontB = BoldFontName("REVIEWCASEORDERB");

        Assert.EndsWith("+Roboto-Bold", fontB, StringComparison.Ordinal);
        Assert.EndsWith("+Roboto-Bold", fontA, StringComparison.Ordinal);
    }

    // ---- (1) Same input => same bytes: PdfPage templates ----------------------------------------

    /// <summary>
    /// Images are deduplicated by content hash, but PdfPage forms are keyed by the byte[] reference
    /// (<c>DocumentResources.Form</c>). The same template read once per page set (a common pattern:
    /// <c>PdfPage(File.ReadAllBytes(path))</c> inside the page lambda) produces different bytes than
    /// the same template passed as one array, and embeds the template once per page set
    /// (20 page sets over f1040.pdf: 66 KB with one array, 966 KB with one array per page set).
    /// </summary>
    [Fact]
    public void The_same_template_content_gives_the_same_bytes_whether_or_not_the_array_is_shared()
    {
        byte[] template = Assets.Read("Corpus/fw9.pdf");

        byte[] Generate(Func<byte[]> templateFor) => Document.Create(container =>
        {
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                container.Page(page =>
                {
                    page.Background().PdfPage(templateFor());
                    page.Content().Text($"Contribuable {index}");
                });
            }
        })
        .WithMetadata(new DocumentMetadata { TimeProvider = new FixedClock(Now) })
        .GeneratePdf();

        byte[] shared = Generate(() => template);
        byte[] copied = Generate(() => (byte[])template.Clone());
        Assets.Save("review-guarantees-template-shared.pdf", shared);
        Assets.Save("review-guarantees-template-copied.pdf", copied);

        Assert.True(copied.Length < shared.Length * 1.5, $"one array: {shared.Length} bytes, one copy per page set: {copied.Length} bytes");
        Assert.Equal(shared, copied);
    }

    private static byte[] Render(Action<IContainer> content) =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(400, 300, Unit.Point);
            page.Margin(20);
            page.Content().Element(content);
        }))
        .WithMetadata(new DocumentMetadata { TimeProvider = new FixedClock(Now) })
        .GeneratePdf();

    private static void RegisterAs(string family, string file)
    {
        using FileStream stream = File.OpenRead(Assets.Path($"Fonts/{file}"));
        FontManager.RegisterFontWithCustomName(family, stream);
    }

    private static string BoldFontName(string family)
    {
        byte[] pdf = Render(c => c.Text("Gras").FontFamily(family).Bold());
        using PdfDocument document = PdfDocument.Open(pdf);
        Letter letter = document.GetPage(1).Letters[0];
        return letter.FontName ?? string.Empty;
    }
}
