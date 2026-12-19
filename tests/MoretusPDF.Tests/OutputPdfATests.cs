using System.Security.Cryptography;
using System.Text;
using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;

namespace MoretusPDF.Tests;

public sealed class OutputPdfATests
{
    private static readonly DateTimeOffset Created = new(2026, 3, 4, 5, 6, 7, TimeSpan.FromHours(1));

    private static DocumentMetadata Metadata() => new()
    {
        Title = "Facture été & <co>",
        Author = "Atypical Consulting",
        Subject = "Archive",
        Keywords = "pdfa, test",
        Creator = "Tests",
        CreationDate = Created,
        ModifiedDate = Created.AddDays(1),
    };

    private static Document Build(Action<PageDescriptor> content, PDFA_Conformance conformance, DocumentMetadata? metadata = null) =>
        Document.Create(container => container.Page(content))
            .WithMetadata(metadata ?? Metadata())
            .WithSettings(new DocumentSettings { PDFA_Conformance = conformance });

    private static Document Simple(PDFA_Conformance conformance) =>
        Build(page => page.Content().Text("Archival text").FontFamily("Roboto"), conformance);

    /// <summary>A realistic document: both font flavours, a table, a PNG with alpha, an RGB JPEG, a translucent background, a link.</summary>
    private static Document Full(PDFA_Conformance conformance) => Build(
        page =>
        {
            page.Size(400, 600);
            page.Margin(20);
            page.Content().Column(column =>
            {
                column.Item().Text("TrueType Roboto").FontFamily("Roboto");
                column.Item().Text("CFF Source Sans").FontFamily("Source Sans 3");
                column.Item().Background("#80FF0000").Text(text => text.Hyperlink("example", "https://example.org").FontFamily("Roboto"));
                column.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn();
                        columns.RelativeColumn();
                    });
                    table.Cell().Text("A").FontFamily("Roboto");
                    table.Cell().Text("B").FontFamily("Roboto");
                });
                column.Item().Width(60).Image(Assets.Read("Images/logo-rgba.png"));
                column.Item().Width(60).Image(Assets.Read("Images/jpeg-rgb-baseline.jpg"));
            });
        },
        conformance);

    private static string Xmp(byte[] pdf)
    {
        string text = Encoding.UTF8.GetString(pdf);
        int start = text.IndexOf("<?xpacket begin", StringComparison.Ordinal);
        int end = text.IndexOf("<?xpacket end", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "no uncompressed XMP packet in the file");
        return text[start..end];
    }

    [Fact]
    public void Output_without_PDFA_is_not_PDFA_and_is_unchanged()
    {
        byte[] pdf = Simple(PDFA_Conformance.None).GeneratePdf();

        Assert.Equal(GoldenSha256, Convert.ToHexString(SHA256.HashData(pdf)));
        Assert.DoesNotContain("/OutputIntents", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
        Assert.NotEmpty(PdfValidation.CheckPdfA(pdf, "2b"));
    }

    [Fact]
    public void Settings_default_to_no_conformance_and_round_trip()
    {
        Assert.Equal(PDFA_Conformance.None, DocumentSettings.Default.PDFA_Conformance);
        DocumentSettings settings = new() { PDFA_Conformance = PDFA_Conformance.PDFA_2B };
        Document document = Document.Create(container => container.Page(page => page.Content().Text("x").FontFamily("Roboto")));
        Assert.Same(settings, document.WithSettings(settings).GetSettings());
        Assert.Equal(PDFA_Conformance.PDFA_2B, document.GetSettings().PDFA_Conformance);
    }

    [Fact]
    public void PDFA_2B_writes_xmp_and_an_srgb_output_intent_deterministically()
    {
        byte[] pdf = Simple(PDFA_Conformance.PDFA_2B).GeneratePdf();
        Assets.Save("pdfa-simple.pdf", pdf);
        string file = Encoding.Latin1.GetString(pdf);

        Assert.Contains("/Type /Metadata /Subtype /XML", file, StringComparison.Ordinal);
        Assert.DoesNotContain("/Type /Metadata /Subtype /XML /Filter", file, StringComparison.Ordinal);
        Assert.Contains("/OutputIntents [<< /Type /OutputIntent /S /GTS_PDFA1", file, StringComparison.Ordinal);
        Assert.Equal(pdf, Simple(PDFA_Conformance.PDFA_2B).GeneratePdf());

        string xmp = Xmp(pdf);
        Assert.Contains("<pdfaid:part>2</pdfaid:part>", xmp, StringComparison.Ordinal);
        Assert.Contains("<pdfaid:conformance>B</pdfaid:conformance>", xmp, StringComparison.Ordinal);
        Assert.Contains("Facture été &amp; &lt;co&gt;", xmp, StringComparison.Ordinal);
        Assert.Contains("<xmp:CreateDate>2026-03-04T05:06:07+01:00</xmp:CreateDate>", xmp, StringComparison.Ordinal);
        Assert.Contains("<xmp:ModifyDate>2026-03-05T05:06:07+01:00</xmp:ModifyDate>", xmp, StringComparison.Ordinal);
        Assert.Contains("<pdf:Producer>MoretusPDF</pdf:Producer>", xmp, StringComparison.Ordinal);

        using PdfDocument document = PdfDocument.Open(pdf);
        Assert.Equal("Facture été & <co>", document.Information.Title);
        Assert.Equal("Atypical Consulting", document.Information.Author);
        Assert.Empty(PdfValidation.CheckPdfA(pdf, "2b"));
    }

    [Fact]
    public void PDFA_2B_without_metadata_still_identifies_the_conformance()
    {
        byte[] pdf = Build(page => page.Content().Text("x").FontFamily("Roboto"), PDFA_Conformance.PDFA_2B, new DocumentMetadata { Producer = string.Empty }).GeneratePdf();
        Assets.Save("pdfa-no-metadata.pdf", pdf);
        string xmp = Xmp(pdf);

        Assert.Contains("<pdfaid:conformance>B</pdfaid:conformance>", xmp, StringComparison.Ordinal);
        Assert.DoesNotContain("CreateDate", xmp, StringComparison.Ordinal);
        Assert.DoesNotContain("dc:title", xmp, StringComparison.Ordinal);
        Assert.Empty(PdfValidation.CheckPdfA(pdf, "2b"));
    }

    [Fact]
    public void Full_document_is_PDFA_2B_with_transparency_groups_only_where_needed()
    {
        byte[] pdf = Full(PDFA_Conformance.PDFA_2B).GeneratePdf();
        Assets.Save("pdfa-full.pdf", pdf);
        Assert.Contains("/Group << /Type /Group /S /Transparency /CS /DeviceRGB >>", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);

        byte[] opaque = Simple(PDFA_Conformance.PDFA_2B).GeneratePdf();
        Assert.DoesNotContain("/Transparency", Encoding.Latin1.GetString(opaque), StringComparison.Ordinal);

        Assert.Empty(PdfValidation.CheckPdfA(pdf, "2b"));
    }

    [Fact]
    public void Full_document_without_PDFA_has_no_group_or_metadata()
    {
        string file = Encoding.Latin1.GetString(Full(PDFA_Conformance.None).GeneratePdf());

        Assert.DoesNotContain("/Transparency", file, StringComparison.Ordinal);
        Assert.DoesNotContain("/Metadata", file, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PDFA_Conformance.PDFA_2B)]
    [InlineData(PDFA_Conformance.PDFA_3B)]
    [InlineData(PDFA_Conformance.PDFA_3U)]
    public void A_missing_glyph_is_refused(PDFA_Conformance level)
    {
        Document document = Build(page => page.Content().Text("漢").FontFamily("Roboto"), level);
        DocumentDrawingException error = Assert.Throws<DocumentDrawingException>(() => document.GeneratePdf());
        Assert.Contains(".notdef", error.Message, StringComparison.Ordinal);

        Assert.NotEmpty(Build(page => page.Content().Text("漢").FontFamily("Roboto"), PDFA_Conformance.None).GeneratePdf());
    }

    [Fact]
    public void A_CMYK_JPEG_is_refused()
    {
        byte[] jpeg = Assets.Read("Images/jpeg-cmyk-adobe.jpg");
        Document Make(PDFA_Conformance level) => Build(page => page.Content().Width(50).Image(jpeg), level);

        Assert.Contains("CMYK", Assert.Throws<DocumentDrawingException>(() => Make(PDFA_Conformance.PDFA_2B).GeneratePdf()).Message, StringComparison.Ordinal);
        Assert.Contains("CMYK", Assert.Throws<DocumentDrawingException>(() => Make(PDFA_Conformance.PDFA_3B).GeneratePdf()).Message, StringComparison.Ordinal);
        Assert.NotEmpty(Make(PDFA_Conformance.None).GeneratePdf());
    }

    [Fact]
    public void An_imported_page_is_refused()
    {
        byte[] template = Simple(PDFA_Conformance.None).GeneratePdf();
        Document Make(PDFA_Conformance level) => Build(page => page.Background().PdfPage(template), level);

        Assert.Contains("PdfPage", Assert.Throws<DocumentDrawingException>(() => Make(PDFA_Conformance.PDFA_2B).GeneratePdf()).Message, StringComparison.Ordinal);
        Assert.Contains("PdfPage", Assert.Throws<DocumentDrawingException>(() => Make(PDFA_Conformance.PDFA_3B).GeneratePdf()).Message, StringComparison.Ordinal);
        Assert.NotEmpty(Make(PDFA_Conformance.None).GeneratePdf());
    }

    [Theory]
    [InlineData((PDFA_Conformance)99)]
    public void Other_levels_fail_clearly(PDFA_Conformance level)
    {
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => Simple(level).GeneratePdf());
        Assert.Contains("PDFA_2B", error.Message, StringComparison.Ordinal);
        Assert.Contains("PDFA_3B", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The Factur-X extension schema (Factur-X 1.07, PDF/A-3 XMP extension) and its fx: values, as a hybrid
    /// e-invoice declares them: written here so the library test does not depend on the demo.
    /// </summary>
    private const string FacturXExtension = """
        <rdf:Description rdf:about="" xmlns:pdfaExtension="http://www.aiim.org/pdfa/ns/extension/" xmlns:pdfaSchema="http://www.aiim.org/pdfa/ns/schema#" xmlns:pdfaProperty="http://www.aiim.org/pdfa/ns/property#">
          <pdfaExtension:schemas>
            <rdf:Bag>
              <rdf:li rdf:parseType="Resource">
                <pdfaSchema:schema>Factur-X PDFA Extension Schema</pdfaSchema:schema>
                <pdfaSchema:namespaceURI>urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#</pdfaSchema:namespaceURI>
                <pdfaSchema:prefix>fx</pdfaSchema:prefix>
                <pdfaSchema:property>
                  <rdf:Seq>
                    <rdf:li rdf:parseType="Resource">
                      <pdfaProperty:name>DocumentFileName</pdfaProperty:name>
                      <pdfaProperty:valueType>Text</pdfaProperty:valueType>
                      <pdfaProperty:category>external</pdfaProperty:category>
                      <pdfaProperty:description>The name of the embedded XML document</pdfaProperty:description>
                    </rdf:li>
                    <rdf:li rdf:parseType="Resource">
                      <pdfaProperty:name>DocumentType</pdfaProperty:name>
                      <pdfaProperty:valueType>Text</pdfaProperty:valueType>
                      <pdfaProperty:category>external</pdfaProperty:category>
                      <pdfaProperty:description>The type of the hybrid document in capital letters, e.g. INVOICE or ORDER</pdfaProperty:description>
                    </rdf:li>
                    <rdf:li rdf:parseType="Resource">
                      <pdfaProperty:name>Version</pdfaProperty:name>
                      <pdfaProperty:valueType>Text</pdfaProperty:valueType>
                      <pdfaProperty:category>external</pdfaProperty:category>
                      <pdfaProperty:description>The actual version of the standard applying to the embedded XML document</pdfaProperty:description>
                    </rdf:li>
                    <rdf:li rdf:parseType="Resource">
                      <pdfaProperty:name>ConformanceLevel</pdfaProperty:name>
                      <pdfaProperty:valueType>Text</pdfaProperty:valueType>
                      <pdfaProperty:category>external</pdfaProperty:category>
                      <pdfaProperty:description>The conformance level of the embedded XML document</pdfaProperty:description>
                    </rdf:li>
                  </rdf:Seq>
                </pdfaSchema:property>
              </rdf:li>
            </rdf:Bag>
          </pdfaExtension:schemas>
        </rdf:Description>
        <rdf:Description rdf:about="" xmlns:fx="urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#">
          <fx:DocumentType>INVOICE</fx:DocumentType>
          <fx:DocumentFileName>factur-x.xml</fx:DocumentFileName>
          <fx:Version>1.0</fx:Version>
          <fx:ConformanceLevel>BASIC</fx:ConformanceLevel>
        </rdf:Description>
        """;

    private static readonly byte[] InvoiceXml = Encoding.UTF8.GetBytes("""<?xml version="1.0" encoding="UTF-8"?><rsm:CrossIndustryInvoice xmlns:rsm="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100"/>""");

    /// <summary>A PDF/A-3 invoice: <c>factur-x.xml</c> embedded as the alternative representation, with the Factur-X XMP.</summary>
    private static Document FacturX(PDFA_Conformance conformance)
    {
        DocumentMetadata metadata = Metadata();
        metadata.XmpExtension = FacturXExtension;
        DocumentSettings settings = new() { PDFA_Conformance = conformance };
        settings.Attachments.Add(new DocumentOperation.DocumentAttachment
        {
            Key = "factur-x.xml",
            Content = InvoiceXml,
            MimeType = "text/xml",
            Description = "Factur-X invoice",
            Relationship = DocumentOperation.DocumentAttachmentRelationship.Alternative,
        });

        return Document.Create(container => container.Page(page => page.Content().Text("Invoice 2026-001").FontFamily("Roboto")))
            .WithMetadata(metadata)
            .WithSettings(settings);
    }

    [Fact]
    public void PDFA_3B_with_an_xml_attachment_and_the_factur_x_extension_is_valid()
    {
        byte[] pdf = FacturX(PDFA_Conformance.PDFA_3B).GeneratePdf();
        Assets.Save("pdfa3b-facturx.pdf", pdf);

        string path = System.IO.Path.Combine(Assets.OutputDirectory, "pdfa3b-facturx.pdf");
        Assert.Equal(["factur-x.xml"], PdfValidation.QpdfAttachmentKeys(path));
        Assert.Equal(InvoiceXml, PdfValidation.QpdfAttachment(path, "factur-x.xml"));
        using (PdfDocument document = PdfDocument.Open(pdf))
        {
            Assert.True(document.Advanced.TryGetEmbeddedFiles(out IReadOnlyList<UglyToad.PdfPig.Content.EmbeddedFile>? files));
            UglyToad.PdfPig.Content.EmbeddedFile file = Assert.Single(files!);
            Assert.Equal("factur-x.xml", file.Name);
            Assert.Equal(InvoiceXml, file.Bytes);
        }

        Assert.Contains("/AFRelationship /Alternative", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
        Assert.Empty(PdfValidation.CheckPdfA(pdf, "3b"));
    }

    [Fact]
    public void PDFA_3B_writes_part_3_and_the_extension_verbatim_deterministically()
    {
        byte[] pdf = FacturX(PDFA_Conformance.PDFA_3B).GeneratePdf();
        Assert.Equal(pdf, FacturX(PDFA_Conformance.PDFA_3B).GeneratePdf());

        string xmp = Xmp(pdf);
        Assert.Contains("<pdfaid:part>3</pdfaid:part><pdfaid:conformance>B</pdfaid:conformance>", xmp, StringComparison.Ordinal);
        Assert.Contains(FacturXExtension, xmp, StringComparison.Ordinal);
        Assert.Equal(1, xmp.Split("<fx:ConformanceLevel>BASIC</fx:ConformanceLevel>").Length - 1);
        Assert.EndsWith("</rdf:Description>\n</rdf:RDF>\n</x:xmpmeta>\n", xmp, StringComparison.Ordinal);
    }

    [Fact]
    public void PDFA_3B_without_attachments_or_extension_differs_from_2B_only_in_the_part()
    {
        string xmp2 = Xmp(Simple(PDFA_Conformance.PDFA_2B).GeneratePdf());
        string xmp3 = Xmp(Simple(PDFA_Conformance.PDFA_3B).GeneratePdf());
        Assert.Equal(xmp2.Replace("<pdfaid:part>2</pdfaid:part>", "<pdfaid:part>3</pdfaid:part>", StringComparison.Ordinal), xmp3);
    }

    [Fact]
    public void Full_document_is_PDFA_3B()
    {
        byte[] pdf = Full(PDFA_Conformance.PDFA_3B).GeneratePdf();
        Assets.Save("pdfa3b-full.pdf", pdf);
        Assert.Contains("<pdfaid:part>3</pdfaid:part>", Xmp(pdf), StringComparison.Ordinal);
        Assert.Empty(PdfValidation.CheckPdfA(pdf, "3b"));
    }

    [Fact]
    public void Verapdf_requirement_is_reported_when_missing_and_required()
    {
        // Documents the skip/require rule: absent + required = a failure string, never a silent pass.
        if (PdfValidation.VeraPdfPath is not null)
        {
            return;
        }

        Environment.SetEnvironmentVariable("MORETUS_REQUIRE_VERAPDF", "1");
        try
        {
            Assert.Contains("MORETUS_VERAPDF", Assert.Single(PdfValidation.CheckPdfA([], "2b")), StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("MORETUS_REQUIRE_VERAPDF", null);
        }
    }

    [Fact]
    public void Full_document_is_PDFA_3U()
    {
        byte[] pdf = Full(PDFA_Conformance.PDFA_3U).GeneratePdf();
        Assets.Save("pdfa3u-full.pdf", pdf);
        Assert.Contains("<pdfaid:part>3</pdfaid:part><pdfaid:conformance>U</pdfaid:conformance>", Xmp(pdf), StringComparison.Ordinal);
        Assert.Empty(PdfValidation.CheckPdfA(pdf, "3u"));
    }

    [Fact]
    public void PDFA_3U_with_an_xml_attachment_and_the_factur_x_extension_is_valid()
    {
        byte[] pdf = FacturX(PDFA_Conformance.PDFA_3U).GeneratePdf();
        Assets.Save("pdfa3u-facturx.pdf", pdf);
        Assert.Contains("<pdfaid:part>3</pdfaid:part><pdfaid:conformance>U</pdfaid:conformance>", Xmp(pdf), StringComparison.Ordinal);
        Assert.Empty(PdfValidation.CheckPdfA(pdf, "3u"));
    }

    [Fact]
    public void Conformance_values_keep_their_numbers()
    {
        Assert.Equal(0, (int)PDFA_Conformance.None);
        Assert.Equal(1, (int)PDFA_Conformance.PDFA_2B);
        Assert.Equal(2, (int)PDFA_Conformance.PDFA_3B);
        Assert.Equal(3, (int)PDFA_Conformance.PDFA_3U);
    }

    private const string GoldenSha256 = "DA7208361F809358C4C5ECF7F1F862741F4FBB55655577C7EC11A061D39C3183";

    /// <summary>Acceptance criterion 7 of #84: text, multi-line, check box, radio group, combo and list box, in a TrueType and a CFF face.</summary>
    [Fact]
    public void A_form_with_every_field_type_is_PDFA_2B()
    {
        byte[] pdf = Build(
            page =>
            {
                page.Size(400, 600);
                page.Margin(20);
                page.DefaultTextStyle(style => style.FontFamily("Roboto"));
                page.Content().Column(column =>
                {
                    column.Spacing(6);
                    column.Item().TextField("applicant.name").Value("Jane Doe").Required().Tooltip("Full name");
                    column.Item().TextField("applicant.address").Multiline().Value("Line one\nLine two");
                    column.Item().DefaultTextStyle(style => style.FontFamily("Source Sans 3")).TextField("cff").Value("CFF face");
                    column.Item().Width(14).Height(14).CheckBox("consent").Checked();
                    column.Item().Width(14).Height(14).CheckBox("newsletter");
                    column.Item().Row(row =>
                    {
                        row.ConstantItem(14).Height(14).RadioButton("plan", "basic");
                        row.ConstantItem(14).Height(14).RadioButton("plan", "premium").Selected();
                        row.ConstantItem(14).Height(14).RadioButton("plan", "gold");
                    });
                    column.Item().ComboBox("country", ["Belgium", "France", "Netherlands"]).Value("France");
                    column.Item().ComboBox("city", ["Antwerp"]).Editable().Value("Ghent");
                    column.Item().ListBox("language", ["EN", "FR", "NL", "DE", "ES"]).Value("NL").ReadOnly();
                });
            },
            PDFA_Conformance.PDFA_2B).GeneratePdf();
        Assets.Save("pdfa-form.pdf", pdf);

        string text = Encoding.Latin1.GetString(pdf);
        Assert.Contains("/AcroForm", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/NeedAppearances", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ZapfDingbats", text, StringComparison.Ordinal);
        Assert.Empty(PdfValidation.CheckPdfA(pdf, "2b"));
    }

    [Fact]
    public void A_PDFA_3B_form_with_an_attachment_keeps_the_form_and_the_file()
    {
        DocumentSettings settings = new()
        {
            PDFA_Conformance = PDFA_Conformance.PDFA_3B,
            Attachments = { new() { Key = "data.xml", Content = Encoding.UTF8.GetBytes("<data/>"), MimeType = "text/xml" } },
        };
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(300, 200);
            page.Margin(20);
            page.DefaultTextStyle(style => style.FontFamily("Roboto"));
            page.Content().Column(column =>
            {
                column.Item().Section("top").TextField("name").Value("Jane Doe");
                column.Item().Hyperlink("https://example.com").Text("Link");
            });
        }))
        .WithMetadata(new DocumentMetadata { TimeProvider = new FixedClock(Typography.Now) })
        .WithSettings(settings)
        .GeneratePdf();
        Assets.Save("pdfa-3b-form-attachment.pdf", pdf);

        string text = Encoding.Latin1.GetString(pdf);
        Assert.Matches(@"/Type /Catalog [^\n]*/Names [^\n]*/AcroForm [^\n]*/AF ", text);
        Assert.Contains("/EmbeddedFiles", text, StringComparison.Ordinal);
        Assert.Equal("Jane Doe", Assert.Single(Operations.PdfForm.GetFields(pdf)).Value);
        Assert.Empty(PdfValidation.CheckPdfA(pdf, "3b"));
    }
}
