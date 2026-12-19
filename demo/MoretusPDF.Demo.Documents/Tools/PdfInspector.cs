using System.Globalization;
using System.Text;
using System.Xml.Linq;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Outline;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>The size of one page, in PDF points (1/72 inch), as it is shown: the page's rotation is not applied.</summary>
/// <param name="Number">1-based page number.</param>
/// <param name="Width">Width in points.</param>
/// <param name="Height">Height in points.</param>
/// <param name="Rotation">The page's /Rotate, 0, 90, 180 or 270.</param>
/// <param name="Name">The standard paper size ("A4", "Letter"...) when the page matches one, in either orientation.</param>
public sealed record PdfPageSize(int Number, double Width, double Height, int Rotation, string? Name)
{
    /// <summary>E.g. "A4, 595 × 842 pt", or "595 × 842 pt" when the size has no name.</summary>
    public string Label
    {
        get
        {
            string size = $"{Width.ToString("0.#", CultureInfo.InvariantCulture)} × {Height.ToString("0.#", CultureInfo.InvariantCulture)} pt";
            return Name is null ? size : $"{Name}, {size}";
        }
    }
}

/// <summary>One bookmark of the outline, flattened in reading order.</summary>
/// <param name="Title">The bookmark's text.</param>
/// <param name="Level">0 for a top-level bookmark.</param>
/// <param name="Page">The page it points at, or null when it points elsewhere (or nowhere).</param>
public sealed record OutlineEntry(string Title, int Level, int? Page);

/// <summary>What <see cref="PdfInspector.Inspect"/> reads from a PDF.</summary>
public sealed record PdfReport
{
    /// <summary>The number of pages.</summary>
    public required int PageCount { get; init; }

    /// <summary>The version of the file header, e.g. "1.7".</summary>
    public required string Version { get; init; }

    /// <summary>The size of every page.</summary>
    public required IReadOnlyList<PdfPageSize> Pages { get; init; }

    /// <summary>The Info dictionary's fields that are set, in the order Title, Author, Subject, Keywords, Creator, Producer, Created, Modified.</summary>
    public required IReadOnlyList<KeyValuePair<string, string>> Info { get; init; }

    /// <summary>The fonts the pages draw text with, sorted, without the random prefix of a subset ("ABCDEF+Roboto" is "Roboto").</summary>
    public required IReadOnlyList<string> Fonts { get; init; }

    /// <summary>The number of images drawn on the pages (an image drawn twice counts twice).</summary>
    public required int ImageCount { get; init; }

    /// <summary>The bookmarks, flattened; empty when the file has none.</summary>
    public required IReadOnlyList<OutlineEntry> Outline { get; init; }

    /// <summary>The PDF/A flavour the XMP metadata claims ("PDF/A-2b"), or null. A claim, not a validation.</summary>
    public string? PdfAClaim { get; init; }
}

/// <summary>The file cannot be inspected: it is not a PDF, it is damaged beyond reading, or it is encrypted.</summary>
public sealed class PdfInspectException : Exception
{
    /// <summary>Creates the exception.</summary>
    public PdfInspectException()
    {
    }

    /// <summary>Creates the exception with the reason shown to the visitor.</summary>
    public PdfInspectException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with the reason shown to the visitor and its cause.</summary>
    public PdfInspectException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Reads what a PDF contains, with PdfPig: page sizes, version, Info fields, fonts, images, bookmarks and the PDF/A
/// claim of its XMP metadata, and the text of every page. Pure and deterministic; nothing is written.
/// Encrypted files are reported as unreadable, never opened. Text comes in PdfPig's reading order, which is best
/// effort: columns, tables and unusual encodings can come out in a different order than a person reads them.
/// </summary>
public static class PdfInspector
{
    private static readonly XNamespace PdfAId = "http://www.aiim.org/pdfa/ns/id/";

    private static readonly (string Name, double Width, double Height)[] Papers =
    [
        ("A3", 842, 1191),
        ("A4", 595, 842),
        ("A5", 420, 595),
        ("Letter", 612, 792),
        ("Legal", 612, 1008),
        ("Tabloid", 792, 1224),
    ];

    /// <summary>Reads the structure of <paramref name="pdf"/>; throws <see cref="PdfInspectException"/> when it cannot be read.</summary>
    public static PdfReport Inspect(byte[] pdf)
    {
        using PdfDocument document = Open(pdf);
        try
        {
            List<PdfPageSize> pages = [];
            SortedSet<string> fonts = new(StringComparer.Ordinal);
            int images = 0;
            foreach (Page page in document.GetPages())
            {
                pages.Add(new PdfPageSize(page.Number, page.Width, page.Height, (int)page.Rotation.Value, PaperName(page.Width, page.Height)));
                foreach (string font in page.Letters.Select(letter => letter.FontName).OfType<string>().Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.Ordinal))
                {
                    fonts.Add(WithoutSubsetPrefix(font));
                }

                images += page.GetImages().Count();
            }

            return new PdfReport
            {
                PageCount = document.NumberOfPages,
                Version = document.Version.ToString("0.0", CultureInfo.InvariantCulture),
                Pages = pages,
                Info = InfoFields(document.Information),
                Fonts = [.. fonts],
                ImageCount = images,
                Outline = OutlineOf(document),
                PdfAClaim = PdfAClaimOf(document),
            };
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            throw new PdfInspectException($"The PDF could not be read: {Reason(exception)}", exception);
        }
    }

    /// <summary>The text of every page, in page order (best effort, see the type's remarks); throws <see cref="PdfInspectException"/> when the file cannot be read.</summary>
    public static IReadOnlyList<string> ExtractText(byte[] pdf)
    {
        using PdfDocument document = Open(pdf);
        try
        {
            return [.. document.GetPages().Select(PageText)];
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            throw new PdfInspectException($"The text could not be read: {Reason(exception)}", exception);
        }
    }

    /// <summary>
    /// True when PdfPig reads the whole file with its strict parser, pages, text and images included: the check
    /// the repair report uses for "valid before" and "valid after".
    /// </summary>
    public static bool IsStrictlyValid(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        try
        {
            using PdfDocument document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false });
            if (document.NumberOfPages == 0)
            {
                return false;
            }

            foreach (Page page in document.GetPages())
            {
                _ = page.Text;
                _ = page.GetImages().Count();
            }

            return true;
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return false;
        }
    }

    /// <summary>The first line of an exception message, as a reason for a visitor.</summary>
    internal static string Reason(Exception exception)
    {
        string message = (exception.InnerException?.Message is { Length: > 0 } inner ? inner : exception.Message).Trim();
        int newline = message.IndexOfAny(['\r', '\n']);
        return newline > 0 ? message[..newline] : message;
    }

    /// <summary>The words of a page in the order PdfPig reads them, a line break wherever the next word sits on another line.</summary>
    private static string PageText(Page page)
    {
        StringBuilder text = new();
        Word? previous = null;
        foreach (Word word in page.GetWords())
        {
            if (previous is not null)
            {
                bool sameLine = Math.Abs(word.BoundingBox.Bottom - previous.BoundingBox.Bottom) < Math.Max(previous.BoundingBox.Height, word.BoundingBox.Height) / 2;
                text.Append(sameLine ? ' ' : '\n');
            }

            text.Append(word.Text);
            previous = word;
        }

        return text.ToString();
    }

    private static PdfDocument Open(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        if (pdf.Length == 0)
        {
            throw new PdfInspectException("The file is empty.");
        }

        PdfDocument document;
        try
        {
            document = PdfDocument.Open(pdf);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            if (IsEncryptedFailure(exception))
            {
                throw new PdfInspectException("The PDF is password protected. It is not opened here: remove its password first.", exception);
            }

            throw new PdfInspectException($"The file is not a readable PDF: {Reason(exception)}", exception);
        }

        if (document.IsEncrypted)
        {
            document.Dispose();
            throw new PdfInspectException("The PDF is encrypted. It is not opened here: remove its protection first.");
        }

        return document;
    }

    private static bool IsEncryptedFailure(Exception exception) =>
        exception.GetType().Name.Contains("Encrypted", StringComparison.Ordinal) || exception.Message.Contains("encrypted", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the file is encrypted, with a user password or only an owner password (restrictions).</summary>
    internal static bool IsEncrypted(byte[] pdf)
    {
        try
        {
            using PdfDocument document = PdfDocument.Open(pdf);
            return document.IsEncrypted;
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return IsEncryptedFailure(exception);
        }
    }

    private static bool IsReadFailure(Exception exception) =>
        exception is not (OutOfMemoryException or OperationCanceledException or PdfInspectException);

    private static string? PaperName(double width, double height)
    {
        double shortSide = Math.Min(width, height);
        double longSide = Math.Max(width, height);
        foreach ((string name, double paperWidth, double paperHeight) in Papers)
        {
            if (Math.Abs(shortSide - paperWidth) <= 2 && Math.Abs(longSide - paperHeight) <= 2)
            {
                return name;
            }
        }

        return null;
    }

    private static string WithoutSubsetPrefix(string font) =>
        font.Length > 7 && font[6] == '+' && font[..6].All(char.IsAsciiLetterUpper) ? font[7..] : font;

    private static List<KeyValuePair<string, string>> InfoFields(DocumentInformation information)
    {
        (string Label, string? Value)[] fields =
        [
            ("Title", information.Title),
            ("Author", information.Author),
            ("Subject", information.Subject),
            ("Keywords", information.Keywords),
            ("Creator", information.Creator),
            ("Producer", information.Producer),
            ("Created", MetadataEditor.FormatDate(information.CreationDate)),
            ("Modified", MetadataEditor.FormatDate(information.ModifiedDate)),
        ];
        return [.. fields.Where(field => !string.IsNullOrWhiteSpace(field.Value)).Select(field => KeyValuePair.Create(field.Label, field.Value!.Trim()))];
    }

    private static List<OutlineEntry> OutlineOf(PdfDocument document)
    {
        List<OutlineEntry> entries = [];
        if (document.TryGetBookmarks(out Bookmarks? bookmarks))
        {
            foreach (BookmarkNode root in bookmarks.Roots)
            {
                Add(root, 0);
            }
        }

        return entries;

        void Add(BookmarkNode node, int level)
        {
            entries.Add(new OutlineEntry(node.Title, level, node is DocumentBookmarkNode document ? document.PageNumber : null));
            foreach (BookmarkNode child in node.Children)
            {
                Add(child, level + 1);
            }
        }
    }

    /// <summary>"PDF/A-2b" from the XMP's pdfaid:part and pdfaid:conformance, which are elements or attributes.</summary>
    private static string? PdfAClaimOf(PdfDocument document)
    {
        if (!document.TryGetXmpMetadata(out XmpMetadata? xmp))
        {
            return null;
        }

        XDocument? xml;
        try
        {
            xml = xmp.GetXDocument();
        }
        catch (Exception exception) when (exception is System.Xml.XmlException or InvalidOperationException)
        {
            return null;
        }

        string? Value(string name) =>
            xml.Descendants().Select(element => element.Attribute(PdfAId + name)?.Value).FirstOrDefault(value => value is not null)
            ?? xml.Descendants(PdfAId + name).Select(element => element.Value).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

        string? part = Value("part")?.Trim();
        string? conformance = Value("conformance")?.Trim().ToLowerInvariant();
        if (part is not { Length: 1 } || !char.IsAsciiDigit(part[0]))
        {
            return null;
        }

        // PDF/A-4 has no conformance letter; a value that is not one of the letters is left out rather than repeated.
        return conformance is { Length: 1 } && "abuef".Contains(conformance, StringComparison.Ordinal) ? $"PDF/A-{part}{conformance}" : $"PDF/A-{part}";
    }
}
