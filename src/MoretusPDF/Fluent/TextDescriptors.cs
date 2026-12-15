using System.Globalization;
using MoretusPDF.Elements;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Fluent;

/// <summary>Styles one span of text.</summary>
public class TextSpanDescriptor
{
    internal TextSpanDescriptor(TextSpan span) => Span = span;

    internal TextSpan Span { get; }
}

/// <summary>A single-span text block: span style plus paragraph alignment.</summary>
public sealed class TextBlockDescriptor : TextSpanDescriptor
{
    private readonly TextElement paragraph;

    internal TextBlockDescriptor(TextSpan span, TextElement paragraph)
        : base(span) => this.paragraph = paragraph;

    /// <summary>Left-aligned lines (default).</summary>
    public TextBlockDescriptor AlignLeft() => Align(0);

    /// <summary>Centred lines.</summary>
    public TextBlockDescriptor AlignCenter() => Align(0.5f);

    /// <summary>Right-aligned lines.</summary>
    public TextBlockDescriptor AlignRight() => Align(1);

    private TextBlockDescriptor Align(float value)
    {
        paragraph.Alignment = value;
        return this;
    }
}

/// <summary>Builds a paragraph from several spans.</summary>
public sealed class TextDescriptor
{
    private readonly TextElement paragraph;

    internal TextDescriptor(TextElement paragraph) => this.paragraph = paragraph;

    /// <summary>Default style of the spans of this paragraph.</summary>
    public void DefaultTextStyle(TextStyle style) => paragraph.DefaultStyle = style ?? throw new ArgumentNullException(nameof(style));

    /// <summary>Default style of the spans of this paragraph.</summary>
    public void DefaultTextStyle(Func<TextStyle, TextStyle> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        paragraph.DefaultStyle = handler(TextStyle.Default);
    }

    /// <summary>Left-aligned lines (default).</summary>
    public void AlignLeft() => paragraph.Alignment = 0;

    /// <summary>Centred lines.</summary>
    public void AlignCenter() => paragraph.Alignment = 0.5f;

    /// <summary>Right-aligned lines.</summary>
    public void AlignRight() => paragraph.Alignment = 1;

    /// <summary>Adds a span.</summary>
    public TextSpanDescriptor Span(string? text) => Add(new TextSpan { Text = text ?? string.Empty });

    /// <summary>Adds a span followed by a line break.</summary>
    public TextSpanDescriptor Line(string? text) => Span((text ?? string.Empty) + "\n");

    /// <summary>Adds an empty line.</summary>
    public TextSpanDescriptor EmptyLine() => Span("\n");

    /// <summary>The number of the page being drawn.</summary>
    public TextSpanDescriptor CurrentPageNumber() =>
        Add(new TextSpan { Dynamic = context => context.PageNumber.ToString(CultureInfo.InvariantCulture) });

    /// <summary>The total number of pages (computed by a first layout pass).</summary>
    public TextSpanDescriptor TotalPages() =>
        Add(new TextSpan { Dynamic = context => context.TotalPages.ToString(CultureInfo.InvariantCulture) });

    private TextSpanDescriptor Add(TextSpan span)
    {
        paragraph.Spans.Add(span);
        return new TextSpanDescriptor(span);
    }
}

/// <summary>Style methods for text spans.</summary>
public static class TextSpanDescriptorExtensions
{
    /// <summary>Replaces the span style values that <paramref name="style"/> sets.</summary>
    public static T Style<T>(this T descriptor, TextStyle style)
        where T : TextSpanDescriptor
    {
        ArgumentNullException.ThrowIfNull(style);
        return descriptor.Change(s => style.InheritFrom(s));
    }

    /// <summary>Font size in points.</summary>
    public static T FontSize<T>(this T descriptor, float value)
        where T : TextSpanDescriptor => descriptor.Change(s => s.FontSize(value));

    /// <summary>
    /// Font families, as registered in <see cref="Drawing.FontManager"/>, in fallback order: each
    /// character uses the first family that has its glyph, then any registered font that has it.
    /// </summary>
    public static T FontFamily<T>(this T descriptor, params string[] values)
        where T : TextSpanDescriptor => descriptor.Change(s => s.FontFamily(values));

    /// <summary>Text colour.</summary>
    public static T FontColor<T>(this T descriptor, string value)
        where T : TextSpanDescriptor => descriptor.Change(s => s.FontColor(value));

    /// <summary>Font weight; the closest registered face is chosen with the CSS font matching rules.</summary>
    public static T Weight<T>(this T descriptor, FontWeight weight)
        where T : TextSpanDescriptor => descriptor.Change(s => s.Weight(weight));

    /// <summary>Weight 100.</summary>
    public static T Thin<T>(this T descriptor)
        where T : TextSpanDescriptor => descriptor.Weight(FontWeight.Thin);

    /// <summary>Weight 200.</summary>
    public static T ExtraLight<T>(this T descriptor)
        where T : TextSpanDescriptor => descriptor.Weight(FontWeight.ExtraLight);

    /// <summary>Weight 300.</summary>
    public static T Light<T>(this T descriptor)
        where T : TextSpanDescriptor => descriptor.Weight(FontWeight.Light);

    /// <summary>Weight 400.</summary>
    public static T NormalWeight<T>(this T descriptor)
        where T : TextSpanDescriptor => descriptor.Weight(FontWeight.Normal);

    /// <summary>Weight 500.</summary>
    public static T Medium<T>(this T descriptor)
        where T : TextSpanDescriptor => descriptor.Weight(FontWeight.Medium);

    /// <summary>Weight 600.</summary>
    public static T SemiBold<T>(this T descriptor)
        where T : TextSpanDescriptor => descriptor.Weight(FontWeight.SemiBold);

    /// <summary>Weight 700 (synthesized when the family has no face of 600 or more); false restores 400.</summary>
    public static T Bold<T>(this T descriptor, bool value = true)
        where T : TextSpanDescriptor => descriptor.Change(s => s.Bold(value));

    /// <summary>Weight 800.</summary>
    public static T ExtraBold<T>(this T descriptor)
        where T : TextSpanDescriptor => descriptor.Weight(FontWeight.ExtraBold);

    /// <summary>Weight 900.</summary>
    public static T Black<T>(this T descriptor)
        where T : TextSpanDescriptor => descriptor.Weight(FontWeight.Black);

    /// <summary>Weight 1000.</summary>
    public static T ExtraBlack<T>(this T descriptor)
        where T : TextSpanDescriptor => descriptor.Weight(FontWeight.ExtraBlack);

    /// <summary>Italic style (synthesized when no italic face of the family is registered).</summary>
    public static T Italic<T>(this T descriptor, bool value = true)
        where T : TextSpanDescriptor => descriptor.Change(s => s.Italic(value));

    /// <summary>Line height as a multiple of the font size.</summary>
    public static T LineHeight<T>(this T descriptor, float? value)
        where T : TextSpanDescriptor => descriptor.Change(s => s.LineHeight(value));

    private static T Change<T>(this T descriptor, Func<TextStyle, TextStyle> change)
        where T : TextSpanDescriptor
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        descriptor.Span.Style = change(descriptor.Span.Style);
        return descriptor;
    }
}

/// <summary>Fluent construction of <see cref="TextStyle"/>.</summary>
public static class TextStyleExtensions
{
    /// <summary>Font size in points.</summary>
    public static TextStyle FontSize(this TextStyle style, float value) => Checked(style) with { Size = value };

    /// <summary>
    /// Font families, as registered in <see cref="Drawing.FontManager"/>, in fallback order: each
    /// character uses the first family that has its glyph, then any registered font that has it,
    /// else the .notdef glyph of the first family.
    /// </summary>
    public static TextStyle FontFamily(this TextStyle style, params string[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length == 0)
        {
            throw new ArgumentException("At least one font family is required.", nameof(values));
        }

        foreach (string value in values)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value, nameof(values));
        }

        return Checked(style) with { Families = [.. values] };
    }

    /// <summary>Text colour.</summary>
    public static TextStyle FontColor(this TextStyle style, string value)
    {
        _ = Rendering.PdfColor.Parse(value);
        return Checked(style) with { Color = value };
    }

    /// <summary>Font weight; the closest registered face is chosen with the CSS font matching rules.</summary>
    public static TextStyle Weight(this TextStyle style, FontWeight weight)
    {
        if (!Enum.IsDefined(weight))
        {
            throw new ArgumentOutOfRangeException(nameof(weight), weight, "Unknown font weight.");
        }

        return Checked(style) with { Weight = weight };
    }

    /// <summary>Weight 100.</summary>
    public static TextStyle Thin(this TextStyle style) => style.Weight(FontWeight.Thin);

    /// <summary>Weight 200.</summary>
    public static TextStyle ExtraLight(this TextStyle style) => style.Weight(FontWeight.ExtraLight);

    /// <summary>Weight 300.</summary>
    public static TextStyle Light(this TextStyle style) => style.Weight(FontWeight.Light);

    /// <summary>Weight 400.</summary>
    public static TextStyle NormalWeight(this TextStyle style) => style.Weight(FontWeight.Normal);

    /// <summary>Weight 500.</summary>
    public static TextStyle Medium(this TextStyle style) => style.Weight(FontWeight.Medium);

    /// <summary>Weight 600.</summary>
    public static TextStyle SemiBold(this TextStyle style) => style.Weight(FontWeight.SemiBold);

    /// <summary>Weight 700 (synthesized when the family has no face of 600 or more); false restores 400.</summary>
    public static TextStyle Bold(this TextStyle style, bool value = true) => style.Weight(value ? FontWeight.Bold : FontWeight.Normal);

    /// <summary>Weight 800.</summary>
    public static TextStyle ExtraBold(this TextStyle style) => style.Weight(FontWeight.ExtraBold);

    /// <summary>Weight 900.</summary>
    public static TextStyle Black(this TextStyle style) => style.Weight(FontWeight.Black);

    /// <summary>Weight 1000.</summary>
    public static TextStyle ExtraBlack(this TextStyle style) => style.Weight(FontWeight.ExtraBlack);

    /// <summary>Italic style.</summary>
    public static TextStyle Italic(this TextStyle style, bool value = true) => Checked(style) with { IsItalic = value };

    /// <summary>Line height as a multiple of the font size; null restores the font's natural line height.</summary>
    public static TextStyle LineHeight(this TextStyle style, float? value) => Checked(style) with { LineHeightFactor = value };

    private static TextStyle Checked(TextStyle style) => style ?? throw new ArgumentNullException(nameof(style));
}
