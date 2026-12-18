using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Samples;

/// <summary>
/// Typography: kerning (always on, read from the font), justified paragraphs, font weights and font fallback.
/// FontFamily accepts a list: each character uses the first family that has it, then any other registered family.
/// </summary>
public sealed class TypographySample : ISample
{
    public string Id => "typography";

    public string Title => "Typography";

    public string Description => "Kerning pairs, justified text, Roboto’s weights and per-character font fallback between Source Sans 3 and Roboto.";

    public string Feature => "Kerning · Justify · FontFamily fallback · weights";

    private const string Paragraph =
        "Good typesetting is mostly invisible. The reader should notice the ideas, not the spaces between the words. " +
        "Justified text gives a page a calm, even edge, as long as the lines are long enough for the extra space to " +
        "spread over many gaps. Kerning works at a smaller scale: it moves single pairs of letters, such as A and V, " +
        "closer together so that the word keeps an even colour.";

    public IDocument Create() =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(2, Unit.Centimetre);
            page.DefaultTextStyle(style => style.FontSize(11).FontFamily("Roboto"));

            page.Content().Column(column =>
            {
                column.Spacing(10);
                column.Item().Text("Typography").FontSize(28).Bold();

                // 1. Kerning: pairs like AV, Ta, Yo and WA are tightened by the font's own kerning tables.
                Heading(column, "Kerning");
                column.Item().Text("AVATAR Toyota WAVE").FontSize(44).Bold().FontColor(Colors.Indigo.Darken3);
                column.Item().Text("Yesterday’s “Tempo” Wave · AWAY · LT VA").FontSize(22).Light();

                // 2. Justification: the same paragraph aligned left, then justified.
                Heading(column, "Left aligned and justified");
                column.Item().Row(row =>
                {
                    row.Spacing(20);
                    row.RelativeItem().Text(Paragraph).AlignLeft();
                    row.RelativeItem().Text(Paragraph).Justify();
                });

                // 3. Weights and styles of the Roboto family.
                Heading(column, "Weights and styles");
                column.Item().Text(text =>
                {
                    text.DefaultTextStyle(style => style.FontSize(16));
                    text.Span("Light  ").Light();
                    text.Span("Regular  ");
                    text.Span("Medium  ").Medium();
                    text.Span("Bold  ").Bold();
                    text.Span("Italic").Italic();
                });

                // 4. Fallback: Source Sans 3 first, Roboto for anything it lacks; and the other way round.
                Heading(column, "Font fallback");
                column.Item().Text(
                    "This paragraph asks for FontFamily(\"Source Sans 3\", \"Roboto\"): it is set in Source Sans 3, with Roboto " +
                    "as the fallback for any character Source Sans 3 does not have.")
                    .FontFamily("Source Sans 3", "Roboto").FontSize(13);
                column.Item().Text(text =>
                {
                    text.DefaultTextStyle(style => style.FontSize(13));
                    text.Span("This line asks for Roboto only, yet Roboto has no check mark or arrow: ");
                    text.Span("✓ → ●").FontSize(16);
                    text.Span(" are taken from Source Sans 3, per character, with no extra code.");
                });

                // 5. A size scale.
                Heading(column, "Sizes");
                foreach (float size in new[] { 8f, 10f, 12f, 16f, 20f })
                {
                    column.Item().Text($"{size:0} pt · Antwerp, home of the Plantin press since 1555").FontSize(size);
                }
            });
        }))
        .WithMetadata(new DocumentMetadata { Title = "Typography", Creator = "MoretusPDF Studio" });

    private static void Heading(ColumnDescriptor column, string text) =>
        column.Item().PaddingTop(12).Text(text.ToUpperInvariant()).FontSize(9).SemiBold().LetterSpacing(0.1f).FontColor(Colors.Grey.Darken1);
}
