// Probes written the way QuestPDF 2024.x code is written; only "QuestPDF." was replaced by "MoretusPDF.".
using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;

namespace MoretusPDF.Tests;

internal sealed record ReviewStatementLine(string Label, decimal Amount);

/// <summary>A row source that, like a DbDataReader or a CSV stream reader, can be read only once.</summary>
internal sealed class ReviewForwardOnlyRows(IReadOnlyList<ReviewStatementLine> rows) : IEnumerable<ReviewStatementLine>
{
    private bool consumed;

    public IEnumerator<ReviewStatementLine> GetEnumerator()
    {
        if (consumed)
        {
            yield break;
        }

        consumed = true;
        foreach (ReviewStatementLine row in rows)
        {
            yield return row;
        }
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A typical QuestPDF statement document class.</summary>
internal sealed class ReviewStatementDocument(IEnumerable<ReviewStatementLine> lines) : IDocument
{
    private static readonly TextStyle TitleStyle = TextStyle.Default.FontSize(18).Bold().FontColor(Colors.Blue.Darken2);

    private int rowNumber;

    public int ComposeCalls { get; private set; }

    public DocumentMetadata GetMetadata() => DocumentMetadata.Default;

    public DocumentSettings GetSettings() => DocumentSettings.Default;

    public void Compose(IDocumentContainer container)
    {
        ComposeCalls++;
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(2, Unit.Centimetre);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(TextStyle.Default.FontSize(10).FontFamily("Roboto").LineHeight(1.2f));

            page.Header().Text("Statement").Style(TitleStyle);
            page.Content().PaddingTop(10).Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(30);
                    columns.RelativeColumn(3);
                    columns.RelativeColumn();
                });

                table.Header(header =>
                {
                    header.Cell().Element(CellStyle).Text("#").Bold();
                    header.Cell().Element(CellStyle).Text("Label").Bold();
                    header.Cell().Element(CellStyle).AlignRight().Text("Amount").Bold();
                });

                foreach (ReviewStatementLine line in lines)
                {
                    rowNumber++;
                    table.Cell().Element(CellStyle).Text($"{rowNumber}");
                    table.Cell().Element(CellStyle).Text(line.Label);
                    table.Cell().Element(CellStyle).AlignRight().Text($"{line.Amount:0.00}");
                }
            });

            page.Footer().AlignCenter().Text(text =>
            {
                text.Span("Page ");
                text.CurrentPageNumber();
                text.Span(" of ");
                text.TotalPages();
            });
        });
    }

    private static IContainer CellStyle(IContainer container) =>
        container.BorderBottom(1).BorderColor(Colors.Grey.Lighten2).PaddingVertical(4);
}

[Collection(GlobalSettingsTests.Name)]
public sealed partial class ReviewApiTests
{
    private static List<ReviewStatementLine> Lines(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new ReviewStatementLine($"Entry {i:000}", i * 1.25m))];

    [Fact]
    public void Compose_is_called_once_per_generation_as_in_QuestPDF()
    {
        ReviewStatementDocument document = new(Lines(3));

        _ = document.GeneratePdf();

        Assert.Equal(1, document.ComposeCalls);
    }

    [Fact]
    public void Rows_from_a_forward_only_source_are_rendered()
    {
        byte[] pdf = new ReviewStatementDocument(new ReviewForwardOnlyRows(Lines(5))).GeneratePdf();

        string text = string.Concat(Pdf.PageTexts(pdf));
        for (int i = 1; i <= 5; i++)
        {
            Assert.Contains($"Entry {i:000}", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Row_numbers_kept_in_a_document_field_start_at_one()
    {
        byte[] pdf = new ReviewStatementDocument(Lines(3)).GeneratePdf();

        using PdfDocument document = PdfDocument.Open(pdf);
        List<string> words = [.. document.GetPage(1).GetWords().Select(w => w.Text)];
        int entry = words.IndexOf("Entry");
        Assert.Equal("1", words[entry - 1]);
    }

    [Fact]
    public void Layout_exceptions_live_where_QuestPDF_puts_them()
    {
        // QuestPDF: catch (QuestPDF.Drawing.Exceptions.DocumentLayoutException) { ... }
        Assert.Equal("MoretusPDF.Drawing.Exceptions", typeof(DocumentLayoutException).Namespace);
        Assert.Equal("MoretusPDF.Drawing.Exceptions", typeof(DocumentComposeException).Namespace);
    }

    [Fact]
    public void Fonts_helper_constants_exist()
    {
        // QuestPDF: TextStyle.Default.FontFamily(Fonts.Arial)
        Assert.NotNull(typeof(Colors).Assembly.GetType("MoretusPDF.Helpers.Fonts"));
    }

    [Fact]
    public void CheckIfAllTextGlyphsAreAvailable_reports_a_missing_glyph_instead_of_printing_a_box()
    {
        // QuestPDF: with the setting on, text containing a glyph no font has fails the generation.
        MoretusPDF.Settings.CheckIfAllTextGlyphsAreAvailable = true;
        try
        {
            Assert.ThrowsAny<Exception>(() => Typography.Render(c => c.Text("Reference \uE000 42")));
        }
        finally
        {
            MoretusPDF.Settings.CheckIfAllTextGlyphsAreAvailable = false;
        }
    }

    [Fact]
    public void Packaged_readme_has_no_relative_links()
    {
        // nuget.org does not resolve relative links: the README is packed as is (PackageReadmeFile).
        string readme = File.ReadAllText(RepositoryFile("README.md"));

        string[] relative = [.. RelativeLink().Matches(readme).Select(m => m.Value)];

        Assert.Empty(relative);
    }

    private static string RepositoryFile(string name)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MoretusPDF.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, name);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\]\((?!https?:|#|mailto:)[^)]+\)")]
    private static partial System.Text.RegularExpressions.Regex RelativeLink();
}
