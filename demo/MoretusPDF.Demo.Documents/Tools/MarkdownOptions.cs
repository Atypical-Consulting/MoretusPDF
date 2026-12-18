using MoretusPDF.Demo.Documents.Fonts;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>The paper of the PDF made from Markdown.</summary>
public enum MarkdownPageSize
{
    /// <summary>210 x 297 mm.</summary>
    A4,

    /// <summary>8.5 x 11 in.</summary>
    Letter,
}

/// <summary>
/// How Markdown is typeset: every size and colour in one place, so the layout can be tested and shown in the C# panel.
/// Sizes are in points, colours are CSS hex strings.
/// </summary>
public sealed record MarkdownTheme
{
    /// <summary>The default theme.</summary>
    public static MarkdownTheme Default { get; } = new();

    /// <summary>The font family of the whole document.</summary>
    public string FontFamily { get; init; } = DemoFonts.Roboto;

    /// <summary>The size of body text.</summary>
    public float BodySize { get; init; } = 11;

    /// <summary>The size of the six heading levels, h1 first.</summary>
    public IReadOnlyList<float> HeadingSizes { get; init; } = [26, 21, 17, 14, 12, 11];

    /// <summary>The space between two blocks.</summary>
    public float BlockSpacing { get; init; } = 9;

    /// <summary>The page margin in millimetres.</summary>
    public float MarginMillimetres { get; init; } = 22;

    /// <summary>Body text.</summary>
    public string TextColor { get; init; } = "#1F2937";

    /// <summary>Headings.</summary>
    public string HeadingColor { get; init; } = "#0F4C5C";

    /// <summary>Links.</summary>
    public string LinkColor { get; init; } = "#1D4ED8";

    /// <summary>Quotes, image placeholders and other secondary text.</summary>
    public string MutedColor { get; init; } = "#6B7280";

    /// <summary>The background of code, inline and fenced.</summary>
    public string CodeBackground { get; init; } = "#F1F5F9";

    /// <summary>Rules, quote bars and table borders.</summary>
    public string RuleColor { get; init; } = "#CBD5E1";

    /// <summary>The background of the header row of a table.</summary>
    public string TableHeaderBackground { get; init; } = "#E2E8F0";
}

/// <summary>What the PDF is made from: the paper and the theme (whose font family is the "theme font").</summary>
public sealed class MarkdownOptions
{
    /// <summary>The paper.</summary>
    public MarkdownPageSize PageSize { get; set; } = MarkdownPageSize.A4;

    /// <summary>The font of the document: <see cref="DemoFonts.Roboto"/> or <see cref="DemoFonts.SourceSans3"/>.</summary>
    public string FontFamily { get; set; } = DemoFonts.Roboto;

    /// <summary>The theme with the chosen font applied.</summary>
    public MarkdownTheme Theme => MarkdownTheme.Default with { FontFamily = FontFamily };
}
