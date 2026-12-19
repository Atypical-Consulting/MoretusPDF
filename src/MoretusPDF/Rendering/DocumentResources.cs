using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using MoretusPDF.Drawing;
using MoretusPDF.Fonts;
using MoretusPDF.Images;
using MoretusPDF.Pdf;
using static MoretusPDF.Pdf.PdfFormat;

namespace MoretusPDF.Rendering;

/// <summary>
/// Fonts, images and imported pages used by one render pass. Owned by a single render, never
/// shared between threads: that is what keeps concurrent documents from losing each other's glyphs.
/// </summary>
internal sealed class DocumentResources
{
    private readonly Dictionary<OpenTypeFont, FontUsage> fonts = [];
    // Keyed by content hash: the same picture loaded twice (or decoded on each layout pass) is written once.
    private readonly Dictionary<string, (ImageData Image, string Name)> images = [];

    // Keyed by alpha byte, sorted, so the /ExtGState dictionary does not depend on drawing order.
    private readonly SortedDictionary<byte, string> opacities = [];

    // Keyed by content hash and page: the same template passed as one array or as copies is written once.
    private readonly Dictionary<(string Hash, int Page), (byte[] Pdf, string Name)> forms = [];
    private readonly Dictionary<byte[], string> templateHashes = new(ReferenceEqualityComparer.Instance);

    // SVG drawings by content hash, in first-use order: one Form XObject per distinct drawing.
    private readonly Dictionary<string, (Svg.SvgDrawing Drawing, string Name)> svgs = new(StringComparer.Ordinal);

    public FontUsage Font(OpenTypeFont font)
    {
        if (!fonts.TryGetValue(font, out FontUsage? usage))
        {
            usage = new FontUsage(font, $"F{fonts.Count + 1}");
            fonts.Add(font, usage);
        }

        return usage;
    }

    public string Image(ImageData image)
    {
        if (!images.TryGetValue(image.ContentHash, out (ImageData Image, string Name) entry))
        {
            entry = (image, $"Im{images.Count + 1}");
            images.Add(image.ContentHash, entry);
        }

        return entry.Name;
    }

    /// <summary>Name of the graphics state that sets fill and stroke opacity to alpha/255.</summary>
    public string Opacity(byte alpha)
    {
        if (!opacities.TryGetValue(alpha, out string? name))
        {
            name = string.Create(CultureInfo.InvariantCulture, $"Ga{alpha:X2}");
            opacities.Add(alpha, name);
        }

        return name;
    }

    public string Form(byte[] pdf, int page)
    {
        if (!templateHashes.TryGetValue(pdf, out string? hash))
        {
            hash = Convert.ToHexString(SHA256.HashData(pdf));
            templateHashes.Add(pdf, hash);
        }

        if (!forms.TryGetValue((hash, page), out (byte[] Pdf, string Name) entry))
        {
            entry = (pdf, $"Fm{forms.Count + 1}");
            forms.Add((hash, page), entry);
        }

        return entry.Name;
    }

    /// <summary>Name of the Form XObject of an SVG drawing; identical drawings share one.</summary>
    public string Svg(Svg.SvgDrawing drawing)
    {
        if (!svgs.TryGetValue(drawing.Hash, out (Svg.SvgDrawing Drawing, string Name) entry))
        {
            entry = (drawing.Runs.Count == 0 ? drawing : Show(drawing), string.Create(CultureInfo.InvariantCulture, $"Sv{svgs.Count + 1}"));
            svgs.Add(drawing.Hash, entry);
        }

        return entry.Name;
    }

    /// <summary>
    /// Encodes the glyph runs of a drawing's text with this document's fonts, as the text engine
    /// does (kerning as TJ adjustments, subsetting, ToUnicode, the .notdef record), in run order.
    /// </summary>
    private Svg.SvgDrawing Show(Svg.SvgDrawing drawing)
    {
        string[] arrays = new string[drawing.Runs.Count];
        StringBuilder text = new();
        for (int i = 0; i < arrays.Length; i++)
        {
            Svg.SvgGlyphRun run = drawing.Runs[i];
            OpenTypeFont font = drawing.Fonts[run.Font];
            FontUsage usage = Font(font);
            double toThousandths = 1000.0 / font.UnitsPerEm;
            text.Clear().Append('<');
            for (int j = 0; j < run.Glyphs.Length; j++)
            {
                if (run.Glyphs[j].Kern != 0 && j > 0)
                {
                    text.Append("> ");
                    AppendNum(text, -run.Glyphs[j].Kern * toThousandths);
                    text.Append(" <");
                }

                usage.Encode(run.Glyphs[j], text);
            }

            arrays[i] = text.Append('>').ToString();
        }

        return drawing.Show(arrays);
    }

    private static int WriteSvg(PdfWriter writer, Svg.SvgDrawing drawing, Dictionary<OpenTypeFont, int> fontIds)
    {
        // The drawing's own names for the document's fonts its text shows, in every form that may show it.
        string? fontEntry = drawing.Fonts.Count == 0 ? null
            : $" /Font <<{string.Concat(drawing.Fonts.Select((font, index) => string.Create(CultureInfo.InvariantCulture, $" /T{index + 1} {fontIds[font]} 0 R")))} >>";

        // Patterns are written last (a tile paints groups, and other patterns), under ids reserved
        // first so that everything can name them. A drawing without patterns reserves nothing.
        Dictionary<string, int> ids = new(StringComparer.Ordinal);
        StringBuilder patterns = new();
        foreach (Svg.SvgPattern pattern in drawing.Patterns)
        {
            ids.Add(pattern.Name, writer.Reserve());
            patterns.Append(CultureInfo.InvariantCulture, $" /{pattern.Name} {ids[pattern.Name]} 0 R");
        }

        // Like the states below: inline when only the drawing's own content paints with them.
        string? patternEntry = patterns.Length == 0 ? null
            : drawing.Forms.Count == 0 && drawing.Patterns.All(pattern => pattern.Content is null) ? $" /Pattern <<{patterns} >>"
            : string.Create(CultureInfo.InvariantCulture, $" /Pattern {writer.Add($"<<{patterns} >>")} 0 R");

        // Soft masks next: the graphics states refer to them. The groups come inner first, so each
        // is written after the groups it paints. A clip mask has no resources; a gradient's opacity
        // mask paints a pattern.
        HashSet<string> luminosity = new(StringComparer.Ordinal);
        foreach (Svg.SvgForm mask in drawing.Forms.Where(form => form.IsMask))
        {
            string entries = mask.Luminosity ? $"{patternEntry}{fontEntry}" : string.Empty;
            string resources = entries.Length > 0 ? $" /Resources <<{entries} >>" : " /Resources << >>";
            ids.Add(mask.Name, writer.AddStream(NestedForm(mask, resources), mask.Content));
            if (mask.Luminosity)
            {
                luminosity.Add(mask.Name);
            }
        }

        StringBuilder states = new();
        foreach (Svg.SvgAlpha alpha in drawing.Alphas)
        {
            string softMask = alpha.Mask is string name
                ? string.Create(CultureInfo.InvariantCulture, $" /SMask << /Type /Mask /S /{(luminosity.Contains(name) ? "Luminosity" : "Alpha")} /G {ids[name]} 0 R >>")
                : string.Empty;
            states.Append(CultureInfo.InvariantCulture, $" /{alpha.Name} << /Type /ExtGState /ca {Num(alpha.Fill)} /CA {Num(alpha.Stroke)}{softMask} >>");
        }

        // A drawing without nested forms or tiles keeps its states inline; with them, every form shares one dictionary.
        string? stateEntry = states.Length == 0 ? null
            : drawing.Forms.Count == 0 && drawing.Patterns.All(pattern => pattern.Content is null) ? $" /ExtGState <<{states} >>"
            : string.Create(CultureInfo.InvariantCulture, $" /ExtGState {writer.Add($"<<{states} >>")} 0 R");

        string Resources(IReadOnlyList<string> groups)
        {
            StringBuilder xobjects = new();
            foreach (string group in groups)
            {
                xobjects.Append(CultureInfo.InvariantCulture, $" /{group} {ids[group]} 0 R");
            }

            string xobjectEntry = xobjects.Length == 0 ? string.Empty : $" /XObject <<{xobjects} >>";
            return stateEntry is null && patternEntry is null && fontEntry is null && xobjectEntry.Length == 0
                ? " /Resources << >>"
                : $" /Resources <<{stateEntry}{patternEntry}{fontEntry}{xobjectEntry} >>";
        }

        foreach (Svg.SvgForm group in drawing.Forms.Where(form => !form.IsMask))
        {
            ids.Add(group.Name, writer.AddStream(NestedForm(group, Resources(group.Forms)), group.Content));
        }

        foreach (Svg.SvgPattern pattern in drawing.Patterns)
        {
            if (pattern.Content is byte[] tile)
            {
                writer.SetStream(ids[pattern.Name], pattern.Dictionary + Resources(pattern.Forms), tile);
            }
            else
            {
                writer.Set(ids[pattern.Name], $"<<{pattern.Dictionary} >>");
            }
        }

        return writer.AddStream($" /Type /XObject /Subtype /Form /BBox [0 0 {Num(drawing.Width)} {Num(drawing.Height)}]{Resources(drawing.Invoked)}", drawing.Content);
    }

    /// <summary>The dictionary entries of a transparency group form nested in an SVG drawing.</summary>
    private static string NestedForm(Svg.SvgForm form, string resources) => string.Create(
        CultureInfo.InvariantCulture,
        $" /Type /XObject /Subtype /Form /BBox [{Num(form.Left)} {Num(form.Bottom)} {Num(form.Right)} {Num(form.Top)}] /Group << /Type /Group /S /Transparency{(form.Luminosity ? " /CS /DeviceRGB" : string.Empty)} >>{resources}");

    /// <summary>Writes every resource object and returns the shared /Resources dictionary.</summary>
    public string Write(PdfWriter writer) => Write(writer, writer);

    /// <summary>
    /// Writes the fonts, images and graphics states into any object sink, such as an incremental
    /// update (the appearances of filled form fields), and returns their /Resources dictionary.
    /// Imported pages and SVG drawings are copied with the numbering of a whole new document, so
    /// resources that hold one are refused.
    /// </summary>
    /// <exception cref="InvalidOperationException">An imported page or an SVG drawing was drawn with these resources.</exception>
    public string WriteStandalone(IPdfObjectSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        if (forms.Count > 0 || svgs.Count > 0)
        {
            throw new InvalidOperationException("Imported pages and SVG drawings can only be written into a new document.");
        }

        return Write(sink, writer: null);
    }

    private string Write(IPdfObjectSink sink, PdfWriter? writer)
    {
        StringBuilder fontEntries = new();
        Dictionary<OpenTypeFont, int> fontIds = [];
        foreach ((OpenTypeFont font, FontUsage usage) in fonts)
        {
            fontIds.Add(font, usage.Write(sink));
            fontEntries.Append(CultureInfo.InvariantCulture, $" /{usage.Name} {fontIds[font]} 0 R");
        }

        StringBuilder xobjects = new();
        Dictionary<string, int> written = [];
        foreach ((ImageData image, string name) in images.Values)
        {
            xobjects.Append(CultureInfo.InvariantCulture, $" /{name} {image.Write(sink, written)} 0 R");
        }

        if (forms.Count > 0)
        {
            WriteImportedForms(writer!, xobjects);
        }

        foreach ((Svg.SvgDrawing drawing, string name) in svgs.Values)
        {
            xobjects.Append(CultureInfo.InvariantCulture, $" /{name} {WriteSvg(writer!, drawing, fontIds)} 0 R");
        }

        StringBuilder states = new();
        foreach ((byte alpha, string name) in opacities)
        {
            string opacity = Num(alpha / 255.0);
            states.Append(CultureInfo.InvariantCulture, $" /{name} << /Type /ExtGState /ca {opacity} /CA {opacity} >>");
        }

        string extGState = states.Length == 0 ? string.Empty : $" /ExtGState <<{states} >>";
        return $"<< /ProcSet [/PDF /Text /ImageB /ImageC] /Font <<{fontEntries} >> /XObject <<{xobjects} >>{extGState} >>";
    }

    // Kept out of Write on purpose: PdfImporter names PdfPig types, and a runtime that resolves them when a
    // method is compiled (Mono, in Blazor WebAssembly) would load PdfPig on every generation, even with no
    // imported page. Only call this when there are forms, and keep it from being inlined.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void WriteImportedForms(PdfWriter writer, StringBuilder xobjects)
    {
        foreach (((_, int page), (byte[] pdf, string name)) in forms)
        {
            using PdfImporter importer = new(pdf, writer);
            xobjects.Append(CultureInfo.InvariantCulture, $" /{name} {importer.ImportAsForm(page)} 0 R");
        }
    }

    /// <summary>True when any drawn image is DeviceCMYK, which no sRGB output intent allows.</summary>
    public bool HasCmykImages => images.Values.Any(entry => entry.Image.ColorSpace == "/DeviceCMYK");

    /// <summary>True when a page of another PDF was drawn.</summary>
    public bool HasImportedPages => forms.Count > 0;

    /// <summary>True when any font drew the .notdef glyph (a character no registered font has).</summary>
    public bool UsesNotdef => fonts.Values.Any(usage => usage.UsesNotdef);
}

/// <summary>
/// Glyphs of one font used by one document, and their Unicode values for ToUnicode. A glyph shows
/// the character it was first used for under its own id as code (Identity-H). When the font maps
/// other characters to the same glyph (a no-break space and a space, U+2011 and a hyphen, a micro
/// sign and a mu), each of them gets its own code above the font's glyph ids, mapped to the same
/// glyph by an embedded encoding CMap, so that every character extracts as itself.
/// </summary>
internal sealed class FontUsage(OpenTypeFont font, string name)
{
    // Code = glyph id -> the character it was first used for.
    private readonly SortedDictionary<ushort, int> glyphs = [];

    // Extra codes, numbered from the font's glyph count in order of first use.
    private readonly Dictionary<(ushort Glyph, int CodePoint), ushort> aliases = [];

    public string Name { get; } = name;

    /// <summary>Writes one glyph as a 2-byte hexadecimal code to <paramref name="output"/> and records it for embedding and ToUnicode.</summary>
    public void Encode(ShapedGlyph glyph, StringBuilder output)
    {
        ushort code = glyph.Id;
        UsesNotdef |= glyph.Id == 0;
        if (glyph.Id != 0 && !glyphs.TryAdd(glyph.Id, glyph.CodePoint) && glyphs[glyph.Id] != glyph.CodePoint)
        {
            code = Alias(glyph);
        }

        output.Append(CultureInfo.InvariantCulture, $"{code:X4}");
    }

    private ushort Alias(ShapedGlyph glyph)
    {
        if (!aliases.TryGetValue((glyph.Id, glyph.CodePoint), out ushort code))
        {
            int next = font.GlyphCount + aliases.Count;
            if (next > ushort.MaxValue)
            {
                // No 2-byte code left above the glyph ids: the glyph extracts as its first character.
                return glyph.Id;
            }

            code = (ushort)next;
            aliases.Add((glyph.Id, glyph.CodePoint), code);
        }

        return code;
    }

    public int Write(IPdfObjectSink writer)
    {
        double scale = 1000.0 / font.UnitsPerEm;
        int flags = 32 | (font.Italic ? 64 : 0);
        string bbox = string.Join(' ', font.BoundingBox.Select(v => Num(v * scale)));
        string baseFont;
        string fontFileEntry;
        string cidFontType;
        if (font.IsCff)
        {
            // The whole CFF program is embedded, so the name carries no subset tag.
            baseFont = Pdf.PdfFormat.Name(font.PostScriptName);
            fontFileEntry = $"/FontFile3 {writer.AddStream(" /Subtype /OpenType", font.CffProgram())} 0 R";
            cidFontType = "/Subtype /CIDFontType0";
        }
        else
        {
            byte[] subset = font.Subset(glyphs.Keys);
            baseFont = Pdf.PdfFormat.Name(SubsetTag() + "+" + font.PostScriptName);
            fontFileEntry = $"/FontFile2 {writer.AddStream($" /Length1 {subset.Length}", subset)} 0 R";
            cidFontType = "/Subtype /CIDFontType2 /CIDToGIDMap /Identity";
        }

        int descriptor = writer.Add(
            $"<< /Type /FontDescriptor /FontName {baseFont} /Flags {flags} /FontBBox [{bbox}] /ItalicAngle {Num(font.ItalicAngle)} " +
            $"/Ascent {Num(font.Ascender * scale)} /Descent {Num(font.Descender * scale)} /CapHeight {Num(font.CapHeight * scale)} /StemV 80 {fontFileEntry} >>");
        int cidFont = writer.Add(
            $"<< /Type /Font {cidFontType} /BaseFont {baseFont} /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> " +
            $"/FontDescriptor {descriptor} 0 R /DW 0 /W [{Widths(scale)}] >>");
        int toUnicode = writer.AddStream(string.Empty, Encoding.ASCII.GetBytes(ToUnicode()));
        string encoding = aliases.Count == 0 ? "/Identity-H" : $"{EncodingCMap(writer)} 0 R";
        return writer.Add($"<< /Type /Font /Subtype /Type0 /BaseFont {baseFont} /Encoding {encoding} /DescendantFonts [{cidFont} 0 R] /ToUnicode {toUnicode} 0 R >>");
    }

    /// <summary>Every code written, in ascending order, with the glyph (CID) it shows and the character it stands for.</summary>
    private IEnumerable<(ushort Code, ushort Glyph, int CodePoint)> Codes() =>
        glyphs.Select(g => (g.Key, g.Key, g.Value))
            .Concat(aliases.OrderBy(a => a.Value).Select(a => (a.Value, a.Key.Glyph, a.Key.CodePoint)));

    /// <summary>
    /// The encoding CMap used when some glyph has more than one code: each code to its glyph id as
    /// CID (horizontal writing, like Identity-H).
    /// </summary>
    private int EncodingCMap(IPdfObjectSink writer)
    {
        string cmapName = $"MoretusPDF-{Name}-H";
        StringBuilder cmap = new($"/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> def\n/CMapName /{cmapName} def\n/CMapType 1 def\n/WMode 0 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
        foreach ((ushort Code, ushort Glyph, int CodePoint)[] chunk in Codes().Chunk(100))
        {
            cmap.Append(CultureInfo.InvariantCulture, $"{chunk.Length} begincidchar\n");
            foreach ((ushort code, ushort glyph, _) in chunk)
            {
                cmap.Append(CultureInfo.InvariantCulture, $"<{code:X4}> {glyph}\n");
            }

            cmap.Append("endcidchar\n");
        }

        cmap.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        return writer.AddStream(
            $" /Type /CMap /CMapName /{cmapName} /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /WMode 0",
            Encoding.ASCII.GetBytes(cmap.ToString()));
    }

    private string Widths(double scale)
    {
        StringBuilder widths = new();
        int previous = -2;
        foreach (ushort glyph in glyphs.Keys)
        {
            widths.Append(glyph == previous + 1 ? " " : (previous < 0 ? string.Empty : "] ") + glyph.ToString(CultureInfo.InvariantCulture) + " [");
            widths.Append(Num(font.GetAdvance(glyph) * scale));
            previous = glyph;
        }

        return previous < 0 ? string.Empty : widths.Append(']').ToString();
    }

    private string ToUnicode()
    {
        StringBuilder cmap = new("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
        foreach ((ushort Code, ushort Glyph, int CodePoint)[] chunk in Codes().Chunk(100))
        {
            cmap.Append(CultureInfo.InvariantCulture, $"{chunk.Length} beginbfchar\n");
            foreach ((ushort code, _, int codePoint) in chunk)
            {
                string utf16 = Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(char.ConvertFromUtf32(codePoint)));
                cmap.Append(CultureInfo.InvariantCulture, $"<{code:X4}> <{utf16}>\n");
            }

            cmap.Append("endbfchar\n");
        }

        return cmap.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n").ToString();
    }

    /// <summary>Six capital letters derived from the glyph set: stable across runs, distinct across subsets.</summary>
    private string SubsetTag()
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(font.PostScriptName + ":" + string.Join(',', glyphs.Keys)));
        return new string([.. hash.Take(6).Select(b => (char)('A' + (b % 26)))]);
    }

    /// <summary>True once glyph 0 (.notdef) was shown: PDF/A forbids referencing it.</summary>
    public bool UsesNotdef { get; private set; }
}
