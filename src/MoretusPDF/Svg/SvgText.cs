using System.Globalization;
using System.Text;
using MoretusPDF.Drawing;
using MoretusPDF.Elements;
using MoretusPDF.Fonts;
using MoretusPDF.Rendering;

namespace MoretusPDF.Svg;

/// <summary>
/// A piece of text laid out: glyphs of one font, shaped and kerned by MoretusPDF's text engine, with
/// the style of the element holding them and the origin of their baseline in user space.
/// </summary>
internal sealed record SvgPlacedText(Piece Piece, SvgStyle Style, double X, double Y);

/// <summary>Glyphs a drawing shows with one TJ: the index of their font in <see cref="SvgDrawing.Fonts"/>, and the glyphs with their kerning.</summary>
internal sealed record SvgGlyphRun(int Font, ShapedGlyph[] Glyphs);

/// <summary>Glyphs to show: their font, size, letter spacing and baseline origin in user space.</summary>
internal sealed record SvgTextShow(ResolvedFont Font, ShapedGlyph[] Glyphs, double Size, double X, double Y, double LetterSpacing);

/// <summary>The text and tspan elements: whitespace, positioning, text chunks and anchors.</summary>
internal sealed partial class SvgRenderer
{
    /// <summary>Most characters the text elements of one drawing may hold, use expansions included.</summary>
    public const int MaxTextCharacters = 100_000;

    private int textCharacters;

    // Styles resolved to fonts so far, by family list, weight, italic, size and letter spacing.
    private readonly Dictionary<(IReadOnlyList<string>? Families, int Weight, bool Italic, double Size, double Spacing), ResolvedStyle> resolvedStyles = [];

    /// <summary>One addressable character: the style of the element holding it, and its explicit position, if any.</summary>
    private readonly record struct SvgCharacter(Rune Rune, SvgStyle Style, double? X, double? Y, double Dx, double Dy)
    {
        public bool Positioned => X is not null || Y is not null || Dx != 0 || Dy != 0;
    }

    /// <summary>The x, y, dx and dy lists of a text or tspan element, and the index of its first character.</summary>
    private sealed record SvgPositions(int Start, double[]? X, double[]? Y, double[]? Dx, double[]? Dy);

    /// <summary>
    /// Lays out a text element whose own style is <paramref name="style"/>: its characters after
    /// whitespace handling, split into runs of one style, shaped with the registered fonts (fallback
    /// and kerning included), placed one after another from the current text position, and shifted
    /// by the text-anchor of each text chunk (a chunk starts at each absolute x or y).
    /// </summary>
    internal List<SvgPlacedText> Layout(SvgNode text, SvgStyle style)
    {
        List<SvgCharacter> characters = [];
        List<SvgPositions> positions = [];
        bool space = true;
        Collect(text, style, characters, positions, ref space);

        // Collapsed text never ends with a space (a preserved one stays).
        if (characters is [.., { Rune.Value: ' ' } last] && !last.Style.PreserveSpace)
        {
            characters.RemoveAt(characters.Count - 1);
        }

        List<SvgPlacedText> placed = [];
        double x = 0;
        double y = 0;
        int chunk = 0;
        int anchor = characters.Count > 0 ? characters[0].Style.TextAnchor : 0;
        int index = 0;
        Span<char> buffer = stackalloc char[2];
        while (index < characters.Count)
        {
            SvgCharacter first = characters[index];
            int end = index + 1;
            while (end < characters.Count && ReferenceEquals(characters[end].Style, first.Style) && !characters[end].Positioned)
            {
                end++;
            }

            ThrowProblems(first.Style);

            if (first.X is not null || first.Y is not null)
            {
                Anchor(placed, chunk, anchor, x);
                chunk = placed.Count;
                anchor = first.Style.TextAnchor;
            }

            x = (first.X ?? x) + first.Dx;
            y = (first.Y ?? y) + first.Dy;

            if (first.Style.FontSize > 0)
            {
                StringBuilder run = new();
                for (int i = index; i < end; i++)
                {
                    _ = run.Append(buffer[..characters[i].Rune.EncodeToUtf16(buffer)]);
                }

                foreach (Piece piece in Resolve(first.Style).Shape(run.ToString()))
                {
                    placed.Add(new SvgPlacedText(piece, first.Style, x, y));
                    x += piece.Width;
                }
            }

            index = end;
        }

        Anchor(placed, chunk, anchor, x);
        return placed;
    }

    /// <summary>
    /// Draws a text element: each piece is painted like a shape (fill, stroke, opacities, gradients
    /// and patterns), and paint servers in bounding box units fit the box of the whole text element.
    /// </summary>
    private void Text(SvgNode text, SvgStyle style)
    {
        List<SvgPlacedText> placed = Layout(text, style);
        if (placed.Count == 0)
        {
            return;
        }

        double left = double.MaxValue;
        double top = double.MaxValue;
        double right = double.MinValue;
        double bottom = double.MinValue;
        foreach (SvgPlacedText piece in placed)
        {
            OpenTypeFont font = piece.Piece.Font.Font;
            double scale = piece.Style.FontSize / font.UnitsPerEm;
            left = Math.Min(left, piece.X);
            right = Math.Max(right, piece.X + piece.Piece.Width);
            top = Math.Min(top, piece.Y - (font.Ascender * scale));
            bottom = Math.Max(bottom, piece.Y - (font.Descender * scale));
        }

        List<SvgSegment> box =
        [
            SvgSegment.Move(left, top),
            SvgSegment.Line(right, top),
            SvgSegment.Line(right, bottom),
            SvgSegment.Line(left, bottom),
            SvgSegment.Close,
        ];
        foreach (SvgPlacedText piece in placed)
        {
            SvgTextShow show = new(piece.Piece.Font, piece.Piece.Glyphs, piece.Style.FontSize, piece.X, piece.Y, piece.Style.LetterSpacing);
            Shape(box, piece.Style, fillable: true, show);
        }
    }

    /// <summary>Shifts the pieces of a text chunk (from <paramref name="chunk"/> on, ending at <paramref name="end"/>) by its anchor.</summary>
    private static void Anchor(List<SvgPlacedText> placed, int chunk, int anchor, double end)
    {
        if (chunk >= placed.Count)
        {
            return;
        }

        double start = placed[chunk].X;
        double shift = anchor switch
        {
            1 => -(end - start) / 2,
            2 => -(end - start),
            _ => 0,
        };
        if (shift == 0)
        {
            return;
        }

        for (int i = chunk; i < placed.Count; i++)
        {
            placed[i] = placed[i] with { X = placed[i].X + shift };
        }
    }

    /// <summary>
    /// Appends the characters of an element and its tspan and a descendants, in document order.
    /// Line feeds and tabs are spaces; unless xml:space is preserve, a space after a space (or at
    /// the start of the text) is dropped.
    /// </summary>
    private void Collect(SvgNode element, SvgStyle style, List<SvgCharacter> characters, List<SvgPositions> positions, ref bool space)
    {
        SvgPositions? own = element.Name is "text" or "tspan" ? Positions(element, style, characters.Count) : null;
        if (own is not null)
        {
            positions.Add(own);
        }

        foreach (SvgNode child in element.Children)
        {
            if (child.Text is string content)
            {
                foreach (Rune character in content.EnumerateRunes())
                {
                    Rune rune = character.Value is '\n' or '\r' or '\t' ? new Rune(' ') : character;
                    if (!style.PreserveSpace && rune.Value == ' ' && space)
                    {
                        continue;
                    }

                    space = rune.Value == ' ';
                    if (++textCharacters > MaxTextCharacters)
                    {
                        throw new InvalidDataException($"SVG text has more than {MaxTextCharacters} characters.");
                    }

                    characters.Add(Character(rune, style, positions, characters.Count));
                }
            }
            else if (child.IsSvg)
            {
                switch (child.Name)
                {
                    case "tspan" or "a":
                        try
                        {
                            SvgStyle inner = Compute(child, style, out bool displayed, out string? clipPath);
                            ThrowProblems(inner);
                            if (clipPath is not null)
                            {
                                throw new NotSupportedException($"SVG clip-path on <{child.Name}> inside <text> is not supported.");
                            }

                            if (displayed)
                            {
                                Collect(child, inner, characters, positions, ref space);
                            }
                        }
                        catch (InvalidDataException error) when (!SvgNode.Blames(error))
                        {
                            throw child.Blame(error);
                        }

                        break;
                    case "title" or "desc" or "metadata":
                        break;
                    default:
                        throw new NotSupportedException($"SVG <{child.Name}> inside <text> is not supported.");
                }
            }
        }

        if (own is not null)
        {
            positions.RemoveAt(positions.Count - 1);
        }
    }

    /// <summary>A character, with the x, y, dx and dy of the innermost element that gives one for its index.</summary>
    private static SvgCharacter Character(Rune rune, SvgStyle style, List<SvgPositions> positions, int index)
    {
        double? x = null;
        double? y = null;
        double? dx = null;
        double? dy = null;
        for (int i = positions.Count - 1; i >= 0; i--)
        {
            SvgPositions list = positions[i];
            int at = index - list.Start;
            x ??= At(list.X, at);
            y ??= At(list.Y, at);
            dx ??= At(list.Dx, at);
            dy ??= At(list.Dy, at);
        }

        return new SvgCharacter(rune, style, x, y, dx ?? 0, dy ?? 0);
    }

    private static double? At(double[]? list, int index) => list is not null && index < list.Length ? list[index] : null;

    /// <summary>The position lists of a text or tspan element; null when it has none.</summary>
    private SvgPositions? Positions(SvgNode node, SvgStyle style, int start)
    {
        foreach (string name in (string[])["rotate", "textLength", "lengthAdjust"])
        {
            if (node.Attribute(name) is string value)
            {
                throw new NotSupportedException($"SVG {name} on <{node.Name}> is not supported ({name}=\"{value}\").");
            }
        }

        double[]? x = Lengths(node, "x", style.FontSize, viewportWidth);
        double[]? y = Lengths(node, "y", style.FontSize, viewportHeight);
        double[]? dx = Lengths(node, "dx", style.FontSize, viewportWidth);
        double[]? dy = Lengths(node, "dy", style.FontSize, viewportHeight);
        return x is null && y is null && dx is null && dy is null ? null : new SvgPositions(start, x, y, dx, dy);
    }

    private static double[]? Lengths(SvgNode node, string name, double fontSize, double percentBase)
    {
        if (node.Attribute(name) is not string value)
        {
            return null;
        }

        string[] items = value.Split([' ', ',', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        return items.Length == 0 ? null : [.. items.Select(item => FontRelative(item, fontSize, percentBase))];
    }

    /// <summary>The fonts of a style: MoretusPDF's registered families only, with their fallback chain.</summary>
    private ResolvedStyle Resolve(SvgStyle style)
    {
        (IReadOnlyList<string>?, int, bool, double, double) key = (style.FontFamilies, style.FontWeight, style.FontItalic, style.FontSize, style.LetterSpacing);
        if (!resolvedStyles.TryGetValue(key, out ResolvedStyle? resolved))
        {
            float size = (float)SvgNumbers.Check(style.FontSize, "font-size");
            resolved = new ResolvedStyle(FontManager.Resolve(style.FontFamilies, style.FontWeight, style.FontItalic), size, PdfColor.Black, null)
            {
                LetterSpacingFactor = (float)(SvgNumbers.Check(style.LetterSpacing, "letter-spacing") / size),
            };
            resolvedStyles.Add(key, resolved);
        }

        return resolved;
    }

    /// <summary>
    /// Applies one text property (font, anchor, spacing, xml:space); other names leave the style as
    /// it is. A value that is invalid, or that text cannot be drawn with, is recorded rather than
    /// thrown (<see cref="SvgStyle.TextProblems"/>): it fails only where text is drawn.
    /// </summary>
    private SvgStyle ComputeText(SvgStyle style, string name, string value)
    {
        try
        {
            switch (name)
            {
                case "font-family":
                    string[] families = [.. value.Split(',').Select(family => family.Trim().Trim('"', '\'').Trim()).Where(family => family.Length > 0)];
                    return style with { FontFamilies = families.Length == 0 ? null : families };
                case "font-size":
                    double size = FontSize(value, style.FontSize);
                    return Problem(size >= 0 ? style with { FontSize = size } : style, name, null);
                case "font-weight":
                    return Problem(style with { FontWeight = Weight(value, style.FontWeight) }, name, null);
                case "font-style":
                    return style with { FontItalic = value != "normal" };
                case "text-anchor":
                    return style with { TextAnchor = value switch { "middle" => 1, "end" => 2, _ => 0 } };
                case "letter-spacing":
                    return Problem(style with { LetterSpacing = value == "normal" ? 0 : FontRelative(value, style.FontSize, diagonal) }, name, null);
                case "xml:space":
                    return style with { PreserveSpace = value == "preserve" };
                case "font" or "font-variant" or "text-decoration" or "dominant-baseline" or "alignment-baseline" or "baseline-shift"
                    or "writing-mode" or "word-spacing" or "direction" or "unicode-bidi" or "text-transform"
                    or "white-space" or "inline-size" or "shape-inside" or "shape-subtract" or "shape-padding" or "shape-margin":
                    bool drawn = (name, value) switch
                    {
                        ("font-variant" or "unicode-bidi" or "word-spacing" or "white-space", "normal") => true,
                        ("text-decoration" or "text-transform" or "shape-inside" or "shape-subtract", "none") => true,
                        ("dominant-baseline" or "alignment-baseline", "auto" or "alphabetic" or "baseline") => true,
                        ("baseline-shift", "baseline" or "0") => true,
                        ("writing-mode", "horizontal-tb" or "lr" or "lr-tb") => true,
                        ("word-spacing" or "inline-size" or "shape-padding" or "shape-margin", "0") => true,
                        ("direction", "ltr") => true,
                        _ => false,
                    };
                    return Problem(style, name, drawn ? null : ($"SVG text with {name}=\"{value}\" is not supported.", false));
                default:
                    return style;
            }
        }
        catch (InvalidDataException error)
        {
            return Problem(style, name, (error.Message, true));
        }
    }

    /// <summary>The style with the problem of one text property recorded, or cleared when null.</summary>
    private static SvgStyle Problem(SvgStyle style, string name, (string Message, bool Invalid)? problem) => problem is (string, bool) recorded
        ? style with { TextProblems = (style.TextProblems ?? System.Collections.Immutable.ImmutableSortedDictionary.Create<string, (string, bool)>(StringComparer.Ordinal)).SetItem(name, recorded) }
        : style.TextProblems?.ContainsKey(name) == true ? style with { TextProblems = style.TextProblems.Remove(name) } : style;

    /// <summary>Throws the first text problem of a style that draws text: InvalidDataException for an invalid value, else NotSupportedException.</summary>
    private static void ThrowProblems(SvgStyle style)
    {
        if (style.TextProblems is { Count: > 0 } problems)
        {
            (string message, bool invalid) = problems.First().Value;
            throw invalid ? new InvalidDataException(message) : new NotSupportedException(message);
        }
    }

    /// <summary>A font-size: a keyword, larger or smaller, or a length where em, ex and % are relative to the parent's size.</summary>
    private static double FontSize(string value, double parent) => value switch
    {
        "xx-small" => 9,
        "x-small" => 10,
        "small" => 13,
        "medium" => 16,
        "large" => 18,
        "x-large" => 24,
        "xx-large" => 32,
        "xxx-large" => 48,
        "larger" => parent * 1.2,
        "smaller" => parent / 1.2,
        _ => FontRelative(value, parent, parent),
    };

    /// <summary>A length where em and ex are relative to <paramref name="fontSize"/>, and % to <paramref name="percentBase"/>.</summary>
    private static double FontRelative(string value, double fontSize, double percentBase)
    {
        string text = value.Trim();
        if (text.EndsWith("rem", StringComparison.OrdinalIgnoreCase))
        {
            // The root font size: SVG drawn alone has the CSS initial size, 16 px.
            return SvgNumbers.Check(SvgPaint.ParseLength(text[..^3], 0) * 16, value);
        }

        return text.EndsWith("em", StringComparison.OrdinalIgnoreCase)
            ? SvgNumbers.Check(SvgPaint.ParseLength(text[..^2], 0) * fontSize, value)
            : text.EndsWith("ex", StringComparison.OrdinalIgnoreCase)
                ? SvgNumbers.Check(SvgPaint.ParseLength(text[..^2], 0) * fontSize / 2, value)
                : SvgPaint.ParseLength(text, percentBase);
    }

    /// <summary>A font-weight: normal, bold, bolder, lighter (relative to the parent's) or a number from 1 to 1000.</summary>
    private static int Weight(string value, int parent) => value switch
    {
        "normal" => 400,
        "bold" => 700,
        "bolder" => parent < 350 ? 400 : parent < 550 ? 700 : 900,
        "lighter" => parent < 550 ? 100 : parent < 750 ? 400 : 700,
        _ => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int weight) && weight is >= 1 and <= 1000
            ? weight
            : throw new InvalidDataException($"SVG font-weight '{value}' is not a weight."),
    };
}
