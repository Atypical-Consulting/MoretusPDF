using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

/// <summary>
/// The README examples, copied as written (fonts come from <see cref="FontFixture"/>, files from
/// the test assets), so the documented code compiles and does what the README says.
/// </summary>
public sealed class IntegrationReadmeTests
{
    private sealed record Passenger(string Number, string Name, decimal Fare);

    [Fact]
    public void The_main_example_renders_what_the_README_describes()
    {
        Image logo = Image.FromFile(Assets.Path("Images/logo-rgba.png"));
        Passenger[] passengers = [.. Enumerable.Range(1, 120).Select(i => new Passenger($"{i:D3}", $"Hélène Dupré-Çelik {i}", 100 + i))];
        FixedClock timeProvider = new(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero));

        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(1.5f, Unit.Centimetre);
            page.DefaultTextStyle(x => x.FontSize(9).FontFamily("Roboto", "DejaVu Sans"));

            page.Header().Row(row =>
            {
                row.RelativeItem().Text("Passenger manifest").FontSize(16).Bold();
                row.ConstantItem(64).Height(32).Image(logo).FitArea();
            });

            page.Content().Column(column =>
            {
                column.Item().PaddingBottom(8).Text(text =>
                {
                    text.Justify();
                    text.ParagraphFirstLineIndentation(12);
                    text.Span("Boarding closes 20 minutes before departure. Details on ");
                    text.Hyperlink("our website", "https://example.org/boarding").Underline().FontColor(Colors.Blue.Darken2);
                    text.Span(".");
                });

                column.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(30);
                        columns.RelativeColumn(3);
                        columns.RelativeColumn();
                    });

                    table.Header(header =>
                    {
                        header.Cell().Background(Colors.Blue.Darken2).Padding(3).Text("#").FontColor(Colors.White);
                        header.Cell().Background(Colors.Blue.Darken2).Padding(3).Text("Passenger").FontColor(Colors.White);
                        header.Cell().Background(Colors.Blue.Darken2).Padding(3).Text("Fare").FontColor(Colors.White);
                    });
                    table.Footer(footer => footer.Cell().ColumnSpan(3).AlignRight().Text("continued").Italic());

                    foreach (Passenger p in passengers)
                    {
                        table.Cell().BorderBottom(0.5f).Padding(3).Text(p.Number);
                        table.Cell().BorderBottom(0.5f).Padding(3).Text(p.Name);
                        table.Cell().BorderBottom(0.5f).Padding(3).AlignRight().Text($"{p.Fare:0.00} €");
                    }
                });
            });

            page.Foreground().AlignCenter().AlignMiddle()
                .Text("DRAFT").FontSize(80).FontColor("#20FF0000");

            page.Footer().AlignCenter().Text(text =>
            {
                text.Span("Page ");
                text.CurrentPageNumber();
                text.Span(" of ");
                text.TotalPages().Format(total => total?.ToString("N0", System.Globalization.CultureInfo.InvariantCulture));
            });
        }))
        .WithMetadata(new DocumentMetadata { Title = "Manifest", TimeProvider = timeProvider })
        .GeneratePdf();
        Assets.Save("integration-readme-example.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        int pages = document.NumberOfPages;
        Assert.True(pages >= 3);
        Assert.Equal("Manifest", document.Information.Title);
        foreach (Page page in document.GetPages())
        {
            Assert.Contains("Passenger", page.Text, StringComparison.Ordinal);                           // repeated header
            Assert.Contains($"Page {page.Number} of {pages}", page.Text, StringComparison.Ordinal);
            Assert.Contains("DRAFT", page.Text, StringComparison.Ordinal);
            Assert.Single(page.GetImages());
        }

        Assert.Contains("continued", document.GetPage(1).Text, StringComparison.Ordinal);               // repeated footer
        Assert.Equal("https://example.org/boarding", Assert.Single(document.GetPage(1).GetHyperlinks()).Uri);
        string all = string.Concat(document.GetPages().Select(p => p.Text));
        Assert.All(passengers, p => Assert.Contains(p.Name.Replace(" ", string.Empty, StringComparison.Ordinal), all.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal));

        // The watermark is translucent: an ExtGState with 0x20 / 255 fill opacity.
        Assert.Contains("/ca 0.1255", System.Text.Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);

    }

    [Fact]
    public void The_pagination_and_merge_snippets_behave_as_documented()
    {
        string longText = "Summary " + string.Join(' ', Enumerable.Range(0, 150).Select(i => $"w{i}"));
        byte[] generated = Placed.Page(content => content.Column(column =>
        {
            column.Item().Height(300).Text("Filler");
            column.Item().ShowEntire().Height(80).Text("Signature");
            column.Item().Height(230).Text("Filler2");
            column.Item().EnsureSpace(120).Text(longText);
            column.Item().PageBreak();
            column.Item().Row(row =>
            {
                row.AutoItem().Text("Label:");
                row.RelativeItem().Text("value");
            });
            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                });
                table.Cell().RowSpan(2).Text("Spans two rows");
                table.Cell().Text("r1");
                table.Cell().Text("r2");
            });
        }));
        Assets.Save("integration-readme-pagination.pdf", generated);

        List<PlacedWord> words = Placed.Words(generated);
        Assert.Equal(1, words.Single("Filler").Page);
        Assert.Equal(2, words.Single("Signature").Page);     // 80 pt do not fit in the 60 pt left: not split, moved
        Assert.Equal(2, words.Single("Filler2").Page);
        Assert.Equal(3, words.Single("Summary").Page);       // would be split with 50 pt < 120 pt left: moved
        int last = words.Single("w149").Page;
        Assert.Equal(last + 1, words.Single("Label:").Page); // after the page break
        Assert.True(words.Single("value").Left - words.Single("Label:").Right < 1);

        byte[] separator = Placed.Page(content => content.Text("Annex"));
        byte[] chart = Assets.Read("Corpus/fw9.pdf");
        MergeResult result = PdfMerger.Merge(generated,
        [
            new MergeGroup(separator, [chart, [1, 2, 3]], Name: "Charts"),
        ]);
        Assets.Save("integration-readme-merge.pdf", result.Pdf);

        SkippedDocument skipped = Assert.Single(result.Skipped);
        Assert.Equal(("Charts", 1), (skipped.GroupName, skipped.Position));
        Assert.False(PdfMerger.IsReadable([1, 2, 3], out string? reason));
        Assert.NotNull(reason);

        using PdfDocument merged = PdfDocument.Open(result.Pdf);
        using PdfDocument w9 = PdfDocument.Open(chart);
        Assert.Equal(Placed.PageCount(generated) + 1 + w9.NumberOfPages, merged.NumberOfPages);
        Assert.True(merged.TryGetBookmarks(out UglyToad.PdfPig.Outline.Bookmarks? bookmarks));
        Assert.Contains(bookmarks.GetNodes(), node => node.Title == "Charts");
    }

    [Fact]
    public void The_form_field_snippets_behave_as_documented()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().TextField("applicant.name").Value("Jane Doe").MaxLength(60).Required();
            column.Item().TextField("applicant.address").Multiline().FontSize(10);
            column.Item().Row(row =>
            {
                row.ConstantItem(12).CheckBox("consent").Checked();
                row.ConstantItem(12).RadioButton("plan", "basic").Selected();
                row.ConstantItem(12).RadioButton("plan", "premium");
            });
            column.Item().ComboBox("country", ["Belgium", "France", "Netherlands"]).Value("Belgium");
            column.Item().Height(48).ListBox("language", ["EN", "FR", "NL"]).Value("FR").ReadOnly();
        }));
        Assets.Save("integration-readme-form.pdf", pdf);

        IReadOnlyList<FormField> fields = PdfForm.GetFields(pdf);
        Assert.Equal(["applicant.name", "applicant.address", "consent", "plan", "country", "language"], fields.Select(field => field.Name));
        Assert.True(fields.Single(field => field.Name == "language").IsReadOnly);

        byte[] filled = PdfForm.Fill(pdf, new Dictionary<string, string>
        {
            ["applicant.name"] = "Zoë Ñúñez",
            ["consent"] = "Off",
            ["plan"] = "premium",
        }, new FormFillOptions { FontFamily = "Roboto" });
        Assets.Save("integration-readme-form-filled.pdf", filled);

        Assert.True(filled.AsSpan().StartsWith(pdf));
        Dictionary<string, string?> values = PdfForm.GetFields(filled).ToDictionary(field => field.Name, field => field.Value);
        Assert.Equal("Zoë Ñúñez", values["applicant.name"]);
        Assert.Equal("Off", values["consent"]);
        Assert.Equal("premium", values["plan"]);
    }

    [Fact]
    public void The_signature_snippet_behaves_as_documented()
    {
        // The README's document, through the test page helper; the README's TimeProvider.System is a fixed clock here.
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Text("Approved by the board.");
            column.Item().Width(200).Height(60).SignatureField("Approval");
        }));

        using System.Security.Cryptography.X509Certificates.X509Certificate2 certificate = TestCertificates.Rsa(2048);
        byte[] signed = PdfSigner.Sign(pdf, new SignatureOptions
        {
            Certificate = certificate,
            TimeProvider = new FixedClock(Typography.Now),
            FieldName = "Approval",
            Reason = "Approved",
            Location = "Brussels",
        });
        Assets.Save("integration-readme-signed.pdf", signed);
        PdfValidation.PdfSig(System.IO.Path.Combine(Assets.OutputDirectory, "integration-readme-signed.pdf"), 1);

        Assert.True(signed.AsSpan().StartsWith(pdf));
        FormField field = Assert.Single(PdfForm.GetFields(signed));
        Assert.Equal(FormFieldType.Signature, field.Type);
        Assert.Equal("Approval", field.Name);
    }
}
