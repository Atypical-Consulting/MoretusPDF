using MoretusPDF.Demo.Documents.Tools;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class LabelTemplatesTests
{
    // First and last label of each sheet, in millimetres from the top-left corner: X, Y, right edge, bottom edge.
    // Worked out by hand from the datasheet geometry, not from the code under test.
    [Theory]
    [InlineData("3x7", 21, 7.2, 15.15, 70.7, 53.25, 139.2, 243.75, 202.7, 281.85)]
    [InlineData("3x8", 24, 7.2, 12.9, 70.7, 46.8, 139.2, 250.2, 202.7, 284.1)]
    [InlineData("2x7", 14, 4.65, 15.15, 103.75, 53.25, 106.25, 243.75, 205.35, 281.85)]
    [InlineData("4x10", 40, 8, 21.5, 56.5, 46.9, 153.5, 250.1, 202, 275.5)]
    public void The_first_and_last_labels_sit_where_the_sheet_prints_them(
        string id, int perSheet, double firstX, double firstY, double firstRight, double firstBottom, double lastX, double lastY, double lastRight, double lastBottom)
    {
        LabelTemplate template = LabelTemplates.Find(id)!;

        Assert.Equal(perSheet, template.PerSheet);
        AssertSlot(template.Slot(0), firstX, firstY, firstRight, firstBottom);
        AssertSlot(template.Slot(perSheet - 1), lastX, lastY, lastRight, lastBottom);
    }

    [Fact]
    public void Every_template_fits_on_the_sheet_with_equal_side_margins()
    {
        foreach (LabelTemplate template in LabelTemplates.All)
        {
            Assert.Null(template.Problem());
            LabelSlot last = template.Slot(template.PerSheet - 1);
            Assert.InRange(LabelTemplate.PageWidth - last.Right - template.MarginLeft, -0.15, 0.15);
        }
    }

    [Fact]
    public void Slots_run_along_the_rows_without_overlapping()
    {
        LabelTemplate template = LabelTemplates.Find("3x8")!;
        for (int slot = 1; slot < template.PerSheet; slot++)
        {
            LabelSlot previous = template.Slot(slot - 1);
            LabelSlot current = template.Slot(slot);
            if (slot % template.Columns == 0)
            {
                Assert.True(current.Y >= previous.Bottom - 0.001);
                Assert.Equal(template.MarginLeft, current.X, 3);
            }
            else
            {
                Assert.Equal(previous.Y, current.Y, 3);
                Assert.True(current.X >= previous.Right - 0.001);
            }
        }
    }

    [Fact]
    public void A_slot_outside_the_sheet_is_refused()
    {
        LabelTemplate template = LabelTemplates.All[0];
        Assert.Throws<ArgumentOutOfRangeException>(() => template.Slot(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => template.Slot(template.PerSheet));
    }

    [Fact]
    public void A_grid_that_does_not_fit_A4_says_why()
    {
        LabelTemplate wide = LabelTemplates.Custom with { Columns = 4 };
        LabelTemplate tall = LabelTemplates.Custom with { Rows = 8 };

        Assert.Contains("wide", wide.Problem(), StringComparison.Ordinal);
        Assert.Contains("high", tall.Problem(), StringComparison.Ordinal);
        Assert.NotNull((LabelTemplates.Custom with { Columns = 0 }).Problem());
        Assert.NotNull((LabelTemplates.Custom with { LabelWidth = 1 }).Problem());
        Assert.NotNull((LabelTemplates.Custom with { MarginLeft = -1 }).Problem());
        Assert.Null(LabelTemplates.Custom.Problem());
    }

    [Fact]
    public void Templates_are_found_by_id()
    {
        Assert.Equal("3x7", LabelTemplates.Find("3x7")!.Id);
        Assert.Null(LabelTemplates.Find("nope"));
        Assert.Null(LabelTemplates.Find(null));
        Assert.Equal(LabelTemplates.CustomId, LabelTemplates.Custom.Id);
        Assert.Equal(LabelTemplates.All.Count, LabelTemplates.All.Select(template => template.Id).Distinct().Count());
    }

    private static void AssertSlot(LabelSlot slot, double x, double y, double right, double bottom)
    {
        Assert.Equal(x, slot.X, 0.1);
        Assert.Equal(y, slot.Y, 0.1);
        Assert.Equal(right, slot.Right, 0.1);
        Assert.Equal(bottom, slot.Bottom, 0.1);
    }
}
