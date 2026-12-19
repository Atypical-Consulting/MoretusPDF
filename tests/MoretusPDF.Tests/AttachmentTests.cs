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
    public void An_xmp_extension_with_other_top_level_content_is_refused(string extension)
    {
        InvalidDataException error = Refused<InvalidDataException>([], PDFA_Conformance.PDFA_2B, extension);
        Assert.Contains("DocumentMetadata.XmpExtension", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ValidExtension)]
    [InlineData(ValidExtension + "<!-- comment -->\n  " + ValidExtension)]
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
    public void Operation_with_a_password_is_not_supported_yet()
    {
        DocumentOperation operation = DocumentOperation.FromBinaryData(SimplePdf(), "secret");

        NotSupportedException error = Assert.Throws<NotSupportedException>(() => operation.Save());
        Assert.Contains("password", error.Message, StringComparison.Ordinal);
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

        // Name tree sorted by encoded key (ASCII before UTF-16BE); /AF in the given order.
        List<int> af = AssociatedFiles(pdf);
        Assert.Equal(3, af.Count);
        string russian = "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes("Счёт.xml")) + ">";
        Assert.Contains($"/EmbeddedFiles << /Names [(a.csv) {af[2]} 0 R (notes \\(draft\\).txt) {af[1]} 0 R {russian} {af[0]} 0 R] >>", raw, StringComparison.Ordinal);

        Assert.StartsWith($"<< /Type /Filespec /F (____.xml) /UF {russian} /AFRelationship /Alternative /EF ", ObjectBody(pdf, af[0]), StringComparison.Ordinal);
        Assert.StartsWith("<< /Type /Filespec /F (notes \\(draft\\).txt) /UF (notes \\(draft\\).txt) /Desc <FEFF", ObjectBody(pdf, af[1]), StringComparison.Ordinal);
        Assert.Contains("/AFRelationship /Unspecified /EF ", ObjectBody(pdf, af[1]), StringComparison.Ordinal);
        Assert.StartsWith("<< /Type /Filespec /F (Donn_es.csv) /UF <FEFF", ObjectBody(pdf, af[2]), StringComparison.Ordinal);
        Assert.Contains("/AFRelationship /Supplement /EF ", ObjectBody(pdf, af[2]), StringComparison.Ordinal);
        Assert.Contains("/Subtype /application#2Fxml ", raw, StringComparison.Ordinal);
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
}
