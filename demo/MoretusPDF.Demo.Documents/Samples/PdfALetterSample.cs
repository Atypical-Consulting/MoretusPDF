using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Samples;

/// <summary>
/// A business letter generated as PDF/A-2b, the archival flavour of PDF: one setting adds the XMP metadata, the sRGB
/// output intent and the other requirements, and checks that every character has an embedded font.
/// </summary>
public sealed class PdfALetterSample : ISample
{
    public string Id => "pdfa-letter";

    public string Title => "Archival letter (PDF/A-2b)";

    public string Description => "A one-page business letter generated as PDF/A-2b, ready for long-term archiving.";

    public string Feature => "DocumentSettings.PDFA_Conformance";

    public IDocument Create() =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.MarginHorizontal(2.5f, Unit.Centimetre);
            page.MarginVertical(2, Unit.Centimetre);
            page.DefaultTextStyle(style => style.FontSize(11).FontFamily("Roboto").LineHeight(1.45f));

            page.Header().Row(row =>
            {
                row.RelativeItem().Column(sender =>
                {
                    sender.Item().Text("Studio Vrijdagmarkt SRL").FontSize(13).Bold().FontColor("#0F4C5C");
                    sender.Item().Text("Vrijdagmarkt 22 · 2000 Antwerpen · Belgium").FontSize(9).FontColor(Colors.Grey.Darken1);
                });
                row.AutoItem().AlignBottom().Text("Antwerp, 18 December 2026").FontSize(10);
            });

            page.Content().PaddingTop(40).Column(column =>
            {
                column.Spacing(12);
                column.Item().Text(address =>
                {
                    address.Line("Brasserie De Zeven Torens BV");
                    address.Line("Accounts department");
                    address.Line("Korenmarkt 7");
                    address.Span("9000 Gent");
                });

                column.Item().PaddingTop(20).Text("Subject: your invoices are now archived as PDF/A").Bold();
                column.Item().Text("Dear Ms Claes,");
                column.Item().Text(
                    "From January, every invoice we send you will be a PDF/A file. PDF/A is the version of PDF made for " +
                    "archiving: the file carries its fonts and colour profile and does not depend on anything outside it, " +
                    "so it will open and print the same way in ten or twenty years.").Justify();
                column.Item().Text(
                    "Belgian law asks companies to keep their invoices for ten years, and many archiving services accept " +
                    "only PDF/A. You do not need to change anything on your side: the files open in any PDF reader, and " +
                    "your accounting software will import them as before.").Justify();
                column.Item().Text(
                    "This letter is itself a PDF/A-2b file, generated in your browser by MoretusPDF. If you open its " +
                    "document properties, you will find the conformance level in its metadata.").Justify();
                column.Item().Text("Kind regards,");
                column.Item().PaddingTop(24).Text(signature =>
                {
                    signature.Line("Lies Van den Broeck").SemiBold();
                    signature.Span("Managing partner").FontColor(Colors.Grey.Darken1);
                });
            });

            page.Footer().AlignCenter().Text("VAT BE 0123.456.749 · hello@vrijdagmarkt.example").FontSize(8).FontColor(Colors.Grey.Medium);
        }))
        .WithMetadata(new DocumentMetadata
        {
            Title = "Your invoices are now archived as PDF/A",
            Author = "Studio Vrijdagmarkt SRL",
            Creator = "MoretusPDF Studio",
            // A fixed date keeps the output deterministic; PDF/A records it in the XMP metadata too.
            CreationDate = new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero),
        })
        .WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_2B });
}
