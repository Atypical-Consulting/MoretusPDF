using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Filters;
using UglyToad.PdfPig.Tokens;
using static MoretusPDF.Pdf.PdfFormat;

namespace MoretusPDF.Pdf;

/// <summary>
/// Copies objects of an existing PDF (read by PdfPig: object streams, xref streams, incremental
/// updates, owner-password encryption) into a <see cref="PdfWriter"/>. Streams keep their original
/// filters; PdfPig has already removed the encryption.
/// </summary>
internal sealed class PdfImporter : IDisposable
{
    private static readonly string[] Inherited = ["Resources", "MediaBox", "CropBox", "Rotate"];

    private readonly PdfDocument document;
    private readonly PdfWriter writer;
    private readonly Dictionary<IndirectReference, int> map = [];
    private readonly Queue<IndirectReference> pending = new();

    public PdfImporter(byte[] pdf, PdfWriter writer)
    {
        document = Open(pdf);
        this.writer = writer;
    }

    public static PdfDocument Open(byte[] pdf) =>
        PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });

    public void Dispose() => document.Dispose();

    /// <summary>Size of a page in points (crop box, falling back to media box).</summary>
    public (float Width, float Height) PageSize(int pageNumber)
    {
        double[] box = Box(Page(pageNumber).Attributes);
        return ((float)(box[2] - box[0]), (float)(box[3] - box[1]));
    }

    /// <summary>
    /// Copies every page under <paramref name="parentId"/> and returns the new page ids. Throws if
    /// the document or any page content cannot be read, so callers can treat the file as unreadable.
    /// </summary>
    public IReadOnlyList<int> ImportPages(int parentId)
    {
        List<PageNode> pages = Pages();
        if (pages.Count == 0)
        {
            throw new InvalidDataException("The document has no pages.");
        }

        // Reserve page ids first so links and annotations pointing at pages resolve to the copies.
        foreach (PageNode page in pages)
        {
            map[page.Reference] = writer.Reserve();
        }

        foreach (PageNode page in pages)
        {
            _ = Content(page.Attributes);
            StringBuilder dictionary = new($"<< /Type /Page /Parent {parentId} 0 R");
            foreach ((string key, IToken value) in page.Attributes)
            {
                if (key is not "Type" and not "Parent")
                {
                    dictionary.Append(' ').Append(Name(key)).Append(' ');
                    Write(value, dictionary);
                }
            }

            writer.Set(map[page.Reference], dictionary.Append(" >>").ToString());
        }

        Flush();
        return [.. pages.Select(p => map[p.Reference])];
    }

    /// <summary>Copies one page as a Form XObject, so it can be drawn (vectorially) under other content.</summary>
    public int ImportAsForm(int pageNumber)
    {
        Dictionary<string, IToken> attributes = Page(pageNumber).Attributes;
        double[] box = Box(attributes);
        StringBuilder dictionary = new($" /Type /XObject /Subtype /Form /BBox [{string.Join(' ', box.Select(Num))}] /Matrix [1 0 0 1 {Num(-box[0])} {Num(-box[1])}]");
        if (attributes.TryGetValue("Resources", out IToken? resources))
        {
            dictionary.Append(" /Resources ");
            Write(resources, dictionary);
        }

        // ponytail: page /Rotate is ignored; templates are expected upright (A4 portrait forms).
        int id = writer.AddStream(dictionary.ToString(), Content(attributes));
        Flush();
        return id;
    }

    /// <summary>Copies the document information dictionary, if any.</summary>
    public int? ImportInfo()
    {
        if (document.Structure.Trailer.Info is not IToken info)
        {
            return null;
        }

        StringBuilder text = new();
        Write(info, text);
        Flush();
        return info is IndirectReferenceToken ? map[((IndirectReferenceToken)info).Data] : writer.Add(text.ToString());
    }

    private PageNode Page(int pageNumber)
    {
        List<PageNode> pages = Pages();
        return pageNumber >= 1 && pageNumber <= pages.Count
            ? pages[pageNumber - 1]
            : throw new ArgumentOutOfRangeException(nameof(pageNumber), $"The document has {pages.Count} page(s).");
    }

    private List<PageNode> Pages()
    {
        List<PageNode> pages = [];
        HashSet<IndirectReference> visited = [];
        IToken root = document.Structure.Catalog.CatalogDictionary.Data["Pages"];
        Walk(root, [], pages, visited);
        return pages;
    }

    private void Walk(IToken token, Dictionary<string, IToken> inherited, List<PageNode> pages, HashSet<IndirectReference> visited)
    {
        if (token is not IndirectReferenceToken reference || !visited.Add(reference.Data) || visited.Count > 100_000)
        {
            return;
        }

        if (Resolve(token) is not DictionaryToken node)
        {
            return;
        }

        Dictionary<string, IToken> attributes = new(inherited);
        foreach ((string key, IToken value) in node.Data)
        {
            if (key != "Kids" || Resolve(node.Data.GetValueOrDefault("Type")) is NameToken { Data: "Page" })
            {
                attributes[key] = value;
            }
        }

        if (Resolve(node.Data.GetValueOrDefault("Kids")) is ArrayToken kids && Resolve(node.Data.GetValueOrDefault("Type")) is not NameToken { Data: "Page" })
        {
            Dictionary<string, IToken> forChildren = attributes
                .Where(a => Inherited.Contains(a.Key))
                .ToDictionary(a => a.Key, a => a.Value);
            foreach (IToken kid in kids.Data)
            {
                Walk(kid, forChildren, pages, visited);
            }

            return;
        }

        pages.Add(new PageNode(reference.Data, attributes));
    }

    /// <summary>Decoded, concatenated content streams of a page. Also proves the content is readable.</summary>
    private byte[] Content(Dictionary<string, IToken> attributes)
    {
        IToken? contents = Resolve(attributes.GetValueOrDefault("Contents"));
        IEnumerable<IToken> streams = contents is ArrayToken array ? array.Data : contents is null ? [] : [contents];
        using MemoryStream output = new();
        foreach (IToken item in streams)
        {
            if (Resolve(item) is StreamToken stream)
            {
                output.Write(stream.Decode(DefaultFilterProvider.Instance).Span);
                output.WriteByte((byte)'\n');
            }
        }

        return output.ToArray();
    }

    private double[] Box(Dictionary<string, IToken> attributes)
    {
        IToken? box = Resolve(attributes.GetValueOrDefault("CropBox")) ?? Resolve(attributes.GetValueOrDefault("MediaBox"));
        if (box is ArrayToken { Length: 4 } array && array.Data.Select(Resolve).All(t => t is NumericToken))
        {
            double[] values = [.. array.Data.Select(t => ((NumericToken)Resolve(t)!).Double)];
            return [Math.Min(values[0], values[2]), Math.Min(values[1], values[3]), Math.Max(values[0], values[2]), Math.Max(values[1], values[3])];
        }

        return [0, 0, 595.28, 841.89];
    }

    private IToken? Resolve(IToken? token) =>
        token is IndirectReferenceToken reference ? document.Structure.GetObject(reference.Data)?.Data : token;

    /// <summary>Copies every object reached so far. A missing object becomes null, as PDF readers do.</summary>
    private void Flush()
    {
        while (pending.TryDequeue(out IndirectReference reference))
        {
            IToken? token = document.Structure.GetObject(reference)?.Data;
            int id = map[reference];
            if (token is StreamToken stream)
            {
                StringBuilder dictionary = new("<<");
                foreach ((string key, IToken value) in stream.StreamDictionary.Data)
                {
                    if (key != "Length")
                    {
                        dictionary.Append(' ').Append(Name(key)).Append(' ');
                        Write(value, dictionary);
                    }
                }

                byte[] data = FirstFilter(stream.StreamDictionary) == "FlateDecode"
                    ? CheckedFlate(stream.Data.Span, reference)
                    : stream.Data.ToArray();
                dictionary.Append(CultureInfo.InvariantCulture, $" /Length {data.Length} >>");
                writer.SetRaw(id, PdfWriter.StreamObject(dictionary.ToString(), data));
                continue;
            }

            StringBuilder text = new();
            Write(token ?? NullToken.Instance, text);
            writer.Set(id, text.ToString());
        }
    }

    private string? FirstFilter(DictionaryToken dictionary) => Resolve(dictionary.Data.GetValueOrDefault("Filter")) switch
    {
        NameToken name => name.Data,
        ArrayToken { Length: > 0 } array => (Resolve(array.Data[0]) as NameToken)?.Data,
        _ => null,
    };

    /// <summary>
    /// Copying a FlateDecode stream verbatim must not write corrupt zlib data: data that does not
    /// inflate makes the document unreadable (the merger skips and reports it). Data that inflates
    /// but ends early or carries a wrong Adler-32 trailer is re-compressed as readers decode it.
    /// </summary>
    private static byte[] CheckedFlate(ReadOnlySpan<byte> data, IndirectReference reference)
    {
        byte[] inflated;
        try
        {
            using MemoryStream input = new(data.ToArray());
            using ZLibStream zlib = new(input, CompressionMode.Decompress);
            using MemoryStream output = new();
            zlib.CopyTo(output);
            inflated = output.ToArray();
        }
        catch (InvalidDataException exception)
        {
            throw new InvalidDataException($"Object {reference.ObjectNumber}: corrupt FlateDecode stream ({exception.Message})", exception);
        }

        bool complete = data.Length >= 6 && Adler32(inflated) == BinaryPrimitives.ReadUInt32BigEndian(data[^4..]);
        return complete ? data.ToArray() : PdfWriter.Deflate(inflated);
    }

    private static uint Adler32(byte[] data)
    {
        uint a = 1;
        uint b = 0;
        foreach (byte value in data)
        {
            a = (a + value) % 65521;
            b = (b + a) % 65521;
        }

        return (b << 16) | a;
    }

    private void Write(IToken token, StringBuilder output)
    {
        switch (token)
        {
            case IndirectReferenceToken reference:
                if (!map.TryGetValue(reference.Data, out int id))
                {
                    id = writer.Reserve();
                    map[reference.Data] = id;
                    pending.Enqueue(reference.Data);
                }

                output.Append(CultureInfo.InvariantCulture, $"{id} 0 R");
                break;
            case NameToken name:
                output.Append(Name(name.Data));
                break;
            case NumericToken number:
                output.Append(number.HasDecimalPlaces ? Num(number.Double) : number.Long.ToString(CultureInfo.InvariantCulture));
                break;
            case BooleanToken boolean:
                output.Append(boolean.Data ? "true" : "false");
                break;
            case StringToken text:
                output.Append('<').Append(Convert.ToHexString(text.GetBytes())).Append('>');
                break;
            case HexToken hex:
                output.Append('<').Append(Convert.ToHexString(hex.Bytes)).Append('>');
                break;
            case ArrayToken array:
                output.Append('[');
                foreach (IToken item in array.Data)
                {
                    Write(item, output);
                    output.Append(' ');
                }

                output.Append(']');
                break;
            case DictionaryToken dictionary:
                output.Append("<<");
                foreach ((string key, IToken value) in dictionary.Data)
                {
                    output.Append(' ').Append(Name(key)).Append(' ');
                    Write(value, output);
                }

                output.Append(" >>");
                break;
            default:
                output.Append("null");
                break;
        }
    }

    private sealed record PageNode(IndirectReference Reference, Dictionary<string, IToken> Attributes);
}
