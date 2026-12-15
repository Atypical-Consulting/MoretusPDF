namespace MoretusPDF.Infrastructure;

/// <summary>Immutable text style. Unset values are inherited from the enclosing default text style.</summary>
public sealed record TextStyle
{
    /// <summary>The empty style: everything inherited.</summary>
    public static TextStyle Default { get; } = new();

    internal float? Size { get; init; }

    /// <summary>Families in fallback order: per character, the first one that has the glyph wins.</summary>
    internal IReadOnlyList<string>? Families { get; init; }

    internal string? Color { get; init; }

    internal FontWeight? Weight { get; init; }

    internal bool? IsItalic { get; init; }

    internal float? LineHeightFactor { get; init; }

    /// <summary>Values set here win; unset values come from <paramref name="parent"/>.</summary>
    internal TextStyle InheritFrom(TextStyle parent) => new()
    {
        Size = Size ?? parent.Size,
        Families = Families ?? parent.Families,
        Color = Color ?? parent.Color,
        Weight = Weight ?? parent.Weight,
        IsItalic = IsItalic ?? parent.IsItalic,
        LineHeightFactor = LineHeightFactor ?? parent.LineHeightFactor,
    };
}
