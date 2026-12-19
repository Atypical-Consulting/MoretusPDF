using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using MoretusPDF.Pdf.Security;

namespace MoretusPDF.Pdf;

/// <summary>
/// Writes a PDF file object by object, entirely in memory. Output depends only on the objects
/// written, in the order they are written: no clock, no random identifier.
/// </summary>
internal sealed class PdfWriter : IPdfObjectSink
{
    private readonly List<StoredObject?> objects = [];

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

    public void Set(int id, string body) => objects[id - 1] = new StoredObject(Encoding.Latin1.GetBytes(body), Payload: null, Closing: null);

    /// <summary>
    /// Sets a stream object whose payload is already encoded. <paramref name="dictionary"/> is the dictionary up to,
    /// not including, its /Length entry: <see cref="Finish"/> writes <c> /Length n</c>, then <paramref name="closing"/>
    /// (<c>&gt;&gt;</c> or <c> &gt;&gt;</c>), so the length stays right when the payload is encrypted.
    /// </summary>
    public void SetEncodedStream(int id, string dictionary, byte[] payload, string closing) =>
        objects[id - 1] = new StoredObject(Encoding.Latin1.GetBytes(dictionary), payload, closing);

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
        SetEncodedStream(id, $"<<{dictionaryEntries}{filter}", payload, ">>");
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

    /// <summary>
    /// Serializes the file. The trailer /ID is a hash of the written body, so it is stable and content-addressed.
    /// With <paramref name="encryption"/>, every string and stream is encrypted (AES-256, revision 6) by a handler
    /// seeded with the SHA-256 of the unencrypted body, the /Encrypt dictionary is appended as the last object (in
    /// clear), and the trailer gains /Encrypt. Strings and streams are encrypted in one pass, in object order and,
    /// inside an object, in writing order (the dictionary's strings, then the stream data), the order a caller's
    /// <see cref="EncryptionOptions.Randomness"/> is drawn in.
    /// </summary>
    public byte[] Finish(int catalogId, int? infoId, EncryptionOptions? encryption = null)
    {
        StandardSecurityHandler? security = encryption is null ? null : new StandardSecurityHandler(encryption, ContentHash());
        int count = objects.Count + (security is null ? 0 : 1);
        using MemoryStream output = new();
        output.Write("%PDF-1.7\n%\xE2\xE3\xCF\xD3\n"u8);
        long[] offsets = new long[count];
        for (int i = 0; i < objects.Count; i++)
        {
            offsets[i] = output.Position;
            WriteObject(output, i + 1, objects[i], security);
        }

        string encrypt = string.Empty;
        if (security is not null)
        {
            // The /Encrypt dictionary itself is never encrypted.
            offsets[^1] = output.Position;
            WriteObject(output, count, new StoredObject(Encoding.ASCII.GetBytes(security.EncryptDictionary()), Payload: null, Closing: null), security: null);
            encrypt = string.Create(CultureInfo.InvariantCulture, $" /Encrypt {count} 0 R");
        }

        long xref = output.Position;
        StringBuilder table = new();
        table.Append(CultureInfo.InvariantCulture, $"xref\n0 {count + 1}\n0000000000 65535 f\r\n");
        foreach (long offset in offsets)
        {
            table.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n\r\n");
        }

        string id = Convert.ToHexString(SHA256.HashData(output.GetBuffer().AsSpan(0, (int)output.Length))[..16]);
        string info = infoId is int value ? $" /Info {value} 0 R" : string.Empty;
        table.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {count + 1} /Root {catalogId} 0 R{info}{encrypt} /ID [<{id}> <{id}>] >>\nstartxref\n{xref}\n%%EOF\n");
        output.Write(Encoding.ASCII.GetBytes(table.ToString()));
        return output.ToArray();
    }

    /// <summary>The SHA-256 of the unencrypted body (every object as <see cref="Finish"/> writes it without encryption), in object order.</summary>
    private byte[] ContentHash()
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using MemoryStream scratch = new();
        for (int i = 0; i < objects.Count; i++)
        {
            scratch.SetLength(0);
            WriteObject(scratch, i + 1, objects[i], security: null);
            hash.AppendData(scratch.GetBuffer(), 0, (int)scratch.Length);
        }

        return hash.GetHashAndReset();
    }

    /// <summary>Writes <c>n 0 obj</c>, the body (a missing object is null), and <c>endobj</c>, encrypting strings and stream data when <paramref name="security"/> is set.</summary>
    private static void WriteObject(MemoryStream output, int number, StoredObject? stored, StandardSecurityHandler? security)
    {
        output.Write(Encoding.ASCII.GetBytes($"{number} 0 obj\n"));
        if (stored is null)
        {
            output.Write("null"u8);
        }
        else
        {
            output.Write(security is null ? stored.Body : ObjectStrings.Rewrite(stored.Body, plain => security.Encrypt(number, plain)));
            if (stored.Payload is byte[] payload)
            {
                // With /EncryptMetadata false, the data of a /Type /Metadata stream stays in clear.
                byte[] data = security is null || (!security.EncryptMetadata && ObjectStrings.IsMetadata(stored.Body))
                    ? payload
                    : security.Encrypt(number, payload);
                output.Write(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $" /Length {data.Length}{stored.Closing}\nstream\n")));
                output.Write(data);
                output.Write("\nendstream"u8);
            }
        }

        output.Write("\nendobj\n"u8);
    }

    /// <summary>
    /// One object as written: a non-stream body, or a stream's dictionary up to its /Length entry with the
    /// encoded payload and the dictionary's closing (<c>&gt;&gt;</c> or <c> &gt;&gt;</c>).
    /// </summary>
    private sealed record StoredObject(byte[] Body, byte[]? Payload, string? Closing);

    /// <summary>
    /// The bytes of a complete, unencrypted stream object body: <paramref name="dictionary"/>, then the
    /// payload between <c>stream</c> and <c>endstream</c>. Used by <see cref="PdfUpdate"/>, which writes its own objects.
    /// </summary>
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
}
