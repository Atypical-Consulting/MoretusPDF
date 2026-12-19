namespace MoretusPDF.Demo.Services;

/// <summary>A tool of MoretusPDF Studio, as the Home grid, the navbar's Tools menu and the search palette show it.</summary>
/// <param name="Id">Stable identifier, e.g. "merge": what <see cref="Workspace"/> addresses files to.</param>
/// <param name="Title">Short name, e.g. "Merge PDFs".</param>
/// <param name="Category">The group the tool is listed under; groups appear in the order of their first tool.</param>
/// <param name="Route">The page's route as written in Site/Site.targets, e.g. "/merge".</param>
/// <param name="Icon">A <c>UiIcon</c> name.</param>
/// <param name="Description">One or two sentences for the Home card and the palette.</param>
/// <param name="Keywords">Other words a visitor may type in the palette to find the tool (lower case).</param>
public sealed record ToolInfo(
    string Id,
    string Title,
    string Category,
    string Route,
    string Icon,
    string Description,
    IReadOnlyList<string> Keywords)
{
    /// <summary>The link text of the Home card, e.g. "Merge files".</summary>
    public string Action { get; init; } = "Open";

    /// <summary>
    /// Media types the tool takes as input from another tool's result ("Continue with..."), e.g. "application/pdf".
    /// Empty: the tool takes no file.
    /// </summary>
    public IReadOnlyList<string> Accepts { get; init; } = [];

    /// <summary>
    /// The page reads PDFs with PdfPig: the router loads PdfPig (lazily, see App.razor) before showing it, so no
    /// other page pays for the download.
    /// </summary>
    public bool NeedsPdfReader { get; init; }

    /// <summary>The route relative to the base href, for a link: "merge".</summary>
    public string Href => Route.TrimStart('/');

    /// <summary>True when the tool takes a file of this media type.</summary>
    public bool AcceptsMediaType(string mediaType) => Accepts.Contains(mediaType, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The page parses Markdown with Markdig: the router loads Markdig (lazily, see App.razor) before showing it, so no
    /// other page pays for the download.
    /// </summary>
    public bool NeedsMarkdown { get; init; }
}

/// <summary>
/// Every tool of the Studio, in one place: the Home tools grid, the navbar's Tools menu, the Ctrl+K palette, the
/// "Continue with..." menu and the router's lazy loading all read this list. Adding a tool is one entry here, its
/// page, and its route in Site/Site.targets (a test checks the two lists agree).
/// </summary>
public static class ToolCatalog
{
    /// <summary>The media type of a PDF file.</summary>
    public const string Pdf = "application/pdf";

    /// <summary>Every tool, in display order.</summary>
    public static IReadOnlyList<ToolInfo> All { get; } =
    [
        new("invoice", "Invoice", "Create", "/invoice", "invoice",
            "Fill in a form and watch the PDF update as you type. VAT per rate, three languages, your logo. The draft stays in this browser.",
            ["bill", "receipt", "quote", "vat", "form", "logo", "billing"])
        {
            Action = "Create an invoice",
        },
        new("images-to-pdf", "Images to PDF", "Create", "/images-to-pdf", "image",
            "Turn PNG, JPEG and SVG files into one PDF, one image per page. Choose the page size, margin and fit; SVG stays vector.",
            ["photo", "picture", "scan", "png", "jpeg", "jpg", "svg", "convert", "vector", "logo"])
        {
            Action = "Convert images",
        },
        new("csv-to-pdf", "CSV to PDF", "Create", "/csv-to-pdf", "table",
            "Turn pasted or dropped CSV into a clean PDF table: delimiter detected, numbers right-aligned, the header repeated on every page.",
            ["table", "spreadsheet", "excel", "data", "tsv", "comma", "semicolon", "rows", "columns", "convert"])
        {
            Action = "Convert a CSV",
        },
        new("labels", "Labels and QR codes", "Create", "/labels", "qr",
            "Print address, product or shelf labels on A4 sheet stock, from a CSV or a list, with an optional QR code on each. Nothing is uploaded.",
            ["label", "labels", "qr", "qr code", "avery", "herma", "sticker", "address", "shelf", "barcode", "sheet", "csv"])
        {
            Action = "Make labels",
        },
        new("mail-merge", "Mail merge", "Create", "/mail-merge", "files",
            "Make personalised letters or certificates from a CSV: write the text with {column} fields and get one PDF, or a ZIP of one PDF per person.",
            ["letters", "certificates", "invitations", "personalise", "template", "batch", "csv", "zip", "names", "bulk", "fields"])
        {
            Action = "Merge a CSV",
        },
        new("markdown-to-pdf", "Markdown to PDF", "Create", "/markdown-to-pdf", "file",
            "Write or paste Markdown and get a typeset PDF as you type: headings, lists, links, tables and code. Nothing is uploaded.",
            ["md", "text", "document", "write", "convert", "readme", "notes", "table", "heading", "code"])
        {
            Action = "Write Markdown",
            NeedsMarkdown = true,
        },
        new("merge", "Merge PDFs", "Organize", "/merge", "merge",
            "Combine PDF files into one, in the order you choose, with a bookmark per file. A damaged file never breaks the merge.",
            ["combine", "join", "append", "concatenate", "bookmarks", "cover page"])
        {
            Action = "Merge files",
            Accepts = [Pdf],
            NeedsPdfReader = true,
        },
        new("organize", "Organize pages", "Organize", "/organize", "files",
            "Reorder, rotate, delete and extract pages across PDFs, or split one into several. Pages are copied whole: links and bookmarks stay.",
            ["reorder", "rotate", "delete", "remove", "extract", "split", "pages", "sort", "zip", "thumbnails"])
        {
            Action = "Organize pages",
            Accepts = [Pdf],
            NeedsPdfReader = true,
        },
        new("inspect", "Inspect PDF", "Organize", "/inspect", "search",
            "See what a PDF contains: pages, metadata, fonts, images, bookmarks. Extract its text, or repair a damaged file.",
            ["info", "metadata", "text", "extract", "repair", "fix", "damaged", "fonts", "properties", "pdf/a"])
        {
            Action = "Inspect a file",
            Accepts = [Pdf],
            NeedsPdfReader = true,
        },
        new("page-layout", "Page layout", "Organize", "/page-layout", "layout",
            "Print-ready layouts: several pages per sheet, a folded booklet, or every page fitted to A4 or Letter. Vector pages stay sharp.",
            ["n-up", "booklet", "imposition", "print", "a4", "letter", "pages per sheet", "fit", "resize", "paper"])
        {
            Action = "Lay out pages",
            Accepts = [Pdf],
            NeedsPdfReader = true,
        },
        new("metadata", "Metadata", "Organize", "/metadata", "info",
            "Read a PDF's title, author, keywords and dates, edit them or strip them all. Pages, links and bookmarks are untouched.",
            ["author", "title", "keywords", "properties", "info", "strip", "privacy", "xmp", "producer", "clean"])
        {
            Action = "Edit metadata",
            Accepts = [Pdf],
            NeedsPdfReader = true,
        },
        new("page-numbers", "Page numbers", "Edit", "/page-numbers", "hash",
            "Number the pages of a PDF, with a header and a footer if you like: six positions, your format, your start number.",
            ["pagination", "header", "footer", "stamp", "number pages", "paginate"])
        {
            Action = "Number pages",
            Accepts = [Pdf],
            NeedsPdfReader = true,
        },
        new("watermark", "Watermark and sign", "Edit", "/watermark", "stamp",
            "Stamp a text watermark, an image or a signature, drawn or typed, on the pages you choose. A visual signature, not a digital one.",
            ["sign", "signature", "stamp", "draft", "confidential", "logo", "seal", "image"])
        {
            Action = "Watermark or sign",
            Accepts = [Pdf],
            NeedsPdfReader = true,
        },
        new("protect", "Protect PDF", "Edit", "/protect", "lock",
            "Add a password and restrictions to a PDF with AES-256. Nothing is uploaded: the file is encrypted in this browser.",
            ["password", "encrypt", "lock", "secure", "aes", "restrict", "permissions", "print", "copy"])
        {
            Action = "Protect a file",
            Accepts = [Pdf],
            NeedsPdfReader = true,
        },
        new("gallery", "Gallery", "Learn", "/gallery", "gallery",
            "Six documents, one feature each: table of contents, columns, SVG vectors, PDF/A, typography. With the C# that made them.",
            ["samples", "examples", "code", "source", "typography", "svg", "pdf/a", "table of contents"])
        {
            Action = "See the samples",
        },
    ];

    /// <summary>The tools grouped by category, the groups in the order of their first tool.</summary>
    public static IEnumerable<IGrouping<string, ToolInfo>> ByCategory() => All.GroupBy(tool => tool.Category, StringComparer.Ordinal);

    /// <summary>The tool with this id, or null.</summary>
    public static ToolInfo? Find(string id) => All.FirstOrDefault(tool => string.Equals(tool.Id, id, StringComparison.Ordinal));

    /// <summary>
    /// The tool whose page is at <paramref name="path"/>, a path relative to the base href ("merge", "/merge/",
    /// "merge?x=1"), or null.
    /// </summary>
    public static ToolInfo? FindByPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string route = path.Split('?', '#')[0].Trim('/');
        return All.FirstOrDefault(tool => string.Equals(tool.Href, route, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The tools that take a file of this media type, in display order.</summary>
    public static IReadOnlyList<ToolInfo> Accepting(string mediaType) => [.. All.Where(tool => tool.AcceptsMediaType(mediaType))];

    /// <summary>
    /// The tools matching <paramref name="query"/>, best first: every word of the query must start a word of the
    /// title or of a keyword, or appear in the title. A match in the title ranks above a match in the keywords; ties
    /// keep display order. An empty query returns every tool.
    /// </summary>
    public static IReadOnlyList<ToolInfo> Search(string? query)
    {
        string[] terms = (query ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length == 0)
        {
            return All;
        }

        return
        [
            .. All
                .Select(tool => (Tool: tool, Scores: terms.Select(term => Score(tool, term)).ToArray()))
                .Where(match => match.Scores.All(score => score > 0))
                .OrderByDescending(match => match.Scores.Sum())
                .Select(match => match.Tool),
        ];
    }

    private static int Score(ToolInfo tool, string term)
    {
        if (tool.Title.StartsWith(term, StringComparison.OrdinalIgnoreCase))
        {
            return 4;
        }

        if (StartsAWord(tool.Title, term))
        {
            return 3;
        }

        if (tool.Keywords.Any(keyword => StartsAWord(keyword, term)))
        {
            return 2;
        }

        return tool.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    private static bool StartsAWord(string text, string term) =>
        text.Split(' ', '/', '-').Any(word => word.StartsWith(term, StringComparison.OrdinalIgnoreCase))
        || text.StartsWith(term, StringComparison.OrdinalIgnoreCase);
}
