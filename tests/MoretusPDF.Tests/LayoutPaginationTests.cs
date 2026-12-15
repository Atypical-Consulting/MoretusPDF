using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>PageBreak, ShowEntire, EnsureSpace, ShowOnce, SkipOnce, ShowIf: page breaks happen where QuestPDF puts them.</summary>
public sealed class LayoutPaginationTests
{
    private const double Top = 20;

    [Fact]
    public void PageBreak_starts_the_following_content_at_the_top_of_a_new_page()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Spacing(0);
            column.Item().Text("P1");
            column.Item().PageBreak();
            column.Item().Text("P2");
            column.Item().PageBreak();
            column.Item().PageBreak();
            column.Item().Text("P4");
        }));
        Assets.Save("layout-pagebreak.pdf", pdf);

        Assert.Equal(4, Placed.PageCount(pdf));
        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal(["P1", "P2", "P4"], words.Select(w => w.Text));
        Assert.Equal([1, 2, 4], words.Select(w => w.Page));
        Assert.All(words, w => Assert.Equal(words[0].Baseline, w.Baseline, Placed.Tolerance));
        Assert.Equal(Pdf.PageTexts(pdf)[2], string.Empty);
    }

    [Fact]
    public void PageBreak_first_gives_an_empty_first_page_and_last_an_empty_last_page()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().PageBreak();
            column.Item().Text("BODY");
            column.Item().PageBreak();
        }));
        Assets.Save("layout-pagebreak-edges.pdf", pdf);

        Assert.Equal(3, Placed.PageCount(pdf));
        Assert.Equal(2, Placed.Words(pdf).Single("BODY").Page);
    }

    [Fact]
    public void ShowEntire_moves_the_whole_element_to_the_next_page_instead_of_splitting_it()
    {
        static byte[] Render(bool entire) => Placed.Page(content => content.Column(column =>
        {
            column.Item().Height(300);
            IContainer block = column.Item();
            (entire ? block.ShowEntire() : block).Column(lines =>
            {
                for (int i = 0; i < 10; i++)
                {
                    lines.Item().Text($"L{i}");
                }
            });
        }));

        byte[] split = Render(entire: false);
        byte[] entire = Render(entire: true);
        Assets.Save("layout-showentire.pdf", entire);

        List<PlacedWord> control = Placed.Words(split);
        Assert.Equal(1, control.Single("L0").Page);
        Assert.Equal(2, control.Single("L9").Page);

        List<PlacedWord> words = Placed.Words(entire);
        Assert.Equal(2, Placed.PageCount(entire));
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(2, words.Single($"L{i}").Page);
        }

        Assert.InRange(words.Single("L0").Top, Top, Top + 4);
    }

    [Fact]
    public void ShowEntire_content_taller_than_a_page_is_a_layout_error()
    {
        Assert.Throws<DocumentLayoutException>(() => Placed.Page(content => content.ShowEntire().Column(lines =>
        {
            for (int i = 0; i < 40; i++)
            {
                lines.Item().Text($"L{i}");
            }
        })));
    }

    [Theory]
    [InlineData(150f, 20, 2)]
    [InlineData(100f, 20, 1)]
    [InlineData(150f, 3, 1)]
    public void EnsureSpace_breaks_only_when_the_content_would_be_split_with_less_than_min_height_left(float minHeight, int lines, int expectedFirstPage)
    {
        // 360 - 250 = 110 pt left: less than 150, more than 100; 3 lines fit, 20 do not.
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().Height(250);
            column.Item().EnsureSpace(minHeight).Column(block =>
            {
                for (int i = 0; i < lines; i++)
                {
                    block.Item().Text($"E{i}");
                }
            });
        }));
        Assets.Save($"layout-ensurespace-{minHeight}-{lines}.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal(expectedFirstPage, words.Single("E0").Page);
        for (int i = 0; i < lines; i++)
        {
            words.Single($"E{i}");
        }

        if (expectedFirstPage == 2)
        {
            Assert.InRange(words.Single("E0").Top, Top, Top + 4);
        }
    }

    [Fact]
    public void EnsureSpace_defaults_to_150_points()
    {
        static int FirstPage(Func<IContainer, IContainer> ensure, float filler) => Placed.Words(Placed.Page(content => content.Column(column =>
        {
            column.Item().Height(filler);
            ensure(column.Item()).Column(block =>
            {
                for (int i = 0; i < 30; i++)
                {
                    block.Item().Text($"E{i}");
                }
            });
        }))).Single("E0").Page;

        Assert.Equal(2, FirstPage(c => c.EnsureSpace(), 211)); // 149 pt left
        Assert.Equal(1, FirstPage(c => c.EnsureSpace(), 209)); // 151 pt left
    }

    [Fact]
    public void ShowOnce_and_SkipOnce_in_a_header()
    {
        byte[] pdf = Placed.Page(
            content => content.Column(column =>
            {
                for (int i = 0; i < 60; i++)
                {
                    column.Item().Text($"C{i}");
                }
            }),
            page => page.Header().Column(header =>
            {
                header.Item().ShowOnce().Text("FIRSTONLY");
                header.Item().SkipOnce().Text("CONTINUED");
                header.Item().Text("HEADER");
            }));
        Assets.Save("layout-showonce-skiponce.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        int pages = Placed.PageCount(pdf);
        Assert.True(pages >= 3);
        Assert.Equal(1, words.Single("FIRSTONLY").Page);
        Assert.Equal(Enumerable.Range(2, pages - 1), words.Where(w => w.Text == "CONTINUED").Select(w => w.Page));
        Assert.Equal(Enumerable.Range(1, pages), words.Where(w => w.Text == "HEADER").Select(w => w.Page));
        for (int i = 0; i < 60; i++)
        {
            words.Single($"C{i}");
        }

        Placed.AssertInsideContentArea(pdf);
    }

    [Fact]
    public void ShowOnce_header_frees_its_space_on_the_following_pages()
    {
        byte[] pdf = Placed.Page(
            content => content.Column(column =>
            {
                for (int i = 0; i < 40; i++)
                {
                    column.Item().Text($"C{i}");
                }
            }),
            page => page.Header().ShowOnce().Text("TITLE"));
        Assets.Save("layout-showonce-header.pdf", pdf);

        List<PlacedWord> words = Placed.Words(pdf);
        PlacedWord title = words.Single("TITLE");
        PlacedWord firstOnPage2 = words.Where(w => w.Page == 2).First();
        Assert.Equal(title.Baseline, firstOnPage2.Baseline, Placed.Tolerance);
        double lineHeight = words.Single("C1").Baseline - words.Single("C0").Baseline;
        Assert.Equal(title.Baseline + lineHeight, words.Single("C0").Baseline, Placed.Tolerance);
    }

    [Fact]
    public void ShowOnce_content_split_across_pages_is_drawn_entirely_once()
    {
        byte[] pdf = Placed.Page(content => content.ShowOnce().Column(column =>
        {
            for (int i = 0; i < 50; i++)
            {
                column.Item().Text($"S{i}");
            }
        }));

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.Equal(2, Placed.PageCount(pdf));
        Assert.Equal(50, words.Count);
        for (int i = 0; i < 50; i++)
        {
            words.Single($"S{i}");
        }
    }

    [Fact]
    public void ShowIf_false_takes_no_space()
    {
        byte[] pdf = Placed.Page(content => content.Column(column =>
        {
            column.Item().ShowIf(true).Text("YES");
            column.Item().ShowIf(false).Text("NO");
            column.Item().Text("AFTER");
        }));
        byte[] reference = Placed.Page(content => content.Column(column =>
        {
            column.Item().Text("YES");
            column.Item().Text("AFTER");
        }));

        List<PlacedWord> words = Placed.Words(pdf);
        Assert.DoesNotContain(words, w => w.Text == "NO");
        Assert.Equal(Placed.Words(reference).Single("AFTER").Baseline, words.Single("AFTER").Baseline, Placed.Tolerance);
    }
}
