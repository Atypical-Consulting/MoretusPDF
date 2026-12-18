namespace MoretusPDF.Demo.Documents.Generation;

/// <summary>
/// Reads the number of pages of a PDF written by MoretusPDF, without a PDF library: generating a
/// document then does not load PdfPig (3.5 MB), which only the Merge page needs.
/// </summary>
/// <remarks>
/// It only has to read MoretusPDF's own output. The generator and the merger both serialize through the
/// library's one PDF writer, which always writes the same plain structure: a classic cross-reference
/// table (<c>xref</c>, one subsection <c>0 N</c>, 20-byte entries, no object or xref streams), a trailer
/// with <c>/Root c 0 R</c>, a catalog that starts <c>&lt;&lt; /Type /Catalog /Pages p 0 R</c> and one flat
/// page tree node <c>&lt;&lt; /Type /Pages /Kids [...] /Count N &gt;&gt;</c>. The reader follows that chain
/// (startxref, trailer, xref offsets, catalog, page tree) and checks each step, so it never searches
/// content streams, which may be compressed binary. Any other layout throws
/// <see cref="InvalidDataException"/> rather than guessing. A test checks that it agrees with PdfPig on
/// every document the Studio generates.
/// </remarks>
internal static class PdfPageCount
{
    private const int XrefEntryLength = 20;

    /// <summary>Returns the <c>/Count</c> of the page tree, checked against the number of its kids.</summary>
    /// <exception cref="InvalidDataException">The bytes are not laid out the way MoretusPDF writes a PDF.</exception>
    public static int Read(ReadOnlySpan<byte> pdf)
    {
        Expect(pdf, 0, "%PDF-"u8);
        int startxref = pdf.LastIndexOf("startxref"u8);
        if (startxref < 0)
        {
            throw Invalid("there is no startxref");
        }

        int position = Expect(pdf, Number(pdf, startxref + "startxref".Length, out _), "xref"u8);
        if (Number(pdf, position, out position) != 0)
        {
            throw Invalid("the cross-reference table does not start at object 0");
        }

        int size = Number(pdf, position, out position);
        int entries = SkipWhitespace(pdf, position);
        int trailer = Expect(pdf, Offset(pdf, entries + ((long)size * XrefEntryLength)), "trailer"u8);
        int root = pdf[trailer..startxref].IndexOf("/Root"u8);
        if (root < 0)
        {
            throw Invalid("the trailer has no /Root");
        }

        int catalog = Expect(pdf, ObjectBody(pdf, entries, size, Reference(pdf, trailer + root + "/Root".Length)), "<< /Type /Catalog /Pages"u8);
        int kids = Expect(pdf, ObjectBody(pdf, entries, size, Reference(pdf, catalog)), "<< /Type /Pages /Kids ["u8);
        int end = pdf[kids..].IndexOf((byte)']');
        if (end < 0)
        {
            throw Invalid("the page tree /Kids array is not closed");
        }

        int count = Number(pdf, Expect(pdf, kids + end + 1, "/Count"u8), out _);
        if (pdf.Slice(kids, end).Count((byte)'R') != count)
        {
            throw Invalid("the page tree /Count does not match its /Kids");
        }

        return count;
    }

    /// <summary>The position just after the <c>id 0 obj</c> header of object <paramref name="id"/>.</summary>
    private static int ObjectBody(ReadOnlySpan<byte> pdf, int entries, int size, int id)
    {
        if (id < 1 || id >= size)
        {
            throw Invalid($"object {id} is not in the cross-reference table");
        }

        int entry = Offset(pdf, entries + ((long)id * XrefEntryLength));
        if (entry + XrefEntryLength > pdf.Length || pdf[entry + 17] != (byte)'n')
        {
            throw Invalid($"object {id} has no in-use cross-reference entry");
        }

        int start = Offset(pdf, Number(pdf, entry, out _));
        if (Number(pdf, start, out int position) != id || Number(pdf, position, out position) != 0)
        {
            throw Invalid($"the cross-reference offset of object {id} is wrong");
        }

        return Expect(pdf, position, "obj"u8);
    }

    /// <summary>Reads <c>id 0 R</c> and returns id.</summary>
    private static int Reference(ReadOnlySpan<byte> pdf, int position)
    {
        int id = Number(pdf, position, out position);
        if (Number(pdf, position, out position) != 0)
        {
            throw Invalid("an indirect reference has a non-zero generation");
        }

        Expect(pdf, position, "R"u8);
        return id;
    }

    /// <summary>Skips white space, checks that <paramref name="token"/> follows and returns the position after it.</summary>
    private static int Expect(ReadOnlySpan<byte> pdf, int position, ReadOnlySpan<byte> token)
    {
        position = SkipWhitespace(pdf, position);
        if (!pdf[position..].StartsWith(token))
        {
            throw Invalid($"expected \"{System.Text.Encoding.ASCII.GetString(token)}\" at offset {position}");
        }

        return position + token.Length;
    }

    /// <summary>Skips white space and reads a non-negative decimal integer.</summary>
    private static int Number(ReadOnlySpan<byte> pdf, int position, out int end)
    {
        position = SkipWhitespace(pdf, position);
        long value = 0;
        end = position;
        while (end < pdf.Length && char.IsAsciiDigit((char)pdf[end]))
        {
            value = (value * 10) + (pdf[end] - '0');
            if (value > int.MaxValue)
            {
                throw Invalid($"the number at offset {position} is too large");
            }

            end++;
        }

        return end > position ? (int)value : throw Invalid($"expected a number at offset {position}");
    }

    private static int SkipWhitespace(ReadOnlySpan<byte> pdf, int position)
    {
        position = Offset(pdf, position);
        while (position < pdf.Length && pdf[position] is (byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t')
        {
            position++;
        }

        return position;
    }

    private static int Offset(ReadOnlySpan<byte> pdf, long position) =>
        position >= 0 && position <= pdf.Length ? (int)position : throw Invalid($"offset {position} is outside the file");

    private static InvalidDataException Invalid(string reason) => new($"The generated PDF could not be read back: {reason}.");
}
