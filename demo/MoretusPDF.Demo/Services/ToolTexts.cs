namespace MoretusPDF.Demo.Services;

/// <summary>A tool's texts in one language.</summary>
/// <param name="Title">Short name, e.g. "Merge PDFs".</param>
/// <param name="Description">One or two sentences for the Home card, the Tools menu and the palette.</param>
/// <param name="Action">The link text of the Home card, e.g. "Merge files".</param>
/// <param name="Keywords">Other words a visitor may type in the palette to find the tool (lower case).</param>
public sealed record ToolText(string Title, string Description, string Action, IReadOnlyList<string> Keywords);

/// <summary>
/// The tools' texts in the interface language, and the palette's search over them. They live in
/// Resources/Services/ToolCatalog.resx (and its .fr and .nl files): for each tool, under its <see cref="ToolInfo.Key"/>,
/// Merge.Title, Merge.Description, Merge.Action and Merge.Keywords (a comma-separated, lower-case list); for each
/// category, under its id, Category.Create. Plain C# over two lookups, a key to its text in the interface language and
/// in English: Program.cs builds it from the resource files, the tests from the resx files themselves.
/// </summary>
public sealed class ToolTexts
{
    private readonly Func<string, string> _text;
    private readonly Dictionary<string, (ToolText Text, ToolText English)> _tools;

    /// <param name="text">A key's text in the interface language.</param>
    /// <param name="english">A key's text in English, which the search matches too: "merge" still finds Merge PDFs in French.</param>
    public ToolTexts(Func<string, string> text, Func<string, string> english)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(english);
        _text = text;
        _tools = ToolCatalog.All.ToDictionary(tool => tool.Id, tool => (Read(text, tool), Read(english, tool)), StringComparer.Ordinal);
    }

    /// <summary>The tool's title, description, link text and keywords in the interface language.</summary>
    public ToolText Of(ToolInfo tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return _tools[tool.Id].Text;
    }

    /// <summary>The name of a category (<see cref="ToolInfo.Category"/>, e.g. "Create") in the interface language.</summary>
    public string Category(string category) => _text("Category." + category);

    /// <summary>
    /// The tools matching <paramref name="query"/>, best first: every word of the query must start a word of the
    /// title or of a keyword, or appear in the title, in the interface language or in English. A match in the title
    /// ranks above a match in the keywords; ties keep display order. An empty query returns every tool.
    /// </summary>
    public IReadOnlyList<ToolInfo> Search(string? query)
    {
        string[] terms = (query ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length == 0)
        {
            return ToolCatalog.All;
        }

        return
        [
            .. ToolCatalog.All
                .Select(tool => (Tool: tool, Scores: terms.Select(term => Score(tool, term)).ToArray()))
                .Where(match => match.Scores.All(score => score > 0))
                .OrderByDescending(match => match.Scores.Sum())
                .Select(match => match.Tool),
        ];
    }

    private static ToolText Read(Func<string, string> text, ToolInfo tool) => new(
        text(tool.Key + ".Title"),
        text(tool.Key + ".Description"),
        text(tool.Key + ".Action"),
        [.. text(tool.Key + ".Keywords").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]);

    private int Score(ToolInfo tool, string term)
    {
        (ToolText text, ToolText english) = _tools[tool.Id];
        return Math.Max(Score(text, term), Score(english, term));
    }

    private static int Score(ToolText text, string term)
    {
        if (text.Title.StartsWith(term, StringComparison.OrdinalIgnoreCase))
        {
            return 4;
        }

        if (StartsAWord(text.Title, term))
        {
            return 3;
        }

        if (text.Keywords.Any(keyword => StartsAWord(keyword, term)))
        {
            return 2;
        }

        return text.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    private static bool StartsAWord(string text, string term) =>
        text.Split(' ', '/', '-', '\'').Any(word => word.StartsWith(term, StringComparison.OrdinalIgnoreCase))
        || text.StartsWith(term, StringComparison.OrdinalIgnoreCase);
}
