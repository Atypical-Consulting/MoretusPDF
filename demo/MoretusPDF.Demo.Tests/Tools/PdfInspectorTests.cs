using MoretusPDF.Demo.Documents.Tools;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class PdfInspectorTests
{
    [Fact]
    public void A_known_pdf_reports_its_pages_version_info_fonts_and_images()
    {
        byte[] pdf = InspectFixtures.Report();

        PdfReport report = PdfInspector.Inspect(pdf);

        Assert.Equal(2, report.PageCount);
        Assert.Equal(2, report.Pages.Count);
        Assert.Equal("A4", report.Pages[0].Name);
        Assert.Equal("Letter", report.Pages[1].Name);
        Assert.Matches(@"^1\.\d$", report.Version);
        Assert.Equal("Ada Lovelace", report.Info.Single(field => field.Key == "Author").Value);
        Assert.Equal("Quarterly report", report.Info.Single(field => field.Key == "Title").Value);
        Assert.Equal("finance, q4", report.Info.Single(field => field.Key == "Keywords").Value);
        Assert.Equal("2026-12-18 09:30", report.Info.Single(field => field.Key == "Created").Value);
        Assert.Contains(report.Fonts, font => font.Contains("Roboto", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Fonts, font => font.Length > 7 && font[6] == '+');
        Assert.Equal(1, report.ImageCount);
        Assert.Empty(report.Outline);
        Assert.Null(report.PdfAClaim);
    }

    [Fact]
    public void A_pdfa_2b_file_made_by_moretuspdf_claims_pdfa_2b()
    {
        PdfReport report = PdfInspector.Inspect(InspectFixtures.Report(archival: true));

        Assert.Equal("PDF/A-2b", report.PdfAClaim);
    }

    [Fact]
    public void Bookmarks_are_listed_with_their_page()
    {
        PdfReport report = PdfInspector.Inspect(InspectFixtures.WithBookmark("Appendix"));

        OutlineEntry entry = Assert.Single(report.Outline);
        Assert.Equal("Appendix", entry.Title);
        Assert.Equal(0, entry.Level);
        Assert.Equal(3, entry.Page);
    }

    [Fact]
    public void Text_comes_per_page()
    {
        IReadOnlyList<string> pages = PdfInspector.ExtractText(InspectFixtures.Report());

        Assert.Equal(2, pages.Count);
        Assert.Contains("Quarterly report", pages[0], StringComparison.Ordinal);
        Assert.Contains("Second page, café", pages[1], StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_that_is_not_a_pdf_is_reported_with_a_reason()
    {
        PdfInspectException exception = Assert.Throws<PdfInspectException>(() => PdfInspector.Inspect(InspectFixtures.Garbage()));
        Assert.False(string.IsNullOrWhiteSpace(exception.Message));
        Assert.Throws<PdfInspectException>(() => PdfInspector.ExtractText(InspectFixtures.Garbage()));
        Assert.Throws<PdfInspectException>(() => PdfInspector.Inspect([]));
    }

    [Fact]
    public void An_encrypted_pdf_is_reported_as_unreadable_not_opened()
    {
        PdfInspectException exception = Assert.Throws<PdfInspectException>(() => PdfInspector.Inspect(InspectFixtures.Encrypted()));

        Assert.Contains("password", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Strict_validity_tells_a_good_file_from_a_cut_off_one()
    {
        Assert.True(PdfInspector.IsStrictlyValid(InspectFixtures.Report()));
        Assert.False(PdfInspector.IsStrictlyValid(InspectFixtures.BrokenXref()));
        Assert.False(PdfInspector.IsStrictlyValid(InspectFixtures.Garbage()));
    }

    [Fact]
    public void The_samples_show_a_bookmark_and_a_file_only_a_repair_opens_strictly()
    {
        PdfReport report = PdfInspector.Inspect(InspectSamples.Report());
        Assert.Equal(2, report.PageCount);
        Assert.Equal("Appendix", Assert.Single(report.Outline).Title);
        PdfValidation.Validate(InspectSamples.Report(), "inspect-sample");
        Assert.StartsWith("Quarterly report\nRevenue grew", PdfInspector.ExtractText(InspectSamples.Report())[0], StringComparison.Ordinal);

        byte[] damaged = InspectSamples.Damaged();
        Assert.False(PdfInspector.IsStrictlyValid(damaged));
        RepairReport repair = PdfRepairService.Repair(damaged);
        Assert.True(repair.IsValid);
        PdfValidation.Validate(repair.Pdf!, "inspect-sample-repaired");
    }
}
