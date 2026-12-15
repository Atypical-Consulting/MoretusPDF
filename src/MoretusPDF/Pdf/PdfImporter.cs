using System.Globalization;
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

    /// <summary>
    /// Displayed size of a page in points: the crop box (clipped to the media box), turned by the
    /// page's /Rotate, as a viewer shows it.
    /// </summary>
    public (float Width, float Height) PageSize(int pageNumber)
    {
        Dictionary<string, IToken> attributes = Page(pageNumber).Attributes;
        double[] box = Box(attributes);
        (double width, double height) = (box[2] - box[0], box[3] - box[1]);
        return Rotation(attributes) % 180 == 0 ? ((float)width, (float)height) : ((float)height, (float)width);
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

    /// <summary>
    /// Copies one page as a Form XObject, so it can be drawn (vectorially) under other content. The
    /// form is clipped to the visible box and its /Matrix applies the page's /Rotate, so in form
    /// space the page appears upright from (0, 0) to <see cref="PageSize"/>, as a viewer shows it.
    /// </summary>
    public int ImportAsForm(int pageNumber)
    {
        Dictionary<string, IToken> attributes = Page(pageNumber).Attributes;
        double[] box = Box(attributes);
        (double left, double bottom, double right, double top) = (box[0], box[1], box[2], box[3]);

        // Maps the visible box onto [0 0 w h] after turning it clockwise (as /Rotate is displayed).
        double[] matrix = Rotation(attributes) switch
        {
            90 => [0, -1, 1, 0, -bottom, right],
            180 => [-1, 0, 0, -1, right, top],
            270 => [0, 1, -1, 0, top, -left],
            _ => [1, 0, 0, 1, -left, -bottom],
        };
        StringBuilder dictionary = new($" /Type /XObject /Subtype /Form /BBox [{string.Join(' ', box.Select(Num))}] /Matrix [{string.Join(' ', matrix.Select(Num))}]");
        if (attributes.TryGetValue("Resources", out IToken? resources))
        {
            dictionary.Append(" /Resources ");
            Write(resources, dictionary);
        }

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

    /// <summary>
    /// Copies the top-level items of the document outline (bookmarks) with their subtrees. Call it
    /// after <see cref="ImportPages"/> so destinations point at the copied pages. Each item is
    /// returned without /Parent, /Prev and /Next, for the caller to chain under its own root.
    /// </summary>
    public IReadOnlyList<OutlineItem> ImportOutline()
    {
        List<OutlineItem> items = [];
        if (Resolve(Catalog.GetValueOrDefault("Outlines")) is not DictionaryToken root)
        {
            return items;
        }

        List<(int Id, DictionaryToken Item)> top = [];
        HashSet<IndirectReference> seen = [];
        IToken? next = root.Data.GetValueOrDefault("First");
        while (next is IndirectReferenceToken reference && seen.Add(reference.Data) && seen.Count <= 100_000 && Resolve(next) is DictionaryToken item)
        {
            if (!map.ContainsKey(reference.Data))
            {
                // Reserved before copying, so children whose /Parent is this item point at the copy.
                map[reference.Data] = writer.Reserve();
                top.Add((map[reference.Data], item));
            }

            next = item.Data.GetValueOrDefault("Next");
        }

        foreach ((int id, DictionaryToken item) in top)
        {
            StringBuilder entries = new();
            foreach ((string key, IToken value) in item.Data)
            {
                if (key is not "Parent" and not "Prev" and not "Next")
                {
                    entries.Append(' ').Append(Name(key)).Append(' ');
                    Write(value, entries);
                }
            }

            int open = Resolve(item.Data.GetValueOrDefault("Count")) is NumericToken { Int: > 0 } count ? count.Int : 0;
            items.Add(new OutlineItem(id, entries.ToString(), 1 + open));
        }

        Flush();
        return items;
    }

    /// <summary>
    /// Copies the named destinations that outline items and links may refer to (catalog /Dests and
    /// the /Dests name tree) and returns the catalog entries for them, or an empty string. Other
    /// name trees (JavaScript, embedded files) are deliberately left out.
    /// </summary>
    public string ImportNamedDestinations()
    {
        StringBuilder entries = new();
        if (Catalog.GetValueOrDefault("Dests") is IToken dests && Resolve(dests) is DictionaryToken)
        {
            entries.Append(" /Dests ");
            Write(dests, entries);
        }

        if (Resolve(Catalog.GetValueOrDefault("Names")) is DictionaryToken names && names.Data.GetValueOrDefault("Dests") is IToken tree && Resolve(tree) is DictionaryToken)
        {
            entries.Append(" /Names << /Dests ");
            Write(tree, entries);
            entries.Append(" >>");
        }

        Flush();
        return entries.ToString();
    }

    private IReadOnlyDictionary<string, IToken> Catalog => document.Structure.Catalog.CatalogDictionary.Data;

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

    /// <summary>Visible box [llx lly urx ury]: the crop box clipped to the media box, as viewers show it.</summary>
    private double[] Box(Dictionary<string, IToken> attributes)
    {
        double[] media = Rectangle(attributes.GetValueOrDefault("MediaBox")) ?? [0, 0, 612, 792];
        if (Rectangle(attributes.GetValueOrDefault("CropBox")) is not double[] crop)
        {
            return media;
        }

        double[] visible = [Math.Max(crop[0], media[0]), Math.Max(crop[1], media[1]), Math.Min(crop[2], media[2]), Math.Min(crop[3], media[3])];
        return visible[2] > visible[0] && visible[3] > visible[1] ? visible : media;
    }

    /// <summary>A normalized rectangle (lower-left first), or null when the entry is missing, malformed or empty.</summary>
    private double[]? Rectangle(IToken? token)
    {
        if (Resolve(token) is ArrayToken { Length: 4 } array && array.Data.Select(Resolve).All(t => t is NumericToken))
        {
            double[] values = [.. array.Data.Select(t => ((NumericToken)Resolve(t)!).Double)];
            double[] box = [Math.Min(values[0], values[2]), Math.Min(values[1], values[3]), Math.Max(values[0], values[2]), Math.Max(values[1], values[3])];
            return box[2] > box[0] && box[3] > box[1] ? box : null;
        }

        return null;
    }

    /// <summary>
    /// The page's /Rotate (inherited too) as 0, 90, 180 or 270 degrees clockwise. Like pdf.js, a
    /// value that is not a multiple of 90 is ignored.
    /// </summary>
    private int Rotation(Dictionary<string, IToken> attributes)
    {
        if (Resolve(attributes.GetValueOrDefault("Rotate")) is not NumericToken number || number.Double % 90 != 0 || Math.Abs(number.Double) > 1_000_000)
        {
            return 0;
        }

        return (((int)number.Double % 360) + 360) % 360;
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

                dictionary.Append(CultureInfo.InvariantCulture, $" /Length {stream.Data.Length} >>");
                writer.SetRaw(id, PdfWriter.StreamObject(dictionary.ToString(), stream.Data.Span));
                continue;
            }

            StringBuilder text = new();
            Write(token ?? NullToken.Instance, text);
            writer.Set(id, text.ToString());
        }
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

/// <summary>A copied top-level outline item: its object id, its entries without links, and how many items it shows.</summary>
internal sealed record OutlineItem(int Id, string Entries, int Visible);
