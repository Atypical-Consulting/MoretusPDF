using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace MoretusPDF.Pdf;

/// <summary>
/// Writes a PDF file object by object, entirely in memory. Output depends only on the objects
/// written, in the order they are written: no clock, no random identifier.
/// </summary>
internal sealed class PdfWriter : IPdfObjectSink
{
    private readonly List<byte[]?> objects = [];

    /// <summary>Number of allocated object ids. Rolling it back drops the objects allocated after.</summary>
    public int Count => objects.Count;

    public int Reserve()
    {
        objects.Add(null);
        return objects.Count;
    }

    public void Rollback(int count) => objects.RemoveRange(count, objects.Count - count);

    public int Add(string body)
    {
        int id = Reserve();
        Set(id, body);
        return id;
    }

    public void Set(int id, string body) => objects[id - 1] = Encoding.Latin1.GetBytes(body);

    public void SetRaw(int id, byte[] body) => objects[id - 1] = body;

    public int AddStream(string dictionaryEntries, ReadOnlySpan<byte> data, bool compress = true)
    {
        int id = Reserve();
        SetStream(id, dictionaryEntries, data, compress);
        return id;
    }

    public void SetStream(int id, string dictionaryEntries, ReadOnlySpan<byte> data, bool compress = true)
    {
        byte[] payload = compress ? Deflate(data) : data.ToArray();
        string filter = compress ? " /Filter /FlateDecode" : string.Empty;
        SetRaw(id, StreamObject($"<<{dictionaryEntries}{filter} /Length {payload.Length}>>", payload));
    }

    public static byte[] StreamObject(string dictionary, ReadOnlySpan<byte> payload)
    {
        byte[] head = Encoding.Latin1.GetBytes(dictionary + "\nstream\n");
        byte[] tail = "\nendstream"u8.ToArray();
        byte[] body = new byte[head.Length + payload.Length + tail.Length];
        head.CopyTo(body, 0);
        payload.CopyTo(body.AsSpan(head.Length));
        tail.CopyTo(body, head.Length + payload.Length);
        return body;
    }

    public static byte[] Deflate(ReadOnlySpan<byte> data)
    {
        // Some runtimes (.NET 10) write nothing at all when nothing was written to the ZLibStream:
        // an empty FlateDecode stream is not valid zlib data, so write the empty zlib stream instead.
        if (data.IsEmpty)
        {
            return [0x78, 0x9C, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01];
        }

        using MemoryStream output = new();
        using (ZLibStream zlib = new(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(data);
        }

        return output.ToArray();
    }

    /// <summary>Serializes the file. The trailer /ID is a hash of the body, so it is stable and content-addressed.</summary>
    public byte[] Finish(int catalogId, int? infoId)
    {
        using MemoryStream output = new();
        output.Write("%PDF-1.7\n%\xE2\xE3\xCF\xD3\n"u8);
        long[] offsets = new long[objects.Count];
        for (int i = 0; i < objects.Count; i++)
        {
            offsets[i] = output.Position;
            output.Write(Encoding.ASCII.GetBytes($"{i + 1} 0 obj\n"));
            output.Write(objects[i] ?? "null"u8.ToArray());
            output.Write("\nendobj\n"u8);
        }

        long xref = output.Position;
        StringBuilder table = new();
        table.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f\r\n");
        foreach (long offset in offsets)
        {
            table.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n\r\n");
        }

        string id = Convert.ToHexString(SHA256.HashData(output.GetBuffer().AsSpan(0, (int)output.Length))[..16]);
        string info = infoId is int value ? $" /Info {value} 0 R" : string.Empty;
        table.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Count + 1} /Root {catalogId} 0 R{info} /ID [<{id}> <{id}>] >>\nstartxref\n{xref}\n%%EOF\n");
        output.Write(Encoding.ASCII.GetBytes(table.ToString()));
        return output.ToArray();
    }
}
