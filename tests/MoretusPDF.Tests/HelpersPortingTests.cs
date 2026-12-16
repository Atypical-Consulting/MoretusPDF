// This file is written the way QuestPDF 2024.x code is usually written; only the usings were changed from
// "QuestPDF." to "MoretusPDF.". If it stops compiling, a port from QuestPDF stops compiling too.
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

internal sealed record PortedOrderLine(string Name, decimal Price, int Quantity);

internal sealed record PortedOrder(int Number, DateTime IssueDate, string Customer, IReadOnlyList<PortedOrderLine> Lines);

/// <summary>A typical QuestPDF invoice document class.</summary>
internal sealed class PortedInvoiceDocument(PortedOrder model, byte[] logo, PDFA_Conformance archive = PDFA_Conformance.None) : IDocument
{
    public DocumentMetadata GetMetadata() => new()
    {
        Title = $"Invoice #{model.Number}",
        Author = "Ported app",
        CreationDate = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
    };

    public DocumentSettings GetSettings() => new DocumentSettings { PDFA_Conformance = archive };

    public void Compose(IDocumentContainer container)
    {
        container
            .Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(50);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x.FontFamily("Roboto").FontSize(10).LineHeight(1.2f));

                page.Header().Element(ComposeHeader);
                page.Content().Element(ComposeContent);

                page.Footer().AlignCenter().Text(x =>
                {
                    x.Span("Page ");
                    x.CurrentPageNumber();
                    x.Span(" / ");
                    x.TotalPages();
                });
            });
    }

    private void ComposeHeader(IContainer container)
    {
        container.Row(row =>
        {
            row.Spacing(10);

            row.RelativeItem().AlignTop().Column(column =>
            {
                column.Item().Text($"Invoice #{model.Number}").FontSize(20).Bold().FontColor(Colors.Blue.Medium);

                column.Item().Text(text =>
                {
                    text.Span("Issue date: ").Bold();
                    text.Span($"{model.IssueDate:d}");
                });

                column.Item().Text(text =>
                {
                    text.Line("Customer:").Italic();
                    text.Span(model.Customer);
                });
            });

            row.ConstantItem(100).MaxHeight(60).AlignMiddle().Image(logo).FitArea();
        });
    }

    private void ComposeContent(IContainer container)
    {
        container.PaddingTop(20).Layers(layers =>
        {
            layers.Layer().AlignCenter().AlignMiddle().Text("COPY").FontSize(80).FontColor(Colors.Grey.Lighten3);

            layers.PrimaryLayer().Column(column =>
            {
                column.Spacing(5);

                column.Item().Element(ComposeTable);

                decimal total = model.Lines.Sum(x => x.Price * x.Quantity);
                column.Item().PaddingTop(10).AlignRight().Text($"Grand total: {total:0.00}$").FontSize(14).Bold();

                column.Item().PaddingTop(10).LineHorizontal(1).LineColor(Colors.Grey.Medium);

                column.Item().Background(Colors.Grey.Lighten4).Padding(10).Border(1).BorderColor(Colors.Grey.Lighten1).Column(comments =>
                {
                    comments.Spacing(5);
                    comments.Item().Text("Comments").FontSize(14);
                    comments.Item().Height(14).ScaleToFit().Text("Thank you for your order, it will be shipped within two business days.");
                });
            });
        });
    }

    private void ComposeTable(IContainer container)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(25);
                columns.RelativeColumn(3);
                columns.RelativeColumn();
                columns.RelativeColumn();
                columns.RelativeColumn();
            });

            table.Header(header =>
            {
                header.Cell().Element(CellStyle).Text("#");
                header.Cell().Element(CellStyle).Text("Product");
                header.Cell().Element(CellStyle).AlignRight().Text("Unit price");
                header.Cell().Element(CellStyle).AlignRight().Text("Quantity");
                header.Cell().Element(CellStyle).AlignRight().Text("Total");

                static IContainer CellStyle(IContainer container) =>
                    container.DefaultTextStyle(x => x.Bold()).PaddingVertical(5).BorderBottom(1).BorderColor(Colors.Black);
            });

            foreach (PortedOrderLine item in model.Lines)
            {
                int index = model.Lines.ToList().IndexOf(item) + 1;
                table.Cell().Element(CellStyle).Text($"{index}");
                table.Cell().Element(CellStyle).Text(item.Name);
                table.Cell().Element(CellStyle).AlignRight().Text($"{item.Price:0.00}$");
                table.Cell().Element(CellStyle).AlignRight().Text($"{item.Quantity}");
                table.Cell().Element(CellStyle).AlignRight().Text($"{item.Price * item.Quantity:0.00}$");

                static IContainer CellStyle(IContainer container) =>
                    container.BorderBottom(1).BorderColor(Colors.Grey.Lighten2).PaddingVertical(5);
            }
        });
    }
}

/// <summary>Proves that the ported code compiles and renders what it describes.</summary>
public sealed class HelpersPortingTests
{
    private const int Lines = 60;

    private static PortedOrder Order() => new(
        42,
        new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Unspecified),
        "Jean Dupont",
        [.. Enumerable.Range(1, Lines).Select(i => new PortedOrderLine($"Product {i:000}", i + 0.5m, (i % 3) + 1))]);

    [Fact]
    public void Ported_invoice_class_can_be_generated_as_PDFA_2B()
    {
        byte[] pdf = new PortedInvoiceDocument(Order(), Assets.Read("Images/logo-rgba.png"), PDFA_Conformance.PDFA_2B).GeneratePdf();
        Assets.Save("helpers-ported-invoice-pdfa.pdf", pdf);

        Assert.Empty(PdfValidation.CheckPdfA(pdf, "2b"));
    }

    [Fact]
    public void Ported_invoice_class_renders_with_repeated_header_and_page_numbers()
    {
        MoretusPDF.Settings.License = LicenseType.Community;
        byte[] logo = Assets.Read("Images/logo-rgba.png");

        byte[] pdf = new PortedInvoiceDocument(Order(), logo).GeneratePdf();
        Assets.Save("helpers-ported-invoice.pdf", pdf);

        IReadOnlyList<string> pages = Pdf.PageTexts(pdf);
        Assert.True(pages.Count >= 2, $"expected the table to span pages, got {pages.Count}");
        for (int i = 0; i < pages.Count; i++)
        {
            Assert.Contains("Invoice #42", pages[i], StringComparison.Ordinal);       // page header on every page
            Assert.Contains("Unit price", pages[i], StringComparison.Ordinal);        // table header repeated
            Assert.Contains($"Page {i + 1} / {pages.Count}", pages[i], StringComparison.Ordinal);
            Assert.Contains("COPY", pages[i], StringComparison.Ordinal);              // background layer
        }

        string all = string.Concat(pages);
        for (int i = 1; i <= Lines; i++)
        {
            Assert.Contains($"Product {i:000}", all, StringComparison.Ordinal);
        }

        decimal total = Order().Lines.Sum(x => x.Price * x.Quantity);
        Assert.Contains($"Grand total: {total:0.00}$", all, StringComparison.Ordinal);
        Assert.Contains("Thank you for your order", all, StringComparison.Ordinal);

        using PdfDocument document = PdfDocument.Open(pdf);
        Assert.Equal("Invoice #42", document.Information.Title);
        Assert.Equal("Ported app", document.Information.Author);
        Assert.Equal("D:20260102030405+00'00'", document.Information.CreationDate);

        Page first = document.GetPage(1);
        Assert.Equal(PageSizes.A4.Width, first.Width, 0.001);
        IPdfImage logoImage = Assert.Single(first.GetImages());
        Assert.InRange(logoImage.BoundingBox.Height, 1, 60.01);               // MaxHeight(60) + FitArea
        Assert.True(logoImage.BoundingBox.Left >= first.Width - 50 - 100 - 0.01); // ConstantItem(100) at the right margin

        IReadOnlyList<Letter> letters = first.Letters;
        Letter title = letters.First(l => l.Value == "I");
        Assert.Contains("Roboto-Bold", title.FontName, StringComparison.Ordinal);
        Assert.Equal(20, title.PointSize, 0.01);
        (double r, double g, double b) = title.Color.ToRGBValues();
        Assert.Equal((0x21, 0x96, 0xF3), ((int)Math.Round(r * 255), (int)Math.Round(g * 255), (int)Math.Round(b * 255)));
        Assert.Contains(letters, l => l.Value == "C" && l.FontName?.Contains("Roboto-Italic", StringComparison.Ordinal) == true);
        Assert.Contains(letters, l => l.Value == "U" && l.FontName?.Contains("Roboto-Bold", StringComparison.Ordinal) == true); // header DefaultTextStyle(x => x.Bold())

        // Grand total (on the last page) is right-aligned against the right margin.
        Letter lastDollar = document.GetPage(pages.Count).Letters.Last(l => l.Value == "$" && l.PointSize > 13);
        Assert.Equal(first.Width - 50, lastDollar.BoundingBox.Right, 1.5);

        // Deterministic: the same model gives the same bytes.
        Assert.Equal(pdf, new PortedInvoiceDocument(Order(), logo).GeneratePdf());
    }

    [Fact]
    public void Ported_inline_document_with_document_create_renders()
    {
        byte[] pdf = Document
            .Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A5);
                    page.Margin(2, Unit.Centimetre);
                    page.PageColor(Colors.Grey.Lighten5);
                    page.DefaultTextStyle(x => x.FontSize(12).FontFamily("Roboto"));

                    page.Header()
                        .Text("Hello PDF!")
                        .Bold().FontSize(24).FontColor(Colors.Blue.Darken2);

                    page.Content()
                        .PaddingVertical(1, Unit.Centimetre)
                        .Column(x =>
                        {
                            x.Spacing(20);
                            x.Item().Text("Ported from QuestPDF.");
                            x.Item().Height(40).Background(Colors.Teal.Lighten4).AlignCenter().AlignMiddle().Text("Centred").Italic();
                        });

                    page.Footer()
                        .AlignCenter()
                        .Text(x =>
                        {
                            x.Span("Page ");
                            x.CurrentPageNumber();
                        });
                });
            })
            .GeneratePdf();
        Assets.Save("helpers-ported-inline.pdf", pdf);

        string text = Assert.Single(Pdf.PageTexts(pdf));
        Assert.Contains("Hello PDF!", text, StringComparison.Ordinal);
        Assert.Contains("Ported from QuestPDF.", text, StringComparison.Ordinal);
        Assert.Contains("Centred", text, StringComparison.Ordinal);
        Assert.Contains("Page 1", text, StringComparison.Ordinal);
        using PdfDocument document = PdfDocument.Open(pdf);
        Assert.Equal(PageSizes.A5.Height, document.GetPage(1).Height, 0.001);
    }

    [Fact]
    public void Ported_composition_with_decoration_grid_inlined_and_multicolumn_renders()
    {
        byte[] pdf = Document
            .Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A5);
                    page.Margin(1, Unit.Centimetre);
                    page.DefaultTextStyle(x => x.FontSize(10));

                    page.Content().Column(column =>
                    {
                        column.Spacing(10);

                        column.Item().Decoration(decoration =>
                        {
                            decoration.Before().Component<PortedSectionTitle>();
                            decoration.Content().Grid(grid =>
                            {
                                grid.Columns(12);
                                grid.Spacing(5);
                                grid.AlignCenter();

                                foreach (int span in new[] { 6, 6, 4, 4, 4, 3 })
                                {
                                    grid.Item(span).Background(Colors.Grey.Lighten3).Padding(5).Text($"Product {span}");
                                }
                            });
                        });

                        column.Item().Inlined(inlined =>
                        {
                            inlined.Spacing(5);
                            inlined.AlignJustify();
                            inlined.BaselineMiddle();

                            foreach (string tag in new[] { "pdf", "layout", "fluent", "deterministic", "managed" })
                            {
                                inlined.Item().Border(1).Padding(3).Text(tag);
                            }
                        });

                        column.Item().MultiColumn(multiColumn =>
                        {
                            multiColumn.Columns(2);
                            multiColumn.Spacing(15);
                            multiColumn.BalanceHeight();
                            multiColumn.Spacer().AlignCenter().LineVertical(1).LineColor(Colors.Grey.Medium);
                            multiColumn.Content().Text(string.Join(" ", Enumerable.Repeat("Newsletter text flowing through two columns.", 20)));
                        });

                        column.Item().Component(new PortedSectionTitle());
                    });
                });
            })
            .GeneratePdf();
        Assets.Save("helpers-ported-composition.pdf", pdf);

        string text = Assert.Single(Pdf.PageTexts(pdf));
        Assert.Contains("Catalogue", text, StringComparison.Ordinal);
        Assert.Contains("Product 3", text, StringComparison.Ordinal);
        Assert.Contains("deterministic", text, StringComparison.Ordinal);
        Assert.Contains("Newsletter", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Ported_svg_logo_and_inline_svg_render_as_vectors()
    {
        SvgImage logo = SvgImage.FromFile(Assets.Path("svg/all-commands.svg"));
        byte[] pdf = Document
            .Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A5);
                    page.Margin(2, Unit.Centimetre);

                    page.Header()
                        .Height(60)
                        .Svg(logo)
                        .FitArea();

                    page.Content()
                        .Column(column =>
                        {
                            column.Item().Width(120).Svg("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\"><circle cx=\"12\" cy=\"12\" r=\"10\"/><path d=\"M9 12l2 2 4-4\"/></svg>");
                            column.Item().Text("Vector logo above.");
                        });
                });
            })
            .GeneratePdf();
        Assets.Save("helpers-ported-svg.pdf", pdf);

        Assert.Contains("Vector logo above.", Assert.Single(Pdf.PageTexts(pdf)), StringComparison.Ordinal);
        Assert.Equal(2, RawPdf.Streams(pdf).Count(s => s.Dictionary.Contains("/Subtype /Form", StringComparison.Ordinal)));
    }
}

/// <summary>A reusable QuestPDF component: a titled section whose title repeats on every page it spans.</summary>
internal sealed class PortedSectionTitle : IComponent
{
    public void Compose(IContainer container) =>
        container.PaddingBottom(5).BorderBottom(1).Text("Catalogue").Bold().FontSize(14);
}

/// <summary>A table of contents written the way the QuestPDF documentation shows it.</summary>
public sealed class PortedTableOfContentsTests
{
    [Fact]
    public void A_questpdf_shaped_table_of_contents_compiles_and_prints_page_numbers()
    {
        byte[] pdf = Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Margin(30);
            page.Content().Column(column =>
            {
                column.Item().Column(toc =>
                {
                    foreach (string section in new[] { "Intro", "Body" })
                    {
                        toc.Item().SectionLink(section).Row(row =>
                        {
                            row.RelativeItem().Text(section);
                            row.AutoItem().Text(text => text.BeginPageNumberOfSection(section));
                        });
                    }
                });
                column.Item().PageBreak();
                column.Item().Section("Intro").Text("Introduction");
                column.Item().PageBreak();
                column.Item().Section("Body").Text("The body");
            });
        })).GeneratePdf();

        Assert.Contains("Intro2", Pdf.PageTexts(pdf)[0].Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("Body3", Pdf.PageTexts(pdf)[0].Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }
}
