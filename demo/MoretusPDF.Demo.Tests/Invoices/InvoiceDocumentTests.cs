using System.Diagnostics;
using System.Globalization;
using System.Text;
using MoretusPDF.Demo.Documents.Generation;
using MoretusPDF.Demo.Documents.Invoices;
using MoretusPDF.Fluent;
using UglyToad.PdfPig;

namespace MoretusPDF.Demo.Tests.Invoices;

public sealed class InvoiceDocumentTests
{
    private static byte[] Generate(Invoice invoice) => new InvoiceDocument(invoice).GeneratePdf();

    private static Invoice WithLines(int count)
    {
        Invoice invoice = InvoiceSamples.Create();
        invoice.Lines =
        [
            .. Enumerable.Range(1, count).Select(i => new InvoiceLine
            {
                Description = $"Line item number {i.ToString(CultureInfo.InvariantCulture)}, design and layout work",
                Quantity = i % 4 + 1,
                UnitPrice = 10m + i,
                VatRate = VatRates.Presets[i % VatRates.Presets.Count],
            }),
        ];
        return invoice;
    }

    [Fact]
    public void The_sample_invoice_is_a_valid_one_page_pdf_with_its_metadata()
    {
        byte[] pdf = Generate(InvoiceSamples.Create());

        PdfValidation.Validate(pdf, "invoice-sample");
        using PdfDocument document = PdfText.Open(pdf);
        Assert.Equal(1, document.NumberOfPages);
        Assert.Equal("Invoice 2026-0142", document.Information.Title);
        Assert.Equal("Studio Vrijdagmarkt SRL", document.Information.Author);
        Assert.Equal("MoretusPDF Studio", document.Information.Creator);
        Assert.StartsWith("D:20261218", document.Information.CreationDate, StringComparison.Ordinal);

        string text = document.GetPage(1).Text;
        Assert.Contains("INVOICE", text, StringComparison.Ordinal);
        Assert.Contains("Brasserie De Zeven Torens BV", text, StringComparison.Ordinal);
        Assert.Contains("BE68 5390 0754 7034", text, StringComparison.Ordinal);
        Assert.Contains("+++123/4567/89002+++", text, StringComparison.Ordinal);
        Assert.Contains("Page 1 / 1", text, StringComparison.Ordinal);
        // Net 2,608.80 at 21 % + 504 at 12 % + 69 at 6 % + 18.60 at 0 % = 3,200.40; VAT 547.85 + 60.48 + 4.14 = 612.47.
        Assert.Contains("3,200.40", text, StringComparison.Ordinal);
        Assert.Contains("3,812.87", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_invoice_gives_the_same_bytes()
    {
        Assert.Equal(Generate(InvoiceSamples.Create()), Generate(InvoiceSamples.Create()));
        Assert.Equal(Generate(WithLines(40)), Generate(WithLines(40)));
    }

    [Fact]
    public void An_invoice_without_lines_shows_a_placeholder_row_and_zero_totals()
    {
        Invoice invoice = InvoiceSamples.Create();
        invoice.Lines.Clear();

        byte[] pdf = Generate(invoice);

        PdfValidation.Validate(pdf, "invoice-no-lines");
        string text = PdfText.All(pdf);
        Assert.Contains("No line items", text, StringComparison.Ordinal);
        Assert.Contains("0.00", text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_invoice_still_renders()
    {
        byte[] pdf = Generate(new Invoice());

        PdfValidation.Validate(pdf, "invoice-empty");
        string text = PdfText.All(pdf);
        Assert.DoesNotContain("VAT number", text, StringComparison.Ordinal);
        Assert.DoesNotContain("IBAN", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Notes", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Due date", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Blank_fields_leave_no_dangling_label()
    {
        Invoice invoice = InvoiceSamples.Create();
        invoice.Issuer.VatNumber = "  ";
        invoice.Issuer.Iban = string.Empty;
        invoice.Issuer.Bic = string.Empty;
        invoice.PaymentReference = string.Empty;
        invoice.Notes = "\n";
        invoice.Client.VatNumber = string.Empty;

        string text = PdfText.All(Generate(invoice));

        Assert.DoesNotContain("VAT number:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("IBAN:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("BIC:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Reference:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Notes", text, StringComparison.Ordinal);
        Assert.Contains("Payment details", text, StringComparison.Ordinal); // the due date is still there
    }

    [Fact]
    public void Three_hundred_lines_span_pages_and_repeat_the_table_header()
    {
        Invoice invoice = WithLines(300);
        _ = Generate(WithLines(5)); // warm up the JIT so the timing below is the generation itself

        long start = Stopwatch.GetTimestamp();
        byte[] pdf = Generate(invoice);
        TimeSpan elapsed = Stopwatch.GetElapsedTime(start);

        PdfValidation.Validate(pdf, "invoice-300-lines");
        IReadOnlyList<string> pages = PdfText.Pages(pdf);
        Assert.True(pages.Count >= 3, $"expected at least 3 pages, got {pages.Count}");
        Assert.Contains("Line item number", pages[1], StringComparison.Ordinal);
        for (int i = 1; i < pages.Count; i++)
        {
            Assert.Contains($"Page {i + 1} / {pages.Count}", pages[i], StringComparison.Ordinal);
            Assert.Contains("INVOICE 2026-0142", pages[i], StringComparison.Ordinal); // the running header
            if (pages[i].Contains("Line item number", StringComparison.Ordinal))
            {
                // The table continues on this page, so its header is repeated.
                Assert.Contains("DescriptionQtyUnit priceVATAmount", pages[i], StringComparison.Ordinal);
            }
        }

        Assert.DoesNotContain("BILL TO", pages[1], StringComparison.Ordinal);
        string all = PdfText.All(pdf);
        Assert.Contains("Line item number 300,", all, StringComparison.Ordinal);
        Assert.True(all.IndexOf("Line item number 300,", StringComparison.Ordinal) < all.IndexOf("Total incl. VAT", StringComparison.Ordinal));
        Report($"300-line invoice: {elapsed.TotalMilliseconds:F0} ms, {pages.Count} pages, {pdf.Length} bytes");
    }

    [Fact]
    public void A_very_long_description_wraps()
    {
        Invoice invoice = InvoiceSamples.Create();
        string words = string.Join(' ', Enumerable.Repeat("Bespoke illustration work for the seasonal menu and its translations", 40));
        invoice.Lines[0].Description = words + " END";
        invoice.Lines[1].Description = new string('W', 400); // one unbreakable word

        byte[] pdf = Generate(invoice);

        PdfValidation.Validate(pdf, "invoice-long-description");
        Assert.Contains("END", PdfText.All(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void Lines_without_description_still_render()
    {
        Invoice invoice = InvoiceSamples.Create();
        invoice.Lines.Add(new InvoiceLine { Quantity = 3, UnitPrice = 1.11m, VatRate = 21 });

        byte[] pdf = Generate(invoice);

        PdfValidation.Validate(pdf, "invoice-blank-description");
        Assert.Contains("3.33", PdfText.All(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void An_svg_logo_is_drawn_as_vectors()
    {
        byte[] pdf = Generate(InvoiceSamples.Create());

        Assert.Equal([0], PdfText.ImageCounts(pdf));
        Assert.Contains("/Type /XObject /Subtype /Form", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void An_svg_logo_is_recognised_by_its_markup_without_a_content_type()
    {
        Invoice invoice = InvoiceSamples.Create();
        invoice.Logo!.ContentType = string.Empty;

        PdfValidation.Validate(Generate(invoice), "invoice-svg-sniffed");
    }

    [Fact]
    public void A_png_logo_is_embedded_as_an_image()
    {
        Invoice invoice = InvoiceSamples.Create();
        invoice.Logo = new InvoiceLogo
        {
            FileName = "logo-rgba.png",
            ContentType = "image/png",
            Data = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "logo-rgba.png")),
        };

        byte[] pdf = Generate(invoice);

        PdfValidation.Validate(pdf, "invoice-png-logo");
        Assert.Equal([1], PdfText.ImageCounts(pdf));
    }

    [Fact]
    public void Archival_produces_pdfa_2b()
    {
        Invoice invoice = InvoiceSamples.Create();
        invoice.Archival = true;

        byte[] pdf = Generate(invoice);

        PdfValidation.Validate(pdf, "invoice-pdfa");
        Assert.True(PdfText.ContainsBytes(pdf, "pdfaid:part"));
        Assert.True(PdfText.ContainsBytes(pdf, "/OutputIntents"));
        Assert.False(PdfText.ContainsBytes(Generate(InvoiceSamples.Create()), "pdfaid:part"));
    }

    [Theory]
    [InlineData(InvoiceLanguage.English, "INVOICE", "BILL TO", "1,200.00", "18 December 2026")]
    [InlineData(InvoiceLanguage.French, "FACTURE", "FACTURÉ À", "1\u202F200,00", "18 décembre 2026")]
    [InlineData(InvoiceLanguage.Dutch, "FACTUUR", "FACTUUR AAN", "1.200,00", "18 december 2026")]
    public void Each_language_prints_its_labels_numbers_and_dates(InvoiceLanguage language, string title, string billTo, string amount, string date)
    {
        Invoice invoice = InvoiceSamples.Create();
        invoice.Language = language;

        byte[] pdf = Generate(invoice);

        PdfValidation.Validate(pdf, $"invoice-{language.ToString().ToLowerInvariant()}");
        string text = PdfText.All(pdf);
        Assert.Contains(title, text, StringComparison.Ordinal);
        Assert.Contains(billTo, text, StringComparison.Ordinal);
        Assert.Contains(amount, text, StringComparison.Ordinal);
        Assert.Contains(date, text, StringComparison.Ordinal);
        Assert.Contains(string.Format(CultureInfo.InvariantCulture, InvoiceText.For(language).PageOf, 1, 1), text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_invalid_svg_logo_is_reported_with_a_friendly_exception()
    {
        Invoice invoice = InvoiceSamples.Create();
        invoice.Logo = new InvoiceLogo { FileName = "broken.svg", ContentType = "image/svg+xml", Data = "<svg><path d="u8.ToArray() };

        Assert.False(invoice.Logo.TryValidate(out string? error));
        Assert.Contains("broken.svg", error, StringComparison.Ordinal);
        InvoiceLogoException exception = Assert.Throws<InvoiceLogoException>(() => new InvoiceDocument(invoice));
        Assert.Equal(error, exception.Message);
    }

    [Fact]
    public void An_unsupported_svg_feature_is_named()
    {
        InvoiceLogo logo = new()
        {
            FileName = "html.svg",
            Data = """<svg xmlns="http://www.w3.org/2000/svg" width="10" height="10"><foreignObject width="10" height="10"/></svg>"""u8.ToArray(),
        };

        Assert.False(logo.TryValidate(out string? error));
        Assert.Contains("SVG feature", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("image/gif", new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 })]
    [InlineData("image/png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0 })]
    [InlineData("image/png", new byte[0])]
    public void Unreadable_raster_logos_fail_validation(string contentType, byte[] data)
    {
        InvoiceLogo logo = new() { FileName = "logo", ContentType = contentType, Data = data };

        Assert.False(logo.TryValidate(out string? error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Valid_logos_pass_validation()
    {
        Assert.True(InvoiceSamples.Create().Logo!.TryValidate(out string? error));
        Assert.Null(error);
    }

    [Fact]
    public void The_generator_reports_the_invoice_page_count()
    {
        GenerationResult result = PdfGenerator.Generate(new InvoiceDocument(WithLines(120)));

        Assert.True(result.PageCount >= 2);
    }

    private static void Report(string line)
    {
        TestContext.Current.TestOutputHelper?.WriteLine(line);
        Directory.CreateDirectory(PdfValidation.OutputDirectory);
        File.AppendAllText(Path.Combine(PdfValidation.OutputDirectory, "timings.txt"), line + Environment.NewLine);
    }

    [Fact]
    public void An_invoice_at_the_limits_renders()
    {
        Invoice invoice = InvoiceSamples.Create();
        invoice.Lines =
        [
            new InvoiceLine { Description = "Largest", Quantity = InvoiceLimits.MaxQuantity, UnitPrice = InvoiceLimits.MaxUnitPrice, VatRate = InvoiceLimits.MaxVatRate },
            new InvoiceLine { Description = "Credit", Quantity = -InvoiceLimits.MaxQuantity, UnitPrice = InvoiceLimits.MaxUnitPrice, VatRate = InvoiceLimits.MinVatRate },
        ];

        byte[] pdf = Generate(invoice);

        PdfValidation.Validate(pdf, "invoice-limits");
    }
}
