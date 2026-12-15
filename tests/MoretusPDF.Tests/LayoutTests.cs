using System.Text;
using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;
using UglyToad.PdfPig;

namespace MoretusPDF.Tests;

public sealed class LayoutTests
{
    [Fact]
    public void IDocument_classes_render_like_QuestPDF_ones()
    {
        byte[] pdf = new BoardingPass("DUPONT/JEAN MR", "12C").GeneratePdf();
        Assets.Save("boarding-pass.pdf", pdf);

        string text = Pdf.PageTexts(pdf).Single();
        Assert.Contains("DUPONT/JEAN MR", text, StringComparison.Ordinal);
        Assert.Contains("SIÈGE 12C", text, StringComparison.Ordinal);
        Assert.Contains("CONFIDENTIEL", text, StringComparison.Ordinal);
        using PdfDocument document = PdfDocument.Open(pdf);
        Assert.Equal("Carte d'embarquement", document.Information.Title);
        Assert.Equal(2, document.GetPage(1).GetImages().Count());
        Assert.Contains("/SMask", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void Long_text_wraps_inside_its_column_and_continues_on_next_page()
    {
        string paragraph = string.Join(' ', Enumerable.Range(1, 900).Select(i => $"mot{i}"));
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Margin(30);
            page.Content().Row(row =>
            {
                row.ConstantItem(100).Background(Colors.Grey.Lighten3).Text("Colonne fixe");
                row.RelativeItem().PaddingLeft(10).Text(paragraph).FontSize(10).LineHeight(1.4f);
            });
        })).GeneratePdf();
        Assets.Save("layout-long-text.pdf", pdf);

        IReadOnlyList<string> pages = Pdf.PageTexts(pdf);
        Assert.True(pages.Count >= 2);
        string all = string.Concat(pages);
        Assert.Contains("mot1 ", all, StringComparison.Ordinal);
        Assert.EndsWith("mot900", pages[^1].TrimEnd(), StringComparison.Ordinal);
        Assert.All(Pdf.Letters(pdf), l => Assert.InRange(l.BoundingBox.Right, 0, PageSizes.A5.Width - 29));
    }

    [Fact]
    public void Column_span_and_table_header_repeat()
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Margin(20);
            page.Content().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                    columns.ConstantColumn(60);
                });
                table.Header(header => header.Cell().ColumnSpan(3).Text("ENTÊTE"));
                for (int i = 0; i < 120; i++)
                {
                    table.Cell().ColumnSpan(2).Text($"Ligne {i}");
                    table.Cell().AlignRight().Text("x");
                }
            });
        })).GeneratePdf();
        Assets.Save("layout-table-header-repeat.pdf", pdf);

        IReadOnlyList<string> pages = Pdf.PageTexts(pdf);
        Assert.True(pages.Count >= 2);
        Assert.All(pages, p => Assert.StartsWith("ENTÊTE", p, StringComparison.Ordinal));
    }

    [Fact]
    public void ScaleToFit_shrinks_text_into_a_fixed_box()
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Content().Width(80).Height(20).ScaleToFit().Text("Un texte beaucoup trop long pour la boîte").FontSize(20);
        })).GeneratePdf();
        Assets.Save("layout-scale-to-fit.pdf", pdf);

        IReadOnlyList<UglyToad.PdfPig.Content.Letter> letters = Pdf.Letters(pdf);
        Assert.Equal("Un texte beaucoup trop long pour la boîte".Replace(" ", string.Empty, StringComparison.Ordinal), string.Concat(letters.Where(l => l.Value != " ").Select(l => l.Value)));
        Assert.All(letters, l => Assert.InRange(l.BoundingBox.Right, 0, 81));
    }

    [Fact]
    public void Composing_two_children_in_one_container_is_reported()
    {
        Document document = Document.Create(container => container.Page(page =>
        {
            IContainer content = page.Content();
            content.Text("one");
            content.Text("two");
        }));

        Assert.Throws<DocumentComposeException>(() => document.GeneratePdf());
    }

    [Fact]
    public void Truncated_or_damaged_files_never_break_a_merge()
    {
        byte[] basePdf = SampleDocuments.Simple("Base").GeneratePdf();
        foreach (string name in new[] { "fw9.pdf", "f1040.pdf", "faa-airport-diagram.pdf", "encrypted-aes256-nouserpw.pdf" })
        {
            byte[] source = Assets.Read($"Corpus/{name}");
            List<byte[]> damaged = [.. Enumerable.Range(1, 9).Select(tenth => source[..(source.Length * tenth / 10)])];
            byte[] flipped = (byte[])source.Clone();
            for (int i = 2000; i < flipped.Length; i += 997)
            {
                flipped[i] ^= 0x5A;
            }

            damaged.Add(flipped);
            MergeResult result = PdfMerger.Merge(basePdf, [new MergeGroup(null, damaged)]);
            Assets.Save($"layout-damaged-merge-{name}", result.Pdf);

            using PdfDocument merged = PdfDocument.Open(result.Pdf);
            int expectedPages = 1;
            for (int i = 0; i < damaged.Count; i++)
            {
                bool readable = PdfMerger.IsReadable(damaged[i]);
                Assert.Equal(readable, result.Skipped.All(s => s.Position != i));
                if (readable)
                {
                    using PdfDocument alone = PdfDocument.Open(damaged[i], new ParsingOptions { UseLenientParsing = true });
                    expectedPages += alone.NumberOfPages;
                }
            }

            Assert.Equal(expectedPages, merged.NumberOfPages);
        }
    }

    private sealed class BoardingPass(string passenger, string seat) : IDocument
    {
        public DocumentMetadata GetMetadata() => new() { Title = "Carte d'embarquement" };

        public void Compose(IDocumentContainer container) => container.Page(page =>
        {
            page.Size(PageSizes.A5.Landscape());
            page.Margin(10, Unit.Millimetre);
            page.DefaultTextStyle(TextStyle.Default.FontSize(11).FontColor(Colors.Grey.Darken4));
            page.Content().Layers(layers =>
            {
                layers.Layer().AlignCenter().AlignMiddle().Text("CONFIDENTIEL").FontSize(60).FontColor(Colors.Grey.Lighten3);
                layers.PrimaryLayer().Column(column =>
                {
                    column.Spacing(8);
                    column.Item().Row(row =>
                    {
                        row.RelativeItem().Text(passenger).FontSize(18).Bold();
                        row.ConstantItem(32).Image(Assets.Read("Images/palette-2bit.png"));
                    });
                    column.Item().LineHorizontal(0.5f);
                    column.Item().Border(1).BorderColor(Colors.Blue.Darken2).Padding(6).Text($"SIÈGE {seat}").Italic();
                    column.Item().MaxHeight(60).Image(Assets.Read("Images/logo-rgba.png")).FitArea();
                });
            });
        });
    }
}
