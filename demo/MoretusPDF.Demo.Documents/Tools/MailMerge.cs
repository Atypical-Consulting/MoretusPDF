using System.Globalization;
using System.IO.Compression;
using System.Text;
using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>What a merged document looks like.</summary>
public enum MailLayout
{
    /// <summary>A letter: logo, title, paragraphs, then a signature line at the foot of the text.</summary>
    Letter,

    /// <summary>A certificate: landscape, framed, everything centred.</summary>
    Certificate,
}

/// <summary>The paper of a letter (a certificate is landscape on the same paper).</summary>
public enum MailPageSize
{
    /// <summary>210 x 297 mm.</summary>
    A4,

    /// <summary>8.5 x 11 in.</summary>
    Letter,
}

/// <summary>The template of a mail merge: text with <c>{column}</c> fields, plus the page.</summary>
public sealed class MailMergeOptions
{
    /// <summary>The longest title, body or signature, in characters.</summary>
    public const int MaxTextLength = 20_000;

    /// <summary>Letter or certificate.</summary>
    public MailLayout Layout { get; set; }

    /// <summary>The paper.</summary>
    public MailPageSize PageSize { get; set; }

    /// <summary>The font family of the whole document.</summary>
    public string FontFamily { get; set; } = DemoFonts.Roboto;

    /// <summary>The heading; may hold fields. None when empty.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>The text, with fields; a blank line starts a new paragraph.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>The line printed under the signature rule (a name and role, say); may hold fields. The rule is drawn when it is not empty.</summary>
    public string Signature { get; set; } = string.Empty;

    /// <summary>An optional logo, SVG or PNG/JPEG, at the top of the page.</summary>
    public ImageInput? Logo { get; set; }

    /// <summary>The column that names the files of a ZIP; none (or a column that does not exist) names them row-1, row-2...</summary>
    public string FileNameColumn { get; set; } = string.Empty;
}

/// <summary>
/// Mail merge: one personalised page per row of a <see cref="CsvTable"/>, as one PDF or as a ZIP of single-page PDFs.
/// Pure and deterministic (the same table and template give the same bytes, the ZIP entries in row order). Needs the
/// demo fonts (<see cref="DemoFonts"/>) to be registered.
/// </summary>
public static class MailMerge
{
    /// <summary>The most rows that are merged at once: the PDFs are made on one browser thread.</summary>
    public const int MaxRows = 500;

    private const int MaxFileNameLength = 80;
    private const string Accent = "#0F4C5C";
    private const string Muted = "#4B5563";
    private static readonly DateTimeOffset ZipTimestamp = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The fields of the title, body and signature that name no column of the table, each once.</summary>
    public static IReadOnlyList<string> MissingColumns(CsvTable table, MailMergeOptions options)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(options);
        return
        [
            .. new[] { options.Title, options.Body, options.Signature }
                .SelectMany(text => MailTemplate.Parse(text).MissingColumns(table.Headers))
                .Distinct(StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>The reason the merge cannot start (an unknown column, too many rows, no rows), or null when it can.</summary>
    public static string? Problem(CsvTable table, MailMergeOptions options)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Title.Length > MailMergeOptions.MaxTextLength || options.Body.Length > MailMergeOptions.MaxTextLength || options.Signature.Length > MailMergeOptions.MaxTextLength)
        {
            return $"The template is too long: each text has at most {MailMergeOptions.MaxTextLength:N0} characters.";
        }

        IReadOnlyList<string> missing = MissingColumns(table, options);
        if (missing.Count > 0)
        {
            return $"The template uses {(missing.Count == 1 ? "a column" : "columns")} the data does not have: {string.Join(", ", missing.Select(name => "{" + name + "}"))}.";
        }

        if (table.Rows.Count == 0)
        {
            return "The data has no rows.";
        }

        return table.Rows.Count > MaxRows
            ? $"The data has {table.Rows.Count:N0} rows: at most {MaxRows} are merged at once. Split the file."
            : null;
    }

    /// <summary>One PDF, one page per row.</summary>
    /// <exception cref="InvalidOperationException">The merge cannot start: see <see cref="Problem"/>.</exception>
    public static byte[] Create(CsvTable table, MailMergeOptions options) => Build(table, options, Enumerable.Range(0, table?.Rows.Count ?? 0));

    /// <summary>A PDF of the single row <paramref name="row"/> (zero-based).</summary>
    public static byte[] CreateRow(CsvTable table, MailMergeOptions options, int row)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, table.Rows.Count);
        return Build(table, options, [row]);
    }

    private static byte[] Build(CsvTable table, MailMergeOptions options, IEnumerable<int> rows)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(options);
        if (Problem(table, options) is { } problem)
        {
            throw new InvalidOperationException(problem);
        }

        Template template = new(options);
        int[] selected = [.. rows];
        return Document.Create(container =>
        {
            foreach (int row in selected)
            {
                container.Page(page => Page(page, options, template, table, row));
            }
        }).GeneratePdf();
    }

    /// <summary>The file name of every row's PDF in a ZIP: from the chosen column, made safe, unique, never empty.</summary>
    public static IReadOnlyList<string> FileNames(CsvTable table, MailMergeOptions options)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(options);
        int column = string.IsNullOrWhiteSpace(options.FileNameColumn) ? -1 : MailTemplate.FindColumn(table.Headers, options.FileNameColumn);
        HashSet<string> taken = new(StringComparer.OrdinalIgnoreCase);
        List<string> names = [];
        for (int row = 0; row < table.Rows.Count; row++)
        {
            string stem = column >= 0 ? SanitizeFileName(table.Rows[row][column]) : string.Empty;
            if (stem.Length == 0)
            {
                stem = string.Create(CultureInfo.InvariantCulture, $"row-{row + 1}");
            }

            string unique = stem;
            for (int copy = 2; !taken.Add(unique); copy++)
            {
                unique = string.Create(CultureInfo.InvariantCulture, $"{stem}-{copy}");
            }

            names.Add(unique + ".pdf");
        }

        return names;
    }

    /// <summary>
    /// A cell made safe as a file name stem: characters a file system refuses become hyphens, runs of spaces and hyphens
    /// collapse, leading and trailing dots, spaces and hyphens go, and the length is capped. Empty when nothing is left.
    /// </summary>
    public static string SanitizeFileName(string? value)
    {
        StringBuilder text = new();
        foreach (char c in value ?? string.Empty)
        {
            char mapped = char.IsControl(c) || "\\/:*?\"<>|".Contains(c, StringComparison.Ordinal) ? '-' : char.IsWhiteSpace(c) ? ' ' : c;
            if (mapped is ' ' or '-' && text.Length > 0 && text[^1] is ' ' or '-')
            {
                continue;
            }

            text.Append(mapped);
        }

        string result = text.ToString().Trim(' ', '-', '.');
        if (result.Length > MaxFileNameLength)
        {
            result = result[..MaxFileNameLength].TrimEnd(' ', '-', '.');
            if (result.Length > 0 && char.IsHighSurrogate(result[^1]))
            {
                result = result[..^1];
            }
        }

        // Names a file system reserves, whatever their extension.
        string[] reserved = ["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", .. Enumerable.Range(1, 9).Select(n => "COM" + n), .. Enumerable.Range(1, 9).Select(n => "LPT" + n)];
        return reserved.Contains(result, StringComparer.OrdinalIgnoreCase) ? result + "-" : result;
    }

    /// <summary>A ZIP of the files, in the order given (the same files always give the same bytes).</summary>
    public static byte[] Zip(IReadOnlyList<(string Name, byte[] Content)> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        using MemoryStream stream = new();
        using (ZipArchive archive = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, byte[] content) in files)
            {
                ZipArchiveEntry entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                entry.LastWriteTime = ZipTimestamp;
                using Stream target = entry.Open();
                target.Write(content);
            }
        }

        return stream.ToArray();
    }

    /// <summary>A ZIP with one single-page PDF per row, named by <see cref="FileNames"/>.</summary>
    /// <exception cref="InvalidOperationException">The merge cannot start: see <see cref="Problem"/>.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellation"/> was cancelled.</exception>
    public static byte[] CreateZip(CsvTable table, MailMergeOptions options, IProgress<int>? progress = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(options);
        if (Problem(table, options) is { } problem)
        {
            throw new InvalidOperationException(problem);
        }

        IReadOnlyList<string> names = FileNames(table, options);
        List<(string Name, byte[] Content)> files = [];
        for (int row = 0; row < table.Rows.Count; row++)
        {
            cancellation.ThrowIfCancellationRequested();
            files.Add((names[row], CreateRow(table, options, row)));
            progress?.Report(row + 1);
        }

        return Zip(files);
    }

    // ---- layout ----

    private sealed class Template
    {
        public Template(MailMergeOptions options)
        {
            Title = MailTemplate.Parse(options.Title);
            Body = MailTemplate.Parse(options.Body);
            Signature = MailTemplate.Parse(options.Signature);
        }

        public MailTemplate Title { get; }

        public MailTemplate Body { get; }

        public MailTemplate Signature { get; }
    }

    private static void Page(PageDescriptor page, MailMergeOptions options, Template template, CsvTable table, int row)
    {
        bool certificate = options.Layout == MailLayout.Certificate;
        PageSize paper = options.PageSize == MailPageSize.Letter ? PageSizes.Letter : PageSizes.A4;
        string title = template.Title.Expand(table.Headers, table.Rows[row]).Trim();
        string body = template.Body.Expand(table.Headers, table.Rows[row]).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim('\n');
        string signature = template.Signature.Expand(table.Headers, table.Rows[row]).Trim();

        page.Size(certificate ? paper.Landscape() : paper.Portrait());
        page.Margin(certificate ? 14 : 25, Unit.Millimetre);
        page.PageColor(Colors.White);
        page.DefaultTextStyle(style => style.FontFamily(options.FontFamily).FontSize(certificate ? 15 : 11).FontColor("#1F2937").LineHeight(1.35f));

        if (certificate)
        {
            page.Content().Border(3, Accent).Padding(8).Border(0.75f, Accent).Padding(22).Column(column =>
            {
                column.Spacing(12);
                Logo(column, options, centred: true);
                column.Item().PaddingTop(14).AlignCenter().Text(title).FontSize(34).Bold().FontColor(Accent);
                column.Item().PaddingTop(10).Column(text => Paragraphs(text, body, centred: true));
                column.Item().PaddingTop(24).Element(item => SignatureBlock(item, signature, centred: true));
            });
        }
        else
        {
            page.Content().Column(column =>
            {
                column.Spacing(10);
                Logo(column, options, centred: false);
                if (title.Length > 0)
                {
                    column.Item().PaddingBottom(4).Text(title).FontSize(20).Bold().FontColor(Accent);
                }

                column.Item().Column(text => Paragraphs(text, body, centred: false));
                column.Item().PaddingTop(28).Element(item => SignatureBlock(item, signature, centred: false));
            });
        }
    }

    private static void Logo(ColumnDescriptor column, MailMergeOptions options, bool centred)
    {
        if (options.Logo is not { Problem: null } logo)
        {
            return;
        }

        IContainer box = column.Item().Height(54);
        box = centred ? box.AlignCenter() : box.AlignLeft();
        if (logo.Svg is { } svg)
        {
            box.Svg(svg).FitArea();
        }
        else if (logo.Raster is { } raster)
        {
            box.Image(raster).FitArea();
        }
    }

    // A blank line separates paragraphs; a line break inside one is kept.
    private static void Paragraphs(ColumnDescriptor column, string body, bool centred)
    {
        column.Spacing(0);
        foreach (string line in body.Split('\n'))
        {
            if (line.Trim().Length == 0)
            {
                column.Item().Height(10);
                continue;
            }

            IContainer item = column.Item();
            (centred ? item.AlignCenter() : item).Text(line.TrimEnd());
        }
    }

    private static void SignatureBlock(IContainer container, string signature, bool centred)
    {
        if (signature.Length == 0)
        {
            return;
        }

        IContainer block = centred ? container.AlignCenter() : container.AlignLeft();
        block.Width(200).Column(column =>
        {
            column.Item().PaddingBottom(4).LineHorizontal(0.75f).LineColor(Muted);
            column.Item().Text(signature).FontSize(10).FontColor(Muted);
        });
    }
}
