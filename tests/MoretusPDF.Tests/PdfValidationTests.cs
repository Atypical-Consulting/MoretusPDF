using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MoretusPDF.Fluent;
using MoretusPDF.Pdf;

namespace MoretusPDF.Tests;

/// <summary>Proves the validator itself: it accepts generated files and catches each kind of defect.</summary>
public sealed partial class PdfValidationTests
{
    private static readonly byte[] Valid = SampleDocuments.Simple("Validé").GeneratePdf();

    [Fact]
    public void A_generated_document_has_no_problem() => Assert.Empty(PdfValidation.Check(Valid));

    [Fact]
    public void Broken_header_is_reported() =>
        AssertProblem(Mutate(Valid, "%PDF-1.7", "%PDX-1.7"), "header");

    [Fact]
    public void Xref_offset_not_pointing_at_its_object_is_reported()
    {
        string text = Encoding.Latin1.GetString(Valid);
        Match entry = XrefEntry().Matches(text)[1];
        long shifted = long.Parse(entry.Groups[1].Value, CultureInfo.InvariantCulture) + 1;
        AssertProblem(Mutate(Valid, entry.Value, $"{shifted:D10} 00000 n"), "does not point at \"2 0 obj\"");
    }

    [Fact]
    public void Wrong_size_in_trailer_is_reported()
    {
        int size = int.Parse(TrailerSize().Match(Encoding.Latin1.GetString(Valid)).Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.InRange(size, 10, 98);
        AssertProblem(Mutate(Valid, $"/Size {size} ", $"/Size {size + 1} "), "/Size");
    }

    [Fact]
    public void Wrong_stream_length_is_reported()
    {
        Match length = StreamLength().Match(Encoding.Latin1.GetString(Valid));
        int value = int.Parse(length.Groups[1].Value, CultureInfo.InvariantCulture);
        AssertProblem(Mutate(Valid, length.Value, $"/Length {value - 1}>>"), "is not followed by endstream");
    }

    [Fact]
    public void Truncated_or_corrupt_flate_data_is_reported()
    {
        // Flip the last byte of the first stream: the zlib Adler-32 trailer no longer matches.
        byte[] pdf = (byte[])Valid.Clone();
        int endstream = Encoding.Latin1.GetString(pdf).IndexOf("\nendstream", StringComparison.Ordinal);
        pdf[endstream - 1] ^= 0xFF;
        AssertProblem(pdf, "FlateDecode stream");
    }

    [Fact]
    public void Reference_to_a_missing_object_is_reported() =>
        AssertProblem(Mutate(Valid, "/FontFile2 6 0 R", "/FontFile2 0 0 R"), "references 0 0 R, which is not in the xref table");

    [Fact]
    public void Type0_font_without_ToUnicode_is_reported() =>
        AssertProblem(Mutate(Valid, "/ToUnicode", "/ToUnicodX"), "Type0 font without a ToUnicode");

    [Fact]
    public void A_date_taken_from_the_system_clock_is_reported()
    {
        byte[] pdf = SampleDocuments.Simple("Horodaté", TimeProvider.System).GeneratePdf();
        AssertProblem(pdf, "system clock");
        Assert.Empty(PdfValidation.Check(SampleDocuments.Simple("Horodaté", new FixedClock(new DateTimeOffset(2020, 1, 2, 3, 4, 5, TimeSpan.Zero))).GeneratePdf()));
    }

    [Fact]
    public void Save_keeps_an_invalid_file_aside_and_throws()
    {
        byte[] broken = Mutate(Valid, "/ToUnicode", "/ToUnicodX");
        string path = Path.Combine(Assets.OutputDirectory, "validation-broken.pdf");
        File.Delete(path);

        Assert.Throws<InvalidDataException>(() => Assets.Save("validation-broken.pdf", broken));
        Assert.False(File.Exists(path));
        Assert.True(File.Exists(Assets.Pending(path)));
    }

    [Fact]
    public void Qpdf_check_failures_are_reported()
    {
        Assert.SkipWhen(PdfValidation.QpdfPath is null, "qpdf is not on PATH (CI installs it).");
        Match length = StreamLength().Match(Encoding.Latin1.GetString(Valid));
        byte[] broken = Mutate(Valid, length.Value, $"/Length {int.Parse(length.Groups[1].Value, CultureInfo.InvariantCulture) - 1}>>");
        string path = Assets.Pending(Path.Combine(Assets.OutputDirectory, "validation-qpdf.pdf"));
        Directory.CreateDirectory(Assets.OutputDirectory);
        File.WriteAllBytes(path, broken);

        Assert.Contains(PdfValidation.Check(broken, path), e => e.StartsWith("qpdf --check", StringComparison.Ordinal));
        File.WriteAllBytes(path, Valid);
        Assert.Empty(PdfValidation.Check(Valid, path));
    }

    [Theory]
    [InlineData("fw4.pdf")]
    [InlineData("fw9.pdf")]
    [InlineData("f1040.pdf")]
    [InlineData("nasa-tm-2002-211805-pdf13.pdf")]
    [InlineData("Synthetic/objstm-extends.pdf")]
    public void Files_with_xref_streams_or_earlier_updates_have_no_structure_problem(string name) =>
        Assert.Empty(PdfValidation.Check(Assets.Read($"Corpus/{name}")));

    [Fact]
    public void An_update_whose_size_shrinks_is_reported()
    {
        byte[] updated = Updated();
        int size = int.Parse(TrailerSize().Matches(Encoding.Latin1.GetString(updated))[^1].Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.InRange(size, 13, 99);
        AssertProblem(MutateLast(updated, $"/Size {size} ", $"/Size {size - 3} "), "shrinks");
    }

    [Fact]
    public void An_update_entry_not_pointing_at_its_object_is_reported()
    {
        byte[] updated = Updated();
        Match entry = XrefEntry().Matches(Encoding.Latin1.GetString(updated))[^1];
        long shifted = long.Parse(entry.Groups[1].Value, CultureInfo.InvariantCulture) + 1;
        AssertProblem(MutateLast(updated, entry.Value, $"{shifted:D10} 00000 n"), "does not point at");
    }

    /// <summary>The generated document with one object added by an incremental update (classic table).</summary>
    private static byte[] Updated()
    {
        using PdfUpdate update = new(Valid);
        _ = update.Add("<< /Added true >>");
        byte[] updated = update.Finish().Bytes;
        Assert.Empty(PdfValidation.Check(updated));
        return updated;
    }

    /// <summary>Replaces the last occurrence, with the same length.</summary>
    private static byte[] MutateLast(byte[] pdf, string find, string replace)
    {
        string text = Encoding.Latin1.GetString(pdf);
        int at = text.LastIndexOf(find, StringComparison.Ordinal);
        Assert.True(at >= 0, $"\"{find}\" not found");
        Assert.Equal(find.Length, replace.Length);
        return Encoding.Latin1.GetBytes(string.Concat(text.AsSpan(0, at), replace, text.AsSpan(at + find.Length)));
    }

    private static void AssertProblem(byte[] pdf, string expected)
    {
        List<string> errors = PdfValidation.Check(pdf);
        Assert.True(errors.Exists(e => e.Contains(expected, StringComparison.Ordinal)), $"expected a problem containing \"{expected}\", got:\n{string.Join('\n', errors)}");
    }

    /// <summary>Replaces the first occurrence; same-length replacements keep every offset valid.</summary>
    private static byte[] Mutate(byte[] pdf, string find, string replace)
    {
        string text = Encoding.Latin1.GetString(pdf);
        int at = text.IndexOf(find, StringComparison.Ordinal);
        Assert.True(at >= 0, $"\"{find}\" not found");
        Assert.Equal(find.Length, replace.Length);
        return Encoding.Latin1.GetBytes(string.Concat(text.AsSpan(0, at), replace, text.AsSpan(at + find.Length)));
    }

    [GeneratedRegex(@"(\d{10}) 00000 n")]
    private static partial Regex XrefEntry();

    [GeneratedRegex(@"/Size (\d+)")]
    private static partial Regex TrailerSize();

    [GeneratedRegex(@"/Length (\d+)>>")]
    private static partial Regex StreamLength();
}
