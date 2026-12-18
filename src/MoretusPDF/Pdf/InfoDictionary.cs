using System.Text;
using MoretusPDF.Operations;
using static MoretusPDF.Pdf.PdfFormat;

namespace MoretusPDF.Pdf;

/// <summary>Applies a <see cref="DocumentInfoOverride"/> to the entries of a document information dictionary.</summary>
internal static class InfoDictionary
{
    /// <summary>
    /// The information dictionary made of <paramref name="original"/> (keys with their values already
    /// written as PDF) changed by <paramref name="overrides"/>, or null when no entry is left. A
    /// replaced entry keeps its place; a new one is appended in the order Title, Author, Subject,
    /// Keywords, Creator, Producer, so the result depends on the inputs only.
    /// </summary>
    public static string? Build(IReadOnlyList<(string Key, string Value)> original, DocumentInfoOverride overrides)
    {
        (string Key, string? Value)[] fields = Fields(overrides);
        IReadOnlyDictionary<string, string> changes = Changes(overrides);

        StringBuilder text = new();
        foreach ((string key, string value) in original)
        {
            if (!changes.TryGetValue(key, out string? changed))
            {
                text.Append(' ').Append(Name(key)).Append(' ').Append(value);
            }
            else if (changed.Length > 0)
            {
                text.Append(' ').Append(Name(key)).Append(' ').Append(TextString(changed));
            }
        }

        foreach ((string key, string? value) in fields)
        {
            if (value is { Length: > 0 } && !original.Any(entry => entry.Key == key))
            {
                text.Append(' ').Append(Name(key)).Append(' ').Append(TextString(value));
            }
        }

        return text.Length == 0 ? null : $"<<{text} >>";
    }

    /// <summary>The entries <paramref name="overrides"/> replaces (non-empty text) or removes (empty text).</summary>
    public static IReadOnlyDictionary<string, string> Changes(DocumentInfoOverride overrides) =>
        Fields(overrides).Where(field => field.Value is not null).ToDictionary(field => field.Key, field => field.Value!, StringComparer.Ordinal);

    private static (string Key, string? Value)[] Fields(DocumentInfoOverride overrides) =>
    [
        ("Title", overrides.Title), ("Author", overrides.Author), ("Subject", overrides.Subject),
        ("Keywords", overrides.Keywords), ("Creator", overrides.Creator), ("Producer", overrides.Producer),
    ];
}
