using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;
using MoretusPDF.Pdf;
using MoretusPDF.Pdf.Security;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;

namespace MoretusPDF.Tests;

/// <summary>
/// PdfWriter encryption: the string tokenizer that finds and decodes every string of an object, the stream
/// storage that writes /Length after encryption (and the unencrypted bytes unchanged), and whole documents
/// encrypted through DocumentSettings.Encryption and MergeOptions.Encryption, checked with qpdf and PdfPig.
/// </summary>
public sealed partial class WriterEncryptionTests
{
    private static readonly EncryptionOptions Passwords = new() { UserPassword = "u", OwnerPassword = "o" };

    private const string Logo =
        """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 50"><rect width="100" height="50" fill="#0055aa"/><circle cx="50" cy="25" r="20" fill="#ffcc00"/></svg>""";

    [Theory]
    [InlineData("(abc)", "<616263>")]
    [InlineData("(a(b)c)", "<6128622963>")]
    [InlineData("(a(b(c))d)", "<6128622863292964>")]
    [InlineData(@"(a\)b)", "<612962>")]
    [InlineData(@"(a\(b)", "<612862>")]
    [InlineData(@"(a\\b)", "<615C62>")]
    [InlineData(@"(\053)", "<2B>")]
    [InlineData(@"(\53x)", "<2B78>")]
    [InlineData(@"(\0053)", "<0533>")]
    [InlineData(@"(\7)", "<07>")]
    [InlineData(@"(\777)", "<FF>")]
    [InlineData(@"(\n\r\t\b\f)", "<0A0D09080C>")]
    [InlineData(@"(\q)", "<71>")]
    [InlineData("(ab\\\ncd)", "<61626364>")]
    [InlineData("(ab\\\r\ncd)", "<61626364>")]
    [InlineData("(ab\\\rcd)", "<61626364>")]
    [InlineData("(a\r\nb)", "<610A62>")]
    [InlineData("(a\rb)", "<610A62>")]
    [InlineData("(a\nb)", "<610A62>")]
    [InlineData("(50% off)", "<353025206F6666>")]
    [InlineData("()", "<>")]
    [InlineData("<48 65\n6C\t6c 6F>", "<48656C6C6F>")]
    [InlineData("<ABC>", "<ABC0>")]
    [InlineData("<a>", "<A0>")]
    [InlineData("<>", "<>")]
    public void Strings_are_decoded_to_their_bytes(string body, string expected)
    {
        Assert.Equal(expected, Rewritten(body));
    }

    [Theory]
    [InlineData("<< /A (x) >>", "<< /A <78> >>")]
    [InlineData("<</A(x)>>", "<</A<78>>>")]
    [InlineData("<< /A << /B <78> >> >>", "<< /A << /B <78> >> >>")]
    [InlineData("[(a) <62> 1 0 R /N]", "[<61> <62> 1 0 R /N]")]
    [InlineData("/A#28 (x)", "/A#28 <78>")]
    [InlineData("/A#29#3C(x)", "/A#29#3C<78>")]
    [InlineData("% (not a string) <ab\n(x)", "% (not a string) <ab\n<78>")]
    [InlineData("<< /Type /Page /Count 3 /Kids [4 0 R] >>", "<< /Type /Page /Count 3 /Kids [4 0 R] >>")]
    [InlineData("null", "null")]
    public void Only_string_tokens_are_rewritten(string body, string expected)
    {
        Assert.Equal(expected, Rewritten(body));
    }

    [Fact]
    public void Strings_are_transformed_in_writing_order()
    {
        List<string> seen = [];
        ObjectStrings.Rewrite("<< /A (first) /B [<7365636F6E64> (th(i)rd)] >>"u8, bytes =>
        {
            seen.Add(Encoding.Latin1.GetString(bytes));
            return [];
        });

        Assert.Equal(["first", "second", "th(i)rd"], seen);
    }

    [Theory]
    [InlineData("(abc")]
    [InlineData("(a(b)")]
    [InlineData("(abc\\")]
    [InlineData("<414")]
    [InlineData("<41G1>")]
    public void A_malformed_string_throws(string body)
    {
        Assert.Throws<InvalidDataException>(() => ObjectStrings.Rewrite(Encoding.Latin1.GetBytes(body), bytes => bytes));
    }

    [Theory]
    [InlineData("<< /Type /Metadata /Subtype /XML", true)]
    [InlineData("<</Type/Metadata/Subtype/XML", true)]
    [InlineData("<< /Subtype /XML /Type /Metadata", true)]
    [InlineData("<< /Type /MetadataX", false)]
    [InlineData("<< /Type /XObject /Subtype /Form", false)]
    public void Metadata_streams_are_recognised(string dictionary, bool expected)
    {
        Assert.Equal(expected, ObjectStrings.IsMetadata(Encoding.Latin1.GetBytes(dictionary)));
    }

    [Fact]
    public void Unencrypted_streams_keep_both_length_spellings()
    {
        PdfWriter writer = new();
        int catalog = writer.Add("<< /Type /Catalog >>");
        writer.SetStream(writer.Reserve(), " /N 1", "abc"u8, compress: false);
        writer.SetEncodedStream(writer.Reserve(), "<< /N 2", "de"u8.ToArray(), " >>");
        string pdf = Encoding.Latin1.GetString(writer.Finish(catalog, infoId: null));

        Assert.Contains("2 0 obj\n<< /N 1 /Length 3>>\nstream\nabc\nendstream\nendobj\n", pdf, StringComparison.Ordinal);
        Assert.Contains("3 0 obj\n<< /N 2 /Length 2 >>\nstream\nde\nendstream\nendobj\n", pdf, StringComparison.Ordinal);
        Assert.DoesNotContain("/Encrypt", pdf, StringComparison.Ordinal);
        Assert.Contains("trailer\n<< /Size 4 /Root 1 0 R /ID [<", pdf, StringComparison.Ordinal);
    }

    [Fact]
    public void Encryption_rewrites_strings_and_streams_and_appends_the_encrypt_dictionary()
    {
        PdfWriter writer = new();
        int catalog = writer.Reserve();
        int content = writer.AddStream(string.Empty, "BT ET"u8);
        int info = writer.Add("<< /Title (Secret title) >>");
        writer.Set(catalog, $"<< /Type /Catalog{StandardSecurityHandler.CatalogEntry} >>");
        string pdf = Encoding.Latin1.GetString(writer.Finish(catalog, info, Passwords));

        Assert.DoesNotContain("Secret title", pdf, StringComparison.Ordinal);
        Assert.Matches(@"3 0 obj\n<< /Title <[0-9A-F]{64}> >>\nendobj", pdf);           // IV + one padded block
        Assert.Contains($"{content} 0 obj\n<< /Filter /FlateDecode /Length ", pdf, StringComparison.Ordinal);
        Assert.Contains("4 0 obj\n<< /Filter /Standard /V 5 /R 6", pdf, StringComparison.Ordinal);
        Assert.Contains("trailer\n<< /Size 5 /Root 1 0 R /Info 3 0 R /Encrypt 4 0 R /ID [<", pdf, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Metadata_stays_in_clear_only_when_metadata_is_not_encrypted(bool encryptMetadata)
    {
        string xmp = "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>";
        PdfWriter writer = new();
        int catalog = writer.Reserve();
        int pages = writer.Reserve();
        int content = writer.AddStream(string.Empty, "0 0 m 10 10 l S"u8);
        int page = writer.Add($"<< /Type /Page /Parent {pages} 0 R /MediaBox [0 0 100 100] /Resources << >> /Contents {content} 0 R >>");
        writer.Set(pages, $"<< /Type /Pages /Kids [{page} 0 R] /Count 1 >>");
        int metadata = writer.AddStream(" /Type /Metadata /Subtype /XML", Encoding.UTF8.GetBytes(xmp), compress: false);
        writer.Set(catalog, $"<< /Type /Catalog /Pages {pages} 0 R /Metadata {metadata} 0 R{StandardSecurityHandler.CatalogEntry} >>");
        byte[] pdf = writer.Finish(catalog, writer.Add("<< /Title (Metadata) >>"), Passwords with { EncryptMetadata = encryptMetadata });

        Assert.Equal(!encryptMetadata, Encoding.Latin1.GetString(pdf).Contains(xmp, StringComparison.Ordinal));
        Directory.CreateDirectory(Assets.OutputDirectory);
        string path = Assets.Pending(Path.Combine(Assets.OutputDirectory, $"writer-encryption-metadata-{encryptMetadata}.pdf"));
        File.WriteAllBytes(path, pdf);
        try
        {
            PdfValidation.QpdfCheck(path, "u");
            Assert.Contains(xmp, PdfValidation.Qpdf("--password=u", $"--show-object={metadata}", "--filtered-stream-data", path).Output, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void An_encrypted_document_opens_with_either_password_and_matches_the_plain_one()
    {
        byte[] plain = Sample().GeneratePdf();
        byte[] encrypted = Sample(Encryption()).GeneratePdf();

        string text = Encoding.Latin1.GetString(encrypted);
        Assert.Contains("/Encrypt ", text, StringComparison.Ordinal);
        Assert.Contains(StandardSecurityHandler.CatalogEntry, text, StringComparison.Ordinal);
        Assert.DoesNotContain("example.org", text, StringComparison.Ordinal);
        Assert.DoesNotContain("(chapter", text, StringComparison.Ordinal);

        byte[] decrypted = Assets.SaveEncrypted("writer-encryption.pdf", encrypted, "u");
        string path = Path.Combine(Assets.OutputDirectory, "writer-encryption.pdf");
        PdfValidation.QpdfCheck(path, "o");
        Assert.NotEqual(0, PdfValidation.Qpdf("--check", "--password=wrong", path).ExitCode);
        Assert.Equal(0, PdfValidation.QpdfRequiresPassword(path));
        Assert.Contains("R = 6", PdfValidation.QpdfShowEncryption(path, "o"), StringComparison.Ordinal);

        Assert.Equal(Pdf.PageTexts(plain), Pdf.PageTexts(decrypted));
        using (PdfDocument document = PdfDocument.Open(decrypted))
        {
            Assert.Equal("Rapport Ærø — 日本", document.Information.Title);
            Assert.Equal("Zoë Ångström", document.Information.Author);
        }

        using (PdfDocument document = PdfDocument.Open(encrypted, new ParsingOptions { Password = "u", UseLenientParsing = false }))
        {
            Assert.Equal(Pdf.PageTexts(plain), [.. document.GetPages().Select(page => page.Text)]);
            Assert.Equal("Rapport Ærø — 日本", document.Information.Title);
            Assert.Equal("https://example.org/encrypted", Assert.Single(document.GetPage(1).GetHyperlinks()).Uri);
        }

        Assert.Throws<PdfDocumentEncryptedException>(() =>
        {
            using PdfDocument document = PdfDocument.Open(encrypted, new ParsingOptions { UseLenientParsing = false });
            _ = document.NumberOfPages;
        });
    }

    [Fact]
    public void Encrypted_output_is_deterministic_and_does_not_depend_on_the_aes_implementation()
    {
        byte[] first = Sample(Encryption()).GeneratePdf();
        byte[] second = Sample(Encryption()).GeneratePdf();
        byte[] managed;
        using (AesCipher.ForceManaged())
        {
            managed = Sample(Encryption()).GeneratePdf();
        }

        Assert.Equal(first, second);
        Assert.Equal(first, managed);
        Assert.NotEqual(first, Sample(Encryption(user: "v")).GeneratePdf());
    }

    [Fact]
    public void A_caller_randomness_source_is_drawn_in_writing_order()
    {
        byte[] first = Sample(Encryption(randomness: new CountingRandom())).GeneratePdf();
        byte[] second = Sample(Encryption(randomness: new CountingRandom())).GeneratePdf();

        Assert.Equal(first, second);
        Assert.NotEqual(first, Sample(Encryption()).GeneratePdf());
        byte[] decrypted = Assets.SaveEncrypted("writer-encryption-randomness.pdf", first, "o");
        Assert.Equal(Pdf.PageTexts(Sample().GeneratePdf()), Pdf.PageTexts(decrypted));
    }

    [Fact]
    public void A_merge_result_is_encrypted_with_its_imported_streams()
    {
        byte[] source = Sample().GeneratePdf();
        byte[] plain = PdfMerger.Merge(source, [new MergeGroup(null, [source], "Again")], new MergeOptions()).Pdf;
        byte[] encrypted = PdfMerger.Merge(source, [new MergeGroup(null, [source], "Again")], new MergeOptions { Encryption = Encryption() }).Pdf;

        Assert.DoesNotContain("/Encrypt", Encoding.Latin1.GetString(plain), StringComparison.Ordinal);
        Assert.Contains(StandardSecurityHandler.CatalogEntry, Encoding.Latin1.GetString(encrypted), StringComparison.Ordinal);
        byte[] decrypted = Assets.SaveEncrypted("writer-encryption-merge.pdf", encrypted, "u");
        Assert.Equal(Pdf.PageTexts(plain), Pdf.PageTexts(decrypted));

        using PdfDocument document = PdfDocument.Open(encrypted, new ParsingOptions { Password = "o", UseLenientParsing = false });
        Assert.Equal(Pdf.PageTexts(plain), [.. document.GetPages().Select(page => page.Text)]);
    }

    [Fact]
    public void Unencrypted_imported_streams_keep_the_importer_length_spelling()
    {
        byte[] source = Sample().GeneratePdf();
        byte[] merged = PdfMerger.Merge(source, [new MergeGroup(null, [source], "Again")], new MergeOptions()).Pdf;
        string pdf = Encoding.Latin1.GetString(merged);

        // The importer closes an imported stream dictionary with " >>" after /Length, so a change of that spelling fails here.
        Assert.Matches(ImportedStream(), pdf);
        Assert.True(ImportedStream().Count(pdf) >= Pdf.PageTexts(merged).Count, "every imported page brings at least its content stream");
        Assert.DoesNotContain("/Encrypt", pdf, StringComparison.Ordinal);
        PdfValidation.Validate(merged);
    }

    /// <summary>Two pages: a hyperlink, a section link to a named destination on page 2, an SVG, and non-ASCII metadata.</summary>
    private static Document Sample(DocumentOperation.Encryption256Bit? encryption = null) => Document.Create(container => container.Page(page =>
    {
        page.Size(PageSizes.A5);
        page.Margin(30);
        page.Content().Column(column =>
        {
            column.Item().Text(text =>
            {
                text.Span("Encrypted report, see ");
                text.Hyperlink("the website", "https://example.org/encrypted");
                text.Span(" (and parentheses \\ backslashes).");
            });
            column.Item().SectionLink("chapter").Text("Go to the chapter");
            column.Item().Width(120).Svg(Logo);
            column.Item().PageBreak();
            column.Item().Section("chapter").Text("The chapter, on page 2.");
        });
        page.Footer().AlignCenter().Text(text =>
        {
            text.CurrentPageNumber();
            text.Span(" / ");
            text.TotalPages();
        });
    }))
    .WithMetadata(new DocumentMetadata
    {
        Title = "Rapport Ærø — 日本",
        Author = "Zoë Ångström",
        Subject = "(unbalanced \\ subject",
        TimeProvider = new FixedClock(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero)),
    })
    .WithSettings(new DocumentSettings { Encryption = encryption });

    /// <summary>The public settings matching <see cref="Passwords"/>.</summary>
    private static DocumentOperation.Encryption256Bit Encryption(string user = "u", RandomNumberGenerator? randomness = null) =>
        new() { UserPassword = user, OwnerPassword = "o", Randomness = randomness };

    private static string Rewritten(string body) =>
        Encoding.Latin1.GetString(ObjectStrings.Rewrite(Encoding.Latin1.GetBytes(body), bytes => bytes));

    /// <summary>A deterministic source: 0, 1, 2, … 255, 0, …</summary>
    private sealed class CountingRandom : RandomNumberGenerator
    {
        private byte next;

        public override void GetBytes(byte[] data)
        {
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = next++;
            }
        }
    }

    /// <summary>An unencrypted stream copied by the importer: its dictionary ends with "/Length n >>" (a space before ">>").</summary>
    [GeneratedRegex(@"/Length \d+ >>\nstream\n")]
    private static partial Regex ImportedStream();
}
