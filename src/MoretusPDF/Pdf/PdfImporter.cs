using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using MoretusPDF.Operations;
using MoretusPDF.Pdf.Security;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Filters;
using UglyToad.PdfPig.Tokens;
using static MoretusPDF.Pdf.PdfFormat;

namespace MoretusPDF.Pdf;

/// <summary>
/// Copies objects of an existing PDF (read by PdfPig: object streams, xref streams, incremental
/// updates, encryption with an empty user password or a given one) into a <see cref="PdfWriter"/>.
/// Streams keep their original filters; PdfPig has already removed the encryption.
/// </summary>
internal sealed class PdfImporter : IDisposable
{
    private const int MaxPageTreeNodes = 1_000_000;
    private const int MaxPageTreeDepth = 256;
    private static readonly string[] Inherited = ["Resources", "MediaBox", "CropBox", "Rotate"];
    private static readonly System.Buffers.SearchValues<byte> Blank = System.Buffers.SearchValues.Create(" \t\r\n\f\0"u8);
    private static readonly ParsingOptions Options = new() { UseLenientParsing = true, SkipMissingFonts = true };

    private readonly PdfDocument document;
    private readonly PdfWriter writer;
    private readonly Dictionary<IndirectReference, int> map = [];
    private readonly Queue<IndirectReference> pending = new();

    // Page content streams judged by Content(): damaged ones are copied up to the damage.
    private readonly HashSet<IndirectReference> contentStreams = [];

    // Set by ImportAsForm: a PdfPage template has no skip-and-report fallback, so any damaged
    // Flate stream is copied as far as it decodes instead of failing the generation.
    private bool asForm;
    private readonly bool keepNamedDestinations;
    private Dictionary<string, IToken>? destinations;

    // Set by ImportPages when it copies a selection: the pages left out, treated as gone.
    private HashSet<IndirectReference>? dropped;

    /// <param name="pdf">The PDF to copy from.</param>
    /// <param name="writer">The writer receiving the copies.</param>
    /// <param name="keepNamedDestinations">
    /// True when the output catalog gets this document's named destinations (see
    /// <see cref="ImportNamedDestinations"/>), so links may keep naming them. Otherwise every
    /// destination name a link or GoTo action uses is replaced by the explicit destination it names
    /// in this document (or null when it names none), so it can never resolve into another document.
    /// </param>
    /// <param name="password">The user or owner password of an encrypted PDF; null when there is none.</param>
    public PdfImporter(byte[] pdf, PdfWriter writer, bool keepNamedDestinations = false, string? password = null)
    {
        document = Open(pdf, password);
        this.writer = writer;
        this.keepNamedDestinations = keepNamedDestinations;
    }

    /// <summary>
    /// Opens a PDF leniently, after the narrow repairs of <see cref="PdfRepair"/>: stream lengths
    /// running past the end of the file, and (only when PdfPig finds no trailer) a missing trailer.
    /// </summary>
    public static PdfDocument Open(byte[] pdf, string? password = null)
    {
        ParsingOptions options = password is null
            ? Options
            : new ParsingOptions { UseLenientParsing = Options.UseLenientParsing, SkipMissingFonts = Options.SkipMissingFonts, Password = password, Passwords = PasswordForms(password) };
        byte[] repaired = PdfRepair.StreamLengths(pdf);
        try
        {
            return PdfDocument.Open(repaired, options);
        }
        catch (PdfDocumentFormatException) when (PdfRepair.WithTrailer(repaired) is byte[] withTrailer)
        {
            return PdfDocument.Open(withTrailer, options);
        }
    }

    /// <summary>
    /// The password as given and, when it differs, its SASLprep form: PdfPig only UTF-8 encodes the
    /// password, while an AES-256 file (ours included) stores the hash of the prepared one.
    /// </summary>
    private static List<string> PasswordForms(string password)
    {
        List<string> forms = [password];
        try
        {
            string prepared = SaslPrep.PrepareText(password);
            if (!string.Equals(prepared, password, StringComparison.Ordinal))
            {
                forms.Add(prepared);
            }
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            // No prepared form (a prohibited character, or no normalisation data): try the password as given.
        }

        return forms;
    }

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
    public IReadOnlyList<int> ImportPages(int parentId) => ImportPages(parentId, null, 0);

    /// <summary>
    /// Copies the pages <paramref name="pageNumbers"/> names (1-based, in that order, repeats
    /// allowed; null for every page) under <paramref name="parentId"/> and returns the new page ids,
    /// one per occurrence. Pages left out are not written, and later copies treat them as gone:
    /// references to them become null and destinations to them are dropped. A non-zero
    /// <paramref name="rotation"/> is added to each page's /Rotate (modulo 360). Throws if the
    /// document or any page content cannot be read, so callers can treat the file as unreadable.
    /// </summary>
    public IReadOnlyList<int> ImportPages(int parentId, IReadOnlyList<int>? pageNumbers, int rotation)
    {
        List<PageNode> all = Pages();
        if (all.Count == 0)
        {
            throw new InvalidDataException("The document has no pages.");
        }

        List<PageNode> pages = all;
        if (pageNumbers is not null)
        {
            pages = [.. pageNumbers.Select(number => all[number - 1])];
            HashSet<IndirectReference> kept = [.. pages.Select(page => page.Reference)];
            dropped = [.. all.Select(page => page.Reference).Where(reference => !kept.Contains(reference))];
        }

        // Reserve page ids first so links and annotations pointing at pages resolve to the copies.
        // A page listed twice in the tree gets a second copy (as qpdf does); links go to the first.
        List<int> ids = [];
        foreach (PageNode page in pages)
        {
            int id = writer.Reserve();
            ids.Add(id);
            map.TryAdd(page.Reference, id);
        }

        HashSet<IndirectReference> copied = [];
        for (int index = 0; index < pages.Count; index++)
        {
            PageNode page = pages[index];
            _ = Content(page.Attributes);
            bool repeated = pageNumbers is not null && !copied.Add(page.Reference);
            StringBuilder dictionary = new($"<< /Type /Page /Parent {parentId} 0 R");
            foreach ((string key, IToken value) in page.Attributes)
            {
                if (key is not "Type" and not "Parent" && (rotation == 0 || key != "Rotate"))
                {
                    dictionary.Append(' ').Append(Name(key)).Append(' ');
                    if (repeated && key == "Annots")
                    {
                        WriteAnnotationCopies(value, ids[index], dictionary);
                    }
                    else
                    {
                        Write(value, dictionary);
                    }
                }
            }

            // Resources is required on a page; viewers treat a missing one as empty.
            if (!page.Attributes.ContainsKey("Resources"))
            {
                dictionary.Append(" /Resources << >>");
            }

            if (rotation != 0)
            {
                dictionary.Append(CultureInfo.InvariantCulture, $" /Rotate {(Rotation(page.Attributes) + rotation) % 360}");
            }

            writer.Set(ids[index], dictionary.Append(" >>").ToString());
        }

        Flush();
        return ids;
    }

    /// <summary>The number of pages in the document's page tree.</summary>
    public int PageCount => Pages().Count;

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

        asForm = true;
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
    /// Writes the document information dictionary changed by <paramref name="overrides"/> (see
    /// <see cref="InfoDictionary.Build"/>) and returns its id, or null when no entry is left.
    /// </summary>
    public int? ImportInfo(DocumentInfoOverride overrides)
    {
        List<(string Key, string Value)> entries = [];
        if (!overrides.ClearAll && TryResolve(document.Structure.Trailer.Info) is DictionaryToken info)
        {
            // A value that is replaced or removed is never written, so it cannot be left behind.
            IReadOnlyDictionary<string, string> changes = InfoDictionary.Changes(overrides);
            foreach ((string key, IToken value) in info.Data)
            {
                StringBuilder text = new();
                if (!changes.ContainsKey(key))
                {
                    Write(value, text);
                }

                entries.Add((key, text.ToString()));
            }

            Flush();
        }

        return InfoDictionary.Build(entries, overrides) is string body ? writer.Add(body) : null;
    }

    /// <summary>
    /// Copies the top-level items of the document outline (bookmarks) with their subtrees. Call it
    /// after <see cref="ImportPages(int, IReadOnlyList{int}, int)"/> so destinations point at the copied pages. Each item is
    /// returned without /Parent, /Prev and /Next, for the caller to chain under its own root.
    /// </summary>
    public IReadOnlyList<OutlineItem> ImportOutline()
    {
        List<OutlineItem> items = [];
        if (TryResolve(Catalog.GetValueOrDefault("Outlines")) is not DictionaryToken root)
        {
            return items;
        }

        if (dropped is not null)
        {
            return KeptOutline(root);
        }

        List<(int Id, DictionaryToken Item)> top = [];
        HashSet<IndirectReference> seen = [];
        IToken? next = root.Data.GetValueOrDefault("First");
        while (next is IndirectReferenceToken reference && seen.Add(reference.Data) && seen.Count <= 100_000 && TryResolve(next) is DictionaryToken item)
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

            int open = TryResolve(item.Data.GetValueOrDefault("Count")) is NumericToken { Int: > 0 } count ? count.Int : 0;
            items.Add(new OutlineItem(id, entries.ToString(), 1 + open));
        }

        Flush();
        return items;
    }

    /// <summary>
    /// The outline rebuilt for a page selection: an item pointing at a page left out is dropped and
    /// its kept children take its place; every other item keeps its entries and its open state.
    /// </summary>
    private List<OutlineItem> KeptOutline(DictionaryToken root)
    {
        List<OutlineItem> items = [];
        foreach (OutlineNode node in OutlineNodes(root.Data.GetValueOrDefault("First"), [], 0))
        {
            int id = writer.Reserve();
            (string entries, int shown) = OutlineEntries(node, id);
            items.Add(new OutlineItem(id, entries, 1 + shown));
        }

        Flush();
        return items;
    }

    /// <summary>The kept items of an outline level and their kept children (cycles, size and depth bounded).</summary>
    private List<OutlineNode> OutlineNodes(IToken? first, HashSet<IndirectReference> seen, int depth)
    {
        List<OutlineNode> nodes = [];
        IToken? next = first;
        while (depth <= MaxPageTreeDepth && next is IndirectReferenceToken reference && seen.Add(reference.Data) && seen.Count <= 100_000 && TryResolve(next) is DictionaryToken item)
        {
            List<OutlineNode> children = OutlineNodes(item.Data.GetValueOrDefault("First"), seen, depth + 1);
            if (TargetsDropped(item.Data.GetValueOrDefault("Dest")) || GoesToDropped(item.Data.GetValueOrDefault("A")))
            {
                nodes.AddRange(children);
            }
            else
            {
                nodes.Add(new OutlineNode(item, children, TryResolve(item.Data.GetValueOrDefault("Count")) is NumericToken { Int: > 0 }));
            }

            next = item.Data.GetValueOrDefault("Next");
        }

        return nodes;
    }

    /// <summary>
    /// The entries of a kept outline item, without its links to its parent and siblings, after
    /// writing its children under <paramref name="id"/>; also how many descendants it shows.
    /// </summary>
    private (string Entries, int Shown) OutlineEntries(OutlineNode node, int id)
    {
        StringBuilder entries = new();
        foreach ((string key, IToken value) in node.Item.Data)
        {
            if (key is not ("Parent" or "Prev" or "Next" or "First" or "Last" or "Count"))
            {
                entries.Append(' ').Append(Name(key)).Append(' ');
                Write(value, entries);
            }
        }

        if (node.Children.Count == 0)
        {
            return (entries.ToString(), 0);
        }

        List<int> ids = [.. node.Children.Select(_ => writer.Reserve())];
        int total = 0;
        for (int i = 0; i < ids.Count; i++)
        {
            (string child, int shown) = OutlineEntries(node.Children[i], ids[i]);
            string previous = i > 0 ? $" /Prev {ids[i - 1]} 0 R" : string.Empty;
            string following = i < ids.Count - 1 ? $" /Next {ids[i + 1]} 0 R" : string.Empty;
            writer.Set(ids[i], $"<<{child} /Parent {id} 0 R{previous}{following} >>");
            total += 1 + shown;
        }

        // A positive count opens the item; a closed one gives the negated count it would show.
        entries.Append(CultureInfo.InvariantCulture, $" /First {ids[0]} 0 R /Last {ids[^1]} 0 R /Count {(node.Open ? total : -total)}");
        return (entries.ToString(), node.Open ? total : 0);
    }

    private sealed record OutlineNode(DictionaryToken Item, List<OutlineNode> Children, bool Open);

    /// <summary>
    /// Copies the optional content groups of the document and the parts of its default
    /// configuration that say what is visible: which groups are off (honouring /BaseState),
    /// /Order, /AS, /RBGroups and /Locked. Call it after <see cref="ImportPages(int, IReadOnlyList{int}, int)"/>.
    /// </summary>
    public OptionalContent ImportOptionalContent()
    {
        OptionalContent content = new();
        if (TryResolve(Catalog.GetValueOrDefault("OCProperties")) is not DictionaryToken properties
            || TryResolve(properties.Data.GetValueOrDefault("OCGs")) is not ArrayToken groups)
        {
            return content;
        }

        DictionaryToken? defaults = TryResolve(properties.Data.GetValueOrDefault("D")) as DictionaryToken;
        bool baseOff = defaults is not null && TryResolve(defaults.Data.GetValueOrDefault("BaseState")) is NameToken { Data: "OFF" };
        HashSet<IndirectReference> on = References(defaults, "ON");
        HashSet<IndirectReference> off = References(defaults, "OFF");
        foreach (IToken group in groups.Data)
        {
            if (group is IndirectReferenceToken reference)
            {
                string written = Written(group);
                content.Groups.Add(written);
                if (baseOff ? !on.Contains(reference.Data) : off.Contains(reference.Data))
                {
                    content.Off.Add(written);
                }
            }
        }

        foreach ((string key, List<string> target) in new[] { ("Order", content.Order), ("AS", content.AutoStates), ("RBGroups", content.RadioGroups), ("Locked", content.Locked) })
        {
            if (defaults is not null && TryResolve(defaults.Data.GetValueOrDefault(key)) is ArrayToken items)
            {
                target.AddRange(items.Data.Select(Written));
            }
        }

        Flush();
        return content;
    }

    /// <summary>
    /// Copies the named destinations that outline items and links may refer to: the catalog /Dests entry, and the
    /// /Dests name tree, returned apart so that the caller writes it into the one catalog /Names dictionary
    /// (<see cref="CatalogNames.Entry"/>). The base document's embedded files are copied by <see cref="ImportEmbeddedFiles"/>.
    /// </summary>
    public NamedDestinations ImportNamedDestinations()
    {
        if (dropped is not null)
        {
            return KeptNamedDestinations();
        }

        StringBuilder catalogDests = new();
        if (Catalog.GetValueOrDefault("Dests") is IToken dests && TryResolve(dests) is DictionaryToken)
        {
            catalogDests.Append(" /Dests ");
            Write(dests, catalogDests);
        }

        string? nameTree = null;
        if (TryResolve(Catalog.GetValueOrDefault("Names")) is DictionaryToken names && names.Data.GetValueOrDefault("Dests") is IToken tree && TryResolve(tree) is DictionaryToken)
        {
            StringBuilder written = new();
            Write(tree, written);
            nameTree = written.ToString();
        }

        Flush();
        return new NamedDestinations(catalogDests.ToString(), nameTree);
    }

    /// <summary>
    /// The named destinations rebuilt for a page selection, without those pointing at a page left
    /// out: the catalog /Dests dictionary, and the /Dests name tree as one leaf in its key order.
    /// </summary>
    private NamedDestinations KeptNamedDestinations()
    {
        StringBuilder catalogDests = new();
        if (TryResolve(Catalog.GetValueOrDefault("Dests")) is DictionaryToken dests)
        {
            StringBuilder kept = new();
            foreach ((string key, IToken value) in dests.Data.Where(entry => !TargetsDropped(entry.Value)))
            {
                kept.Append(' ').Append(Name(key)).Append(' ');
                Write(value, kept);
            }

            catalogDests.Append(" /Dests <<").Append(kept).Append(" >>");
        }

        string? nameTree = null;
        if (TryResolve(Catalog.GetValueOrDefault("Names")) is DictionaryToken names && TryResolve(names.Data.GetValueOrDefault("Dests")) is DictionaryToken)
        {
            List<(string Key, IToken Value)> pairs = [];
            CollectDestinations(names.Data.GetValueOrDefault("Dests"), [], 0, pairs);
            StringBuilder kept = new();
            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach ((string key, IToken value) in pairs.Where(pair => seen.Add(pair.Key) && !TargetsDropped(pair.Value)))
            {
                kept.Append('<').Append(Convert.ToHexString(Encoding.Latin1.GetBytes(key))).Append("> ");
                Write(value, kept);
                kept.Append(' ');
            }

            nameTree = $"<< /Names [{kept}] >>";
        }

        Flush();
        return new NamedDestinations(catalogDests.ToString(), nameTree);
    }

    /// <summary>
    /// Copies the document's attachments, with their embedded file streams: the file specifications of the catalog's
    /// /EmbeddedFiles name tree (kids included, cycles and depth bounded as for /Dests), keyed by their decoded text
    /// (the first entry of a key wins), and those of the catalog's /AF array, in its order. A key in
    /// <paramref name="replaced"/> is listed in <see cref="ImportedEmbeddedFiles.Keys"/> but not copied, and every file
    /// specification of it leaves /AF: those of all its tree entries (later duplicates included) and a direct one whose
    /// /UF (else /F) is the key. Attachments are document-level, so a page selection keeps them all. Nothing is
    /// written when the document has neither a tree nor /AF.
    /// </summary>
    public ImportedEmbeddedFiles ImportEmbeddedFiles(IReadOnlySet<string> replaced)
    {
        ArgumentNullException.ThrowIfNull(replaced);
        List<(string Key, IToken Value)> pairs = [];
        if (TryResolve(Catalog.GetValueOrDefault("Names")) is DictionaryToken names)
        {
            CollectDestinations(names.Data.GetValueOrDefault("EmbeddedFiles"), [], 0, pairs);
        }

        HashSet<string> keys = new(StringComparer.Ordinal);
        HashSet<IndirectReference> kept = [];
        HashSet<IndirectReference> left = [];
        List<(string Key, IToken Value)> copied = [];
        foreach ((string name, IToken value) in pairs)
        {
            string key = DecodedText(Encoding.Latin1.GetBytes(name));
            if (TryResolve(value) is not DictionaryToken)
            {
                continue;
            }

            // Every entry of a replaced key leaves /AF, a later duplicate too; only the first entry of a key is copied.
            bool replacing = replaced.Contains(key);
            bool first = keys.Add(key);
            if (value is IndirectReferenceToken reference && (replacing || first))
            {
                _ = (replacing ? left : kept).Add(reference.Data);
            }

            if (first && !replacing)
            {
                copied.Add((key, value));
            }
        }

        List<EmbeddedFileEntry> entries = [.. copied.Select(pair => new EmbeddedFileEntry(pair.Key, Copied(pair.Value)))];
        List<int> associated = [];
        if (TryResolve(Catalog.GetValueOrDefault("AF")) is ArrayToken files)
        {
            foreach (IToken item in files.Data)
            {
                if (TryResolve(item) is not DictionaryToken specification)
                {
                    continue;
                }

                // An indirect file specification leaves with its replaced key; a direct one, which no tree entry can
                // point to, leaves when its name (/UF, else /F) is a replaced key.
                bool leaves = item is IndirectReferenceToken reference
                    ? left.Contains(reference.Data) && !kept.Contains(reference.Data)
                    : FileSpecificationName(specification) is string fileName && replaced.Contains(fileName);
                if (leaves)
                {
                    continue;
                }

                int id = Copied(item);
                if (!associated.Contains(id))
                {
                    associated.Add(id);
                }
            }
        }

        Flush();
        return entries.Count == 0 && associated.Count == 0 && keys.Count == 0 ? ImportedEmbeddedFiles.None : new ImportedEmbeddedFiles(entries, associated, keys);
    }

    /// <summary>The decoded name of a file specification: its /UF, else its /F; null when it has neither as a string.</summary>
    private string? FileSpecificationName(DictionaryToken specification) =>
        (DestinationName(TryResolve(specification.Data.GetValueOrDefault("UF"))) ?? DestinationName(TryResolve(specification.Data.GetValueOrDefault("F")))) is string name
            ? DecodedText(Encoding.Latin1.GetBytes(name))
            : null;

    /// <summary>
    /// The object id of the copy of <paramref name="value"/>: an indirect object keeps its own copy, a direct one is
    /// written as a new object.
    /// </summary>
    private int Copied(IToken value)
    {
        if (value is IndirectReferenceToken reference && dropped?.Contains(reference.Data) != true)
        {
            _ = Written(value);
            return map[reference.Data];
        }

        return writer.Add(Written(value));
    }

    /// <summary>
    /// The text of a PDF text string's bytes: UTF-16BE or UTF-8 after their byte order mark, else PDFDocEncoding
    /// (Latin-1 but for 0x18–0x1F and 0x80–0xA0; its undefined codes stay as their Latin-1 characters).
    /// </summary>
    internal static string DecodedText(byte[] bytes)
    {
        if (bytes is [0xFE, 0xFF, ..])
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes is [0xEF, 0xBB, 0xBF, ..])
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        const string Low = "\u02D8\u02C7\u02C6\u02D9\u02DD\u02DB\u02DA\u02DC";
        const string High = "\u2022\u2020\u2021\u2026\u2014\u2013\u0192\u2044\u2039\u203A\u2212\u2030\u201E\u201C\u201D\u2018\u2019\u201A\u2122\uFB01\uFB02\u0141\u0152\u0160\u0178\u017D\u0131\u0142\u0153\u0161\u017E\u009F\u20AC";
        return string.Create(bytes.Length, bytes, static (text, source) =>
        {
            for (int i = 0; i < source.Length; i++)
            {
                byte code = source[i];
                text[i] = code switch
                {
                    >= 0x18 and <= 0x1F => Low[code - 0x18],
                    >= 0x80 and <= 0xA0 => High[code - 0x80],
                    _ => (char)code,
                };
            }
        });
    }

    /// <summary>
    /// The stream's data decoded by our own inflater when its last filter is FlateDecode (the one
    /// PdfPig passes through undecoded on failure), after the filters before it; null otherwise.
    /// <paramref name="damaged"/> tells whether the Flate data is corrupt partway (see <see cref="PdfRepair.Inflate"/>).
    /// </summary>
    private byte[]? Inflated(StreamToken stream, out bool damaged)
    {
        damaged = false;
        IToken? filter = Resolve(stream.StreamDictionary.Data.GetValueOrDefault("Filter"));
        IToken[] filters = filter is ArrayToken array ? [.. array.Data.Select(Resolve).OfType<IToken>()] : filter is null ? [] : [filter];
        if (filters.Length == 0 || filters[^1] is not NameToken { Data: "FlateDecode" or "Fl" })
        {
            return null;
        }

        ReadOnlyMemory<byte> data = stream.Data;
        if (filters.Length > 1)
        {
            // Undo the filters before Flate (ASCII85, ASCIIHex...) with PdfPig, then inflate ourselves.
            Dictionary<NameToken, IToken> before = new() { [NameToken.Filter] = new ArrayToken(filters[..^1]) };
            if (Resolve(stream.StreamDictionary.Data.GetValueOrDefault("DecodeParms")) is ArrayToken { Length: > 1 } parameters)
            {
                before[NameToken.DecodeParms] = new ArrayToken([.. parameters.Data.Take(filters.Length - 1)]);
            }

            data = new StreamToken(new DictionaryToken(before), stream.Data.ToArray()).Decode(DefaultFilterProvider.Instance);
        }

        return PdfRepair.Inflate(data.Span, out damaged);
    }

    private HashSet<IndirectReference> References(DictionaryToken? dictionary, string key) =>
        dictionary is not null && TryResolve(dictionary.Data.GetValueOrDefault(key)) is ArrayToken array
            ? [.. array.Data.OfType<IndirectReferenceToken>().Select(r => r.Data)]
            : [];

    private string Written(IToken token)
    {
        StringBuilder text = new();
        Write(token, text);
        return text.ToString();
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
        IToken root = Catalog.GetValueOrDefault("Pages") ?? throw new InvalidDataException("The catalog has no page tree.");
        int nodes = 0;
        Walk(root, [], pages, [], ref nodes, 0);
        return pages;
    }

    /// <summary>
    /// Collects the pages under a page tree node, with inherited attributes. A node that is its own
    /// ancestor (a cycle) is skipped, as PDFium does; a node listed more than once elsewhere is
    /// walked each time, as PDFium and qpdf show such a page twice. A kid that is missing or is not
    /// a dictionary throws, because a page the tree announces would otherwise be silently lost.
    /// </summary>
    private void Walk(IToken token, Dictionary<string, IToken> inherited, List<PageNode> pages, HashSet<IndirectReference> ancestors, ref int nodes, int depth)
    {
        if (token is not IndirectReferenceToken reference)
        {
            throw new InvalidDataException("The page tree holds a kid that is not an indirect reference.");
        }

        if (ancestors.Contains(reference.Data))
        {
            return;
        }

        if (++nodes > MaxPageTreeNodes || depth > MaxPageTreeDepth)
        {
            throw new InvalidDataException("The page tree is too large or too deep.");
        }

        if (TryResolve(token) is not DictionaryToken node)
        {
            throw new InvalidDataException($"The page tree references a missing or invalid page (object {reference.Data.ObjectNumber} {reference.Data.Generation}).");
        }

        bool isPage = Resolve(node.Data.GetValueOrDefault("Type")) is NameToken { Data: "Page" };
        Dictionary<string, IToken> attributes = new(inherited);
        foreach ((string key, IToken value) in node.Data)
        {
            if (key != "Kids" || isPage)
            {
                attributes[key] = value;
            }
        }

        if (!isPage && Resolve(node.Data.GetValueOrDefault("Kids")) is ArrayToken kids)
        {
            Dictionary<string, IToken> forChildren = attributes
                .Where(a => Inherited.Contains(a.Key))
                .ToDictionary(a => a.Key, a => a.Value);
            ancestors.Add(reference.Data);
            foreach (IToken kid in kids.Data)
            {
                Walk(kid, forChildren, pages, ancestors, ref nodes, depth + 1);
            }

            ancestors.Remove(reference.Data);
            return;
        }

        pages.Add(new PageNode(reference.Data, attributes));
    }

    /// <summary>The object a reference points at, or null when it is missing or cannot be parsed (as viewers treat it).</summary>
    private IToken? TryResolve(IToken? token)
    {
        try
        {
            return Resolve(token);
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException or OperationCanceledException))
        {
            return null;
        }
    }

    /// <summary>
    /// Decoded, concatenated content streams of a page, as viewers draw them: a Flate stream
    /// damaged partway gives the part that decodes before the damage, and is skipped when that part
    /// paints nothing. Also proves the content is readable: throws when the page has such a corrupt
    /// stream and no other stream that decodes to something (garbage can decode to nothing by chance).
    /// </summary>
    private byte[] Content(Dictionary<string, IToken> attributes)
    {
        IToken? raw = attributes.GetValueOrDefault("Contents");
        IToken? contents = Resolve(raw);
        IEnumerable<IToken> streams = contents is ArrayToken array ? array.Data : contents is null || raw is null ? [] : [raw];
        using MemoryStream output = new();
        bool corrupt = false;
        bool decoded = false;
        foreach (IToken item in streams)
        {
            if (Resolve(item) is StreamToken stream)
            {
                if (item is IndirectReferenceToken reference)
                {
                    contentStreams.Add(reference.Data);
                }

                byte[]? inflated = Inflated(stream, out bool damaged);
                ReadOnlySpan<byte> data;
                if (inflated is not null && damaged)
                {
                    if (!PdfRepair.Paints(inflated))
                    {
                        corrupt = true;
                        continue;
                    }

                    // Close the string it stops inside, or it swallows the streams after it.
                    data = PdfRepair.CloseOpenTokens(inflated);
                }
                else if (inflated is not null && !stream.StreamDictionary.Data.ContainsKey("DecodeParms"))
                {
                    // Already decoded: no need to decode it again with PdfPig.
                    data = inflated;
                }
                else
                {
                    data = stream.Decode(DefaultFilterProvider.Instance).Span;
                }

                output.Write(data);
                output.WriteByte((byte)'\n');

                // PdfPig passes Flate data it cannot decode through raw: count what really inflates.
                decoded |= inflated is not null ? inflated.Length > 0 : data.IndexOfAnyExcept(Blank) >= 0;
            }
        }

        return corrupt && !decoded
            ? throw new InvalidDataException("A page content stream cannot be decoded (corrupt FlateDecode data).")
            : output.ToArray();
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
            IToken? token = TryResolve(new IndirectReferenceToken(reference));
            int id = map[reference];
            if (token is StreamToken stream)
            {
                // Flate behind other filters ([/ASCII85Decode /FlateDecode]) is judged like plain
                // Flate, the way Content() judges it; when damaged, it is written back as plain Flate.
                byte[] data;
                bool rewritten = false;
                if (FirstFilter(stream.StreamDictionary) is "FlateDecode" or "Fl")
                {
                    data = CheckedFlate(stream.Data.Span, reference);
                }
                else if (Inflated(stream, out bool damaged) is { } inflated && damaged)
                {
                    data = Repaired(inflated, damaged, reference, cause: null);
                    rewritten = true;
                }
                else
                {
                    data = stream.Data.ToArray();
                }

                StringBuilder dictionary = new("<<");
                foreach ((string key, IToken value) in stream.StreamDictionary.Data)
                {
                    if (key != "Length" && !(rewritten && key is "Filter" or "DecodeParms"))
                    {
                        dictionary.Append(' ').Append(Name(key)).Append(' ');
                        Write(value, dictionary);
                    }
                }

                if (rewritten)
                {
                    // Only the Flate filter remains, with its own parameters (a predictor stays encoded).
                    dictionary.Append(" /Filter /FlateDecode");
                    if (Resolve(stream.StreamDictionary.Data.GetValueOrDefault("DecodeParms")) is ArrayToken { Length: > 0 } parameters
                        && Resolve(parameters.Data[^1]) is DictionaryToken flate)
                    {
                        dictionary.Append(" /DecodeParms ");
                        Write(flate, dictionary);
                    }
                }

                // The writer adds " /Length n" before the closing " >>".
                writer.SetEncodedStream(id, dictionary.ToString(), data, " >>");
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
    /// Copying a FlateDecode stream verbatim must not write corrupt zlib data. An intact stream is
    /// copied byte for byte, without re-compression; when its /Length also counts the end-of-line
    /// before <c>endstream</c> (common in Distiller files), that end-of-line is left out so the
    /// copied data ends with its Adler-32 trailer. A stream that inflates but ends early or carries
    /// a wrong Adler-32 trailer is re-compressed as readers decode it. A page content stream damaged
    /// partway is re-compressed as far as it decodes, with the string it stops inside closed (<see cref="PdfRepair.Inflate"/>, the decoder
    /// <see cref="Content"/> judged it with), so a merged page shows what the same page drawn with
    /// <c>PdfPage</c> shows; when that part paints nothing it is copied empty. Any other stream that
    /// does not inflate is handled by <see cref="Repaired"/>.
    /// </summary>
    private byte[] CheckedFlate(ReadOnlySpan<byte> data, IndirectReference reference)
    {
        // Inflate into a pooled buffer, checksumming on the fly: an intact stream needs no copy of
        // its decoded data.
        byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        uint adler = 1;
        try
        {
            using MemoryStream input = new(data.ToArray(), writable: false);
            using ZLibStream zlib = new(input, CompressionMode.Decompress);
            int read;
            while ((read = zlib.Read(buffer)) > 0)
            {
                adler = Adler32(adler, buffer.AsSpan(0, read));
            }
        }
        catch (InvalidDataException exception)
        {
            byte[] decoded = PdfRepair.Inflate(data, out bool damaged);
            return Repaired(decoded, damaged, reference, exception);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        // The zlib data ends with the Adler-32 trailer, possibly followed by end-of-line bytes
        // that /Length counts but that are not part of the data.
        int end = data.Length;
        while (true)
        {
            if (end >= 6 && BinaryPrimitives.ReadUInt32BigEndian(data[(end - 4)..end]) == adler)
            {
                return data[..end].ToArray();
            }

            if (end == 0 || data.Length - end >= 2 || !Blank.Contains(data[end - 1]))
            {
                break;
            }

            end--;
        }

        return PdfWriter.Deflate(PdfRepair.Inflate(data, out _));
    }

    /// <summary>
    /// Continues an Adler-32 checksum (RFC 1950) over <paramref name="data"/>. The modulo is taken
    /// once per 5552 bytes, the longest run whose sums cannot overflow 32 bits.
    /// </summary>
    private static uint Adler32(uint adler, ReadOnlySpan<byte> data)
    {
        const uint Modulus = 65521;
        uint a = adler & 0xFFFF;
        uint b = adler >> 16;
        while (!data.IsEmpty)
        {
            int length = Math.Min(data.Length, 5552);
            foreach (byte value in data[..length])
            {
                a += value;
                b += a;
            }

            a %= Modulus;
            b %= Modulus;
            data = data[length..];
        }

        return (b << 16) | a;
    }

    private void Write(IToken token, StringBuilder output)
    {
        switch (token)
        {
            case IndirectReferenceToken reference when dropped?.Contains(reference.Data) == true:
                // A page left out of a selection is gone: copying it would drag its page tree along.
                output.Append("null");
                break;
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
                foreach (IToken item in array.Data.Where(item => !OnDroppedPage(item)))
                {
                    Write(item, output);
                    output.Append(' ');
                }

                output.Append(']');
                break;
            case DictionaryToken dictionary:
                bool goTo = TryResolve(dictionary.Data.GetValueOrDefault("S")) is NameToken { Data: "GoTo" };
                output.Append("<<");
                foreach ((string key, IToken value) in dictionary.Data)
                {
                    // A link to a page left out of a selection loses its target rather than dangling.
                    if (dropped is not null && ((key == "Dest" && TargetsDropped(value)) || (key == "A" && GoesToDropped(value))))
                    {
                        continue;
                    }

                    output.Append(' ').Append(Name(key)).Append(' ');
                    bool named = !keepNamedDestinations && (key == "Dest" || (goTo && key == "D")) && DestinationName(TryResolve(value)) is not null;
                    Write(named ? NamedDestination(TryResolve(value)!) : value, output);
                }

                output.Append(" >>");
                break;
            default:
                output.Append("null");
                break;
        }
    }

    /// <summary>True when a destination (explicit, named, or wrapped in a /D dictionary) points at a page left out of a selection.</summary>
    private bool TargetsDropped(IToken? destination)
    {
        IToken? target = TryResolve(destination);
        target = DestinationName(target) is not null ? NamedDestination(target!) : target;
        target = target is DictionaryToken wrapped ? TryResolve(wrapped.Data.GetValueOrDefault("D")) : target;
        return dropped is not null && target is ArrayToken { Length: > 0 } array && array.Data[0] is IndirectReferenceToken page && dropped.Contains(page.Data);
    }

    /// <summary>True when an action is a GoTo to a page left out of a selection.</summary>
    private bool GoesToDropped(IToken? action) =>
        TryResolve(action) is DictionaryToken dictionary
        && TryResolve(dictionary.Data.GetValueOrDefault("S")) is NameToken { Data: "GoTo" }
        && TargetsDropped(dictionary.Data.GetValueOrDefault("D"));

    /// <summary>The explicit destination a destination name stands for in this document, or null.</summary>
    private IToken NamedDestination(IToken name)
    {
        if (destinations is null)
        {
            destinations = [];
            if (TryResolve(Catalog.GetValueOrDefault("Dests")) is DictionaryToken dests)
            {
                foreach ((string key, IToken value) in dests.Data)
                {
                    destinations.TryAdd(key, value);
                }
            }

            if (TryResolve(Catalog.GetValueOrDefault("Names")) is DictionaryToken names)
            {
                List<(string Key, IToken Value)> pairs = [];
                CollectDestinations(names.Data.GetValueOrDefault("Dests"), [], 0, pairs);
                foreach ((string key, IToken value) in pairs)
                {
                    destinations.TryAdd(key, value);
                }
            }
        }

        IToken? target = DestinationName(name) is string found ? TryResolve(destinations.GetValueOrDefault(found)) : null;
        target = target is DictionaryToken wrapped ? TryResolve(wrapped.Data.GetValueOrDefault("D")) : target;
        return target as ArrayToken ?? (IToken)NullToken.Instance;
    }

    /// <summary>Adds the entries of a name tree node (/Dests, /EmbeddedFiles) and its kids to <paramref name="pairs"/>, in key order (cycles and depth bounded).</summary>
    private void CollectDestinations(IToken? token, HashSet<IndirectReference> visited, int depth, List<(string Key, IToken Value)> pairs)
    {
        if ((token is IndirectReferenceToken reference && !visited.Add(reference.Data)) || depth > MaxPageTreeDepth || TryResolve(token) is not DictionaryToken node)
        {
            return;
        }

        if (TryResolve(node.Data.GetValueOrDefault("Names")) is ArrayToken names)
        {
            for (int i = 0; i + 1 < names.Length; i += 2)
            {
                if (DestinationName(TryResolve(names.Data[i])) is string key)
                {
                    pairs.Add((key, names.Data[i + 1]));
                }
            }
        }

        if (TryResolve(node.Data.GetValueOrDefault("Kids")) is ArrayToken kids)
        {
            foreach (IToken kid in kids.Data)
            {
                CollectDestinations(kid, visited, depth + 1, pairs);
            }
        }
    }

    /// <summary>A destination name (a name or a byte string), as a lookup key; null for anything else.</summary>
    private static string? DestinationName(IToken? token) => token switch
    {
        NameToken name => name.Data,
        StringToken text => Encoding.Latin1.GetString(text.GetBytes()),
        HexToken hex => Encoding.Latin1.GetString([.. hex.Bytes]),
        _ => null,
    };

    private sealed record PageNode(IndirectReference Reference, Dictionary<string, IToken> Attributes);

    /// <summary>
    /// What to write for Flate data that does not inflate cleanly, decoded as viewers decode it.
    /// A page content stream keeps what decodes, with the string it stops inside closed, or nothing
    /// when that part paints nothing. In a <c>PdfPage</c> template any other stream keeps what
    /// decodes too. Elsewhere the document is unreadable: the merger skips and reports it.
    /// </summary>
    private byte[] Repaired(byte[] decoded, bool damaged, IndirectReference reference, Exception? cause)
    {
        if (contentStreams.Contains(reference))
        {
            byte[] content = damaged ? PdfRepair.CloseOpenTokens(decoded) : decoded;
            return PdfWriter.Deflate(PdfRepair.Paints(content) ? content : []);
        }

        return asForm
            ? PdfWriter.Deflate(decoded)
            : throw new InvalidDataException($"Object {reference.ObjectNumber}: corrupt FlateDecode stream ({cause?.Message ?? "damaged data"})", cause);
    }

    /// <summary>
    /// True for an annotation (or bead) whose /P is a page left out of a selection: arrays such as a
    /// form field's /Kids drop it, so the removed page's widgets and their appearances are not copied.
    /// </summary>
    private bool OnDroppedPage(IToken item) =>
        dropped is not null
        && item is IndirectReferenceToken
        && TryResolve(item) is DictionaryToken dictionary
        && dictionary.Data.GetValueOrDefault("P") is IndirectReferenceToken page
        && dropped.Contains(page.Data);

    /// <summary>
    /// Writes the /Annots of a page selected more than once as new annotation dictionaries for this
    /// copy, so no annotation is shared between pages; their /P names this copy. What the
    /// annotations refer to (appearances, fields, popups) is shared with the first copy.
    /// </summary>
    private void WriteAnnotationCopies(IToken annotations, int pageId, StringBuilder output)
    {
        if (TryResolve(annotations) is not ArrayToken array)
        {
            Write(annotations, output);
            return;
        }

        output.Append('[');
        foreach (IToken item in array.Data.Where(item => !OnDroppedPage(item)))
        {
            if (TryResolve(item) is not DictionaryToken annotation)
            {
                Write(item, output);
                output.Append(' ');
                continue;
            }

            // While this copy is written, its page stands for this occurrence rather than the first.
            StringBuilder copy = new();
            if (annotation.Data.GetValueOrDefault("P") is IndirectReferenceToken page && map.TryGetValue(page.Data, out int first))
            {
                map[page.Data] = pageId;
                Write(annotation, copy);
                map[page.Data] = first;
            }
            else
            {
                Write(annotation, copy);
            }

            output.Append(CultureInfo.InvariantCulture, $"{writer.Add(copy.ToString())} 0 R ");
        }

        output.Append(']');
    }
}

/// <summary>A copied top-level outline item: its object id, its entries without links, and how many items it shows.</summary>
internal sealed record OutlineItem(int Id, string Entries, int Visible);
