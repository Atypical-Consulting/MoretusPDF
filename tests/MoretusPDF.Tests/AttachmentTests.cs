using System.Runtime.CompilerServices;
using System.Text;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using static MoretusPDF.Fluent.DocumentOperation;

namespace MoretusPDF.Tests;

public sealed class AttachmentTests
{
    private static readonly byte[] Xml = Encoding.UTF8.GetBytes("<invoice/>");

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
}
