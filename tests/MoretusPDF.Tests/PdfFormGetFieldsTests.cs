using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.AcroForms.Fields;
using static MoretusPDF.Tests.FormFillSupport;

namespace MoretusPDF.Tests;

/// <summary>
/// <see cref="PdfForm.GetFields"/> on generated forms, the IRS corpus forms and hand-built files:
/// fully qualified names, types, values, options, flags and page numbers.
/// </summary>
public sealed class PdfFormGetFieldsTests
{
    [Fact]
    public void A_generated_form_lists_every_field_with_its_type_value_options_flags_and_page()
    {
        IReadOnlyList<FormField> fields = PdfForm.GetFields(GeneratedForm());

        Assert.Equal(["applicant.name", "applicant.address", "reference", "country", "city", "consent", "plan", "language"], fields.Select(f => f.Name));
        FormField name = fields[0];
        Assert.Equal(FormFieldType.Text, name.Type);
        Assert.Equal("Jane Doe", name.Value);
        Assert.Equal(60, name.MaxLength);
        Assert.True(name.IsRequired);
        Assert.False(name.IsReadOnly);
        Assert.False(name.IsMultiline);
        Assert.Empty(name.Options);
        Assert.Equal(1, name.PageNumber);

        Assert.True(fields[1].IsMultiline);
        Assert.Null(fields[1].MaxLength);
        Assert.True(fields[2].IsReadOnly);
        Assert.Equal("REF-42", fields[2].Value);

        Assert.Equal(FormFieldType.ComboBox, fields[3].Type);
        Assert.Equal(["Belgium", "France", "Netherlands"], fields[3].Options);
        Assert.Equal("France", fields[3].Value);
        Assert.Equal(FormFieldType.ComboBox, fields[4].Type);

        Assert.Equal(FormFieldType.CheckBox, fields[5].Type);
        Assert.Equal(["Yes"], fields[5].Options);
        Assert.Equal("Yes", fields[5].Value);

        Assert.Equal(FormFieldType.RadioGroup, fields[6].Type);
        Assert.Equal(["basic", "premium"], fields[6].Options);
        Assert.Equal("basic", fields[6].Value);

        Assert.Equal(FormFieldType.ListBox, fields[7].Type);
        Assert.Equal(["EN", "FR", "NL", "DE", "ES", "IT"], fields[7].Options);
        Assert.Equal("EN", fields[7].Value);
        Assert.Equal(2, fields[7].PageNumber);
    }

    [Theory]
    [InlineData("Corpus/f1040.pdf")]
    [InlineData("Corpus/fw4.pdf")]
    public void The_corpus_forms_list_the_fields_PdfPig_strict_reads(string file)
    {
        byte[] pdf = Assets.Read(file);

        IReadOnlyList<FormField> fields = PdfForm.GetFields(pdf);

        Dictionary<string, AcroFieldBase> pig = PigFields(pdf, out PdfDocument document);
        using (document)
        {
            Assert.Equal(pig.Keys.Order(StringComparer.Ordinal), fields.Select(f => f.Name).Order(StringComparer.Ordinal));
        }

        Assert.All(fields, field => Assert.True(field.PageNumber >= 1));
        Assert.All(fields, field => Assert.Contains(field.Type, new[] { FormFieldType.Text, FormFieldType.CheckBox }));
        FormField box = fields.First(f => f.Type == FormFieldType.CheckBox);
        Assert.Equal("Off", box.Value);
        Assert.Single(box.Options);
        Assert.Contains(fields, f => f.MaxLength is not null);
    }

    [Fact]
    public void Push_buttons_signatures_and_inherited_entries_are_read_from_the_raw_tree()
    {
        string[] kids =
        [
            "<< /Kids [15 0 R 16 0 R] /T (group) /FT /Tx /Ff 3 /MaxLen 5 /V (abc) >>",
            "<< /Type /Annot /Subtype /Widget /Parent 14 0 R /T (a) /Rect [0 0 10 10] /P 3 0 R >>",
            "<< /Parent 14 0 R /T (orphan) >>",
            "<< /Type /Annot /Subtype /Widget /FT /Ch /T (pairs) /Opt [[(e1) (Shown one)] (plain) [(only)]] /V [(e1)] /Rect [0 0 10 10] >>",
        ];
        byte[] pdf = HandForm(
            acroFormExtra: " /AcroForm << /Fields [5 0 R 6 0 R 7 0 R 14 0 R 17 0 R 14 0 R] >>",
            extraObjects: kids);

        IReadOnlyList<FormField> fields = PdfForm.GetFields(pdf);

        Assert.Equal(["name", "push", "sig", "group.a", "group.orphan", "pairs"], fields.Select(f => f.Name));
        Assert.Equal(FormFieldType.PushButton, fields[1].Type);
        Assert.Null(fields[1].Value);
        Assert.Equal(FormFieldType.Signature, fields[2].Type);
        FormField inherited = fields[3];
        Assert.Equal((FormFieldType.Text, "abc", 5, true, true), (inherited.Type, inherited.Value, inherited.MaxLength, inherited.IsReadOnly, inherited.IsRequired));
        Assert.Equal(1, inherited.PageNumber);
        Assert.Null(fields[4].PageNumber);
        FormField pairs = fields[5];
        Assert.Equal(FormFieldType.ListBox, pairs.Type);
        Assert.Equal(["e1", "plain"], pairs.Options);
        Assert.Equal("e1", pairs.Value);
        Assert.Null(pairs.PageNumber);
    }

    [Fact]
    public void A_document_without_a_form_has_no_fields()
    {
        byte[] pdf = HandPdf.Build("<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [] /Count 0 >>");

        Assert.Empty(PdfForm.GetFields(pdf));
    }

    [Fact]
    public void Unreadable_and_encrypted_files_are_refused()
    {
        Assert.Throws<ArgumentNullException>(() => PdfForm.GetFields(null!));
        Assert.Throws<InvalidDataException>(() => PdfForm.GetFields("not a pdf"u8.ToArray()));
        Assert.Throws<NotSupportedException>(() => PdfForm.GetFields(Assets.Read("Corpus/encrypted-aes256-nouserpw.pdf")));
    }

    [Fact]
    public void An_encrypted_generated_form_reads_with_its_password_and_fill_refuses_it()
    {
        DocumentOperation.Encryption256Bit encryption = new() { UserPassword = "u", OwnerPassword = "o" };
        byte[] encrypted = Document.Create(container => container.Page(page =>
        {
            page.Size(300, 200);
            page.Margin(20);
            page.Content().Column(column =>
            {
                column.Item().TextField("name").Value("Jane Doe");
                column.Item().CheckBox("consent").Checked();
            });
        }))
        .WithMetadata(new DocumentMetadata { TimeProvider = new FixedClock(Typography.Now) })
        .WithSettings(new DocumentSettings { Encryption = encryption })
        .GeneratePdf();

        byte[] decrypted = Assets.SaveEncrypted("form-encrypted.pdf", encrypted, "u");

        Dictionary<string, string?> values = PdfForm.GetFields(decrypted).ToDictionary(field => field.Name, field => field.Value);
        Assert.Equal("Jane Doe", values["name"]);
        Assert.Equal("Yes", values["consent"]);
        Assert.Throws<NotSupportedException>(() => PdfForm.GetFields(encrypted));
        Assert.Throws<NotSupportedException>(() => PdfForm.Fill(encrypted, new Dictionary<string, string> { ["name"] = "x" }));
    }
}
