using System.Globalization;
using MoretusPDF.Demo.Documents.Invoices;

namespace MoretusPDF.Demo.Services;

/// <summary>A language of the Studio's interface. English has no URL prefix; French lives under fr/, Dutch under nl/.</summary>
public enum UiLanguage
{
    En,
    Fr,
    Nl,
}

/// <summary>
/// The plain logic behind the scoped <c>Locale</c> service: the language a base-relative path is in, the link to a page in a
/// language, and number, size and date formatting per language. No Blazor dependency, so the tests compile it in.
/// Numbers come from <see cref="InvoiceCulture"/>'s hand-built cultures (the app runs with InvariantGlobalization,
/// so <see cref="CultureInfo.CurrentCulture"/> carries invariant number data even in French or Dutch):
/// 1,234.5 · 1 234,5 (narrow no-break space U+202F) · 1.234,5.
/// </summary>
public static class UiLanguages
{
    /// <summary>Every interface language, English first.</summary>
    public static IReadOnlyList<UiLanguage> All { get; } = [UiLanguage.En, UiLanguage.Fr, UiLanguage.Nl];

    /// <summary>The language's code, as in the URL prefix and the culture name: "en", "fr", "nl".</summary>
    public static string Code(UiLanguage language) => language switch
    {
        UiLanguage.Fr => "fr",
        UiLanguage.Nl => "nl",
        _ => "en",
    };

    /// <summary>
    /// The language of a path relative to the base URI ("", "merge", "fr/", "nl/gallery/typography"): French or Dutch
    /// when the first segment is "fr" or "nl" in any case (the router ignores case), English otherwise.
    /// </summary>
    public static UiLanguage FromPath(string baseRelativePath) => Split(baseRelativePath).Language;

    /// <summary>The page a base-relative path shows, without its language prefix, query or fragment: "fr/merge?x" is "merge".</summary>
    public static string PagePath(string baseRelativePath) => Split(baseRelativePath).Page;

    /// <summary>
    /// The base-relative link to <paramref name="page"/> (itself base-relative, without a language prefix) in
    /// <paramref name="language"/>: "merge", "fr/merge", "nl/merge"; the home page is "", "fr/", "nl/".
    /// </summary>
    public static string Href(UiLanguage language, string page)
    {
        ArgumentNullException.ThrowIfNull(page);
        string path = page.TrimStart('/');
        return language == UiLanguage.En ? path : Code(language) + "/" + path;
    }

    /// <summary>
    /// The page <paramref name="baseRelativePath"/> shows, in <paramref name="language"/>, keeping its query and fragment:
    /// "merge?x=1#y" in French is "fr/merge?x=1#y". Not for hreflang links, which carry no query.
    /// </summary>
    public static string Alternate(string baseRelativePath, UiLanguage language)
    {
        ArgumentNullException.ThrowIfNull(baseRelativePath);
        int end = baseRelativePath.IndexOfAny(['?', '#']);
        string suffix = end < 0 ? string.Empty : baseRelativePath[end..];
        return Href(language, PagePath(baseRelativePath)) + suffix;
    }

    /// <summary>A number with group separators and up to three decimals: 1,234.5 · 1 234,5 · 1.234,5.</summary>
    public static string Number(UiLanguage language, decimal value) => value.ToString("#,##0.###", Numbers(language));

    /// <inheritdoc cref="Number(UiLanguage, decimal)"/>
    public static string Number(UiLanguage language, double value) => value.ToString("#,##0.###", Numbers(language));

    /// <summary>A whole number with group separators: 12,345 · 12 345 · 12.345.</summary>
    public static string Integer(UiLanguage language, long value) => value.ToString("#,0", Numbers(language));

    /// <summary>
    /// A file size with the thresholds of <c>Formatting.Bytes</c> and the language's separators; the units stay
    /// B, KB and MB: "512 B", "48.2 KB" · "48,2 KB", "3.4 MB" · "3,4 MB".
    /// </summary>
    public static string Bytes(UiLanguage language, long size)
    {
        NumberFormatInfo numbers = Numbers(language);
        return size switch
        {
            < 1024 => size.ToString("0", numbers) + " B",
            < 1024 * 1024 => (size / 1024d).ToString("0.#", numbers) + " KB",
            _ => (size / (1024d * 1024d)).ToString("0.#", numbers) + " MB",
        };
    }

    /// <summary>A date with the month name: 18 December 2026 · 18 décembre 2026 (1er février 2027) · 18 december 2026.</summary>
    public static string Date(UiLanguage language, DateOnly date) => InvoiceCulture.For(ToInvoiceLanguage(language)).FormatDate(date);

    /// <summary>The invoice language whose hand-built culture formats this interface language.</summary>
    public static InvoiceLanguage ToInvoiceLanguage(UiLanguage language) => language switch
    {
        UiLanguage.Fr => InvoiceLanguage.French,
        UiLanguage.Nl => InvoiceLanguage.Dutch,
        _ => InvoiceLanguage.English,
    };

    private static NumberFormatInfo Numbers(UiLanguage language) => InvoiceCulture.For(ToInvoiceLanguage(language)).Numbers;

    private static (UiLanguage Language, string Page) Split(string baseRelativePath)
    {
        ArgumentNullException.ThrowIfNull(baseRelativePath);
        string path = baseRelativePath.TrimStart('/');
        int end = path.IndexOfAny(['?', '#']);
        if (end >= 0)
        {
            path = path[..end];
        }

        // The Blazor router matches routes case-insensitively, so "FR/merge" is the French Merge page too.
        int slash = path.IndexOf('/', StringComparison.Ordinal);
        string first = slash < 0 ? path : path[..slash];
        string rest = slash < 0 ? string.Empty : path[(slash + 1)..];
        if (string.Equals(first, "fr", StringComparison.OrdinalIgnoreCase))
        {
            return (UiLanguage.Fr, rest);
        }

        return string.Equals(first, "nl", StringComparison.OrdinalIgnoreCase) ? (UiLanguage.Nl, rest) : (UiLanguage.En, path);
    }

    /// <summary>A duration in whole milliseconds, like <c>Formatting.Milliseconds</c> with the language's separators: "&lt; 1 ms", "84 ms", "1,240 ms" · "1 240 ms" · "1.240 ms".</summary>
    public static string Milliseconds(UiLanguage language, TimeSpan elapsed) => elapsed.TotalMilliseconds < 1
        ? "< 1 ms"
        : elapsed.TotalMilliseconds.ToString("#,0", Numbers(language)) + " ms";
}
