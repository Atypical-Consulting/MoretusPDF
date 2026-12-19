namespace MoretusPDF.Pdf;

/// <summary>
/// Somewhere new indirect objects can be written and numbered: a whole file (<see cref="PdfWriter"/>)
/// or an incremental update appended to an existing file. Writers of shared parts (the form font,
/// field appearances) take this instead of a <see cref="PdfWriter"/>, so the same code serves both.
/// </summary>
internal interface IPdfObjectSink
{
    /// <summary>Writes an object whose body is <paramref name="body"/> (Latin-1) and returns its number.</summary>
    int Add(string body);

    /// <summary>
    /// Writes a stream object and returns its number. <paramref name="dictionaryEntries"/> are the
    /// dictionary entries other than <c>/Filter</c> and <c>/Length</c>, each preceded by a space.
    /// </summary>
    int AddStream(string dictionaryEntries, ReadOnlySpan<byte> data, bool compress = true);
}
