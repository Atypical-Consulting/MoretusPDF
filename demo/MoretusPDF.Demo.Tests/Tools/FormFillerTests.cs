using MoretusPDF.Demo.Documents.Tools;
using MoretusPDF.Fluent;
using MoretusPDF.Operations;
using UglyToad.PdfPig;

namespace MoretusPDF.Demo.Tests.Tools;

/// <summary>The /forms tool: the sample form's fields, a fill round trip, flatten and the refusals, every PDF validated.</summary>
public sealed class FormFillerTests
{
    [Fact]
    public void The_sample_has_one_field_of_each_kind_and_a_read_only_reference()
    {
        byte[] sample = FormSample.Create();
        PdfValidation.Validate(sample, "forms-sample");

        FormRead read = FormFiller.Read(sample);

        Assert.Equal(FormProblem.None, read.Problem);
        Assert.Equal(
            ["reference", "attendee.name", "attendee.email", "attendee.address", "attendee.country", "ticket", "diet", "consent"],
            read.Fields.Select(field => field.Name));
        Dictionary<string, FormField> fields = read.Fields.ToDictionary(field => field.Name);
        Assert.True(fields["reference"].IsReadOnly);
        Assert.False(FormFiller.IsFillable(fields["reference"]));
        Assert.True(fields["attendee.name"].IsRequired);
        Assert.Equal(60, fields["attendee.name"].MaxLength);
        Assert.True(fields["attendee.address"].IsMultiline);
        Assert.Equal(FormFieldType.ComboBox, fields["attendee.country"].Type);
        Assert.Equal(FormSample.Countries, fields["attendee.country"].Options);
        Assert.Equal(FormFieldType.RadioGroup, fields["ticket"].Type);
        Assert.Equal("standard", fields["ticket"].Value);
        Assert.Equal(FormFieldType.ListBox, fields["diet"].Type);
        Assert.Equal(FormFieldType.CheckBox, fields["consent"].Type);
    }

    [Fact]
    public void Only_changed_fillable_values_are_sent_and_a_fill_reads_back()
    {
        byte[] sample = FormSample.Create();
        IReadOnlyList<FormField> fields = FormFiller.Read(sample).Fields;
        Dictionary<string, string> values = new()
        {
            ["reference"] = "changed but read-only",
            ["attendee.name"] = "Zoë Łódź-Ñúñez",
            ["attendee.address"] = "Grote Markt 1\n2000 Antwerpen",
            ["attendee.country"] = "Belgium",
            ["ticket"] = "vip",
            ["diet"] = "Vegan",
            ["consent"] = "Yes",
        };

        Dictionary<string, string> changes = FormFiller.Changes(fields, values);
        byte[] filled = FormFiller.Fill(sample, changes, flatten: false);
        PdfValidation.Validate(filled, "forms-filled");

        Assert.Equal(["attendee.address", "attendee.name", "consent", "diet", "ticket"], changes.Keys.Order(StringComparer.Ordinal));
        Assert.True(filled.AsSpan().StartsWith(sample));
        Dictionary<string, FormField> read = FormFiller.Read(filled).Fields.ToDictionary(field => field.Name);
        Assert.Equal("Zoë Łódź-Ñúñez", read["attendee.name"].Value);
        Assert.Equal("vip", read["ticket"].Value);
        Assert.Equal("Vegan", read["diet"].Value);
        Assert.Equal("Yes", read["consent"].Value);
        Assert.Equal("APD-2027-0042", read["reference"].Value);
    }

    [Fact]
    public void Flatten_draws_the_values_into_the_page_and_leaves_no_fields()
    {
        byte[] sample = FormSample.Create();
        byte[] flattened = FormFiller.Fill(sample, new Dictionary<string, string> { ["attendee.name"] = "Jane Doe" }, flatten: true);
        PdfValidation.Validate(flattened, "forms-flattened");

        Assert.Equal(FormProblem.NoFields, FormFiller.Read(flattened).Problem);
        using PdfDocument document = PdfDocument.Open(flattened);
        Assert.Contains("Jane Doe", document.GetPage(1).Text, StringComparison.Ordinal);
        Assert.Contains("APD-2027-0042", document.GetPage(1).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_without_fields_an_encrypted_file_and_a_damaged_file_say_why()
    {
        byte[] plain = Document.Create(container => container.Page(page => page.Content().Text("No form"))).GeneratePdf();
        byte[] encrypted = DocumentOperation.FromBinaryData(FormSample.Create()).Encrypt(new DocumentOperation.Encryption256Bit { UserPassword = "secret" }).Save();

        Assert.Equal(FormProblem.NoFields, FormFiller.Read(plain).Problem);
        Assert.Equal(FormProblem.Encrypted, FormFiller.Read(encrypted).Problem);
        FormRead damaged = FormFiller.Read("%PDF-1.7 not really"u8.ToArray());
        Assert.Equal(FormProblem.Unreadable, damaged.Problem);
        Assert.False(string.IsNullOrEmpty(damaged.Message));
    }

    [Fact]
    public void An_invalid_value_is_refused_with_the_field_named()
    {
        byte[] sample = FormSample.Create();

        ArgumentException error = Assert.Throws<ArgumentException>(() => FormFiller.Fill(sample, new Dictionary<string, string> { ["attendee.country"] = "Atlantis" }, flatten: false));
        Assert.Contains("attendee.country", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_code_lists_the_values_as_csharp_literals_and_the_flatten_option()
    {
        string code = FormFiller.Code(new Dictionary<string, string> { ["b"] = "two \"quoted\"\nlines", ["a"] = "one" }, flatten: true);

        Assert.Contains("[\"a\"] = \"one\",", code, StringComparison.Ordinal);
        Assert.Contains("[\"b\"] = \"two \\\"quoted\\\"\\nlines\",", code, StringComparison.Ordinal);
        Assert.True(code.IndexOf("[\"a\"]", StringComparison.Ordinal) < code.IndexOf("[\"b\"]", StringComparison.Ordinal));
        Assert.Contains("Flatten = true", code, StringComparison.Ordinal);
        Assert.Contains("PdfForm.GetFields(pdf)", code, StringComparison.Ordinal);
    }
}
