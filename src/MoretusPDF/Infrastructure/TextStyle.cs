namespace MoretusPDF.Infrastructure;

/// <summary>Immutable text style. Unset values are inherited from the enclosing default text style.</summary>
public sealed record TextStyle
{
    /// <summary>The empty style: everything inherited.</summary>
    public static TextStyle Default { get; } = new();

    internal float? Size { get; init; }

    internal string? Family { get; init; }

    internal string? Color { get; init; }

    internal bool? IsBold { get; init; }

    internal bool? IsItalic { get; init; }

    internal float? LineHeightFactor { get; init; }

    /// <summary>Values set here win; unset values come from <paramref name="parent"/>.</summary>
    internal TextStyle InheritFrom(TextStyle parent) => new()
    {
        Size = Size ?? parent.Size,
        Family = Family ?? parent.Family,
        Color = Color ?? parent.Color,
        IsBold = IsBold ?? parent.IsBold,
        IsItalic = IsItalic ?? parent.IsItalic,
        LineHeightFactor = LineHeightFactor ?? parent.LineHeightFactor,
    };
}
