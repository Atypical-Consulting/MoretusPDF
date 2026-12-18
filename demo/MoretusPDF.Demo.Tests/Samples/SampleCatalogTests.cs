using MoretusPDF.Demo.Documents.Generation;
using MoretusPDF.Demo.Documents.Samples;
using MoretusPDF.Fluent;
using UglyToad.PdfPig;

namespace MoretusPDF.Demo.Tests.Samples;

public sealed class SampleCatalogTests
{
    public static TheoryData<string> Ids => [.. SampleCatalog.All.Select(sample => sample.Id)];

    private static ISample Sample(string id) => SampleCatalog.All.Single(sample => sample.Id == id);

    [Fact]
    public void The_catalog_lists_the_six_samples_in_order()
    {
        Assert.Equal(
            ["report-with-toc", "newsletter", "catalogue", "svg-vectors", "pdfa-letter", "typography"],
            SampleCatalog.All.Select(sample => sample.Id));
        Assert.All(SampleCatalog.All, sample =>
        {
            Assert.False(string.IsNullOrWhiteSpace(sample.Title));
            Assert.False(string.IsNullOrWhiteSpace(sample.Description));
            Assert.False(string.IsNullOrWhiteSpace(sample.Feature));
        });
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Each_sample_is_a_valid_deterministic_pdf(string id)
    {
        GenerationResult first = PdfGenerator.Generate(Sample(id).Create());
        GenerationResult second = PdfGenerator.Generate(Sample(id).Create());

        PdfValidation.Validate(first.Pdf, $"sample-{id}");
        Assert.True(first.PageCount >= 1);
        Assert.Equal(first.Pdf, second.Pdf);
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Each_sample_shows_its_own_source(string id)
    {
        ISample sample = Sample(id);

        string source = SampleCatalog.GetSource(sample);

        Assert.Contains($"public sealed class {sample.GetType().Name} : ISample", source, StringComparison.Ordinal);
        Assert.Contains("public IDocument Create()", source, StringComparison.Ordinal);
        Assert.StartsWith("using ", source, StringComparison.Ordinal);
    }

    [Fact]
    public void The_report_has_a_clickable_table_of_contents()
    {
        byte[] pdf = Sample("report-with-toc").Create().GeneratePdf();

        using PdfDocument document = PdfText.Open(pdf);
        Assert.True(document.NumberOfPages >= 3);
        Assert.NotEmpty(document.GetPage(1).GetAnnotations());
    }

    [Fact]
    public void The_catalogue_spans_pages_and_repeats_its_header()
    {
        IReadOnlyList<string> pages = PdfText.Pages(Sample("catalogue").Create().GeneratePdf());

        Assert.True(pages.Count >= 2, $"expected at least 2 pages, got {pages.Count}");
        Assert.All(pages, page => Assert.Contains("Winter catalogue", page, StringComparison.Ordinal));
    }

    [Fact]
    public void The_svg_sample_draws_vectors_not_images()
    {
        byte[] pdf = Sample("svg-vectors").Create().GeneratePdf();

        Assert.All(PdfText.ImageCounts(pdf), count => Assert.Equal(0, count));
        Assert.Contains("stays crisp", PdfText.All(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void The_letter_is_pdfa_2b()
    {
        byte[] pdf = Sample("pdfa-letter").Create().GeneratePdf();

        Assert.True(PdfText.ContainsBytes(pdf, "pdfaid:part"));
        Assert.True(PdfText.ContainsBytes(pdf, "/OutputIntents"));
    }

    [Fact]
    public void The_typography_sample_uses_both_families()
    {
        byte[] pdf = Sample("typography").Create().GeneratePdf();

        Assert.True(PdfText.ContainsBytes(pdf, "Roboto"));
        Assert.True(PdfText.ContainsBytes(pdf, "SourceSans3"));
        Assert.Contains("AVATAR", PdfText.All(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void The_newsletter_flows_in_columns()
    {
        using PdfDocument document = PdfText.Open(Sample("newsletter").Create().GeneratePdf());

        // Words of the body start at (at least) two distinct left edges on the first page.
        IEnumerable<double> lefts = document.GetPage(1).GetWords()
            .Where(word => word.BoundingBox.Bottom < document.GetPage(1).Height * 0.6)
            .Select(word => Math.Round(word.BoundingBox.Left / 50) * 50);
        Assert.True(lefts.Distinct().Count() >= 2);
    }

    [Fact]
    public void Unknown_samples_have_no_source() =>
        Assert.Throws<ArgumentException>(() => SampleCatalog.GetSource(new ForeignSample()));

    private sealed class ForeignSample : ISample
    {
        public string Id => "foreign";

        public string Title => "Foreign";

        public string Description => "Not in the catalog.";

        public string Feature => "None";

        public MoretusPDF.Infrastructure.IDocument Create() => throw new NotSupportedException();
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Find_returns_each_sample_by_id_ignoring_case(string id)
    {
        ISample expected = Sample(id);

        Assert.Same(expected, SampleCatalog.Find(id));
        Assert.Same(expected, SampleCatalog.Find(id.ToUpperInvariant()));
    }

    [Theory]
    [InlineData("nope")]
    [InlineData("")]
    [InlineData(null)]
    public void Find_returns_null_for_an_unknown_id(string? id) =>
        Assert.Null(SampleCatalog.Find(id));
}
