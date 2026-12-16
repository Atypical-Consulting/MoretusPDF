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

/// <summary>A page number span (<see cref="TextDescriptor.CurrentPageNumber"/>, <see cref="TextDescriptor.TotalPages"/>).</summary>
public sealed class TextPageNumberDescriptor : TextSpanDescriptor
{
    private readonly Func<RenderContext, int?> source;

    internal TextPageNumberDescriptor(TextSpan span, Func<RenderContext, int?> source)
        : base(span)
    {
        this.source = source;
        Format(number => number?.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Formats the number, for example <c>.Format(n => $"{n:00}")</c>. A null result prints nothing.
    /// </summary>
    public TextPageNumberDescriptor Format(Func<int?, string?> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        Span.Dynamic = context => formatter(source(context)) ?? string.Empty;
        return this;
    }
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

    /// <summary>Lines fill the whole width; the last line of each paragraph stays left-aligned.</summary>
    public TextBlockDescriptor Justify()
    {
        Align(0);
        paragraph.Justify = true;
        return this;
    }

    /// <summary>Vertical space between paragraphs (a paragraph ends at each line feed).</summary>
    public TextBlockDescriptor ParagraphSpacing(float value, Unit unit = Unit.Point)
    {
        paragraph.ParagraphSpacing = TextDescriptor.Distance(value, unit);
        return this;
    }

    /// <summary>Indentation of the first line of each paragraph.</summary>
    public TextBlockDescriptor ParagraphFirstLineIndentation(float value, Unit unit = Unit.Point)
    {
        paragraph.FirstLineIndentation = TextDescriptor.Distance(value, unit);
        return this;
    }

    private TextBlockDescriptor Align(float value)
    {
        paragraph.Alignment = value;
        paragraph.Justify = false;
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
    public void AlignLeft() => Align(0);

    /// <summary>Centred lines.</summary>
    public void AlignCenter() => Align(0.5f);

    /// <summary>Right-aligned lines.</summary>
    public void AlignRight() => Align(1);

    /// <summary>Lines fill the whole width; the last line of each paragraph stays left-aligned.</summary>
    public void Justify()
    {
        Align(0);
        paragraph.Justify = true;
    }

    /// <summary>Vertical space between paragraphs (a paragraph ends at each line feed); none at the top of a page.</summary>
    public void ParagraphSpacing(float value, Unit unit = Unit.Point) => paragraph.ParagraphSpacing = Distance(value, unit);

    /// <summary>Indentation of the first line of each paragraph.</summary>
    public void ParagraphFirstLineIndentation(float value, Unit unit = Unit.Point) => paragraph.FirstLineIndentation = Distance(value, unit);

    /// <summary>Adds a span.</summary>
    public TextSpanDescriptor Span(string? text) => Add(new TextSpan { Text = text ?? string.Empty });

    /// <summary>
    /// Adds a span that is a clickable link to an external <paramref name="url"/>. It has no style of
    /// its own: add <c>.Underline().FontColor(...)</c> to make it look like a link.
    /// </summary>
#pragma warning disable CA1054 // QuestPDF API parity: the URL is a string.
    public TextSpanDescriptor Hyperlink(string? text, string url)
#pragma warning restore CA1054
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        return Add(new TextSpan { Text = text ?? string.Empty, Url = url });
    }

    /// <summary>
    /// Adds a span that is a clickable link to the section <paramref name="sectionName"/>. It has no style of
    /// its own, like <see cref="Hyperlink"/>.
    /// </summary>
    public TextSpanDescriptor SectionLink(string? text, string sectionName)
    {
        ArgumentException.ThrowIfNullOrEmpty(sectionName);
        return Add(new TextSpan { Text = text ?? string.Empty, Section = sectionName });
    }

    /// <summary>Adds a span followed by a line break.</summary>
    public TextSpanDescriptor Line(string? text) => Span((text ?? string.Empty) + "\n");

    /// <summary>Adds an empty line.</summary>
    public TextSpanDescriptor EmptyLine() => Span("\n");

    /// <summary>The number of the page being drawn.</summary>
    public TextPageNumberDescriptor CurrentPageNumber() => PageNumber(context => context.PageNumber);

    /// <summary>The total number of pages (computed by a first layout pass).</summary>
    public TextPageNumberDescriptor TotalPages() => PageNumber(context => context.ReadTotalPages());

    /// <summary>The page a section starts on (null while unknown, in the first layout pass).</summary>
    public TextPageNumberDescriptor BeginPageNumberOfSection(string sectionName) => SectionNumber(sectionName, (_, range) => range.First);

    /// <summary>The page a section ends on.</summary>
    public TextPageNumberDescriptor EndPageNumberOfSection(string sectionName) => SectionNumber(sectionName, (_, range) => range.Last);

    /// <summary>The page number inside the section (1 on its first page); null on a page outside it.</summary>
    public TextPageNumberDescriptor PageNumberWithinSection(string sectionName) => SectionNumber(sectionName, (context, range) => context.PageNumber >= range.First && context.PageNumber <= range.Last ? context.PageNumber - range.First + 1 : null);

    /// <summary>The number of pages of the section.</summary>
    public TextPageNumberDescriptor TotalPagesWithinSection(string sectionName) => SectionNumber(sectionName, (_, range) => range.Last - range.First + 1);

    internal static float Distance(float value, Unit unit)
    {
        float points = value.ToPoints(unit);
        return float.IsFinite(points) && points >= 0
            ? points
            : throw new ArgumentOutOfRangeException(nameof(value), value, "Expected a finite, non-negative distance.");
    }

    private TextPageNumberDescriptor PageNumber(Func<RenderContext, int?> source)
    {
        TextSpan span = new();
        paragraph.Spans.Add(span);
        return new TextPageNumberDescriptor(span, source);
    }

    private TextPageNumberDescriptor SectionNumber(string sectionName, Func<RenderContext, (int First, int Last), int?> number)
    {
        ArgumentException.ThrowIfNullOrEmpty(sectionName);
        return PageNumber(context => context.ReadSection(sectionName) is { } range ? number(context, range) : null);
    }

    private void Align(float value)
    {
        paragraph.Alignment = value;
        paragraph.Justify = false;
    }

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
    public static T FontColor<T>(this T descriptor, string color)
        where T : TextSpanDescriptor => descriptor.Change(s => s.FontColor(color));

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
    public static T LineHeight<T>(this T descriptor, float? factor)
        where T : TextSpanDescriptor => descriptor.Change(s => s.LineHeight(factor));

    /// <summary>Underlines the span, with the thickness and position of the font, in the text colour.</summary>
    public static T Underline<T>(this T descriptor, bool value = true)
        where T : TextSpanDescriptor => descriptor.Change(s => s.Underline(value));

    /// <summary>Strikes the span through, with the thickness and position of the font, in the text colour.</summary>
    public static T Strikethrough<T>(this T descriptor, bool value = true)
        where T : TextSpanDescriptor => descriptor.Change(s => s.Strikethrough(value));

    /// <summary>Fills the area behind the span (from the font ascent to its descent).</summary>
    public static T BackgroundColor<T>(this T descriptor, string color)
        where T : TextSpanDescriptor => descriptor.Change(s => s.BackgroundColor(color));

    /// <summary>Extra space after every character, as a fraction of the font size (negative tightens).</summary>
    public static T LetterSpacing<T>(this T descriptor, float factor = 0)
        where T : TextSpanDescriptor => descriptor.Change(s => s.LetterSpacing(factor));

    /// <summary>Smaller glyphs raised above the baseline; the line height is unchanged.</summary>
    public static T Superscript<T>(this T descriptor)
        where T : TextSpanDescriptor => descriptor.Change(s => s.Superscript());

    /// <summary>Smaller glyphs lowered below the baseline; the line height is unchanged.</summary>
    public static T Subscript<T>(this T descriptor)
        where T : TextSpanDescriptor => descriptor.Change(s => s.Subscript());

    /// <summary>Cancels <see cref="Superscript{T}"/> or <see cref="Subscript{T}"/>.</summary>
    public static T NormalPosition<T>(this T descriptor)
        where T : TextSpanDescriptor => descriptor.Change(s => s.NormalPosition());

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

        return Checked(style) with { Families = new([.. values]) };
    }

    /// <summary>Text colour.</summary>
    public static TextStyle FontColor(this TextStyle style, string color)
    {
        _ = Rendering.PdfColor.Parse(color);
        return Checked(style) with { Color = color };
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
    public static TextStyle LineHeight(this TextStyle style, float? factor) => Checked(style) with { LineHeightFactor = factor };

    /// <summary>Underlines the text, with the thickness and position of the font, in the text colour.</summary>
    public static TextStyle Underline(this TextStyle style, bool value = true) => Checked(style) with { HasUnderline = value };

    /// <summary>Strikes the text through, with the thickness and position of the font, in the text colour.</summary>
    public static TextStyle Strikethrough(this TextStyle style, bool value = true) => Checked(style) with { HasStrikethrough = value };

    /// <summary>Fills the area behind the text (from the font ascent to its descent).</summary>
    public static TextStyle BackgroundColor(this TextStyle style, string color)
    {
        _ = Rendering.PdfColor.Parse(color);
        return Checked(style) with { Background = color };
    }

    /// <summary>Extra space after every character, as a fraction of the font size (negative tightens).</summary>
    public static TextStyle LetterSpacing(this TextStyle style, float factor = 0) =>
        float.IsFinite(factor)
            ? Checked(style) with { LetterSpacingFactor = factor }
            : throw new ArgumentOutOfRangeException(nameof(factor), factor, "Letter spacing must be finite.");

    /// <summary>Smaller glyphs raised above the baseline; the line height is unchanged.</summary>
    public static TextStyle Superscript(this TextStyle style) => Checked(style) with { Position = TextPosition.Superscript };

    /// <summary>Smaller glyphs lowered below the baseline; the line height is unchanged.</summary>
    public static TextStyle Subscript(this TextStyle style) => Checked(style) with { Position = TextPosition.Subscript };

    /// <summary>Cancels <see cref="Superscript"/> or <see cref="Subscript"/>.</summary>
    public static TextStyle NormalPosition(this TextStyle style) => Checked(style) with { Position = TextPosition.Normal };

    private static TextStyle Checked(TextStyle style) => style ?? throw new ArgumentNullException(nameof(style));
}
