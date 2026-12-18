using System.Globalization;
using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Demo.Documents.Generation;
using MoretusPDF.Demo.Documents.Invoices;
using MoretusPDF.Demo.Documents.Merging;
using MoretusPDF.Demo.Documents.Samples;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;

namespace MoretusPDF.Demo.Tests;

/// <summary>
/// The generator counts pages without PdfPig, by following MoretusPDF's own trailer, catalog and page tree.
/// These tests check that count against PdfPig (strict) on every document the Studio can generate.
/// </summary>
public sealed class PdfPageCountTests
{
    /// <summary>Every document the Studio can generate, by name; sample documents are named "sample-{id}".</summary>
    internal static readonly Dictionary<string, Func<byte[]>> Documents = new Dictionary<string, Func<byte[]>>
    {
        ["hello"] = () => Hello().GeneratePdf(),
        ["invoice-sample"] = () => new InvoiceDocument(InvoiceSamples.Create()).GeneratePdf(),
        ["invoice-archival"] = () => new InvoiceDocument(Archival()).GeneratePdf(),
        ["invoice-120-lines"] = () => new InvoiceDocument(WithLines(120)).GeneratePdf(),
        ["merge-with-cover"] = () => PdfMergeService.Merge(MergeSamples.Create(), new MergeOptions { AddCoverPage = true, CoverTitle = "Pack" }).Pdf,
        ["merge-without-cover"] = () => PdfMergeService.Merge(MergeSamples.Create(), new MergeOptions { AddCoverPage = false }).Pdf,
    }
    .Concat(SampleCatalog.All.Select(sample => KeyValuePair.Create<string, Func<byte[]>>($"sample-{sample.Id}", () => sample.Create().GeneratePdf())))
    .ToDictionary();

    public static TheoryData<string> Names => [.. Documents.Keys];

    /// <summary>The same shape as the home page example: default font, a bold header, italic text.</summary>
    private static IDocument Hello() =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(2, Unit.Centimetre);
            page.Header().Text("Hello from MoretusPDF").FontSize(24).Bold();
            page.Content().Text("Rendered in your browser.").Italic();
            page.Footer().AlignCenter().Text(text => text.CurrentPageNumber());
        }));

    private static Invoice Archival()
    {
        Invoice invoice = InvoiceSamples.Create();
        invoice.Archival = true;
        return invoice;
    }

    private static Invoice WithLines(int count)
    {
        Invoice invoice = InvoiceSamples.Create();
        invoice.Lines =
        [
            .. Enumerable.Range(1, count).Select(i => new InvoiceLine
            {
                Description = $"Line item number {i.ToString(CultureInfo.InvariantCulture)}",
                Quantity = i % 4 + 1,
                UnitPrice = 10m + i,
            }),
        ];
        return invoice;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void The_page_count_agrees_with_PdfPig(string name)
    {
        Assert.True(DemoFonts.IsRegistered);
        byte[] pdf = Documents[name]();

        GenerationResult result = PdfGenerator.Generate(() => pdf);

        using PdfDocument document = PdfText.Open(pdf);
        Assert.Equal(document.NumberOfPages, result.PageCount);
        Assert.True(result.PageCount >= 1);
    }

    [Fact]
    public void The_test_set_has_multi_page_documents() =>
        Assert.True(PdfGenerator.Generate(new InvoiceDocument(WithLines(120))).PageCount >= 2);

    [Theory]
    [InlineData("")]
    [InlineData("not a pdf")]
    [InlineData("%PDF-1.7\n1 0 obj\n<< /Type /Pages /Kids [] /Count 3 >>\nendobj\n%%EOF\n")]
    public void Bytes_that_are_not_a_MoretusPDF_file_throw(string content) =>
        Assert.Throws<InvalidDataException>(() => PdfGenerator.Generate(() => System.Text.Encoding.Latin1.GetBytes(content)));

    [Fact]
    public void A_truncated_file_throws()
    {
        byte[] pdf = Hello().GeneratePdf();

        Assert.Throws<InvalidDataException>(() => PdfGenerator.Generate(() => pdf[..(pdf.Length / 2)]));
    }

    [Fact]
    public void A_damaged_merge_input_throws()
    {
        byte[] damaged = MergeSamples.Create().Single(input => !MoretusPDF.Operations.PdfMerger.IsReadable(input.Data)).Data;

        Assert.Throws<InvalidDataException>(() => PdfGenerator.Generate(() => damaged));
    }
}
