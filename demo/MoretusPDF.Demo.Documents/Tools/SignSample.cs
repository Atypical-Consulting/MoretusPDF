using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>
/// The signed sample of the /sign page: a short purchase order with an empty signature field, which a test signs with
/// <c>PdfSigner.Sign</c> and a throwaway self-signed certificate (the app cannot sign: .NET has no RSA, ECDsa or
/// X509Certificate2 in the browser). The signed file is served as <see cref="Path"/>.
/// </summary>
public static class SignSample
{
    /// <summary>The file name the page shows.</summary>
    public const string FileName = "signed-sample.pdf";

    /// <summary>Where the app serves the signed sample, relative to the base href.</summary>
    public const string Path = "samples/signed-sample.pdf";

    /// <summary>The signature field the sample is signed into.</summary>
    public const string FieldName = "approval";

    /// <summary>The subject of the sample's certificate: self-signed, made for the sample and then thrown away.</summary>
    public const string Subject = "CN=\"MoretusPDF Studio demo, self-signed\"";

    /// <summary>The reason the sample's signature gives.</summary>
    public const string Reason = "Approved for payment";

    /// <summary>The location the sample's signature gives.</summary>
    public const string Location = "Antwerp";

    /// <summary>The date of the sample's document and of its signature.</summary>
    public static DateTimeOffset SigningTime { get; } = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);

    /// <summary>The unsigned purchase order: one A5 page, a few lines of text and the empty signature field.</summary>
    public static byte[] CreateUnsigned(TimeProvider clock) => Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5.Landscape());
            page.Margin(36);
            page.DefaultTextStyle(style => style.FontFamily(DemoFonts.Roboto).FontSize(11));
            page.Header().Text("Purchase order PO-2027-0042").FontSize(18).Bold();
            page.Content().PaddingTop(12).Column(column =>
            {
                column.Spacing(6);
                column.Item().Text("Supplier: Plantin Paper Works, Antwerp");
                column.Item().Text("500 reams of 100 g/m² paper, delivered before 15 January 2027.");
                column.Item().Text("Total: EUR 2,450.00, VAT included.");
                column.Item().PaddingTop(12).Text("Approved by:").FontColor(Colors.Grey.Darken1);
                column.Item().Width(260).Height(70).SignatureField(FieldName);
            });
        }))
        .WithMetadata(new DocumentMetadata { Title = "Purchase order PO-2027-0042", TimeProvider = clock })
        .GeneratePdf();

    /// <summary>The C# that makes and signs a document like the sample, to run on a server or a desktop.</summary>
    public const string Code = """
        using System.Security.Cryptography.X509Certificates;
        using MoretusPDF.Drawing;
        using MoretusPDF.Fluent;
        using MoretusPDF.Helpers;
        using MoretusPDF.Operations;

        // On a server or a desktop: .NET has no RSA, ECDsa or X509Certificate2 in the browser.
        FontManager.RegisterFont(File.OpenRead("Roboto-Regular.ttf"));

        // 1. A document with an empty signature field, where the visible signature goes.
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5.Landscape());
            page.Margin(36);
            page.DefaultTextStyle(style => style.FontFamily("Roboto").FontSize(11));
            page.Header().Text("Purchase order PO-2027-0042").FontSize(18).Bold();
            page.Content().PaddingTop(12).Column(column =>
            {
                column.Item().Text("Total: EUR 2,450.00, VAT included.");
                column.Item().Width(260).Height(70).SignatureField("approval");
            });
        })).GeneratePdf();

        // 2. Sign it: a PAdES B-B signature (ETSI.CAdES.detached), appended as an incremental update.
        //    The certificate must hold its private key: RSA of 2048 bits or more, or ECDSA on P-256.
        using X509Certificate2 certificate = X509CertificateLoader.LoadPkcs12FromFile(
            "signer.pfx", Environment.GetEnvironmentVariable("SIGNER_PASSWORD"));
        byte[] signed = PdfSigner.Sign(pdf, new SignatureOptions
        {
            Certificate = certificate,
            TimeProvider = TimeProvider.System,
            FieldName = "approval",
            Reason = "Approved for payment",
            Location = "Antwerp",
            FontFamily = "Roboto",
        });
        File.WriteAllBytes("purchase-order-signed.pdf", signed);
        """;
}
