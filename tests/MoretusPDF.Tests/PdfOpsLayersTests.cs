using MoretusPDF.Fluent;
using MoretusPDF.Operations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Tokens;

namespace MoretusPDF.Tests;

/// <summary>Merge keeps optional content (layers): a layer hidden by default in its source stays hidden.</summary>
public sealed class PdfOpsLayersTests
{
    [Fact]
    public void Layers_of_every_merged_document_keep_their_default_visibility()
    {
        // First document: BaseState ON with "Hidden" listed in OFF. Second: BaseState OFF with only "Shown" in ON.
        byte[] first = Layered("First", "/BaseState /ON /OFF [6 0 R] /Order [5 0 R 6 0 R]", "Visible", "Hidden");
        byte[] second = Layered("Second", "/BaseState /OFF /ON [5 0 R] /Order [5 0 R 6 0 R] /RBGroups [[5 0 R 6 0 R]]", "Shown", "Dark");
        MergeResult result = PdfMerger.Merge(SampleDocuments.Simple("Base").GeneratePdf(), [new MergeGroup(null, [first, second])]);
        Assets.Save("pdfops-layers.pdf", result.Pdf);
        Assert.Equal(result.Pdf, PdfMerger.Merge(SampleDocuments.Simple("Base").GeneratePdf(), [new MergeGroup(null, [first, second])]).Pdf);

        IReadOnlyList<string> texts = PdfPigCheck.ReopenStrictAndLenient(result.Pdf);
        Assert.Contains("First always", texts[1], StringComparison.Ordinal);
        Assert.Contains("Second always", texts[2], StringComparison.Ordinal);

        using PdfDocument document = PdfDocument.Open(result.Pdf);
        DictionaryToken properties = Get<DictionaryToken>(document, document.Structure.Catalog.CatalogDictionary, "OCProperties");
        Assert.Equal(["Visible", "Hidden", "Shown", "Dark"], Names(document, Get<ArrayToken>(document, properties, "OCGs")));
        DictionaryToken defaults = Get<DictionaryToken>(document, properties, "D");
        Assert.Equal(["Hidden", "Dark"], Names(document, Get<ArrayToken>(document, defaults, "OFF")));
        Assert.Equal(["Visible", "Hidden", "Shown", "Dark"], Names(document, Get<ArrayToken>(document, defaults, "Order")));
        Assert.Single(Get<ArrayToken>(document, defaults, "RBGroups").Data);

        // The page's marked content still points at the same (copied) group objects.
        DictionaryToken page = (DictionaryToken)document.Structure.GetObject(((IndirectReferenceToken)Get<ArrayToken>(document, Get<DictionaryToken>(document, document.Structure.Catalog.CatalogDictionary, "Pages"), "Kids").Data[1]).Data).Data;
        DictionaryToken layers = Get<DictionaryToken>(document, Get<DictionaryToken>(document, page, "Resources"), "Properties");
        Assert.Equal(Get<ArrayToken>(document, defaults, "OFF").Data[0], layers.Data["oc2"]);
    }

    [Fact]
    public void A_real_layered_report_keeps_its_watermark_layer()
    {
        MergeResult result = PdfMerger.Merge(SampleDocuments.Simple("Base").GeneratePdf(), [new MergeGroup(null, [Assets.Read("Corpus/nist-tn2250-optional-content.pdf")])]);
        using PdfDocument document = PdfDocument.Open(result.Pdf);
        DictionaryToken properties = Get<DictionaryToken>(document, document.Structure.Catalog.CatalogDictionary, "OCProperties");
        Assert.Equal(["Watermark"], Names(document, Get<ArrayToken>(document, properties, "OCGs")));
        Assert.False(Get<DictionaryToken>(document, properties, "D").Data.ContainsKey("OFF"));
    }

    [Fact]
    public void Without_layers_no_ocproperties_is_written()
    {
        MergeResult result = PdfMerger.Merge(SampleDocuments.Simple("Base").GeneratePdf(), [new MergeGroup(null, [Assets.Read("Corpus/fw9.pdf")])]);
        Assert.DoesNotContain("/OCProperties", System.Text.Encoding.Latin1.GetString(result.Pdf), StringComparison.Ordinal);
    }

    private static string[] Names(PdfDocument document, ArrayToken groups) =>
        [.. groups.Data.Select(g => Resolve(document, g) is DictionaryToken group && Resolve(document, group.Data["Name"]) is IDataToken<string> name ? name.Data : "?")];

    private static T Get<T>(PdfDocument document, DictionaryToken dictionary, string key)
        where T : IToken => Assert.IsType<T>(Resolve(document, dictionary.Data[key]));

    private static IToken Resolve(PdfDocument document, IToken token) =>
        token is IndirectReferenceToken reference ? document.Structure.GetObject(reference.Data).Data : token;

    /// <summary>One page drawing "&lt;title&gt; always", plus one text in each of two layers (objects 5 and 6).</summary>
    private static byte[] Layered(string title, string defaults, string firstLayer, string secondLayer) => HandPdf.Build(
        $"<< /Type /Catalog /Pages 2 0 R /OCProperties << /OCGs [5 0 R 6 0 R] /D << {defaults} >> >> >>",
        "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources << /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> /Properties << /oc1 5 0 R /oc2 6 0 R >> >> /Contents 4 0 R >>",
        HandPdf.Stream($"BT /F1 12 Tf 10 250 Td ({title} always) Tj ET\n/OC /oc1 BDC BT /F1 12 Tf 10 200 Td ({firstLayer} layer) Tj ET EMC\n/OC /oc2 BDC BT /F1 12 Tf 10 150 Td ({secondLayer} layer) Tj ET EMC"),
        $"<< /Type /OCG /Name ({firstLayer}) >>",
        $"<< /Type /OCG /Name ({secondLayer}) >>");
}
