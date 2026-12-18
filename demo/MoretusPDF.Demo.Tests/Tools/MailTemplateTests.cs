using MoretusPDF.Demo.Documents.Tools;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class MailTemplateTests
{
    private static readonly string[] Headers = ["Name", "City"];

    [Fact]
    public void Fields_are_replaced_by_the_cells_of_the_row()
    {
        MailTemplate template = MailTemplate.Parse("Dear {Name} of {City}!");

        Assert.Equal("Dear Ada of Paris!", template.Expand(Headers, ["Ada", "Paris"]));
        Assert.Equal(["Name", "City"], template.Fields);
    }

    [Fact]
    public void Columns_match_ignoring_case_and_spaces_and_a_field_used_twice_is_listed_once()
    {
        MailTemplate template = MailTemplate.Parse("{ name } {NAME}");

        Assert.Equal(["name"], template.Fields);
        Assert.Equal("Ada Ada", template.Expand(Headers, ["Ada", "Paris"]));
    }

    [Fact]
    public void Doubled_braces_are_literal()
    {
        MailTemplate template = MailTemplate.Parse("Use {{Name}} for {Name}: {{ and }}");

        Assert.Equal("Use {Name} for Ada: { and }", template.Expand(Headers, ["Ada", "Paris"]));
        Assert.Equal(["Name"], template.Fields);
    }

    [Theory]
    [InlineData("open { brace")]
    [InlineData("empty {} braces")]
    [InlineData("lone } brace")]
    [InlineData("nested {a {Name}")]
    public void A_brace_that_forms_no_field_stays_as_text(string text)
    {
        MailTemplate template = MailTemplate.Parse(text);

        Assert.Equal(text.Contains("{Name}", StringComparison.Ordinal) ? ["Name"] : [], template.Fields);
        Assert.Equal(text.Replace("{Name}", "Ada", StringComparison.Ordinal), template.Expand(Headers, ["Ada", "Paris"]));
    }

    [Fact]
    public void Unknown_columns_are_reported_and_kept_visible()
    {
        MailTemplate template = MailTemplate.Parse("{Name} {Phone} {phone} {Zip}");

        Assert.Equal(["Phone", "Zip"], template.MissingColumns(Headers));
        Assert.Equal("Ada {Phone} {phone} {Zip}", template.Expand(Headers, ["Ada", "Paris"]));
    }

    [Fact]
    public void An_empty_cell_or_a_short_row_gives_empty_text_and_values_are_not_reparsed()
    {
        MailTemplate template = MailTemplate.Parse("[{Name}][{City}]");

        Assert.Equal("[][]", template.Expand(Headers, ["", string.Empty]));
        Assert.Equal("[{City}][]", template.Expand(Headers, ["{City}"]));
    }

    [Fact]
    public void Null_and_empty_templates_are_empty()
    {
        Assert.Empty(MailTemplate.Parse(null).Fields);
        Assert.Equal(string.Empty, MailTemplate.Parse(string.Empty).Expand(Headers, ["a", "b"]));
    }
}
