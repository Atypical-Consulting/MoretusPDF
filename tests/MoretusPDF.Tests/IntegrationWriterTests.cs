using System.IO.Compression;
using System.Text;
using MoretusPDF.Pdf;
using MoretusPDF.Rendering;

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

    [Fact]
    public void AppendNum_appends_the_characters_Num_returns()
    {
        Random random = new(5);
        List<double> values = [0, -0.0, 0.00005, 0.00004999, 999999999.99995, 1e9, -1e9, 1e10, -1e10, double.NaN, double.PositiveInfinity, 0.5, -12.34567, 100, 12345.6789];
        for (int i = 0; i < 100_000; i++)
        {
            values.Add((random.NextDouble() * 2 - 1) * 1e10);
            values.Add((random.NextDouble() * 2 - 1) * 1000);
        }

        StringBuilder builder = new();
        foreach (double value in values)
        {
            builder.Clear();
            PdfFormat.AppendNum(builder, value);
            Assert.Equal(PdfFormat.Num(value), builder.ToString());
        }
    }

    [Fact]
    public void AppendOperands_appends_the_characters_Operands_returns()
    {
        Random random = new(6);
        StringBuilder builder = new();
        for (int i = 0; i < 1_000; i++)
        {
            PdfColor color = new((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), 255);
            builder.Clear();
            color.AppendOperands(builder);
            Assert.Equal(color.Operands, builder.ToString());
        }
    }
}
