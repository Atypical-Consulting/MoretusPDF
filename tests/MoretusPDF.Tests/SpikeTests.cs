using System.Text;
using System.Text.RegularExpressions;
using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Operations;
using UglyToad.PdfPig;

namespace MoretusPDF.Tests;

/// <summary>The risk-proving spike: the five hard points of the brief.</summary>
public sealed partial class SpikeTests
{
    private const int Rows = 150;

    [Fact]
    public void Table_spans_pages_with_repeated_header_footer_and_page_x_of_y()
    {
        byte[] pdf = SampleDocuments.Manifest(Rows).GeneratePdf();
        Assets.Save("manifest.pdf", pdf);

        IReadOnlyList<string> pages = Pdf.PageTexts(pdf);
        Assert.True(pages.Count >= 3, $"expected several pages, got {pages.Count}");
        for (int i = 0; i < pages.Count; i++)
        {
            Assert.Contains("Passager", pages[i], StringComparison.Ordinal);
            Assert.Contains("Manifeste passagers", pages[i], StringComparison.Ordinal);
            Assert.Contains($"Page {i + 1} sur {pages.Count}", pages[i], StringComparison.Ordinal);
        }

        // Every row exactly once: nothing lost or duplicated at page breaks.
        string all = string.Join('\n', pages);
        for (int row = 1; row <= Rows; row++)
        {
            Assert.Single(Regex.Matches(all, Regex.Escape(SampleDocuments.PassengerName(row))));
        }

        Assert.Contains("Bruxelles – Nice", all, StringComparison.Ordinal);
        Assert.Contains("130,50 €", all, StringComparison.Ordinal);
    }

    [Fact]
    public void Fonts_are_embedded_subsets_with_bold_and_italic_faces()
    {
        byte[] pdf = SampleDocuments.Manifest(5).GeneratePdf();
        Assets.Save("spike-fonts-embedded.pdf", pdf);
        string raw = Encoding.Latin1.GetString(pdf);
        Assert.Matches(SubsetFont("Roboto-Regular"), raw);
        Assert.Matches(SubsetFont("Roboto-Bold"), raw);
        Assert.Matches(SubsetFont("Roboto-Italic"), raw);
        Assert.Contains("/ToUnicode", raw, StringComparison.Ordinal);

        // Three faces of ~350 KB each: subsetting must keep the file small.
        Assert.True(pdf.Length < 120_000, $"PDF is {pdf.Length} bytes: fonts are probably not subset");

        IReadOnlyList<UglyToad.PdfPig.Content.Letter> letters = Pdf.Letters(pdf);
        Assert.Contains(letters, l => l.Value == "€" && l.FontName?.Contains("Roboto-Regular", StringComparison.Ordinal) == true);
        Assert.Contains(letters, l => l.Value == "S" && l.FontName?.Contains("Roboto-Bold", StringComparison.Ordinal) == true);
        Assert.Contains(letters, l => l.Value == "–" && l.FontName?.Contains("Roboto-Italic", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void Form_template_is_drawn_as_vectors_under_every_page()
    {
        byte[] form = Assets.Read("Corpus/fw9.pdf");
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.Background().PdfPage(form);
            page.Content().PaddingTop(118).PaddingLeft(48).Column(column =>
            {
                column.Item().Text("JEAN DUPONT — Société Générale").FontSize(11).Bold().FontColor(Colors.Blue.Darken4);
                column.Item().PaddingTop(600).Text("Suite : le formulaire reste dessous.");
                column.Item().PaddingTop(400).Text("Fin.");
            });
        })).GeneratePdf();
        Assets.Save("background.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        using PdfDocument original = PdfDocument.Open(form);
        int originalLetters = original.GetPage(1).Letters.Count;
        Assert.True(document.NumberOfPages >= 2);
        foreach (UglyToad.PdfPig.Content.Page page in document.GetPages())
        {
            // Vector, not raster: the form's own text is still text, and no page-sized image was added.
            Assert.Contains("Request for Taxpayer", page.Text, StringComparison.Ordinal);
            Assert.True(page.Letters.Count >= originalLetters);
            Assert.Equal(original.GetPage(1).GetImages().Count(), page.GetImages().Count());
        }

        Assert.Contains("JEAN DUPONT", document.GetPage(1).Text, StringComparison.Ordinal);
        Assert.Contains("/Subtype /Form", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void Merge_appends_real_world_pdfs_and_skips_unreadable_ones()
    {
        byte[] basePdf = SampleDocuments.Manifest(40).GeneratePdf();
        byte[] fw9 = Assets.Read("Corpus/fw9.pdf");
        byte[] truncated = fw9[..(fw9.Length / 2)];
        MergeGroup charts = new(
            SampleDocuments.Simple("Annexe A — Cartes").GeneratePdf(),
            [Assets.Read("Corpus/faa-airport-diagram.pdf"), truncated, Assets.Read("Corpus/f1040.pdf"), Assets.Read("Corpus/encrypted-aes256-nouserpw.pdf"), Assets.Read("Corpus/encrypted-userpw.pdf")],
            "Cartes");
        MergeGroup forms = new(
            SampleDocuments.Simple("Annexe B — Formulaires").GeneratePdf(),
            [Assets.Read("Corpus/fw4.pdf"), "not a pdf at all"u8.ToArray(), Assets.Read("Corpus/encrypted-rc4-nouserpw.pdf"), []],
            "Formulaires");

        MergeResult result = PdfMerger.Merge(basePdf, [charts, forms]);
        Assets.Save("merged.pdf", result.Pdf);

        Assert.Equal(
            [(0, "Cartes", 1), (0, "Cartes", 4), (1, "Formulaires", 1), (1, "Formulaires", 3)],
            result.Skipped.Select(s => (s.GroupIndex, s.GroupName!, s.Position)));
        Assert.Contains("password", result.Skipped[1].Reason, StringComparison.Ordinal);
        Assert.All(result.Skipped, s => Assert.False(string.IsNullOrWhiteSpace(s.Reason)));

        int basePages = Pdf.PageTexts(basePdf).Count;
        using PdfDocument merged = PdfDocument.Open(result.Pdf);
        Assert.Equal(basePages + 1 + 1 + 2 + 1 + 1 + 5 + 1, merged.NumberOfPages);
        Assert.Equal("Manifeste SN 2901", merged.Information.Title);
        Assert.Contains("Annexe A", merged.GetPage(basePages + 1).Text, StringComparison.Ordinal);
        Assert.Contains("Form 1040", merged.GetPage(basePages + 3).Text, StringComparison.Ordinal);
        Assert.Contains("Annexe B", merged.GetPage(basePages + 6).Text, StringComparison.Ordinal);

        // IsReadable applies exactly the same filter.
        Assert.Equal(
            [true, false, true, true, false],
            charts.Documents.Select(PdfMerger.IsReadable));
        Assert.Equal(
            [true, false, true, false],
            forms.Documents.Select(PdfMerger.IsReadable));

        Assert.Equal(result.Pdf, PdfMerger.Merge(basePdf, [charts, forms]).Pdf);
    }

    [Fact]
    public void Same_clock_gives_identical_bytes_and_another_clock_differs()
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 15, 9, 30, 0, TimeSpan.Zero));
        byte[] first = SampleDocuments.Manifest(60, clock).GeneratePdf();
        byte[] second = SampleDocuments.Manifest(60, new FixedClock(clock.GetUtcNow())).GeneratePdf();
        byte[] later = SampleDocuments.Manifest(60, new FixedClock(clock.GetUtcNow().AddSeconds(1))).GeneratePdf();

        Assets.Save("spike-clock-first.pdf", first);
        Assets.Save("spike-clock-later.pdf", later);
        Assert.Equal(first, second);
        Assert.NotEqual(first, later);

        using PdfDocument document = PdfDocument.Open(first);
        Assert.Equal("D:20261215093000+00'00'", document.Information.CreationDate);
    }

    [Fact]
    public void Without_a_clock_no_date_is_written()
    {
        byte[] pdf = SampleDocuments.Simple("Sans date").GeneratePdf();
        Assets.Save("spike-no-clock.pdf", pdf);
        Assert.DoesNotContain("CreationDate", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
        Assert.Equal(pdf, SampleDocuments.Simple("Sans date").GeneratePdf());
    }

    [Fact]
    public async Task Concurrent_renders_keep_every_glyph_of_every_font()
    {
        Document Make(string word) => Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Margin(20);
            page.DefaultTextStyle(x => x.FontFamily("Roboto"));
            page.Content().Column(column =>
            {
                column.Item().Text(word).FontSize(14);
                column.Item().Text($"{word} gras").Bold();
                column.Item().Text($"{word} italique").Italic();
            });
        }));

        string[] words = ["Ærøskøbing àéèêëîïôûüç", "Zürich ÄÖÜß €100", "Łódź ŻÓŁĆ ąęś", "Ελλάδα Ωμέγα", "ÑANDÚ ¿qué? ¡sí!", "Øresund ÅÆØ 0123456789"];
        string[][] texts = await Task.WhenAll(Enumerable.Range(0, 60).Select(i => Task.Run(() =>
        {
            string word = words[i % words.Length];
            byte[] pdf = Make(word).GeneratePdf();
            Assets.Save($"spike-concurrent-{i}.pdf", pdf);
            return new[] { word, string.Join('\n', Pdf.PageTexts(pdf)) };
        }, TestContext.Current.CancellationToken)));

        foreach (string[] pair in texts)
        {
            Assert.Contains(pair[0], pair[1], StringComparison.Ordinal);
            Assert.Contains($"{pair[0]} gras", pair[1], StringComparison.Ordinal);
            Assert.Contains($"{pair[0]} italique", pair[1], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Layout_exception_when_an_element_cannot_fit_an_empty_page()
    {
        Document document = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Content().Height(2000).Text("too tall");
        }));

        Assert.Throws<DocumentLayoutException>(() => document.GeneratePdf());
    }

    [GeneratedRegex(@"/BaseFont /[A-Z]{6}\+")]
    private static partial Regex SubsetPrefix();

    private static string SubsetFont(string name) => SubsetPrefix() + Regex.Escape(name);
}
