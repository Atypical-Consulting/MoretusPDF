using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.CrossReference;
using UglyToad.PdfPig.Exceptions;
using UglyToad.PdfPig.Tokens;

namespace MoretusPDF.Pdf;

/// <summary>
/// Appends an incremental update (ISO 32000-1 §7.5.6) to an existing PDF: every original byte is
/// kept as an exact prefix, the changed and new objects follow, then one cross-reference section in
/// the same form as the file's last one (a classic table or an xref stream) whose trailer chains to
/// the previous section through <c>/Prev</c>. The output depends only on the original bytes and the
/// objects written: no clock, no random identifier.
/// </summary>
/// <remarks>
/// The original is opened with PdfPig in strict mode and kept open as <see cref="Document"/>, so
/// callers read the objects they change from the same parse. Object numbers of replaced objects keep
/// their generation; new objects get generation 0 and numbers from <see cref="Size"/> upwards.
/// </remarks>
internal sealed class PdfUpdate : IPdfObjectSink, IDisposable
{
    private readonly byte[] original;
    private readonly SortedDictionary<int, (int Generation, byte[]? Body)> objects = [];
    private readonly string firstId;
    private int next;

    /// <summary>Opens <paramref name="original"/> for an update.</summary>
    /// <exception cref="NotSupportedException">The file is encrypted.</exception>
    /// <exception cref="InvalidDataException">PdfPig cannot open the file in strict mode (it may only open after a repair).</exception>
    public PdfUpdate(byte[] original)
    {
        ArgumentNullException.ThrowIfNull(original);
        this.original = original;
        Document = Open(original);
        try
        {
            TrailerDictionary trailer = Document.Structure.Trailer;
            Root = trailer.Root;
            Info = trailer.Info is IndirectReferenceToken info ? info.Data : null;
            int highest = Document.Structure.CrossReferenceTable.ObjectOffsets.Keys.Select(reference => (int)reference.ObjectNumber).DefaultIfEmpty(0).Max();
            Size = Math.Max(trailer.Size, highest + 1);
            next = Size;
            PreviousXref = LastStartXref(original);
            UsesXrefStream = !IsClassicTable(original, PreviousXref);
            firstId = trailer.Identifier is { Count: > 0 } identifier && IdBytes(identifier[0]) is byte[] first
                ? Convert.ToHexString(first)
                : Convert.ToHexString(SHA256.HashData(original)[..16]);
        }
        catch
        {
            Document.Dispose();
            throw;
        }
    }

    /// <summary>The original file, parsed by PdfPig in strict mode.</summary>
    public PdfDocument Document { get; }

    /// <summary>The trailer's <c>/Root</c> (the catalog), written again in the new trailer.</summary>
    public IndirectReference Root { get; }

    /// <summary>The trailer's <c>/Info</c>, if any, written again in the new trailer.</summary>
    public IndirectReference? Info { get; }

    /// <summary>The original trailer's <c>/Size</c> (at least the highest object number plus 1): the first number <see cref="Add"/> gives.</summary>
    public int Size { get; }

    /// <summary>The offset of the original file's last cross-reference section (its final <c>startxref</c>), written as <c>/Prev</c>.</summary>
    public long PreviousXref { get; }

    /// <summary>True when the original's last section is an xref stream, so the update writes one too; false for a classic table.</summary>
    public bool UsesXrefStream { get; }

    /// <summary>Writes a new version of an existing object, with the same number and generation.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The original file has no such object number.</exception>
    public void Replace(IndirectReference reference, string body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (reference.ObjectNumber < 1 || reference.ObjectNumber >= Size)
        {
            throw new ArgumentOutOfRangeException(nameof(reference), reference.ObjectNumber, $"The original file has objects 1 to {Size - 1}.");
        }

        objects[(int)reference.ObjectNumber] = (reference.Generation, Encoding.Latin1.GetBytes(body));
    }

    /// <summary>Allocates a new object number whose body is given later with <see cref="Set"/>, for objects that refer to each other.</summary>
    public int Reserve()
    {
        int number = next++;
        objects[number] = (0, null);
        return number;
    }

    /// <summary>Gives the body of an object allocated by this update (<see cref="Reserve"/> or <see cref="Add"/>).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The number was not allocated by this update.</exception>
    public void Set(int number, string body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (number < Size || !objects.ContainsKey(number))
        {
            throw new ArgumentOutOfRangeException(nameof(number), number, "Only objects allocated by this update can be set.");
        }

        objects[number] = (0, Encoding.Latin1.GetBytes(body));
    }

    /// <inheritdoc/>
    public int Add(string body)
    {
        int number = Reserve();
        Set(number, body);
        return number;
    }

    /// <inheritdoc/>
    public int AddStream(string dictionaryEntries, ReadOnlySpan<byte> data, bool compress = true)
    {
        ArgumentNullException.ThrowIfNull(dictionaryEntries);
        byte[] payload = compress ? PdfWriter.Deflate(data) : data.ToArray();
        string filter = compress ? " /Filter /FlateDecode" : string.Empty;
        int number = Reserve();
        objects[number] = (0, PdfWriter.StreamObject($"<<{dictionaryEntries}{filter} /Length {payload.Length}>>", payload));
        return number;
    }

    /// <summary>
    /// Serializes the update: the original bytes (plus an end of line if they lack one), the
    /// written objects in ascending number, then the cross-reference section, trailer,
    /// <c>startxref</c> and <c>%%EOF</c>. The trailer <c>/ID</c> keeps the original first element;
    /// the second is a hash of the original and the new objects. Calling it again gives the same bytes.
    /// </summary>
    /// <exception cref="InvalidOperationException">An object was reserved but never set.</exception>
    public PdfUpdateResult Finish()
    {
        foreach ((int number, (_, byte[]? body)) in objects)
        {
            if (body is null)
            {
                throw new InvalidOperationException($"Object {number} was reserved but never set.");
            }
        }

        using MemoryStream output = new(original.Length + 4096);
        output.Write(original);
        if (original.Length == 0 || original[^1] is not ((byte)'\n' or (byte)'\r'))
        {
            output.WriteByte((byte)'\n');
        }

        SortedDictionary<int, PdfObjectSpan> spans = [];
        foreach ((int number, (int generation, byte[]? body)) in objects)
        {
            long offset = output.Position;
            output.Write(Encoding.ASCII.GetBytes($"{number} {generation} obj\n"));
            output.Write(body);
            output.Write("\nendobj"u8);
            spans[number] = new PdfObjectSpan(offset, (int)(output.Position - offset));
            output.WriteByte((byte)'\n');
        }

        string secondId = Convert.ToHexString(SHA256.HashData(output.GetBuffer().AsSpan(0, (int)output.Length))[..16]);
        long xref = output.Position;
        int size = Math.Max(Size, objects.Count == 0 ? 0 : objects.Keys.Max() + 1);
        string info = Info is IndirectReference reference ? $" /Info {reference.ObjectNumber} {reference.Generation} R" : string.Empty;
        string common = string.Create(CultureInfo.InvariantCulture, $" /Root {Root.ObjectNumber} {Root.Generation} R{info} /ID [<{firstId}> <{secondId}>] /Prev {PreviousXref}");
        if (UsesXrefStream)
        {
            WriteXrefStream(output, spans, xref, size, common);
        }
        else
        {
            WriteXrefTable(output, spans, size, common);
        }

        output.Write(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"startxref\n{xref}\n%%EOF\n")));
        return new PdfUpdateResult(output.ToArray(), spans, xref);
    }

    /// <summary>Closes <see cref="Document"/>.</summary>
    public void Dispose() => Document.Dispose();

    private void WriteXrefTable(MemoryStream output, SortedDictionary<int, PdfObjectSpan> spans, int size, string common)
    {
        StringBuilder table = new("xref\n");
        foreach ((int start, int count) in Runs(spans.Keys))
        {
            table.Append(CultureInfo.InvariantCulture, $"{start} {count}\n");
            for (int number = start; number < start + count; number++)
            {
                table.Append(CultureInfo.InvariantCulture, $"{spans[number].Offset:D10} {objects[number].Generation:D5} n\r\n");
            }
        }

        table.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {size}{common} >>\n");
        output.Write(Encoding.ASCII.GetBytes(table.ToString()));
    }

    /// <summary>The xref stream is itself the next new object: it lists its own offset too.</summary>
    private void WriteXrefStream(MemoryStream output, SortedDictionary<int, PdfObjectSpan> spans, long xref, int size, string common)
    {
        const int RowLength = 7;
        int self = size;
        List<int> numbers = [.. spans.Keys, self];
        byte[] rows = new byte[numbers.Count * RowLength];
        for (int i = 0; i < numbers.Count; i++)
        {
            (long offset, int generation) = numbers[i] == self ? (xref, 0) : (spans[numbers[i]].Offset, objects[numbers[i]].Generation);
            Span<byte> row = rows.AsSpan(i * RowLength, RowLength);
            row[0] = 1;
            row[1] = (byte)(offset >> 24);
            row[2] = (byte)(offset >> 16);
            row[3] = (byte)(offset >> 8);
            row[4] = (byte)offset;
            row[5] = (byte)(generation >> 8);
            row[6] = (byte)generation;
        }

        string index = string.Join(' ', Runs(numbers).Select(run => string.Create(CultureInfo.InvariantCulture, $"{run.Start} {run.Count}")));
        byte[] payload = PdfWriter.Deflate(rows);
        string dictionary = string.Create(CultureInfo.InvariantCulture, $"<< /Type /XRef /Size {self + 1} /Index [{index}] /W [1 4 2]{common} /Filter /FlateDecode /Length {payload.Length} >>");
        output.Write(Encoding.ASCII.GetBytes($"{self} 0 obj\n"));
        output.Write(PdfWriter.StreamObject(dictionary, payload));
        output.Write("\nendobj\n"u8);
    }

    /// <summary>Contiguous runs of ascending object numbers: one xref subsection (or /Index pair) each.</summary>
    private static List<(int Start, int Count)> Runs(IEnumerable<int> numbers)
    {
        List<(int Start, int Count)> runs = [];
        foreach (int number in numbers)
        {
            if (runs.Count > 0 && runs[^1].Start + runs[^1].Count == number)
            {
                runs[^1] = (runs[^1].Start, runs[^1].Count + 1);
            }
            else
            {
                runs.Add((number, 1));
            }
        }

        return runs;
    }

    private static PdfDocument Open(byte[] pdf)
    {
        PdfDocument document;
        try
        {
            document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false, SkipMissingFonts = true });
        }
        catch (PdfDocumentEncryptedException exception)
        {
            throw new NotSupportedException("The document is encrypted: an incremental update cannot be written to it.", exception);
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException or OperationCanceledException))
        {
            throw new InvalidDataException($"PdfPig cannot open the document in strict mode ({exception.Message}). Repair it first, for example through PdfMerger.Merge.", exception);
        }

        if (document.IsEncrypted || document.Structure.Trailer.EncryptionToken is not null)
        {
            document.Dispose();
            throw new NotSupportedException("The document is encrypted: an incremental update cannot be written to it.");
        }

        return document;
    }

    /// <summary>The offset after the file's last <c>startxref</c> keyword.</summary>
    private static long LastStartXref(byte[] pdf)
    {
        int at = pdf.AsSpan().LastIndexOf("startxref"u8);
        if (at < 0)
        {
            throw new InvalidDataException("The document has no startxref.");
        }

        ReadOnlySpan<byte> rest = pdf.AsSpan(at + "startxref".Length);
        int start = 0;
        while (start < rest.Length && IsWhiteSpace(rest[start]))
        {
            start++;
        }

        int end = start;
        while (end < rest.Length && rest[end] is >= (byte)'0' and <= (byte)'9')
        {
            end++;
        }

        if (end == start || !long.TryParse(rest[start..end], NumberStyles.None, CultureInfo.InvariantCulture, out long offset) || offset >= pdf.Length)
        {
            throw new InvalidDataException("The document's startxref offset is missing or out of range.");
        }

        return offset;
    }

    private static bool IsClassicTable(byte[] pdf, long offset)
    {
        int at = (int)offset;
        while (at < pdf.Length && IsWhiteSpace(pdf[at]))
        {
            at++;
        }

        return pdf.AsSpan(at).StartsWith("xref"u8);
    }

    private static bool IsWhiteSpace(byte value) => value is (byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t' or (byte)'\f' or 0;

    private static byte[]? IdBytes(IToken token) => token switch
    {
        HexToken hex => [.. hex.Bytes],
        StringToken text => text.GetBytes(),
        _ => null,
    };
}

/// <summary>Where one object written by <see cref="PdfUpdate.Finish"/> sits in the output.</summary>
/// <param name="Offset">The byte offset of its <c>n g obj</c> header (the value written in the cross-reference section).</param>
/// <param name="Length">Its length in bytes, from the header up to and including <c>endobj</c>.</param>
internal readonly record struct PdfObjectSpan(long Offset, int Length);

/// <summary>
/// The bytes of a finished incremental update and where each new object landed in them. A
/// signature (issue #85) writes its <c>/Contents</c> and <c>/ByteRange</c> as fixed-width
/// placeholders, finds them with <see cref="Locate"/>, and patches <see cref="Bytes"/> in place
/// without changing any length, so every offset stays valid.
/// </summary>
internal sealed class PdfUpdateResult(byte[] bytes, IReadOnlyDictionary<int, PdfObjectSpan> objects, long xrefOffset)
{
    /// <summary>The whole file: the original bytes followed by the update. Mutable, for in-place patches of the same length.</summary>
    public byte[] Bytes { get; } = bytes;

    /// <summary>Each object written by the update, by object number in ascending order.</summary>
    public IReadOnlyDictionary<int, PdfObjectSpan> Objects { get; } = objects;

    /// <summary>The offset of the update's cross-reference section (its <c>startxref</c> value).</summary>
    public long XrefOffset { get; } = xrefOffset;

    /// <summary>The absolute offset of the first occurrence of <paramref name="marker"/> inside object <paramref name="objectNumber"/>.</summary>
    /// <exception cref="KeyNotFoundException">The update wrote no such object.</exception>
    /// <exception cref="ArgumentException">The object does not contain the marker.</exception>
    public long Locate(int objectNumber, ReadOnlySpan<byte> marker)
    {
        PdfObjectSpan span = Objects[objectNumber];
        int at = Bytes.AsSpan((int)span.Offset, span.Length).IndexOf(marker);
        return at < 0
            ? throw new ArgumentException($"Object {objectNumber} does not contain the marker.", nameof(marker))
            : span.Offset + at;
    }
}
