using MoretusPDF.Fluent;
using MoretusPDF.Operations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Actions;
using UglyToad.PdfPig.Annotations;

namespace MoretusPDF.Tests;

/// <summary>Section links are named destinations, so they keep resolving when documents are merged.</summary>
public sealed class PdfOpsSectionMergeTests
{
    [Fact]
    public void Toc_links_still_resolve_after_merging_behind_a_base_document()
    {
        byte[] toc = SectionDocs.Toc((t, name) => t.Span($"go {name}"));
        byte[] basePdf = SampleDocuments.Simple("Base").GeneratePdf();
        int basePages = Pdf.PageTexts(basePdf).Count;

        MergeResult result = PdfMerger.Merge(basePdf, [new MergeGroup(null, [toc])]);
        Assets.Save("pdfops-section-merge.pdf", result.Pdf);

        using PdfDocument merged = PdfDocument.Open(result.Pdf);
        List<int> targets = [];
        foreach (Annotation link in merged.GetPage(basePages + 1).GetAnnotations().Where(a => a.Type == AnnotationType.Link))
        {
            targets.Add(Assert.IsAssignableFrom<AbstractGoToAction>(link.Action).Destination!.PageNumber);
        }

        Assert.Equal([basePages + 2, basePages + 3, basePages + 4], targets);
        for (int c = 1; c <= 3; c++)
        {
            Assert.Contains($"Chapter {c} heading", merged.GetPage(basePages + 1 + c).Text, StringComparison.Ordinal);
        }
    }
}
