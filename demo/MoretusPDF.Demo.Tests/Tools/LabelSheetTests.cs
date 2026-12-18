using MoretusPDF.Demo.Documents.Tools;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class LabelSheetTests
{
    private const double PointsPerMillimetre = 72 / 25.4;

    private static LabelOutcome Create(LabelData data, LabelOptions options)
    {
        LabelOutcome outcome = LabelSheet.Create(data, options);
        PdfValidation.Validate(outcome.Pdf, $"labels-{Guid.NewGuid():N}");
        return outcome;
    }

    private static LabelData Names(int count) => new(["Name", "City"], [.. Enumerable.Range(1, count).Select(i => (IReadOnlyList<string>)[$"Person{i}", $"City{i}"])]);

    private static LabelOptions Options(string id = "3x8", string text = "{Name}", string qr = "", int start = 1) => new()
    {
        Template = LabelTemplates.Find(id)!,
        TextTemplate = text,
        QrTemplate = qr,
        StartPosition = start,
    };

    /// <summary>Where the word is, in millimetres from the top-left corner of its page.</summary>
    private static (double X, double Y) Position(Word word, Page page) =>
        (word.BoundingBox.Left / PointsPerMillimetre, (page.Height - word.BoundingBox.Top) / PointsPerMillimetre);

    private static Word Find(Page page, string text) => page.GetWords().Single(word => word.Text == text);

    [Fact]
    public void Twenty_five_rows_fill_a_3x8_sheet_and_start_a_second()
    {
        LabelOutcome outcome = Create(Names(25), Options());

        Assert.Equal(25, outcome.LabelCount);
        Assert.Equal(2, outcome.SheetCount);
        using PdfDocument document = PdfText.Open(outcome.Pdf);
        Page[] pages = [.. document.GetPages()];
        Assert.Equal(2, pages.Length);
        Assert.Equal(24, pages[0].GetWords().Count());
        Assert.Equal(["Person25"], pages[1].GetWords().Select(word => word.Text));
        Assert.All(pages, page => Assert.Equal(595.28, page.Width, 0.5)); // A4
    }

    [Fact]
    public void Every_label_sits_in_its_own_slot()
    {
        LabelTemplate template = LabelTemplates.Find("3x8")!;
        LabelOutcome outcome = Create(Names(24), Options());

        using PdfDocument document = PdfText.Open(outcome.Pdf);
        Page page = document.GetPages().Single();
        for (int i = 0; i < 24; i++)
        {
            LabelSlot slot = template.Slot(i);
            (double x, double y) = Position(Find(page, $"Person{i + 1}"), page);
            Assert.InRange(x, slot.X + 1.5, slot.X + 2.6); // the 2 mm padding
            Assert.InRange(y, slot.Y, slot.Bottom - 2);
        }
    }

    [Fact]
    public void The_start_position_skips_the_first_slots()
    {
        LabelTemplate template = LabelTemplates.Find("3x8")!;
        LabelOutcome outcome = Create(Names(3), Options(start: 5));

        using PdfDocument document = PdfText.Open(outcome.Pdf);
        Page page = document.GetPages().Single();
        for (int i = 0; i < 3; i++)
        {
            LabelSlot slot = template.Slot(4 + i);
            (double x, double y) = Position(Find(page, $"Person{i + 1}"), page);
            Assert.InRange(x, slot.X + 1.5, slot.X + 2.6);
            Assert.InRange(y, slot.Y, slot.Bottom);
        }

        Assert.Equal(3, page.GetWords().Count());
    }

    [Fact]
    public void A_start_position_late_on_the_sheet_pushes_the_rest_to_the_next()
    {
        LabelOutcome outcome = Create(Names(3), Options(start: 23)); // slots 23 and 24 on sheet one, the third label on sheet two

        Assert.Equal(2, outcome.SheetCount);
        Assert.Equal(["Person3"], PdfText.Pages(outcome.Pdf)[1].Split('\n').Select(line => line.Trim()));
    }

    [Fact]
    public void Fields_are_replaced_in_any_case_and_lines_are_kept()
    {
        LabelOutcome outcome = Create(Names(1), Options(text: "{name}\n{ CITY }"));

        Assert.Empty(outcome.MissingFields);
        string text = PdfText.All(outcome.Pdf);
        Assert.Contains("Person1", text, StringComparison.Ordinal);
        Assert.Contains("City1", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("Person1", StringComparison.Ordinal) < text.IndexOf("City1", StringComparison.Ordinal));
    }

    [Fact]
    public void A_field_that_names_no_column_is_reported_once_and_left_as_typed()
    {
        LabelOutcome outcome = Create(Names(3), Options(text: "{Name} {Phone}", qr: "tel:{Phone}"));

        Assert.Equal(["Phone"], outcome.MissingFields);
        Assert.Contains("{Phone}", PdfText.All(outcome.Pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void A_qr_code_is_one_vector_path_inside_its_label()
    {
        LabelTemplate template = LabelTemplates.Find("3x8")!;
        LabelOutcome outcome = Create(Names(1), Options(text: "{Name}", qr: "https://example.com/{Name}"));

        Assert.Empty(outcome.QrProblems);
        using PdfDocument document = PdfText.Open(outcome.Pdf);
        Page page = document.GetPages().Single();
        Assert.Empty(page.GetImages());
        Assert.NotEmpty(page.Paths);
        LabelSlot slot = template.Slot(0);
        foreach (PdfPath path in page.Paths)
        {
            PdfRectangle box = path.GetBoundingRectangle()!.Value;
            Assert.InRange(box.Left / PointsPerMillimetre, slot.X + (slot.Width / 2) - 0.2, slot.Right);
            Assert.InRange((page.Height - box.Top) / PointsPerMillimetre, slot.Y, slot.Bottom);
        }

        Assert.Contains("Person1", page.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_over_capacity_qr_text_is_one_problem_and_the_other_labels_still_render()
    {
        LabelData data = new(["Name", "Note"], [["A", "short"], ["B", new string('z', 400)], ["C", "short"]]);

        LabelOutcome outcome = Create(data, Options(text: "{Name}", qr: "{Note}"));

        Assert.Equal(3, outcome.LabelCount);
        string problem = Assert.Single(outcome.QrProblems);
        Assert.StartsWith("Row 2:", problem, StringComparison.Ordinal);
        string text = PdfText.All(outcome.Pdf);
        Assert.All(new[] { "A", "B", "C" }, name => Assert.Contains(name, text, StringComparison.Ordinal));
    }

    [Fact]
    public void A_repeated_over_capacity_qr_text_keeps_its_message_on_every_row()
    {
        string tooLong = new('z', 400);
        LabelData data = new(["Note"], [[tooLong], [tooLong]]);

        LabelOutcome outcome = Create(data, Options(text: "{Note}", qr: "{Note}"));

        Assert.Equal(2, outcome.QrProblems.Count);
        Assert.All(outcome.QrProblems, problem => Assert.Contains("400 bytes", problem, StringComparison.Ordinal));
    }

    [Fact]
    public void An_empty_qr_value_means_no_code_for_that_label()
    {
        LabelData data = new(["Name", "Url"], [["A", "https://a.example"], ["B", string.Empty]]);

        LabelOutcome outcome = Create(data, Options(qr: "{Url}"));

        Assert.Empty(outcome.QrProblems);
    }

    [Fact]
    public void Long_text_in_a_small_label_still_gives_a_valid_pdf()
    {
        LabelData data = new(["Name"], [[string.Join(' ', Enumerable.Repeat("a very long address line that cannot fit", 30))]]);

        LabelOutcome outcome = Create(data, Options(id: "4x10", qr: "{Name}"));

        Assert.Equal(1, outcome.SheetCount);
    }

    [Fact]
    public void No_rows_still_make_one_empty_sheet()
    {
        LabelOutcome outcome = Create(new LabelData(["Name"], []), Options());

        Assert.Equal(0, outcome.LabelCount);
        Assert.Equal(1, outcome.SheetCount);
    }

    [Fact]
    public void Outlines_are_drawn_on_request()
    {
        LabelOptions plain = Options();
        LabelOptions outlined = Options();
        outlined.ShowOutlines = true;
        using PdfDocument without = PdfText.Open(Create(Names(1), plain).Pdf);
        using PdfDocument with = PdfText.Open(Create(Names(1), outlined).Pdf);

        Assert.True(with.GetPage(1).Paths.Count > without.GetPage(1).Paths.Count);
    }

    [Fact]
    public void Rows_beyond_the_limit_are_left_out_and_said()
    {
        LabelOutcome outcome = Create(Names(LabelData.MaxLabels + 5), Options(id: "4x10"));

        Assert.True(outcome.Truncated);
        Assert.Equal(LabelData.MaxLabels, outcome.LabelCount);
        Assert.Equal(LabelData.MaxLabels / 40, outcome.SheetCount);
    }

    [Fact]
    public void A_grid_that_does_not_fit_is_refused()
    {
        LabelOptions options = Options();
        options.Template = LabelTemplates.Custom with { Columns = 5 };

        Assert.Throws<ArgumentException>(() => LabelSheet.Create(Names(1), options));
    }

    [Fact]
    public void The_same_input_gives_the_same_bytes()
    {
        LabelOptions options = Options(qr: "{Name}");
        Assert.Equal(LabelSheet.Create(Names(5), options).Pdf, LabelSheet.Create(Names(5), options).Pdf);
    }

    [Fact]
    public void Lines_make_one_label_each()
    {
        LabelData data = LabelData.FromLines("one\r\n\r\n two \nthree\n");

        Assert.Equal(["Text"], data.Headers);
        Assert.Equal(["one", "two", "three"], data.Rows.Select(row => row[0]));
    }

    [Fact]
    public void Fields_lists_the_names_a_template_uses()
    {
        Assert.Equal(["Name", "city"], LabelSheet.Fields("{Name}, { city } {NAME} {}"));
    }
}
