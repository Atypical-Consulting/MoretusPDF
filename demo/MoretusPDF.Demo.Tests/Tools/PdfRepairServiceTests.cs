using MoretusPDF.Demo.Documents.Tools;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class PdfRepairServiceTests
{
    [Fact]
    public void A_pdf_with_no_cross_reference_table_is_rewritten_into_a_valid_one()
    {
        RepairReport report = PdfRepairService.Repair(InspectFixtures.BrokenXref());

        Assert.False(report.WasValid);
        Assert.True(report.Rewritten);
        Assert.True(report.IsValid);
        Assert.Null(report.Failure);
        Assert.Equal(2, report.PagesAfter);
        PdfValidation.Validate(report.Pdf!, "inspect-repaired");
        Assert.Equal(["Quarterly report", "Second page, café"], PdfText.Pages(report.Pdf!).Select(page => page.Trim()).ToArray());
    }

    [Fact]
    public void A_good_file_is_rewritten_and_reported_as_not_needing_a_fix()
    {
        RepairReport report = PdfRepairService.Repair(InspectFixtures.Report());

        Assert.True(report.WasValid);
        Assert.True(report.IsValid);
        Assert.Equal(report.PagesBefore, report.PagesAfter);
        Assert.Empty(report.Skipped);
        PdfValidation.Validate(report.Pdf!, "inspect-rewritten");
    }

    [Fact]
    public void Bookmarks_and_info_survive_a_repair()
    {
        RepairReport report = PdfRepairService.Repair(InspectFixtures.WithBookmark("Appendix"));

        PdfReport after = PdfInspector.Inspect(report.Pdf!);
        Assert.Equal("Appendix", Assert.Single(after.Outline).Title);
        Assert.Contains(after.Info, field => field is { Key: "Author", Value: "Ada Lovelace" });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_unrecoverable_file_gives_a_reason_and_no_pdf(bool empty)
    {
        RepairReport report = PdfRepairService.Repair(empty ? [] : InspectFixtures.Garbage());

        Assert.False(report.Rewritten);
        Assert.False(report.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(report.Failure));
        Assert.Null(report.PagesAfter);
    }

    [Fact]
    public void An_encrypted_file_is_left_alone_rather_than_stripped_of_its_protection()
    {
        RepairReport report = PdfRepairService.Repair(InspectFixtures.Encrypted());

        Assert.False(report.Rewritten);
        Assert.Contains("encrypted", report.Failure, StringComparison.OrdinalIgnoreCase);
    }
}
