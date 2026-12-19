using System.Text;
using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.AcroForms;
using UglyToad.PdfPig.AcroForms.Fields;

namespace MoretusPDF.Tests;

/// <summary>
/// Empty signature fields (<c>/FT /Sig</c>) created by <see cref="FormFieldExtensions.SignatureField"/>: the field
/// and widget read back by PdfPig in strict mode, the bordered appearance without text, the absence of
/// <c>/V</c> and <c>/SigFlags</c> before signing, <see cref="PdfForm.GetFields"/> and <see cref="PdfForm.Fill"/>,
/// byte determinism and PDF/A-2b. Every file goes through <see cref="Assets.Save"/> (qpdf).
/// </summary>
public sealed class SignatureFieldTests
{
    [Fact]
    public void A_signature_field_reads_back_in_PdfPig_strict_as_an_empty_signature_field()
    {
        byte[] pdf = Form();
        Assets.Save("signature-field.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false });
        Assert.True(document.TryGetForm(out AcroForm form));
        Dictionary<string, AcroFieldBase> fields = FormFieldOutputTests.Named(form.Fields, string.Empty).ToDictionary(f => f.Name, f => f.Field);
        Assert.Equal(["applicant.name", "approval.signature"], fields.Keys);
        AcroSignatureField signature = Assert.IsType<AcroSignatureField>(fields["approval.signature"]);
        Assert.Equal(AcroFieldType.Signature, signature.FieldType);
        Assert.Equal("Sign here", signature.Information.AlternateName);
        Assert.Equal(2u, signature.FieldFlags);
        Assert.Equal(1, signature.PageNumber);
    }

    [Fact]
    public void The_field_has_no_value_and_its_widget_prints_with_a_bordered_appearance_without_text()
    {
        byte[] pdf = Form();

        string field = FormFieldOutputTests.Field(pdf, "signature");
        Assert.Contains("/FT /Sig", field, StringComparison.Ordinal);
        Assert.DoesNotContain("/V ", field, StringComparison.Ordinal);
        Assert.DoesNotContain("/DA ", field, StringComparison.Ordinal);
        Assert.Contains("/Subtype /Widget", field, StringComparison.Ordinal);
        Assert.Contains(" /F 4 ", field, StringComparison.Ordinal);
        Assert.DoesNotContain("/AS ", field, StringComparison.Ordinal);

        Dictionary<int, string> objects = Typography.Objects(pdf);
        int normal = FormFieldOutputTests.Reference(field, "N");
        Assert.Contains("/Subtype /Form", objects[normal], StringComparison.Ordinal);
        string content = Encoding.ASCII.GetString(Typography.Stream(pdf, normal));
        Assert.Contains(" re\nS\n", content, StringComparison.Ordinal);
        Assert.Contains("0.5 w", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Tf", content, StringComparison.Ordinal);
        Assert.DoesNotContain("BT", content, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unsigned_form_writes_no_SigFlags()
    {
        byte[] pdf = Form();
        byte[] alone = Build(c => c.SignatureField("signature"));
        Assets.Save("signature-field-alone.pdf", alone);

        Assert.DoesNotContain("/SigFlags", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
        string acroForm = AcroFormDictionary(alone);
        Assert.DoesNotContain("/SigFlags", acroForm, StringComparison.Ordinal);
        Assert.DoesNotContain("NeedAppearances", acroForm, StringComparison.Ordinal);
        Assert.DoesNotContain("/DR", acroForm, StringComparison.Ordinal);
    }

    [Fact]
    public void GetFields_reports_a_signature_field_without_a_value()
    {
        IReadOnlyList<FormField> fields = PdfForm.GetFields(Form());

        Assert.Equal(["applicant.name", "approval.signature"], fields.Select(f => f.Name));
        FormField signature = fields[1];
        Assert.Equal(FormFieldType.Signature, signature.Type);
        Assert.Null(signature.Value);
        Assert.Empty(signature.Options);
        Assert.True(signature.IsRequired);
        Assert.False(signature.IsReadOnly);
        Assert.Equal(1, signature.PageNumber);
    }

    [Fact]
    public void Fill_refuses_a_signature_field_naming_it_and_fills_the_other_fields()
    {
        byte[] pdf = Form();

        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            PdfForm.Fill(pdf, new Dictionary<string, string> { ["approval.signature"] = "Jane" }));
        Assert.Contains("'approval.signature'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("signature field", exception.Message, StringComparison.Ordinal);

        byte[] filled = PdfForm.Fill(pdf, new Dictionary<string, string> { ["applicant.name"] = "John Smith" });
        Assets.Save("signature-field-filled.pdf", filled);
        IReadOnlyList<FormField> fields = PdfForm.GetFields(filled);
        Assert.Equal("John Smith", fields[0].Value);
        Assert.Equal(FormFieldType.Signature, fields[1].Type);
        Assert.Null(fields[1].Value);
    }

    [Fact]
    public void A_signature_field_name_used_by_another_field_type_is_refused()
    {
        DocumentComposeException exception = Assert.Throws<DocumentComposeException>(() => Build(c => c.Column(column =>
        {
            column.Item().TextField("x");
            column.Item().SignatureField("x");
        })));
        Assert.Contains("'x' is drawn both as a text field and as a signature field", exception.Message, StringComparison.Ordinal);

        exception = Assert.Throws<DocumentComposeException>(() => Build(c => c.Column(column =>
        {
            column.Item().SignatureField("approval");
            column.Item().SignatureField("approval.signature");
        })));
        Assert.Contains("'approval' is used both as a field and as the parent of 'approval.signature'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_form_with_a_signature_field_generated_twice_is_byte_identical() =>
        Assert.Equal(Form(), Form());

    [Fact]
    public void A_PDFA_2B_document_with_a_signature_field_is_valid()
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
            {
                page.Size(300, 400);
                page.Margin(20);
                page.DefaultTextStyle(style => style.FontFamily("Roboto"));
                page.Content().Column(column =>
                {
                    column.Spacing(6);
                    column.Item().TextField("applicant.name").Value("Jane Doe");
                    column.Item().Height(50).SignatureField("approval.signature").Tooltip("Sign here");
                });
            }))
            .WithMetadata(new DocumentMetadata { Title = "Signature field", TimeProvider = new FixedClock(Typography.Now) })
            .WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_2B })
            .GeneratePdf();
        Assets.Save("pdfa-signature-field.pdf", pdf);

        string text = Encoding.Latin1.GetString(pdf);
        Assert.DoesNotContain("/NeedAppearances", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/SigFlags", text, StringComparison.Ordinal);
        string field = FormFieldOutputTests.Field(pdf, "signature");
        Assert.Contains(" /F 4 ", field, StringComparison.Ordinal);
        Assert.Contains("/AP << /N ", field, StringComparison.Ordinal);
        Assert.Empty(PdfValidation.CheckPdfA(pdf, "2b"));
    }

    /// <summary>A text field and a required signature field with a tooltip, on one page.</summary>
    private static byte[] Form() => Build(c => c.Column(column =>
    {
        column.Spacing(6);
        column.Item().TextField("applicant.name").Value("Jane Doe");
        column.Item().Height(50).SignatureField("approval.signature").Tooltip("Sign here").Required();
    }));

    private static byte[] Build(Action<IContainer> content) =>
        Document.Create(container => container.Page(page =>
            {
                page.Size(300, 400);
                page.Margin(20);
                page.Content().Element(content);
            }))
            .WithMetadata(new DocumentMetadata { TimeProvider = new FixedClock(Typography.Now) })
            .GeneratePdf();

    private static string AcroFormDictionary(byte[] pdf)
    {
        Dictionary<int, string> objects = Typography.Objects(pdf);
        string catalog = objects.Values.Single(o => o.Contains("/Type /Catalog", StringComparison.Ordinal));
        return objects[FormFieldOutputTests.Reference(catalog, "AcroForm")];
    }
}
