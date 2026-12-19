using System.Runtime.CompilerServices;
using System.Text;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using static MoretusPDF.Fluent.DocumentOperation;

namespace MoretusPDF.Tests;

public sealed class AttachmentTests
{
    private static readonly byte[] Xml = Encoding.UTF8.GetBytes("<invoice/>");

    private static readonly DateTimeOffset DocumentCreated = new(2026, 3, 1, 9, 30, 0, TimeSpan.FromHours(1));

    private static readonly DateTimeOffset DocumentModified = new(2026, 3, 2, 10, 45, 0, TimeSpan.FromHours(1));

    private static readonly byte[] InvoiceXml = Encoding.UTF8.GetBytes(
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<invoice number=\"2026-0142\">"
        + string.Concat(Enumerable.Range(1, 40).Select(line => $"<line n=\"{line}\">Item {line} (é, ü)</line>"))
        + "</invoice>\n");

    private const string ValidExtension =
        "<rdf:Description rdf:about=\"\" xmlns:fx=\"urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#\">"
        + "<fx:DocumentType>INVOICE</fx:DocumentType></rdf:Description>";

    /// <summary>
    /// A one-page document with the given attachments and settings; <paramref name="composed"/> is set when Compose runs,
    /// so a test can prove that validation happened first.
    /// </summary>
    private static Document Build(
        IEnumerable<DocumentAttachment> attachments,
        StrongBox<bool> composed,
        PDFA_Conformance conformance = PDFA_Conformance.None,
        string? xmpExtension = null)
    {
        DocumentSettings settings = new() { PDFA_Conformance = conformance };
        foreach (DocumentAttachment attachment in attachments)
        {
            settings.Attachments.Add(attachment);
        }

        return Document.Create(container =>
            {
                composed.Value = true;
                container.Page(page => page.Content().Text("Attachments").FontFamily("Roboto"));
            })
            .WithMetadata(new DocumentMetadata { Title = "Attachments", XmpExtension = xmpExtension })
            .WithSettings(settings);
    }

    private static TException Refused<TException>(IEnumerable<DocumentAttachment> attachments, PDFA_Conformance conformance = PDFA_Conformance.None, string? xmpExtension = null)
        where TException : Exception
    {
        StrongBox<bool> composed = new();
        TException error = Assert.Throws<TException>(() => Build(attachments, composed, conformance, xmpExtension).GeneratePdf());
        Assert.False(composed.Value, "Compose ran before the settings were checked");
        return error;
    }

    private static byte[] SimplePdf() =>
        Document.Create(container => container.Page(page => page.Content().Text("Source").FontFamily("Roboto"))).GeneratePdf();

    [Fact]
    public void Settings_start_with_an_empty_attachment_list_that_takes_a_collection_initializer()
    {
        DocumentSettings settings = new()
        {
            Attachments = { new() { Key = "data.xml", Content = Xml, MimeType = "text/xml" } },
        };

        Assert.Empty(DocumentSettings.Default.Attachments);
        DocumentAttachment attachment = Assert.Single(settings.Attachments);
        Assert.Equal(DocumentAttachmentRelationship.Unspecified, new DocumentAttachment().Relationship);
        Assert.Equal("application/octet-stream", new DocumentAttachment().MimeType);
        Assert.Equal("text/xml", attachment.MimeType);
        Assert.Null(new DocumentMetadata().XmpExtension);
    }

    [Fact]
    public void Valid_attachments_and_extension_do_not_stop_generation()
    {
        StrongBox<bool> composed = new();
        byte[] pdf = Build([new() { Key = "data.xml", Content = Xml, MimeType = "text/xml" }], composed).GeneratePdf();

        Assert.True(composed.Value);
        PdfValidation.Validate(pdf);
    }

    [Fact]
    public void An_empty_key_is_refused()
    {
        // Neither Key nor AttachmentName is set, so no key can be derived.
        ArgumentException error = Refused<ArgumentException>([new() { Key = string.Empty, Content = Xml }]);
        Assert.Contains("DocumentSettings.Attachments[0]", error.Message, StringComparison.Ordinal);
        Assert.Contains("empty Key", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_path_without_a_file_name_gives_no_key()
    {
        ArgumentException error = Refused<ArgumentException>([new() { Key = "ok", Content = Xml }, new() { FilePath = "folder/" }]);
        Assert.Contains("DocumentSettings.Attachments[1]", error.Message, StringComparison.Ordinal);
        Assert.Contains("empty Key", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Neither_file_path_nor_content_is_refused()
    {
        ArgumentException error = Refused<ArgumentException>([new() { Key = "a.bin" }]);
        Assert.Contains("exactly one of FilePath and Content", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Both_file_path_and_content_are_refused()
    {
        ArgumentException error = Refused<ArgumentException>([new() { Key = "a.bin", FilePath = "a.bin", Content = Xml }]);
        Assert.Contains("exactly one of FilePath and Content", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_null_attachment_is_refused()
    {
        ArgumentException error = Refused<ArgumentException>([null!]);
        Assert.Contains("DocumentSettings.Attachments[0]", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("xml")]
    [InlineData("text/")]
    [InlineData("/xml")]
    [InlineData("text/xml/extra")]
    [InlineData("text/xml; charset=utf-8")]
    [InlineData("text /xml")]
    [InlineData("tèxt/xml")]
    public void A_mime_type_not_of_the_form_type_subtype_is_refused(string mime)
    {
        ArgumentException error = Refused<ArgumentException>([new() { Key = "a.xml", Content = Xml, MimeType = mime }]);
        Assert.Contains("type/subtype", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_null_mime_type_is_refused()
    {
        Refused<ArgumentException>([new() { Key = "a.xml", Content = Xml, MimeType = null! }]);
    }

    [Theory]
    [InlineData("application/vnd.oasis.opendocument.text")]
    [InlineData("text/xml")]
    [InlineData("application/octet-stream")]
    [InlineData("application/x-custom+json")]
    public void Valid_mime_types_are_accepted(string mime)
    {
        StrongBox<bool> composed = new();
        PdfValidation.Validate(Build([new() { Key = "a", Content = Xml, MimeType = mime }], composed).GeneratePdf());
    }

    [Fact]
    public void Two_attachments_with_the_same_key_are_refused()
    {
        InvalidOperationException error = Refused<InvalidOperationException>(
        [
            new() { Key = "data.xml", Content = Xml },
            new() { Key = "data.xml", Content = Xml },
        ]);
        Assert.Contains("DocumentSettings.Attachments", error.Message, StringComparison.Ordinal);
        Assert.Contains("data.xml", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Default_keys_count_as_duplicates_and_nothing_is_read_first()
    {
        // The first key comes from FilePath's file name, the second from AttachmentName. The file does not exist:
        // validation fails on the duplicate before any file is read.
        string missing = Path.Combine(Assets.OutputDirectory, "no-such-folder", "data.xml");
        InvalidOperationException error = Refused<InvalidOperationException>(
        [
            new() { FilePath = missing },
            new() { AttachmentName = "data.xml", Content = Xml },
        ]);
        Assert.Contains("'data.xml'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Keys_are_case_sensitive()
    {
        StrongBox<bool> composed = new();
        PdfValidation.Validate(Build([new() { Key = "Data.xml", Content = Xml }, new() { Key = "data.xml", Content = Xml }], composed).GeneratePdf());
    }

    [Fact]
    public void Attachments_under_PDFA_2B_are_refused()
    {
        InvalidOperationException error = Refused<InvalidOperationException>([new() { Key = "data.xml", Content = Xml }], PDFA_Conformance.PDFA_2B);
        Assert.Contains("DocumentSettings.Attachments", error.Message, StringComparison.Ordinal);
        Assert.Contains("PDFA_3B", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PDFA_Conformance.PDFA_3B)]
    [InlineData(PDFA_Conformance.PDFA_3U)]
    public void Attachments_and_an_extension_are_accepted_under_PDFA_3(PDFA_Conformance conformance)
    {
        StrongBox<bool> composed = new();
        byte[] pdf = Build([new() { Key = "data.xml", Content = Xml, MimeType = "text/xml" }], composed, conformance, ValidExtension).GeneratePdf();

        Assert.True(composed.Value);
        PdfValidation.Validate(pdf);
        Assert.Contains("<pdfaid:part>3</pdfaid:part>", Encoding.UTF8.GetString(pdf), StringComparison.Ordinal);
        Assert.Contains(ValidExtension, Encoding.UTF8.GetString(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void A_malformed_xmp_extension_is_refused_under_PDFA_3B_too()
    {
        InvalidDataException error = Refused<InvalidDataException>([new() { Key = "data.xml", Content = Xml }], PDFA_Conformance.PDFA_3B, "<rdf:Description>");
        Assert.Contains("DocumentMetadata.XmpExtension", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_xmp_extension_without_PDFA_is_refused()
    {
        InvalidOperationException error = Refused<InvalidOperationException>([], xmpExtension: ValidExtension);
        Assert.Contains("DocumentMetadata.XmpExtension", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<rdf:Description")]
    [InlineData("<rdf:Description rdf:about=\"\"><fx:A>1</fx:A></rdf:Description>")]
    [InlineData("<rdf:Description rdf:about=\"\"></rdf:Desc>")]
    [InlineData("<!DOCTYPE x [<!ENTITY e \"boom\">]><rdf:Description rdf:about=\"\">&e;</rdf:Description>")]
    [InlineData("<rdf:Description rdf:about=\"\">&undefined;</rdf:Description>")]
    public void A_malformed_xmp_extension_is_refused(string extension)
    {
        InvalidDataException error = Refused<InvalidDataException>([], PDFA_Conformance.PDFA_2B, extension);
        Assert.Contains("DocumentMetadata.XmpExtension", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<rdf:Bag/>")]
    [InlineData("<Description/>")]
    [InlineData("<x:Description xmlns:x=\"urn:other\"/>")]
    [InlineData("text")]
    [InlineData(ValidExtension + "<rdf:Seq/>")]
    [InlineData("<?xpacket end=\"w\"?>" + ValidExtension)]
    [InlineData("<rdf:Description rdf:about=\"\"><?xpacket end=\"w\"?></rdf:Description>")]
    [InlineData("")]
    [InlineData("<!-- only a comment -->")]
    [InlineData("<!-- <?xpacket end=\"w\"?> -->" + ValidExtension)]
    [InlineData("<rdf:Description rdf:about=\"\"><!-- <?xpacket end=\"w\"?> --></rdf:Description>")]
    [InlineData("<rdf:Description rdf:about=\"\" xmlns:fx=\"urn:fx#\"><fx:Note><![CDATA[<?xpacket end=\"w\"?>]]></fx:Note></rdf:Description>")]
    public void An_xmp_extension_with_other_top_level_content_is_refused(string extension)
    {
        InvalidDataException error = Refused<InvalidDataException>([], PDFA_Conformance.PDFA_2B, extension);
        Assert.Contains("DocumentMetadata.XmpExtension", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ValidExtension)]
    [InlineData(ValidExtension + "\n  " + ValidExtension)]
    [InlineData("<rdf:Description xmlns:fx=\"urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#\"><fx:DocumentType>INVOICE &amp; &lt;?xpacket?&gt;</fx:DocumentType></rdf:Description>")]
    public void A_valid_xmp_extension_passes_validation(string extension)
    {
        StrongBox<bool> composed = new();
        PdfValidation.Validate(Build([], composed, PDFA_Conformance.PDFA_2B, extension).GeneratePdf());
        Assert.True(composed.Value);
    }

    [Fact]
    public void Operation_from_binary_data_saves_a_valid_pdf()
    {
        byte[] saved = DocumentOperation.FromBinaryData(SimplePdf()).Save();

        Assets.Save("attachment-operation-bytes.pdf", saved);
        Assert.Equal(saved, DocumentOperation.FromBinaryData(SimplePdf()).Save());
    }

    [Fact]
    public void Operation_load_file_saves_to_a_path()
    {
        Directory.CreateDirectory(Assets.OutputDirectory);
        string source = Path.Combine(Assets.OutputDirectory, "attachment-operation-source.pdf");
        string target = Path.Combine(Assets.OutputDirectory, "attachment-operation-file.pdf");
        File.WriteAllBytes(source, SimplePdf());

        DocumentOperation.LoadFile(source).Save(target);

        PdfValidation.Validate(File.ReadAllBytes(target), target);
    }

    [Fact]
    public void Operation_on_unreadable_bytes_throws_invalid_data()
    {
        DocumentOperation operation = DocumentOperation.FromBinaryData(Encoding.ASCII.GetBytes("not a pdf"));

        Assert.Throws<InvalidDataException>(() => operation.Save());
    }

    [Fact]
    public void Operation_arguments_are_checked()
    {
        Assert.Throws<ArgumentNullException>(() => DocumentOperation.FromBinaryData(null!));
        Assert.Throws<ArgumentNullException>(() => DocumentOperation.LoadFile(null!));
        Assert.Throws<ArgumentException>(() => DocumentOperation.LoadFile(string.Empty));
    }

    private static DocumentAttachment DataXml() => new()
    {
        Key = "data.xml",
        Content = InvoiceXml,
        MimeType = "text/xml",
        Relationship = DocumentAttachmentRelationship.Data,
        Description = "Source data",
    };

    /// <summary>A one-page document (plain PDF, no PDF/A) with the attachments; <paramref name="content"/> replaces the default page content.</summary>
    private static byte[] WithAttachments(DocumentMetadata metadata, IEnumerable<DocumentAttachment> attachments, Action<IContainer>? content = null)
    {
        DocumentSettings settings = new();
        foreach (DocumentAttachment attachment in attachments)
        {
            settings.Attachments.Add(attachment);
        }

        return Document.Create(container => container.Page(page =>
            {
                if (content is null)
                {
                    page.Content().Text("Attachments").FontFamily("Roboto");
                }
                else
                {
                    content(page.Content());
                }
            }))
            .WithMetadata(metadata)
            .WithSettings(settings)
            .GeneratePdf();
    }

    /// <summary>Saves and validates the PDF (PdfPig strict, qpdf --check) and returns its path.</summary>
    private static string Saved(string name, byte[] pdf)
    {
        Assets.Save(name, pdf);
        return System.IO.Path.Combine(Assets.OutputDirectory, name);
    }

    private static IReadOnlyList<UglyToad.PdfPig.Content.EmbeddedFile> PdfPigFiles(byte[] pdf)
    {
        using UglyToad.PdfPig.PdfDocument document = UglyToad.PdfPig.PdfDocument.Open(pdf);
        Assert.True(document.Advanced.TryGetEmbeddedFiles(out IReadOnlyList<UglyToad.PdfPig.Content.EmbeddedFile>? files), "PdfPig finds no embedded files");
        return [.. files!];
    }

    /// <summary>The entries of every embedded file stream's /Params dictionary, in object order.</summary>
    private static List<string> Params(byte[] pdf) =>
        [.. System.Text.RegularExpressions.Regex.Matches(Encoding.Latin1.GetString(pdf), @"/Type /EmbeddedFile /Subtype \S+ /Params << (.*?) >>").Select(match => match.Groups[1].Value)];

    /// <summary>The object ids listed in the catalog's /AF array.</summary>
    private static List<int> AssociatedFiles(byte[] pdf)
    {
        System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(Encoding.Latin1.GetString(pdf), @"/Type /Catalog [^\n]*? /AF \[([^\]]*)\]");
        Assert.True(match.Success, "the catalog has no /AF array");
        return [.. System.Text.RegularExpressions.Regex.Matches(match.Groups[1].Value, @"(\d+) 0 R").Select(reference => int.Parse(reference.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))];
    }

    /// <summary>The body of indirect object <paramref name="id"/> up to its first line break.</summary>
    private static string ObjectBody(byte[] pdf, int id)
    {
        System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(Encoding.Latin1.GetString(pdf), $@"(?m)^{id} 0 obj\s*(<<[^\n]*)");
        Assert.True(match.Success, $"object {id} is missing");
        return match.Groups[1].Value;
    }

    [Fact]
    public void One_attachment_is_listed_extracted_and_described()
    {
        byte[] pdf = WithAttachments(new DocumentMetadata { Title = "Attachments", CreationDate = DocumentCreated }, [DataXml()]);
        string path = Saved("attachment-one.pdf", pdf);

        Assert.Equal(["data.xml"], PdfValidation.QpdfAttachmentKeys(path));
        Assert.Equal(InvoiceXml, PdfValidation.QpdfAttachment(path, "data.xml"));

        UglyToad.PdfPig.Content.EmbeddedFile file = Assert.Single(PdfPigFiles(pdf));
        Assert.Equal("data.xml", file.Name);
        Assert.Equal(InvoiceXml, file.Bytes.ToArray());

        int fileSpec = Assert.Single(AssociatedFiles(pdf));
        string spec = ObjectBody(pdf, fileSpec);
        Assert.StartsWith("<< /Type /Filespec /F (data.xml) /UF (data.xml) /Desc (Source data) /AFRelationship /Data /EF << /F ", spec, StringComparison.Ordinal);
        Assert.Contains("/Type /EmbeddedFile /Subtype /text#2Fxml /Params << /Size " + InvoiceXml.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + " ", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
        Assert.Contains("/Names << /EmbeddedFiles << /Names [(data.xml) " + fileSpec.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 0 R] >> >>", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void Several_attachments_are_sorted_in_the_name_tree_and_kept_in_order_in_af()
    {
        DocumentAttachment[] attachments =
        [
            new() { Key = "Счёт.xml", Content = Encoding.UTF8.GetBytes("<счёт/>"), MimeType = "application/xml", Relationship = DocumentAttachmentRelationship.Alternative },
            new() { Key = "notes (draft).txt", Content = Encoding.UTF8.GetBytes("notes"), MimeType = "text/plain", Description = "Café notes" },
            new() { Key = "a.csv", Content = Encoding.UTF8.GetBytes("a,b\n1,2\n"), MimeType = "text/csv", AttachmentName = "Données.csv", Relationship = DocumentAttachmentRelationship.Supplement },
        ];
        byte[] pdf = WithAttachments(new DocumentMetadata(), attachments);
        string path = Saved("attachment-several.pdf", pdf);
        string raw = Encoding.Latin1.GetString(pdf);

        Assert.Equal(["a.csv", "notes (draft).txt", "Счёт.xml"], PdfValidation.QpdfAttachmentKeys(path).Order(StringComparer.Ordinal));
        foreach (DocumentAttachment attachment in attachments)
        {
            Assert.Equal(attachment.Content, PdfValidation.QpdfAttachment(path, attachment.Key!));
        }

        Assert.Equal(
            attachments.ToDictionary(attachment => attachment.Key!, attachment => attachment.Content!),
            PdfPigFiles(pdf).ToDictionary(file => file.Name, file => file.Bytes.ToArray()));

        // One key is not ASCII, so every key is UTF-16BE, sorted by those bytes; /AF in the given order.
        List<int> af = AssociatedFiles(pdf);
        Assert.Equal(3, af.Count);
        string russian = Utf16Key("Счёт.xml");
        Assert.Contains($"/EmbeddedFiles << /Names [{Utf16Key("a.csv")} {af[2]} 0 R {Utf16Key("notes (draft).txt")} {af[1]} 0 R {russian} {af[0]} 0 R] >>", raw, StringComparison.Ordinal);

        Assert.StartsWith($"<< /Type /Filespec /F (____.xml) /UF {russian} /AFRelationship /Alternative /EF ", ObjectBody(pdf, af[0]), StringComparison.Ordinal);
        Assert.StartsWith("<< /Type /Filespec /F (notes \\(draft\\).txt) /UF (notes \\(draft\\).txt) /Desc <FEFF", ObjectBody(pdf, af[1]), StringComparison.Ordinal);
        Assert.Contains("/AFRelationship /Unspecified /EF ", ObjectBody(pdf, af[1]), StringComparison.Ordinal);
        Assert.StartsWith("<< /Type /Filespec /F (Donn_es.csv) /UF <FEFF", ObjectBody(pdf, af[2]), StringComparison.Ordinal);
        Assert.Contains("/AFRelationship /Supplement /EF ", ObjectBody(pdf, af[2]), StringComparison.Ordinal);
        Assert.Contains("/Subtype /application#2Fxml ", raw, StringComparison.Ordinal);
    }

    private static string Utf16Key(string key) => "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(key)) + ">";

    [Fact]
    public void Mixed_ascii_and_unicode_keys_are_all_utf16_so_byte_and_text_order_agree()
    {
        // As literal strings, (near.txt) sorts before <FEFF…café.txt> by bytes but after it by text (qpdf's order).
        DocumentAttachment[] attachments =
        [
            new() { Key = "near.txt", Content = Encoding.ASCII.GetBytes("near") },
            new() { Key = "café.txt", Content = Encoding.ASCII.GetBytes("cafe") },
            new() { Key = "zeta.txt", Content = Encoding.ASCII.GetBytes("zeta") },
        ];
        byte[] pdf = WithAttachments(new DocumentMetadata(), attachments);
        string path = Saved("attachment-mixed-keys.pdf", pdf);

        Assert.Equal(["café.txt", "near.txt", "zeta.txt"], PdfValidation.QpdfAttachmentKeys(path).Order(StringComparer.Ordinal));
        Assert.Equal(Encoding.ASCII.GetBytes("cafe"), PdfValidation.QpdfAttachment(path, "café.txt"));
        List<int> af = AssociatedFiles(pdf);
        Assert.Contains(
            $"/EmbeddedFiles << /Names [{Utf16Key("café.txt")} {af[1]} 0 R {Utf16Key("near.txt")} {af[0]} 0 R {Utf16Key("zeta.txt")} {af[2]} 0 R] >>",
            Encoding.Latin1.GetString(pdf),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Attachment_dates_win_over_the_document_dates()
    {
        DocumentAttachment attachment = DataXml();
        attachment.CreationDate = new DateTimeOffset(2025, 1, 2, 3, 4, 5, TimeSpan.FromHours(-5));
        attachment.ModificationDate = new DateTimeOffset(2025, 6, 7, 8, 9, 10, TimeSpan.Zero);
        byte[] pdf = WithAttachments(new DocumentMetadata { CreationDate = DocumentCreated, ModifiedDate = DocumentModified }, [attachment]);
        Saved("attachment-dates.pdf", pdf);

        Assert.Equal($"/Size {InvoiceXml.Length} /CreationDate (D:20250102030405-05'00') /ModDate (D:20250607080910+00'00')", Assert.Single(Params(pdf)));
    }

    [Fact]
    public void Missing_attachment_dates_come_from_the_document()
    {
        DocumentAttachment created = DataXml();
        created.Key = "created.xml";
        created.CreationDate = new DateTimeOffset(2025, 1, 2, 3, 4, 5, TimeSpan.Zero);
        byte[] pdf = WithAttachments(new DocumentMetadata { CreationDate = DocumentCreated, ModifiedDate = DocumentModified }, [DataXml(), created]);
        Saved("attachment-document-dates.pdf", pdf);

        Assert.Equal(
            [
                $"/Size {InvoiceXml.Length} /CreationDate (D:20260301093000+01'00') /ModDate (D:20260302104500+01'00')",
                $"/Size {InvoiceXml.Length} /CreationDate (D:20250102030405+00'00') /ModDate (D:20260302104500+01'00')",
            ],
            Params(pdf));

        byte[] clocked = WithAttachments(new DocumentMetadata { TimeProvider = new FixedClock(DocumentCreated) }, [DataXml()]);
        Assert.Equal($"/Size {InvoiceXml.Length} /CreationDate (D:20260301093000+01'00') /ModDate (D:20260301093000+01'00')", Assert.Single(Params(clocked)));
    }

    [Fact]
    public void Without_any_date_params_hold_only_the_size()
    {
        byte[] pdf = WithAttachments(new DocumentMetadata(), [DataXml()]);
        Saved("attachment-no-dates.pdf", pdf);

        Assert.Equal($"/Size {InvoiceXml.Length}", Assert.Single(Params(pdf)));
    }

    [Fact]
    public void Attachments_are_written_deterministically()
    {
        byte[] Make() => WithAttachments(new DocumentMetadata { Title = "Twice", TimeProvider = new FixedClock(DocumentCreated) }, [DataXml(), new() { Key = "b.bin", Content = [0, 1, 2, 255], Description = "Binary" }]);

        byte[] first = Make();
        Saved("attachment-deterministic.pdf", first);
        Assert.Equal(first, Make());
    }

    [Fact]
    public void Named_destinations_and_attachments_share_one_names_dictionary()
    {
        byte[] pdf = WithAttachments(new DocumentMetadata(), [DataXml()], content => content.Column(column =>
        {
            column.Item().SectionLink("details").Text("Go to details");
            column.Item().Section("details").Text("Details");
        }));
        string path = Saved("attachment-with-sections.pdf", pdf);
        string raw = Encoding.Latin1.GetString(pdf);

        Assert.Single(System.Text.RegularExpressions.Regex.Matches(raw, "/Names << /"));
        Assert.Matches(@"/Type /Catalog [^\n]*/Names << /Dests << /Names \[\(details\) \[\d+ 0 R /XYZ [^\]]*\]\] >> /EmbeddedFiles << /Names \[\(data\.xml\) \d+ 0 R\] >> >>", raw);
        Assert.Equal(["data.xml"], PdfValidation.QpdfAttachmentKeys(path));
        Assert.Equal("data.xml", Assert.Single(PdfPigFiles(pdf)).Name);
    }

    [Fact]
    public void A_file_path_attachment_is_read_into_the_document()
    {
        Directory.CreateDirectory(Assets.OutputDirectory);
        string source = System.IO.Path.Combine(Assets.OutputDirectory, $"attachment-source-{Environment.ProcessId}.csv");
        byte[] csv = Encoding.UTF8.GetBytes("id;name\n1;Ada\n2;Grace\n");
        File.WriteAllBytes(source, csv);
        try
        {
            byte[] pdf = WithAttachments(new DocumentMetadata(), [new() { FilePath = source, MimeType = "text/csv" }]);
            string path = Saved("attachment-file-path.pdf", pdf);
            string key = System.IO.Path.GetFileName(source);

            Assert.Equal([key], PdfValidation.QpdfAttachmentKeys(path));
            Assert.Equal(csv, PdfValidation.QpdfAttachment(path, key));
            UglyToad.PdfPig.Content.EmbeddedFile file = Assert.Single(PdfPigFiles(pdf));
            Assert.Equal(key, file.Name);
            Assert.Equal(csv, file.Bytes.ToArray());
        }
        finally
        {
            File.Delete(source);
        }
    }

    [Fact]
    public void Without_attachments_nothing_is_embedded()
    {
        string raw = Encoding.Latin1.GetString(WithAttachments(new DocumentMetadata(), []));

        Assert.DoesNotContain("/EmbeddedFile", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("/AF ", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("/Names", raw, StringComparison.Ordinal);
    }

    private static readonly byte[] NotesText = Encoding.UTF8.GetBytes("source notes");

    private static DocumentAttachment Notes() => new()
    {
        Key = "notes.txt",
        Content = NotesText,
        MimeType = "text/plain",
        Relationship = DocumentAttachmentRelationship.Supplement,
        Description = "From the source",
    };

    /// <summary>A two-page PDF generated with <paramref name="attachments"/>, plain or PDF/A.</summary>
    private static byte[] SourceWith(PDFA_Conformance conformance, params DocumentAttachment[] attachments)
    {
        DocumentSettings settings = new() { PDFA_Conformance = conformance };
        foreach (DocumentAttachment attachment in attachments)
        {
            settings.Attachments.Add(attachment);
        }

        return Document.Create(container =>
            {
                container.Page(page => page.Content().Text("Source page 1").FontFamily("Roboto"));
                container.Page(page => page.Content().Text("Source page 2").FontFamily("Roboto"));
            })
            .WithMetadata(new DocumentMetadata { Title = "Source", CreationDate = DocumentCreated })
            .WithSettings(settings)
            .GeneratePdf();
    }

    private static int EmbeddedFileStreams(byte[] pdf) =>
        System.Text.RegularExpressions.Regex.Count(Encoding.Latin1.GetString(pdf), @"/Type /EmbeddedFile\b");

    [Fact]
    public void Operation_adds_an_attachment_to_existing_bytes()
    {
        byte[] source = SimplePdf();
        DocumentOperation operation = DocumentOperation.FromBinaryData(source);
        Assert.Same(operation, operation.AddAttachment(DataXml()));
        byte[] pdf = operation.Save();
        string path = Saved("attachment-operation-add.pdf", pdf);

        Assert.Equal(["data.xml"], PdfValidation.QpdfAttachmentKeys(path));
        Assert.Equal(InvoiceXml, PdfValidation.QpdfAttachment(path, "data.xml"));
        UglyToad.PdfPig.Content.EmbeddedFile file = Assert.Single(PdfPigFiles(pdf));
        Assert.Equal("data.xml", file.Name);
        Assert.Equal(InvoiceXml, file.Bytes.ToArray());

        int fileSpec = Assert.Single(AssociatedFiles(pdf));
        Assert.StartsWith("<< /Type /Filespec /F (data.xml) /UF (data.xml) /Desc (Source data) /AFRelationship /Data /EF << /F ", ObjectBody(pdf, fileSpec), StringComparison.Ordinal);
        Assert.Contains("/Names << /EmbeddedFiles << /Names [(data.xml) " + fileSpec.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 0 R] >> >>", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);

        // The merge has no document dates to fall back on, and the output is not PDF/A.
        Assert.Equal(["/Size " + InvoiceXml.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)], Params(pdf));
        Assert.DoesNotContain("/Metadata", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
        Assert.Equal(pdf, DocumentOperation.FromBinaryData(source).AddAttachment(DataXml()).Save());
    }

    [Fact]
    public void Operation_attachment_dates_come_from_the_attachment_only()
    {
        DocumentAttachment dated = new() { Key = "dated.txt", Content = Xml, CreationDate = DocumentCreated, ModificationDate = DocumentModified };
        DocumentAttachment undated = new() { Key = "undated.txt", Content = Xml };

        byte[] pdf = DocumentOperation.FromBinaryData(SourceWith(PDFA_Conformance.None)).AddAttachment(dated).AddAttachment(undated).Save();
        Assets.Save("attachment-operation-dates.pdf", pdf);

        Assert.Equal(
            [
                $"/Size {Xml.Length} /CreationDate {MoretusPDF.Pdf.PdfFormat.Date(DocumentCreated)} /ModDate {MoretusPDF.Pdf.PdfFormat.Date(DocumentModified)}",
                $"/Size {Xml.Length}",
            ],
            Params(pdf));
    }

    [Fact]
    public void Operation_load_file_adds_an_attachment_and_saves_to_a_path()
    {
        Directory.CreateDirectory(Assets.OutputDirectory);
        string source = System.IO.Path.Combine(Assets.OutputDirectory, "attachment-operation-add-source.pdf");
        string target = System.IO.Path.Combine(Assets.OutputDirectory, "attachment-operation-add-file.pdf");
        File.WriteAllBytes(source, SimplePdf());

        DocumentOperation.LoadFile(source).AddAttachment(DataXml()).Save(target);

        byte[] pdf = File.ReadAllBytes(target);
        PdfValidation.Validate(pdf, target);
        Assert.Equal(["data.xml"], PdfValidation.QpdfAttachmentKeys(target));
        Assert.Equal(InvoiceXml, PdfValidation.QpdfAttachment(target, "data.xml"));
        Assert.Equal(InvoiceXml, Assert.Single(PdfPigFiles(pdf)).Bytes.ToArray());
        Assert.Single(AssociatedFiles(pdf));
    }

    [Theory]
    [InlineData(PDFA_Conformance.None)]
    [InlineData(PDFA_Conformance.PDFA_3B)]
    public void Operation_keeps_the_source_attachments(PDFA_Conformance conformance)
    {
        byte[] source = SourceWith(conformance, Notes());

        byte[] pdf = DocumentOperation.FromBinaryData(source).AddAttachment(DataXml()).Save();
        string path = Saved($"attachment-operation-keeps-{conformance}.pdf", pdf);

        Assert.Equal(["data.xml", "notes.txt"], PdfValidation.QpdfAttachmentKeys(path).Order(StringComparer.Ordinal));
        Assert.Equal(NotesText, PdfValidation.QpdfAttachment(path, "notes.txt"));
        Assert.Equal(InvoiceXml, PdfValidation.QpdfAttachment(path, "data.xml"));
        Assert.Equal(["data.xml", "notes.txt"], PdfPigFiles(pdf).Select(file => file.Name).Order(StringComparer.Ordinal));

        List<int> af = AssociatedFiles(pdf);
        Assert.Equal(2, af.Count);
        Assert.Contains("/AFRelationship /Supplement", ObjectBody(pdf, af[0]), StringComparison.Ordinal);
        Assert.Contains("/AFRelationship /Data", ObjectBody(pdf, af[1]), StringComparison.Ordinal);
        Assert.Equal(pdf, DocumentOperation.FromBinaryData(source).AddAttachment(DataXml()).Save());
    }

    [Fact]
    public void Operation_replaces_a_source_attachment_with_the_same_key_when_asked()
    {
        byte[] source = SourceWith(PDFA_Conformance.None, new DocumentAttachment { Key = "data.xml", Content = Xml, MimeType = "text/xml" }, Notes());
        DocumentAttachment replacement = DataXml();
        replacement.Replace = true;

        byte[] pdf = DocumentOperation.FromBinaryData(source).AddAttachment(replacement).Save();
        string path = Saved("attachment-operation-replace.pdf", pdf);

        Assert.Equal(["data.xml", "notes.txt"], PdfValidation.QpdfAttachmentKeys(path).Order(StringComparer.Ordinal));
        Assert.Equal(InvoiceXml, PdfValidation.QpdfAttachment(path, "data.xml"));
        Assert.Equal(InvoiceXml, Assert.Single(PdfPigFiles(pdf), file => file.Name == "data.xml").Bytes.ToArray());
        Assert.Equal(2, EmbeddedFileStreams(pdf));

        List<int> af = AssociatedFiles(pdf);
        Assert.Equal(2, af.Count);
        Assert.Contains("/AFRelationship /Supplement", ObjectBody(pdf, af[0]), StringComparison.Ordinal);
        Assert.StartsWith("<< /Type /Filespec /F (data.xml) /UF (data.xml) /Desc (Source data) /AFRelationship /Data ", ObjectBody(pdf, af[1]), StringComparison.Ordinal);
    }

    [Fact]
    public void Operation_refuses_a_source_key_without_replace()
    {
        byte[] source = SourceWith(PDFA_Conformance.None, new DocumentAttachment { Key = "data.xml", Content = Xml, MimeType = "text/xml" });
        DocumentOperation operation = DocumentOperation.FromBinaryData(source).AddAttachment(DataXml());

        ArgumentException error = Assert.Throws<ArgumentException>(() => operation.Save());
        Assert.Contains("'data.xml'", error.Message, StringComparison.Ordinal);
        Assert.Contains("Replace", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Operation_later_attachment_with_the_same_key_replaces_only_when_asked()
    {
        byte[] first = Encoding.ASCII.GetBytes("first");
        byte[] second = Encoding.ASCII.GetBytes("second");
        DocumentOperation clash = DocumentOperation.FromBinaryData(SimplePdf())
            .AddAttachment(new DocumentAttachment { Key = "a.txt", Content = first })
            .AddAttachment(new DocumentAttachment { Key = "a.txt", Content = second });
        Assert.Contains("'a.txt'", Assert.Throws<ArgumentException>(() => clash.Save()).Message, StringComparison.Ordinal);

        byte[] pdf = DocumentOperation.FromBinaryData(SimplePdf())
            .AddAttachment(new DocumentAttachment { Key = "a.txt", Content = first })
            .AddAttachment(new DocumentAttachment { Key = "b.txt", Content = first })
            .AddAttachment(new DocumentAttachment { Key = "a.txt", Content = second, Replace = true })
            .Save();
        string path = Saved("attachment-operation-replace-added.pdf", pdf);

        Assert.Equal(["a.txt", "b.txt"], PdfValidation.QpdfAttachmentKeys(path).Order(StringComparer.Ordinal));
        Assert.Equal(second, PdfValidation.QpdfAttachment(path, "a.txt"));
        Assert.Equal(2, EmbeddedFileStreams(pdf));
        Assert.Equal(2, AssociatedFiles(pdf).Count);
    }

    [Fact]
    public void Operation_checks_attachments()
    {
        Assert.Throws<ArgumentNullException>(() => DocumentOperation.FromBinaryData(SimplePdf()).AddAttachment(null!));

        DocumentOperation incomplete = DocumentOperation.FromBinaryData(SimplePdf()).AddAttachment(DataXml()).AddAttachment(new DocumentAttachment { Key = "empty" });
        ArgumentException error = Assert.Throws<ArgumentException>(() => incomplete.Save());
        Assert.Contains("DocumentOperation.AddAttachment[1]", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A hand-built PDF whose /EmbeddedFiles tree has kids, a cycle back to the root, a duplicate key (a.txt), a direct
    /// file specification, PDFDocEncoding, UTF-16 and UTF-8 keys, and a chain of kids deeper than the walker goes; its
    /// /AF lists the first a.txt, a file specification that is not in the tree, the duplicate a.txt's file
    /// specification and a direct file specification named a.txt.
    /// </summary>
    private static byte[] HandTree()
    {
        List<string> objects =
        [
            "<< /Type /Catalog /Pages 2 0 R /Names << /EmbeddedFiles 4 0 R >> /AF [7 0 R 10 0 R 311 0 R << /Type /Filespec /F (a.txt) /UF (a.txt) /AFRelationship /Supplement /EF << /F 8 0 R >> >>] >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources << >> >>",
            "<< /Kids [5 0 R 6 0 R 11 0 R] >>",
            "<< /Limits [(a.txt) (café.txt)] /Names [(a.txt) 7 0 R (café.txt) 9 0 R] /Kids [4 0 R] >>",
            $"<< /Names [<FEFF00E9007400E9002E007400780074> 9 0 R ({(char)0x80} bullet.txt) << /Type /Filespec /F (bullet.txt) /UF (bullet.txt) /EF << /F 8 0 R >> >> (a.txt) 311 0 R <EFBBBF757466382DC3A92E747874> 9 0 R] >>",
            "<< /Type /Filespec /F (a.txt) /UF (a.txt) /AFRelationship /Data /EF << /F 8 0 R >> >>",
            HandPdf.Stream("alpha", " /Type /EmbeddedFile /Subtype /text#2Fplain"),
            "<< /Type /Filespec /F (ete.txt) /UF (ete.txt) /EF << /F 8 0 R >> >>",
            "<< /Type /Filespec /F (af-only.txt) /UF (af-only.txt) /AFRelationship /Source /EF << /F 8 0 R >> >>",
        ];

        // Objects 11 to 310: a chain of kids at depths 1 to 300; depth 10 holds near.txt, depth 300 deep.txt.
        for (int id = 11; id <= 310; id++)
        {
            string names = id switch
            {
                20 => " /Names [(near.txt) 9 0 R]",
                310 => " /Names [(deep.txt) 9 0 R]",
                _ => string.Empty,
            };
            string kids = id < 310 ? $" /Kids [{id + 1} 0 R]" : string.Empty;
            objects.Add($"<<{names}{kids} >>");
        }

        // Object 311: the file specification of the second, ignored a.txt entry of the tree, also listed in /AF.
        objects.Add("<< /Type /Filespec /F (a-duplicate.txt) /UF (a-duplicate.txt) /AFRelationship /Unspecified /EF << /F 8 0 R >> >>");
        return HandPdf.Build([.. objects]);
    }

    [Fact]
    public void Operation_reads_a_name_tree_with_kids_a_cycle_and_a_deep_chain()
    {
        byte[] source = HandTree();
        DocumentAttachment added = new() { Key = "new.txt", Content = Encoding.ASCII.GetBytes("new"), MimeType = "text/plain" };

        byte[] pdf = DocumentOperation.FromBinaryData(source).AddAttachment(added).Save();
        string path = Saved("attachment-operation-hand-tree.pdf", pdf);

        Assert.Equal(
            ["a.txt", "café.txt", "near.txt", "new.txt", "utf8-é.txt", "été.txt", "• bullet.txt"],
            PdfValidation.QpdfAttachmentKeys(path).Order(StringComparer.Ordinal));
        Assert.Equal(Encoding.ASCII.GetBytes("alpha"), PdfValidation.QpdfAttachment(path, "a.txt"));
        Assert.Equal(Encoding.ASCII.GetBytes("alpha"), PdfValidation.QpdfAttachment(path, "• bullet.txt"));
        Assert.Equal(Encoding.ASCII.GetBytes("alpha"), PdfValidation.QpdfAttachment(path, "utf8-é.txt"));
        Assert.Equal(Encoding.ASCII.GetBytes("new"), PdfValidation.QpdfAttachment(path, "new.txt"));
        Assert.Equal(7, PdfPigFiles(pdf).Count);
        Assert.Equal(2, EmbeddedFileStreams(pdf));

        List<int> af = AssociatedFiles(pdf);
        Assert.Equal(5, af.Count);
        Assert.Contains("/AFRelationship /Data", ObjectBody(pdf, af[0]), StringComparison.Ordinal);
        Assert.Contains("/AFRelationship /Source", ObjectBody(pdf, af[1]), StringComparison.Ordinal);
        Assert.Contains("/AFRelationship /Unspecified", ObjectBody(pdf, af[2]), StringComparison.Ordinal);
        Assert.Contains("/AFRelationship /Supplement", ObjectBody(pdf, af[3]), StringComparison.Ordinal);
        Assert.StartsWith("<< /Type /Filespec /F (new.txt) ", ObjectBody(pdf, af[4]), StringComparison.Ordinal);
        Assert.Equal(pdf, DocumentOperation.FromBinaryData(source).AddAttachment(added).Save());

        // Replacing a.txt drops from /AF every file specification of a.txt: the first and the duplicate tree entries,
        // and the direct one named a.txt; af-only.txt stays.
        DocumentAttachment replacement = new() { Key = "a.txt", Content = Encoding.ASCII.GetBytes("beta"), Replace = true };
        byte[] replaced = DocumentOperation.FromBinaryData(source).AddAttachment(replacement).Save();
        string replacedPath = Saved("attachment-operation-hand-tree-replace.pdf", replaced);
        Assert.Equal(Encoding.ASCII.GetBytes("beta"), PdfValidation.QpdfAttachment(replacedPath, "a.txt"));
        Assert.Equal(6, PdfValidation.QpdfAttachmentKeys(replacedPath).Count);
        List<int> replacedAf = AssociatedFiles(replaced);
        Assert.Equal(2, replacedAf.Count);
        Assert.Contains("/AFRelationship /Source", ObjectBody(replaced, replacedAf[0]), StringComparison.Ordinal);
        Assert.StartsWith("<< /Type /Filespec /F (a.txt) ", ObjectBody(replaced, replacedAf[1]), StringComparison.Ordinal);
    }

    [Fact]
    public void Merge_keeps_the_base_document_attachments_only()
    {
        byte[] source = SourceWith(PDFA_Conformance.None, Notes());
        byte[] appended = SourceWith(PDFA_Conformance.None, DataXml());

        byte[] pdf = MoretusPDF.Operations.PdfMerger.Merge(source, [new MoretusPDF.Operations.MergeGroup(null, [appended])]).Pdf;
        string path = Saved("attachment-merge-keeps-base.pdf", pdf);

        Assert.Equal(["notes.txt"], PdfValidation.QpdfAttachmentKeys(path));
        Assert.Equal(NotesText, PdfValidation.QpdfAttachment(path, "notes.txt"));
        Assert.Equal("notes.txt", Assert.Single(PdfPigFiles(pdf)).Name);
        Assert.Contains("/AFRelationship /Supplement", ObjectBody(pdf, Assert.Single(AssociatedFiles(pdf))), StringComparison.Ordinal);
        Assert.Equal(1, EmbeddedFileStreams(pdf));
    }

    [Fact]
    public void Merge_with_a_page_selection_keeps_the_attachments()
    {
        byte[] source = SourceWith(PDFA_Conformance.None, Notes());

        byte[] pdf = MoretusPDF.Operations.PdfMerger.Merge(source, [], new MoretusPDF.Operations.MergeOptions { BasePages = MoretusPDF.Operations.PageSelection.Of(2) }).Pdf;
        string path = Saved("attachment-merge-selection.pdf", pdf);

        Assert.Equal(["notes.txt"], PdfValidation.QpdfAttachmentKeys(path));
        Assert.Equal(NotesText, PdfValidation.QpdfAttachment(path, "notes.txt"));
        Assert.Single(AssociatedFiles(pdf));
    }

    [Theory]
    [InlineData("612E747874", "a.txt")]
    [InlineData("FEFF00E90074", "ét")]
    [InlineData("FEFF", "")]
    [InlineData("EFBBBF636166C3A9", "café")]
    [InlineData("EFBBBFE280A2", "•")]
    [InlineData("EFBBBF", "")]
    [InlineData("18", "˘")]
    [InlineData("611F", "a˜")]
    [InlineData("80A0", "•€")]
    [InlineData("9F", "\u009F")]
    [InlineData("E9", "é")]
    public void Name_tree_keys_are_decoded_as_pdf_text_strings(string hex, string expected)
    {
        Assert.Equal(expected, MoretusPDF.Pdf.PdfImporter.DecodedText(Convert.FromHexString(hex)));
    }

    private static IReadOnlyList<UglyToad.PdfPig.Content.EmbeddedFile> PdfPigFiles(byte[] pdf, string password)
    {
        using UglyToad.PdfPig.PdfDocument document = UglyToad.PdfPig.PdfDocument.Open(pdf, new UglyToad.PdfPig.ParsingOptions { Password = password, UseLenientParsing = false });
        Assert.True(document.Advanced.TryGetEmbeddedFiles(out IReadOnlyList<UglyToad.PdfPig.Content.EmbeddedFile>? files), "PdfPig finds no embedded files");
        return [.. files!];
    }

    [Fact]
    public void Encrypted_operation_attachments_round_trip_with_the_password_and_reopen_from_the_encrypted_file()
    {
        byte[] pdf = DocumentOperation.FromBinaryData(SimplePdf())
            .AddAttachment(DataXml())
            .Encrypt(new() { UserPassword = "u", OwnerPassword = "o" })
            .Save();
        byte[] decrypted = Assets.SaveEncrypted("attachment-operation-encrypted.pdf", pdf, "u");
        string path = System.IO.Path.Combine(Assets.OutputDirectory, "attachment-operation-encrypted.pdf");

        // The file specification strings and the embedded file stream are encrypted like every other object.
        string raw = Encoding.Latin1.GetString(pdf);
        Assert.Contains("/Encrypt ", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("(data.xml)", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("(Source data)", raw, StringComparison.Ordinal);
        Assert.Contains("(data.xml)", Encoding.Latin1.GetString(decrypted), StringComparison.Ordinal);
        Assert.Contains("(Source data)", Encoding.Latin1.GetString(decrypted), StringComparison.Ordinal);
        Assert.Equal(1, EmbeddedFileStreams(pdf));

        Assert.Equal(["data.xml"], PdfValidation.QpdfAttachmentKeys(path, "u"));
        Assert.Equal(InvoiceXml, PdfValidation.QpdfAttachment(path, "data.xml", "u"));
        Assert.Equal(InvoiceXml, PdfValidation.QpdfAttachment(path, "data.xml", "o"));
        UglyToad.PdfPig.Content.EmbeddedFile file = Assert.Single(PdfPigFiles(pdf, "u"));
        Assert.Equal("data.xml", file.Name);
        Assert.Equal(InvoiceXml, file.Bytes.ToArray());

        // The encrypted file opens with its password: its attachment is decrypted and kept next to the new one.
        string reopened = System.IO.Path.Combine(Assets.OutputDirectory, "attachment-operation-encrypted-reopened.pdf");
        DocumentOperation.LoadFile(path, "u").AddAttachment(Notes()).Save(reopened);
        byte[] plain = File.ReadAllBytes(reopened);
        PdfValidation.Validate(plain, reopened);
        Assert.DoesNotContain("/Encrypt ", Encoding.Latin1.GetString(plain), StringComparison.Ordinal);
        Assert.Equal(["data.xml", "notes.txt"], PdfValidation.QpdfAttachmentKeys(reopened));
        Assert.Equal(InvoiceXml, PdfValidation.QpdfAttachment(reopened, "data.xml"));
        Assert.Equal(NotesText, PdfValidation.QpdfAttachment(reopened, "notes.txt"));
        Assert.Equal(2, AssociatedFiles(plain).Count);

        // Without the password the encrypted source is refused, attachment or not.
        Assert.Throws<InvalidDataException>(() => DocumentOperation.LoadFile(path).AddAttachment(Notes()).Save());

        // Same input, same bytes.
        Assert.Equal(pdf, DocumentOperation.FromBinaryData(SimplePdf()).AddAttachment(DataXml()).Encrypt(new() { UserPassword = "u", OwnerPassword = "o" }).Save());
    }

    [Fact]
    public void Generated_attachments_are_encrypted_with_the_document()
    {
        DocumentSettings settings = new() { Encryption = new() { UserPassword = "u", OwnerPassword = "o" } };
        settings.Attachments.Add(DataXml());
        byte[] pdf = Document.Create(container => container.Page(page => page.Content().Text("Attachments").FontFamily("Roboto")))
            .WithSettings(settings)
            .GeneratePdf();
        Assets.SaveEncrypted("attachment-generated-encrypted.pdf", pdf, "u");
        string path = System.IO.Path.Combine(Assets.OutputDirectory, "attachment-generated-encrypted.pdf");

        Assert.DoesNotContain("(data.xml)", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
        Assert.Equal(["data.xml"], PdfValidation.QpdfAttachmentKeys(path, "u"));
        Assert.Equal(InvoiceXml, PdfValidation.QpdfAttachment(path, "data.xml", "u"));
        Assert.Equal(InvoiceXml, Assert.Single(PdfPigFiles(pdf, "u")).Bytes.ToArray());

        // The name tree is its own (encrypted) object, not a direct catalog entry PdfPig would read still encrypted.
        Assert.Matches(@"/Type /Catalog [^\n]*/Names \d+ 0 R", Encoding.Latin1.GetString(pdf));
        byte[] reopened = DocumentOperation.FromBinaryData(pdf, "u").Save();
        UglyToad.PdfPig.Content.EmbeddedFile file = Assert.Single(PdfPigFiles(reopened));
        Assert.Equal("data.xml", file.Name);
        Assert.Equal(InvoiceXml, file.Bytes.ToArray());
    }

    [Theory]
    [InlineData(PDFA_Conformance.PDFA_3B)]
    [InlineData(PDFA_Conformance.PDFA_3U)]
    public void PDFA_3_with_attachments_and_encryption_is_refused_before_composing(PDFA_Conformance conformance)
    {
        StrongBox<bool> composed = new();
        Document document = Build([DataXml()], composed, conformance);
        document.GetSettings().Encryption = new() { UserPassword = "u" };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => document.GeneratePdf());
        Assert.Equal("PDF/A (ISO 19005) forbids encryption: set DocumentSettings.PDFA_Conformance to None or remove DocumentSettings.Encryption.", error.Message);
        Assert.False(composed.Value, "Compose ran before the settings were checked");
    }
}
