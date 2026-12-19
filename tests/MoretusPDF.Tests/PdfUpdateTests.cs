using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MoretusPDF.Fluent;
using MoretusPDF.Pdf;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

namespace MoretusPDF.Tests;

/// <summary>
/// The incremental-update writer: the original bytes stay a prefix, the new section matches the
/// form of the file's last one (classic table or xref stream), and every reader sees the change.
/// </summary>
public sealed partial class PdfUpdateTests
{
    private const string Generated = "generated";
    private static readonly byte[] Data = Encoding.ASCII.GetBytes("Appended by PdfUpdate. Appended by PdfUpdate. Appended by PdfUpdate.");

    [Theory]
    [InlineData(Generated, false)]
    [InlineData("fw4.pdf", true)]
    [InlineData("nasa-tm-2002-211805-pdf13.pdf", false)]
    public void An_update_replaces_one_object_and_adds_new_ones_after_the_original_bytes(string source, bool xrefStream)
    {
        byte[] original = Source(source);
        (byte[] updated, int note, int stream) = Update(original);

        Assert.True(updated.AsSpan(0, original.Length).SequenceEqual(original), "the original bytes are not a prefix of the update");
        string appended = Encoding.Latin1.GetString(updated, original.Length, updated.Length - original.Length);
        Assert.Equal(xrefStream, appended.Contains("/Type /XRef", StringComparison.Ordinal));
        Assert.Equal(!xrefStream, appended.Contains("\nxref\n", StringComparison.Ordinal));
        Assert.EndsWith("%%EOF\n", appended, StringComparison.Ordinal);

        Assets.Save($"update-{System.IO.Path.GetFileNameWithoutExtension(source)}.pdf", updated);

        using PdfDocument document = PdfDocument.Open(updated, new ParsingOptions { UseLenientParsing = false });
        Assert.Equal("Updated by PdfUpdate", document.Information.Title);
        DictionaryToken added = Assert.IsType<DictionaryToken>(document.Structure.GetObject(new IndirectReference(note, 0)).Data);
        Assert.Equal("added", Assert.IsType<StringToken>(added.Data["Note"]).Data);
        StreamToken data = Assert.IsType<StreamToken>(document.Structure.GetObject(new IndirectReference(stream, 0)).Data);
        Assert.Equal(Data, data.Decode(document.Structure.FilterProvider, document.Structure.TokenScanner).ToArray());
    }

    [Theory]
    [InlineData(Generated)]
    [InlineData("fw4.pdf")]
    [InlineData("nasa-tm-2002-211805-pdf13.pdf")]
    public void The_trailer_keeps_the_root_and_the_first_id_and_chains_to_the_previous_section(string source)
    {
        byte[] original = Source(source);
        (byte[] updated, int note, int stream) = Update(original);
        string originalTail = Encoding.Latin1.GetString(original, original.Length - 64, 64);
        string trailer = Encoding.Latin1.GetString(updated, original.Length, updated.Length - original.Length);

        long previous = long.Parse(StartXref().Match(originalTail).Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.Contains($"/Prev {previous}", trailer, StringComparison.Ordinal);

        using PdfDocument before = PdfDocument.Open(original, new ParsingOptions { UseLenientParsing = false });
        using PdfDocument after = PdfDocument.Open(updated, new ParsingOptions { UseLenientParsing = false });
        Assert.Equal(before.Structure.Trailer.Root, after.Structure.Trailer.Root);
        Assert.True(after.Structure.Trailer.Size > Math.Max(note, stream));
        Assert.True(after.Structure.Trailer.Size >= before.Structure.Trailer.Size);

        Match id = TrailerId().Match(trailer);
        Assert.True(id.Success, "no /ID in the new trailer");
        if (before.Structure.Trailer.Identifier is { Count: 2 } identifier)
        {
            Assert.Equal(Hex(identifier[0]), id.Groups[1].Value, ignoreCase: true);
        }

        Assert.NotEqual(id.Groups[1].Value, id.Groups[2].Value);
    }

    [Theory]
    [InlineData(Generated)]
    [InlineData("fw4.pdf")]
    public void The_same_update_twice_gives_the_same_bytes(string source)
    {
        byte[] original = Source(source);
        Assert.Equal(Update(original).Bytes, Update(original).Bytes);
    }

    [Theory]
    [InlineData(Generated)]
    [InlineData("fw4.pdf")]
    public void An_update_of_an_update_chains_both_sections(string source)
    {
        (byte[] first, _, _) = Update(Source(source));
        (byte[] second, int note, _) = Update(first);

        Assert.True(second.AsSpan(0, first.Length).SequenceEqual(first));
        Assets.Save($"update-twice-{System.IO.Path.GetFileNameWithoutExtension(source)}.pdf", second);
        using PdfDocument document = PdfDocument.Open(second, new ParsingOptions { UseLenientParsing = false });
        Assert.IsType<DictionaryToken>(document.Structure.GetObject(new IndirectReference(note, 0)).Data);
    }

    [Fact]
    public void Finish_gives_the_offset_of_every_written_object_and_finds_a_placeholder_in_it()
    {
        byte[] original = Source(Generated);
        using PdfUpdate update = new(original);
        int placeholder = update.Add($"<< /Contents <{new string('0', 32)}> /ByteRange [0 0000000000 0000000000 0000000000] >>");
        int other = update.Add("<< /Other true >>");
        PdfUpdateResult result = update.Finish();

        Assert.Equal([placeholder, other], result.Objects.Keys);
        foreach ((int number, PdfObjectSpan span) in result.Objects)
        {
            string text = Encoding.Latin1.GetString(result.Bytes, (int)span.Offset, span.Length);
            Assert.StartsWith($"{number} 0 obj\n", text, StringComparison.Ordinal);
            Assert.EndsWith("endobj", text, StringComparison.Ordinal);
        }

        long contents = result.Locate(placeholder, "/Contents <"u8);
        Assert.Equal("/Contents <0000", Encoding.Latin1.GetString(result.Bytes, (int)contents, 15));
        Assert.InRange(contents, result.Objects[placeholder].Offset, result.Objects[placeholder].Offset + result.Objects[placeholder].Length);
        Assert.Throws<ArgumentException>(() => result.Locate(other, "/Contents <"u8));
        Assert.Throws<KeyNotFoundException>(() => result.Locate(999_999, "/Contents <"u8));
    }

    [Fact]
    public void A_reserved_object_is_written_with_its_number_once_set()
    {
        byte[] original = Source(Generated);
        using PdfUpdate update = new(original);
        int reserved = update.Reserve();
        int note = update.Add($"<< /Points {reserved} 0 R >>");
        update.Set(reserved, "<< /Reserved true >>");
        PdfUpdateResult result = update.Finish();

        Assert.True(reserved < note);
        Assets.Save("update-reserved.pdf", result.Bytes);

        using PdfUpdate unset = new(original);
        _ = unset.Reserve();
        Assert.Throws<InvalidOperationException>(unset.Finish);
    }

    [Fact]
    public void Replacing_an_object_the_file_does_not_have_is_refused()
    {
        using PdfUpdate update = new(Source(Generated));
        Assert.Throws<ArgumentOutOfRangeException>(() => update.Replace(new IndirectReference(0, 0), "null"));
        Assert.Throws<ArgumentOutOfRangeException>(() => update.Replace(new IndirectReference(update.Size, 0), "null"));
        Assert.Throws<ArgumentOutOfRangeException>(() => update.Set(update.Size + 5, "null"));
    }

    [Fact]
    public void An_original_without_a_final_end_of_line_gets_one_before_the_update()
    {
        byte[] original = Source(Generated);
        byte[] trimmed = original.AsSpan(0, original.Length - 1).ToArray();
        Assert.Equal((byte)'F', trimmed[^1]);

        (byte[] updated, _, _) = Update(trimmed);
        Assert.True(updated.AsSpan(0, trimmed.Length).SequenceEqual(trimmed));
        Assert.Equal((byte)'\n', updated[trimmed.Length]);
        Assets.Save("update-no-final-eol.pdf", updated);
    }

    [Theory]
    [InlineData("encrypted-aes256-nouserpw.pdf")]
    [InlineData("encrypted-rc4-nouserpw.pdf")]
    [InlineData("encrypted-userpw.pdf")]
    [InlineData("Synthetic/encrypted-aes128-nouserpw.pdf")]
    [InlineData("Synthetic/encrypted-aes128-userpw.pdf")]
    [InlineData("Synthetic/encrypted-rc4-40-nouserpw.pdf")]
    [InlineData("Synthetic/encrypted-rc4-40-userpw.pdf")]
    public void An_encrypted_file_is_refused(string name) =>
        Assert.Throws<NotSupportedException>(() => new PdfUpdate(Assets.Read($"Corpus/{name}")));

    [Fact]
    public void A_file_PdfPig_cannot_open_strictly_is_refused()
    {
        byte[] original = Source(Generated);
        byte[] truncated = original.AsSpan(0, original.Length - 40).ToArray();
        Assert.Throws<InvalidDataException>(() => new PdfUpdate("not a pdf at all"u8.ToArray()));
        Assert.Throws<InvalidDataException>(() => new PdfUpdate(truncated));
    }

    private static byte[] Source(string name) => name == Generated
        ? SampleDocuments.Simple("Incremental update", new FixedClock(Typography.Now)).GeneratePdf()
        : Assets.Read($"Corpus/{name}");

    /// <summary>Adds a dictionary and a stream, and replaces /Info with one that points at both.</summary>
    private static (byte[] Bytes, int Note, int Stream) Update(byte[] original)
    {
        using PdfUpdate update = new(original);
        int note = update.Add("<< /Note (added) >>");
        int stream = update.AddStream(" /Type /MoretusNote", Data);
        string body = $"<< /Title (Updated by PdfUpdate) /MoretusNote {note} 0 R /MoretusData {stream} 0 R >>";
        if (update.Info is IndirectReference info)
        {
            update.Replace(info, body);
        }
        else
        {
            Assert.Fail("the source has no /Info to replace");
        }

        return (update.Finish().Bytes, note, stream);
    }

    private static string Hex(IToken token) => token switch
    {
        HexToken hex => Convert.ToHexString([.. hex.Bytes]),
        StringToken text => Convert.ToHexString(text.GetBytes()),
        _ => throw new InvalidOperationException($"unexpected /ID element {token}"),
    };

    [GeneratedRegex(@"startxref\s+(\d+)\s+%%EOF\s*\z")]
    private static partial Regex StartXref();

    [GeneratedRegex(@"/ID \[<([0-9A-Fa-f]+)> <([0-9A-Fa-f]+)>\]")]
    private static partial Regex TrailerId();
}
