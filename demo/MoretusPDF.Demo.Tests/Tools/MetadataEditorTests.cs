using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Demo.Documents.Tools;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;
using UglyToad.PdfPig;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class MetadataEditorTests
{
    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 18, 9, 30, 0, TimeSpan.Zero);
    }

    /// <summary>Two pages, one link, non-ASCII Info fields, optionally PDF/A-2b (which carries XMP), plus one bookmark.</summary>
    private static byte[] Fixture(bool archival = false)
    {
        byte[] page = Document.Create(container =>
            {
                container.Page(p =>
                {
                    p.Size(PageSizes.A4);
                    p.Margin(2, Unit.Centimetre);
                    p.DefaultTextStyle(style => style.FontFamily(DemoFonts.Roboto));
                    p.Content().Column(column =>
                    {
                        column.Item().Hyperlink("https://example.com/").Text("A link");
                        column.Item().Text("Café ☕");
                    });
                });
                container.Page(p => p.Content().Text("Second").FontFamily(DemoFonts.Roboto));
            })
            .WithMetadata(new DocumentMetadata { Title = "Café œuvre", Author = "Zoë Müller", Subject = "Sujet", Keywords = "a, b", Creator = "Tests", TimeProvider = new FixedTime() })
            .WithSettings(new DocumentSettings { PDFA_Conformance = archival ? PDFA_Conformance.PDFA_2B : PDFA_Conformance.None })
            .GeneratePdf();
        return archival ? page : PdfMerger.Merge(page, [new MergeGroup(null, [page], "Again")]).Pdf;
    }

    private static (int Pages, int Links, int Bookmarks) Structure(byte[] pdf)
    {
        using PdfDocument document = PdfText.Open(pdf);
        int links = document.GetPages().Sum(page => page.GetAnnotations().Count());
        document.TryGetBookmarks(out UglyToad.PdfPig.Outline.Bookmarks? bookmarks);
        return (document.NumberOfPages, links, bookmarks?.GetNodes().Count() ?? 0);
    }

    [Fact]
    public void Read_returns_the_info_fields_with_their_non_ascii_text()
    {
        MetadataView view = MetadataEditor.Read(Fixture());

        Assert.Equal("Café œuvre", view.Fields.Title);
        Assert.Equal("Zoë Müller", view.Fields.Author);
        Assert.Equal("a, b", view.Fields.Keywords);
        Assert.Null(view.PdfAClaim);
        Assert.False(view.IsEmpty);
    }

    [Fact]
    public void Editing_title_and_author_changes_them_and_keeps_the_other_fields()
    {
        byte[] pdf = Fixture();
        MetadataFields edited = MetadataEditor.Read(pdf).Fields with { Title = "Nouveau titre – ✓", Author = "Ada" };

        byte[] result = MetadataEditor.Apply(pdf, edited);

        MetadataFields after = MetadataEditor.Read(result).Fields;
        Assert.Equal("Nouveau titre – ✓", after.Title);
        Assert.Equal("Ada", after.Author);
        Assert.Equal("Sujet", after.Subject);
        Assert.Equal("a, b", after.Keywords);
        Assert.Equal("Tests", after.Creator);
        PdfValidation.Validate(result, "metadata-edited");
    }

    [Fact]
    public void Applying_the_fields_as_they_are_keeps_everything()
    {
        byte[] pdf = Fixture();
        MetadataView before = MetadataEditor.Read(pdf);

        MetadataView after = MetadataEditor.Read(MetadataEditor.Apply(pdf, before.Fields with { Author = "  Zoë Müller " }));

        Assert.Equal(before, after);
    }

    [Fact]
    public void Clearing_a_field_removes_it()
    {
        byte[] pdf = Fixture();
        MetadataFields edited = MetadataEditor.Read(pdf).Fields with { Subject = "  ", Keywords = null };

        MetadataFields after = MetadataEditor.Read(MetadataEditor.Apply(pdf, edited)).Fields;

        Assert.Null(after.Subject);
        Assert.Null(after.Keywords);
        Assert.Equal("Zoë Müller", after.Author);
    }

    [Fact]
    public void Dates_survive_an_edit()
    {
        byte[] pdf = Fixture();
        MetadataView before = MetadataEditor.Read(pdf);

        Assert.NotNull(before.Created);
        MetadataView after = MetadataEditor.Read(MetadataEditor.Apply(pdf, before.Fields with { Title = "x" }));

        Assert.Equal(before.Created, after.Created);
        Assert.Equal(before.Modified, after.Modified);
    }

    [Fact]
    public void Strip_leaves_no_info_and_no_xmp()
    {
        byte[] pdf = Fixture(archival: true);
        Assert.NotNull(MetadataEditor.Read(pdf).PdfAClaim);
        Assert.True(PdfText.ContainsBytes(pdf, "xmpmeta"));

        byte[] result = MetadataEditor.Strip(pdf);

        MetadataView view = MetadataEditor.Read(result);
        Assert.True(view.IsEmpty);
        Assert.Null(view.PdfAClaim);
        Assert.False(PdfText.ContainsBytes(result, "xmpmeta"));
        Assert.False(PdfText.ContainsBytes(result, "/Author"));
        PdfValidation.Validate(result, "metadata-stripped");
    }

    [Fact]
    public void A_pdfa_file_can_be_edited_and_the_result_is_valid()
    {
        byte[] pdf = Fixture(archival: true);

        byte[] result = MetadataEditor.Apply(pdf, MetadataEditor.Read(pdf).Fields with { Title = "Archive" });

        Assert.Equal("Archive", MetadataEditor.Read(result).Fields.Title);
        PdfValidation.Validate(result, "metadata-pdfa-edited");
    }

    [Fact]
    public void Pages_links_and_bookmarks_are_the_same_after_an_edit_and_after_a_strip()
    {
        byte[] pdf = Fixture();
        (int Pages, int Links, int Bookmarks) expected = Structure(pdf);
        Assert.True(expected.Links > 0);
        Assert.True(expected.Bookmarks > 0);

        Assert.Equal(expected, Structure(MetadataEditor.Apply(pdf, new MetadataFields { Title = "Only title" })));
        Assert.Equal(expected, Structure(MetadataEditor.Strip(pdf)));
        Assert.Equal(PdfText.Pages(pdf), PdfText.Pages(MetadataEditor.Strip(pdf)));
    }

    [Fact]
    public void The_output_is_deterministic()
    {
        byte[] pdf = Fixture();
        MetadataFields edited = new() { Title = "T", Author = "A" };

        Assert.Equal(MetadataEditor.Apply(pdf, edited), MetadataEditor.Apply(pdf, edited));
        Assert.Equal(MetadataEditor.Strip(pdf), MetadataEditor.Strip(pdf));
    }

    [Fact]
    public void An_unreadable_or_encrypted_file_is_reported_in_words()
    {
        Assert.Throws<PdfInspectException>(() => MetadataEditor.Read(InspectFixtures.Garbage()));
        Assert.Throws<PdfInspectException>(() => MetadataEditor.Strip(InspectFixtures.Garbage()));
        Assert.Throws<PdfInspectException>(() => MetadataEditor.Apply(InspectFixtures.Encrypted(), new MetadataFields()));
    }

    [Theory]
    [InlineData("D:20261218093000+01'00'", "2026-12-18 09:30")]
    [InlineData("D:20261218", "2026-12-18")]
    [InlineData("not a date", "not a date")]
    [InlineData(null, "")]
    public void Dates_are_shown_in_a_readable_form(string? raw, string expected) => Assert.Equal(expected, MetadataEditor.FormatDate(raw));

    [Fact]
    public void The_code_shows_only_what_changed()
    {
        MetadataFields original = new() { Title = "Old", Author = "Ada", Subject = "S" };

        string code = MetadataEditor.Code(original, new MetadataFields { Title = "New \"quoted\"", Author = "Ada" }, strip: false);

        Assert.Contains("Title = \"New \\\"quoted\\\"\",", code, StringComparison.Ordinal);
        Assert.Contains("Subject = \"\", // removes the entry,", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Author =", code, StringComparison.Ordinal);
        Assert.Contains("ClearAll = true", MetadataEditor.Code(original, original, strip: true), StringComparison.Ordinal);
        Assert.Contains("No field changed", MetadataEditor.Code(original, original, strip: false), StringComparison.Ordinal);
    }
}
