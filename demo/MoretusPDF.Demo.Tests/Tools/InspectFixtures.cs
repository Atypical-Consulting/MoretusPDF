using System.Text;
using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;

namespace MoretusPDF.Demo.Tests.Tools;

/// <summary>PDFs with known contents for the inspector and repair tests.</summary>
internal static class InspectFixtures
{
    /// <summary>A two-page A4 PDF: Info fields, Roboto text, one image, optionally PDF/A-2b.</summary>
    public static byte[] Report(bool archival = false)
    {
        byte[] logo = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "logo-rgba.png"));
        return Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(2, Unit.Centimetre);
                    page.DefaultTextStyle(style => style.FontFamily(DemoFonts.Roboto));
                    page.Content().Column(column =>
                    {
                        column.Item().Text("Quarterly report");
                        column.Item().Height(60).Image(logo).FitArea();
                    });
                });
                container.Page(page =>
                {
                    page.Size(PageSizes.Letter);
                    page.Margin(2, Unit.Centimetre);
                    page.DefaultTextStyle(style => style.FontFamily(DemoFonts.Roboto));
                    page.Content().Text("Second page, café");
                });
            })
            .WithMetadata(new DocumentMetadata { Title = "Quarterly report", Author = "Ada Lovelace", Subject = "Q4", Keywords = "finance, q4", Creator = "Inspect tests", CreationDate = new DateTimeOffset(2026, 12, 18, 9, 30, 0, TimeSpan.FromHours(1)) })
            .WithSettings(new DocumentSettings { PDFA_Conformance = archival ? PDFA_Conformance.PDFA_2B : PDFA_Conformance.None })
            .GeneratePdf();
    }

    /// <summary><see cref="Report"/> as the base of a merge with one named group, so the file has one bookmark.</summary>
    public static byte[] WithBookmark(string name) =>
        PdfMerger.Merge(Report(), [new MergeGroup(null, [Report()], name)]).Pdf;

    /// <summary>A PDF whose cross-reference offsets are wrong: strict parsers refuse it, a repairing reader does not.</summary>
    public static byte[] BrokenXref()
    {
        byte[] pdf = Report();
        string text = Encoding.Latin1.GetString(pdf);
        int start = text.LastIndexOf("startxref", StringComparison.Ordinal);
        // Cut the file between the objects and the cross-reference table: no table, no trailer, no startxref.
        int xref = text.LastIndexOf("\nxref", start, StringComparison.Ordinal);
        return pdf[..(xref + 1)];
    }

    /// <summary>A one-page PDF protected with a password (RC4, 40 bit) whose user password is not empty.</summary>
    public static byte[] Encrypted()
    {
        string owner = new('A', 32);
        string user = new('B', 32);
        string pdf =
            "%PDF-1.4\n" +
            "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n" +
            "2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n" +
            "3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>\nendobj\n" +
            $"4 0 obj\n<< /Filter /Standard /V 1 /R 2 /O ({owner}) /U ({user}) /P -4 >>\nendobj\n" +
            "trailer\n<< /Size 5 /Root 1 0 R /Encrypt 4 0 R /ID [<00112233445566778899AABBCCDDEEFF> <00112233445566778899AABBCCDDEEFF>] >>\n" +
            "startxref\n0\n%%EOF\n";
        return Encoding.Latin1.GetBytes(pdf);
    }

    /// <summary>Not a PDF at all.</summary>
    public static byte[] Garbage() => "This is a text file, not a PDF."u8.ToArray();
}
