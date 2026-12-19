namespace MoretusPDF.Pdf;

/// <summary>
/// The named destinations taken from a document: <see cref="CatalogDests"/> is the catalog's own <c>/Dests</c> entry
/// (with its leading space, or empty), and <see cref="NameTree"/> is the value of the <c>/Dests</c> name tree that goes
/// into the catalog's <c>/Names</c> dictionary (null without one).
/// </summary>
internal readonly record struct NamedDestinations(string CatalogDests, string? NameTree)
{
    /// <summary>No named destination at all.</summary>
    public static NamedDestinations None { get; } = new(string.Empty, null);
}

/// <summary>Writes the catalog's single <c>/Names</c> dictionary from its name trees.</summary>
internal static class CatalogNames
{
    /// <summary>
    /// The catalog entry <c> /Names &lt;&lt; /Dests … /EmbeddedFiles … &gt;&gt;</c> holding the trees that are not
    /// null, in that order; an empty string when both are null.
    /// </summary>
    public static string Entry(string? destinations, string? embeddedFiles)
    {
        if (destinations is null && embeddedFiles is null)
        {
            return string.Empty;
        }

        string dests = destinations is null ? string.Empty : $" /Dests {destinations}";
        string files = embeddedFiles is null ? string.Empty : $" /EmbeddedFiles {embeddedFiles}";
        return $" /Names <<{dests}{files} >>";
    }
}
