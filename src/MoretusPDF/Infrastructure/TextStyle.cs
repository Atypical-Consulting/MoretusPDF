using System.Collections.ObjectModel;

namespace MoretusPDF.Infrastructure;

/// <summary>Immutable text style. Unset values are inherited from the enclosing default text style.</summary>
public sealed record TextStyle
{
    /// <summary>The empty style: everything inherited.</summary>
    public static TextStyle Default { get; } = new();

    internal float? Size { get; init; }

    /// <summary>Families in fallback order: per character, the first one that has the glyph wins.</summary>
    internal FontFamilies? Families { get; init; }

    internal string? Color { get; init; }

    internal FontWeight? Weight { get; init; }

    internal bool? IsItalic { get; init; }

    internal float? LineHeightFactor { get; init; }

    internal string? Background { get; init; }

    internal bool? HasUnderline { get; init; }

    internal bool? HasStrikethrough { get; init; }

    /// <summary>Extra advance after every glyph, as a fraction of the font size.</summary>
    internal float? LetterSpacingFactor { get; init; }

    internal TextPosition? Position { get; init; }

    /// <summary>Values set here win; unset values come from <paramref name="parent"/>.</summary>
    internal TextStyle InheritFrom(TextStyle parent) => new()
    {
        Size = Size ?? parent.Size,
        Families = Families ?? parent.Families,
        Color = Color ?? parent.Color,
        Weight = Weight ?? parent.Weight,
        IsItalic = IsItalic ?? parent.IsItalic,
        LineHeightFactor = LineHeightFactor ?? parent.LineHeightFactor,
        Background = Background ?? parent.Background,
        HasUnderline = HasUnderline ?? parent.HasUnderline,
        HasStrikethrough = HasStrikethrough ?? parent.HasStrikethrough,
        LetterSpacingFactor = LetterSpacingFactor ?? parent.LetterSpacingFactor,
        Position = Position ?? parent.Position,
    };
}

/// <summary>Font family names compared by value, so that <see cref="TextStyle"/> keeps record equality.</summary>
internal sealed class FontFamilies(IList<string> names) : ReadOnlyCollection<string>(names), IEquatable<FontFamilies>
{
    public bool Equals(FontFamilies? other) => other is not null && this.SequenceEqual(other, StringComparer.Ordinal);

    public override bool Equals(object? obj) => Equals(obj as FontFamilies);

    public override int GetHashCode()
    {
        HashCode hash = new();
        foreach (string name in this)
        {
            hash.Add(name, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }
}

/// <summary>Vertical position of a span relative to the baseline.</summary>
internal enum TextPosition
{
    Normal = 0,
    Superscript = 1,
    Subscript = 2,
}
