using MoretusPDF.Demo.Documents.Generation;

namespace MoretusPDF.Demo.Tests;

public sealed class FormattingTests
{
    [Theory]
    [InlineData("INV 2026/014", "INV-2026-014")]
    [InlineData("  2026-0142  ", "2026-0142")]
    [InlineData("Facture n° 7", "Facture-n-7")]
    [InlineData("../secret", "secret")]
    public void File_name_parts_keep_letters_digits_and_separators(string value, string expected) =>
        Assert.Equal(expected, Formatting.FileNamePart(value, "draft"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("///")]
    public void Blank_or_unusable_file_name_parts_fall_back(string? value) =>
        Assert.Equal("draft", Formatting.FileNamePart(value, "draft"));

    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(512L, "512 B")]
    [InlineData(1536L, "1.5 KB")]
    [InlineData(3 * 1024L * 1024L + 400L * 1024L, "3.4 MB")]
    public void Sizes_are_short_and_culture_independent(long size, string expected) =>
        Assert.Equal(expected, Formatting.Bytes(size));

    [Theory]
    [InlineData(0.4, "< 1 ms")]
    [InlineData(84.2, "84 ms")]
    [InlineData(1240.0, "1,240 ms")]
    public void Durations_are_whole_milliseconds(double milliseconds, string expected) =>
        Assert.Equal(expected, Formatting.Milliseconds(TimeSpan.FromMilliseconds(milliseconds)));

    [Fact]
    public void Counts_have_thousands_separators() =>
        Assert.Equal("12,345", Formatting.Count(12345));
}
