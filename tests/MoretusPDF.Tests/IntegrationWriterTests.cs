using System.IO.Compression;
using MoretusPDF.Pdf;

namespace MoretusPDF.Tests;

/// <summary>Defects found while integrating the feature tracks.</summary>
public sealed class IntegrationWriterTests
{
    /// <summary>
    /// On .NET 10, a ZLibStream that receives no data writes nothing at all, so an empty FlateDecode
    /// stream (a merged source stream that decodes to nothing) was written with /Length 0, which is
    /// not zlib data. Found by the validation harness on the NASA corpus file under net10.0 only.
    /// </summary>
    [Fact]
    public void Deflating_nothing_gives_a_valid_empty_zlib_stream()
    {
        byte[] zlib = PdfWriter.Deflate([]);

        Assert.True(zlib.Length >= 6);
        using MemoryStream input = new(zlib);
        using ZLibStream inflater = new(input, CompressionMode.Decompress);
        using MemoryStream output = new();
        inflater.CopyTo(output);
        Assert.Equal(0, output.Length);
        Assert.Equal([0x00, 0x00, 0x00, 0x01], zlib[^4..]); // Adler-32 of no data
    }

    [Fact]
    public void Deflating_data_round_trips()
    {
        byte[] data = [.. Enumerable.Range(0, 5000).Select(i => (byte)(i * 7))];
        using MemoryStream input = new(PdfWriter.Deflate(data));
        using ZLibStream inflater = new(input, CompressionMode.Decompress);
        using MemoryStream output = new();
        inflater.CopyTo(output);
        Assert.Equal(data, output.ToArray());
    }
}
