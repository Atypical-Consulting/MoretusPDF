using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Demo.Documents.Generation;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Tests;

public sealed class PdfGeneratorTests
{
    private static IDocument Tiny() =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(2, Unit.Centimetre);
            page.DefaultTextStyle(style => style.FontSize(12).FontFamily(DemoFonts.Roboto));
            page.Content().Column(column =>
            {
                column.Spacing(8);
                column.Item().Text("MoretusPDF Studio").FontSize(20).Bold();
                column.Item().Text("Generated in your browser, nothing is uploaded.").FontFamily(DemoFonts.SourceSans3);
            });
        }))
        .WithMetadata(new DocumentMetadata { Title = "Smoke test" });

    [Fact]
    public void A_tiny_document_is_valid_and_deterministic()
    {
        Assert.True(DemoFonts.IsRegistered);

        GenerationResult first = PdfGenerator.Generate(Tiny());
        GenerationResult second = PdfGenerator.Generate(Tiny());

        PdfValidation.Validate(first.Pdf, "demo-smoke");
        Assert.Equal(1, first.PageCount);
        Assert.Equal(first.Pdf.LongLength, first.Size);
        Assert.Matches("^[0-9a-f]{64}$", first.Sha256Hex);
        Assert.True(first.Elapsed > TimeSpan.Zero);
        Assert.Equal(first.Sha256Hex, second.Sha256Hex);
        Assert.Equal(first.Pdf, second.Pdf);
    }

    [Fact]
    public void Registering_the_fonts_again_does_nothing() =>
        Assert.False(DemoFonts.Register(_ => throw new InvalidOperationException("must not be read again")));
}
