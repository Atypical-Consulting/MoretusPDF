using MoretusPDF.Demo.Documents.Tools;
using static MoretusPDF.Demo.Tests.Tools.OrganizePlanTests;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class OrganizeCodeTests
{
    [Fact]
    public void Without_pages_the_program_says_what_to_do()
    {
        Assert.Contains("// Add a PDF", OrganizeCode.Build(null, "organized.pdf"), StringComparison.Ordinal);
        Assert.Contains("// Add a PDF", OrganizeCode.Build(new OrganizePlan([], []), "organized.pdf"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_program_writes_out_the_compiled_merge()
    {
        OrganizePlan plan = new(
            [Source("handbook.pdf", 3, "A"), Source("budget-2027.pdf", 3, "B")],
            [new(0, 1), new(0, 2), new(1, 1), new(1, 2), new(1, 3, 90), new(0, 3)]);

        string code = OrganizeCode.Build(plan, "handbook-organized.pdf");

        Assert.Contains("byte[] handbook = File.ReadAllBytes(\"handbook.pdf\");", code, StringComparison.Ordinal);
        Assert.Contains("byte[] budget2027 = File.ReadAllBytes(\"budget-2027.pdf\");", code, StringComparison.Ordinal);
        Assert.Contains("new MergeDocument(budget2027, PageSelection.Parse(\"1-2\")),", code, StringComparison.Ordinal);
        Assert.Contains("new MergeDocument(budget2027, PageSelection.Parse(\"3\"), Rotation: 90),", code, StringComparison.Ordinal);
        Assert.Contains("byte[] pool = PdfMerger.Merge(handbook, [MergeGroup.From(null, appended)], new MergeOptions { BasePages = PageSelection.Parse(\"1-3\") }).Pdf;", code, StringComparison.Ordinal);
        Assert.Contains("byte[] pdf = PdfMerger.Merge(pool, [], new MergeOptions { BasePages = PageSelection.Parse(\"1-2,4-6,3\") }).Pdf;", code, StringComparison.Ordinal);
        Assert.EndsWith("File.WriteAllBytes(\"handbook-organized.pdf\", pdf);" + Environment.NewLine, code, StringComparison.Ordinal);
    }

    [Fact]
    public void One_pass_when_the_order_needs_no_second()
    {
        string code = OrganizeCode.Build(new OrganizePlan([Source("2027 \"plan\".pdf", 2, "A")], [new(0, 2, 180), new(0, 1, 180)]), "out.pdf");

        Assert.Contains("byte[] file2027Plan = File.ReadAllBytes(\"2027 \\\"plan\\\".pdf\");", code, StringComparison.Ordinal);
        Assert.Contains("byte[] pdf = PdfMerger.Merge(file2027Plan, [], new MergeOptions { BasePages = PageSelection.Parse(\"2,1\"), BaseRotation = 180 }).Pdf;", code, StringComparison.Ordinal);
        Assert.DoesNotContain("pool", code, StringComparison.Ordinal);
    }

    [Fact]
    public void File_names_never_clash_with_the_program_variables_or_each_other()
    {
        string code = OrganizeCode.Build(new OrganizePlan([Source("pdf.pdf", 1, "A"), Source("pdf", 1, "B")], [new(0, 1), new(1, 1)]), "out.pdf");

        Assert.Contains("byte[] pdf2 = File.ReadAllBytes(\"pdf.pdf\");", code, StringComparison.Ordinal);
        Assert.Contains("byte[] pdf3 = File.ReadAllBytes(\"pdf\");", code, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_named_after_a_keyword_gets_a_variable_that_compiles()
    {
        string code = OrganizeCode.Build(new OrganizePlan([Source("new.pdf", 1, "A"), Source("class.pdf", 1, "B")], [new(0, 1), new(1, 1)]), "out.pdf");

        Assert.Contains("byte[] newPdf = File.ReadAllBytes(\"new.pdf\");", code, StringComparison.Ordinal);
        Assert.Contains("byte[] classPdf = File.ReadAllBytes(\"class.pdf\");", code, StringComparison.Ordinal);
    }
}
