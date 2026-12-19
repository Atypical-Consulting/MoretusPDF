using MoretusPDF.Demo.Services;

namespace MoretusPDF.Demo.Tests.Shell;

public sealed class LocaleTests
{
    // French groups digits with a narrow no-break space (U+202F), as InvoiceCulture does.
    private const char Nnbsp = ' ';

    [Theory]
    [InlineData("", UiLanguage.En)]
    [InlineData("merge", UiLanguage.En)]
    [InlineData("fr", UiLanguage.Fr)]
    [InlineData("fr/", UiLanguage.Fr)]
    [InlineData("fr/merge", UiLanguage.Fr)]
    [InlineData("fr?x=1", UiLanguage.Fr)]
    [InlineData("nl/gallery/typography", UiLanguage.Nl)]
    [InlineData("fra/x", UiLanguage.En)]
    [InlineData("gallery/fr", UiLanguage.En)]
    [InlineData("FR/merge", UiLanguage.Fr)]
    [InlineData("Nl/", UiLanguage.Nl)]
    public void The_language_is_the_first_segment_under_the_base(string path, UiLanguage expected) =>
        Assert.Equal(expected, UiLanguages.FromPath(path));

    [Theory]
    [InlineData(UiLanguage.En, "en")]
    [InlineData(UiLanguage.Fr, "fr")]
    [InlineData(UiLanguage.Nl, "nl")]
    public void Each_language_has_its_code(UiLanguage language, string code) => Assert.Equal(code, UiLanguages.Code(language));

    [Theory]
    [InlineData("", "")]
    [InlineData("fr/", "")]
    [InlineData("fr/merge", "merge")]
    [InlineData("nl/gallery/typography?x=1#top", "gallery/typography")]
    [InlineData("fra/x", "fra/x")]
    public void The_page_path_drops_the_language_prefix(string path, string expected) =>
        Assert.Equal(expected, UiLanguages.PagePath(path));

    [Theory]
    [InlineData(UiLanguage.En, "", "")]
    [InlineData(UiLanguage.En, "merge", "merge")]
    [InlineData(UiLanguage.Fr, "", "fr/")]
    [InlineData(UiLanguage.Fr, "merge", "fr/merge")]
    [InlineData(UiLanguage.Nl, "gallery/typography", "nl/gallery/typography")]
    [InlineData(UiLanguage.Nl, "/merge", "nl/merge")]
    public void Href_adds_the_prefix_of_every_language_but_english(UiLanguage language, string page, string expected) =>
        Assert.Equal(expected, UiLanguages.Href(language, page));

    [Theory]
    [InlineData("", UiLanguage.En, "")]
    [InlineData("", UiLanguage.Fr, "fr/")]
    [InlineData("", UiLanguage.Nl, "nl/")]
    [InlineData("fr/", UiLanguage.En, "")]
    [InlineData("fr/", UiLanguage.Nl, "nl/")]
    [InlineData("fr/merge", UiLanguage.En, "merge")]
    [InlineData("fr/merge", UiLanguage.Fr, "fr/merge")]
    [InlineData("fr/merge", UiLanguage.Nl, "nl/merge")]
    [InlineData("nl/gallery/typography", UiLanguage.Fr, "fr/gallery/typography")]
    [InlineData("nl/gallery/typography", UiLanguage.En, "gallery/typography")]
    [InlineData("merge?x=1", UiLanguage.Fr, "fr/merge?x=1")]
    [InlineData("merge?x=1#y", UiLanguage.Fr, "fr/merge?x=1#y")]
    [InlineData("fr/merge#y", UiLanguage.En, "merge#y")]
    [InlineData("nl/?x=1", UiLanguage.Fr, "fr/?x=1")]
    [InlineData("FR/merge", UiLanguage.Nl, "nl/merge")]
    [InlineData("fra/x", UiLanguage.Nl, "nl/fra/x")]
    public void Alternate_is_the_same_page_in_another_language(string path, UiLanguage language, string expected) =>
        Assert.Equal(expected, UiLanguages.Alternate(path, language));

    [Theory]
    [InlineData(UiLanguage.En, "1,234.5")]
    [InlineData(UiLanguage.Fr, "1 234,5")]
    [InlineData(UiLanguage.Nl, "1.234,5")]
    public void Numbers_use_the_language_separators(UiLanguage language, string expected)
    {
        Assert.Equal(expected, UiLanguages.Number(language, 1234.5m));
        Assert.Equal(expected, UiLanguages.Number(language, 1234.5d));
    }

    [Fact]
    public void Numbers_keep_only_the_decimals_they_have()
    {
        Assert.Equal("12", UiLanguages.Number(UiLanguage.En, 12m));
        Assert.Equal("0,125", UiLanguages.Number(UiLanguage.Nl, 0.125m));
        Assert.Equal("-3,5", UiLanguages.Number(UiLanguage.Fr, -3.5m));
    }

    [Theory]
    [InlineData(UiLanguage.En, "1,234,567")]
    [InlineData(UiLanguage.Fr, "1 234 567")]
    [InlineData(UiLanguage.Nl, "1.234.567")]
    public void Integers_are_grouped(UiLanguage language, string expected) =>
        Assert.Equal(expected, UiLanguages.Integer(language, 1_234_567));

    [Theory]
    [InlineData(UiLanguage.En, 512, "512 B")]
    [InlineData(UiLanguage.Fr, 512, "512 B")]
    [InlineData(UiLanguage.En, 49_357, "48.2 KB")]
    [InlineData(UiLanguage.Fr, 49_357, "48,2 KB")]
    [InlineData(UiLanguage.Nl, 49_357, "48,2 KB")]
    [InlineData(UiLanguage.Nl, 2048, "2 KB")]
    [InlineData(UiLanguage.En, 3_565_158, "3.4 MB")]
    [InlineData(UiLanguage.Fr, 3_565_158, "3,4 MB")]
    [InlineData(UiLanguage.Nl, 3_565_158, "3,4 MB")]
    public void Sizes_keep_their_units_and_take_the_language_separators(UiLanguage language, long size, string expected) =>
        Assert.Equal(expected, UiLanguages.Bytes(language, size));

    [Fact]
    public void English_sizes_match_the_invariant_formatting()
    {
        foreach (long size in new long[] { 0, 1023, 1024, 49_357, 1_048_575, 3_565_158 })
        {
            Assert.Equal(Documents.Generation.Formatting.Bytes(size), UiLanguages.Bytes(UiLanguage.En, size));
        }
    }

    [Theory]
    [InlineData(UiLanguage.En, "18 December 2026")]
    [InlineData(UiLanguage.Fr, "18 décembre 2026")]
    [InlineData(UiLanguage.Nl, "18 december 2026")]
    public void Dates_are_written_with_month_names(UiLanguage language, string expected) =>
        Assert.Equal(expected, UiLanguages.Date(language, new DateOnly(2026, 12, 18)));

    [Fact]
    public void French_writes_the_first_of_the_month_as_1er() =>
        Assert.Equal("1er février 2027", UiLanguages.Date(UiLanguage.Fr, new DateOnly(2027, 2, 1)));

    [Fact]
    public void French_groups_with_a_narrow_no_break_space() =>
        Assert.Equal($"12{Nnbsp}345", UiLanguages.Integer(UiLanguage.Fr, 12_345));

    [Theory]
    [InlineData(UiLanguage.En, 0.4, "< 1 ms")]
    [InlineData(UiLanguage.En, 84.2, "84 ms")]
    [InlineData(UiLanguage.En, 1240, "1,240 ms")]
    [InlineData(UiLanguage.Fr, 1240, "1 240 ms")]
    [InlineData(UiLanguage.Nl, 1240, "1.240 ms")]
    public void Durations_are_whole_milliseconds(UiLanguage language, double milliseconds, string expected) =>
        Assert.Equal(expected, UiLanguages.Milliseconds(language, TimeSpan.FromMilliseconds(milliseconds)));

    [Fact]
    public void English_durations_match_the_invariant_formatting()
    {
        foreach (double milliseconds in (double[])[0, 0.5, 1, 84.6, 999.5, 12345.4])
        {
            TimeSpan elapsed = TimeSpan.FromMilliseconds(milliseconds);
            Assert.Equal(MoretusPDF.Demo.Documents.Generation.Formatting.Milliseconds(elapsed), UiLanguages.Milliseconds(UiLanguage.En, elapsed));
        }
    }
}
