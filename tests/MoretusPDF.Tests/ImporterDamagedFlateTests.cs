using System.Text;
using MoretusPDF.Fluent;
using MoretusPDF.Operations;
using UglyToad.PdfPig;

namespace MoretusPDF.Tests;

/// <summary>
/// Flate data damaged partway, on the paths the PR #2 review found unrepaired: behind another
/// filter or under the /Fl abbreviation (merge), in a non-content stream of a template and in a
/// template content stream followed by another (PdfPage).
/// </summary>
public sealed class ImporterDamagedFlateTests
{
    // Decodes "Line 0 visible" to "Line 6 visible", then breaks inside a string ("BT (Li( vi\nE").
    private static readonly byte[] Damaged = Convert.FromHexString(
        "789c85d1310e83301044d19e536c09155edb18d35a22554a9f00052447110d52ce4fa83c0ac534ab2d5ef335294bff50512379bbaec6dff792f659f6558c7ccb5196cfda497ecb9c9bf4af43ac5aa91e42d5966aefab76543b5bb5a7da42e540b581cac0f404912366b4bf86668681eba9a28df19f0162b84c35abb730abcc04f4cae63b4b330199");

    [Fact]
    public void Merge_repairs_damaged_flate_behind_ascii85()
    {
        byte[] pdf = Page(HandPdf.Stream(Ascii85(Damaged), " /Filter [/ASCII85Decode /FlateDecode]"));
        Assert.True(PdfMerger.IsReadable(pdf, out string? reason), reason);

        MergeResult merged = PdfMerger.Merge(pdf, []);

        Assert.Empty(merged.Skipped);
        Assets.Save("importer-damaged-flate-a85.pdf", merged.Pdf);
        Assert.Contains("Line 6 visible", PdfPigCheck.ReopenStrictAndLenient(merged.Pdf)[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Merge_repairs_damaged_flate_under_the_fl_abbreviation()
    {
        byte[] pdf = Page(HandPdf.Stream(Encoding.Latin1.GetString(Damaged), " /Filter /Fl"));

        MergeResult merged = PdfMerger.Merge(pdf, []);

        Assert.Empty(merged.Skipped);
        Assets.Save("importer-damaged-flate-fl.pdf", merged.Pdf);
        Assert.Contains("Line 6 visible", PdfPigCheck.ReopenStrictAndLenient(merged.Pdf)[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Template_with_a_damaged_resource_stream_still_generates()
    {
        byte[] template = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources << /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> /XObject << /X1 5 0 R >> >> /Contents 4 0 R >>",
            HandPdf.Stream(HandPdf.Texts(("Form", 10, 10)) + "/X1 Do\n"),
            HandPdf.Stream(Encoding.Latin1.GetString(Damaged), $" /Type /XObject /Subtype /Form /BBox [0 0 200 200] /Resources {HandPdf.Helvetica} /Filter /FlateDecode"));

        byte[] pdf = Generate(template);

        Assets.Save("importer-damaged-resource-template.pdf", pdf);
        Assert.Contains("Form", PdfPigCheck.ReopenStrictAndLenient(pdf)[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Template_content_after_a_stream_damaged_inside_a_string_is_drawn()
    {
        byte[] template = HandPdf.Build(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources {HandPdf.Helvetica} /Contents [4 0 R 5 0 R] >>",
            HandPdf.Stream(Encoding.Latin1.GetString(Damaged), " /Filter /FlateDecode"),
            HandPdf.Stream(HandPdf.Texts(("After", 10, 10))));

        byte[] pdf = Generate(template);

        Assets.Save("importer-damaged-content-template.pdf", pdf);
        using PdfDocument document = PdfDocument.Open(pdf);
        Assert.Contains(document.GetPage(1).GetWords(), word => word.Text == "After");
    }

    private static byte[] Page(string content) => HandPdf.Build(
        "<< /Type /Catalog /Pages 2 0 R >>",
        "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources {HandPdf.Helvetica} /Contents 4 0 R >>",
        content);

    private static byte[] Generate(byte[] template) => Document.Create(container => container.Page(page =>
    {
        page.Size(200, 200);
        page.Background().PdfPage(template);
    })).GeneratePdf();

    private static string Ascii85(byte[] data)
    {
        StringBuilder output = new();
        for (int i = 0; i < data.Length; i += 4)
        {
            int count = Math.Min(4, data.Length - i);
            uint value = 0;
            for (int j = 0; j < 4; j++)
            {
                value = (value << 8) | (j < count ? data[i + j] : 0u);
            }

            if (value == 0 && count == 4)
            {
                output.Append('z');
                continue;
            }

            char[] digits = new char[5];
            for (int j = 4; j >= 0; j--)
            {
                digits[j] = (char)('!' + (value % 85));
                value /= 85;
            }

            output.Append(digits, 0, count + 1);
        }

        return output.Append("~>").ToString();
    }
}
