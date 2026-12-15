using System.Text;
using MoretusPDF.Drawing;
using MoretusPDF.Infrastructure;
using MoretusPDF.Rendering;

namespace MoretusPDF.Elements;

/// <summary>A span style with its fonts resolved. <see cref="NominalSize"/> drives the line metrics.</summary>
internal sealed record ResolvedStyle(FontSet Fonts, float NominalSize, PdfColor Color, float? LineHeightFactor)
{
    /// <summary>Glyph size of superscripts and subscripts, relative to the nominal size.</summary>
    public const float ScriptScale = 0.65f;

    /// <summary>Rise of a superscript baseline, relative to the nominal size.</summary>
    public const float SuperscriptRise = 0.33f;

    /// <summary>Drop of a subscript baseline, relative to the nominal size.</summary>
    public const float SubscriptDrop = 0.14f;

    public PdfColor Background { get; init; }

    public bool Underline { get; init; }

    public bool Strikethrough { get; init; }

    /// <summary>Extra advance after every glyph, as a fraction of the glyph size.</summary>
    public float LetterSpacingFactor { get; init; }

    public TextPosition Position { get; init; }

    /// <summary>Target of a hyperlink span.</summary>
    public string? Url { get; init; }

    /// <summary>Size of the glyphs: smaller for superscripts and subscripts.</summary>
    public float Size => Position == TextPosition.Normal ? NominalSize : NominalSize * ScriptScale;

    /// <summary>Extra advance after every glyph, in points.</summary>
    public float LetterSpacing => LetterSpacingFactor * Size;

    /// <summary>Offset of the glyph baseline from the line baseline (y grows downwards).</summary>
    public float Shift => Position switch
    {
        TextPosition.Superscript => -NominalSize * SuperscriptRise,
        TextPosition.Subscript => NominalSize * SubscriptDrop,
        _ => 0,
    };

    public float Ascent => Primary.Font.Ascender * Scale;

    public float Descent => -Primary.Font.Descender * Scale;

    public float LineHeight => LineHeightFactor is float factor
        ? factor * NominalSize
        : (Primary.Font.Ascender - Primary.Font.Descender + Primary.Font.LineGap) * Scale;

    private ResolvedFont Primary => Fonts.Primary;

    private float Scale => NominalSize / Primary.Font.UnitsPerEm;

    public static ResolvedStyle From(TextStyle style, string? url)
    {
        FontSet fonts = FontManager.Resolve(style.Families, (int)(style.Weight ?? FontWeight.Normal), style.IsItalic ?? false);
        return new ResolvedStyle(fonts, style.Size ?? 12, PdfColor.Parse(style.Color ?? "#000000"), style.LineHeightFactor)
        {
            Background = style.Background is string background ? PdfColor.Parse(background) : default,
            Underline = style.HasUnderline ?? false,
            Strikethrough = style.HasStrikethrough ?? false,
            LetterSpacingFactor = style.LetterSpacingFactor ?? 0,
            Position = style.Position ?? TextPosition.Normal,
            Url = url,
        };
    }

    /// <summary>
    /// Splits <paramref name="text"/> into pieces of the font that renders each character (fallback
    /// chain), kerning consecutive glyphs of the same piece. Widths are final: drawing reuses them.
    /// </summary>
    public List<Piece> Shape(string text)
    {
        List<Piece> pieces = [];
        List<ShapedGlyph> glyphs = [];
        ResolvedFont? current = null;
        foreach (Rune rune in text.EnumerateRunes())
        {
            ResolvedFont font = Fonts.For(rune.Value);
            if (current is { } previous && previous != font)
            {
                pieces.Add(Piece(previous, glyphs));
                glyphs = [];
            }

            current = font;
            ushort id = font.Font.GetGlyph(rune.Value);
            int kern = glyphs.Count > 0 ? font.Font.GetKerning(glyphs[^1].Id, id) : 0;
            glyphs.Add(new ShapedGlyph(id, rune.Value, kern));
        }

        if (current is { } last)
        {
            pieces.Add(Piece(last, glyphs));
        }

        return pieces;
    }

    /// <summary>A piece made of glyphs already shaped; its width includes their kerning and letter spacing.</summary>
    public Piece Piece(ResolvedFont font, IReadOnlyList<ShapedGlyph> glyphs)
    {
        int units = 0;
        foreach (ShapedGlyph glyph in glyphs)
        {
            units += font.Font.GetAdvance(glyph.Id) + glyph.Kern;
        }

        return new Piece(this, font, [.. glyphs], (units * Size / font.Font.UnitsPerEm) + (glyphs.Count * LetterSpacing));
    }
}

/// <summary>Consecutive glyphs of one style and one font, never broken across lines.</summary>
internal sealed record Piece(ResolvedStyle Style, ResolvedFont Font, ShapedGlyph[] Glyphs, float Width);

internal sealed class TextSpan
{
    public string Text { get; set; } = string.Empty;

    /// <summary>Set for page number spans: text computed at render time.</summary>
    public Func<RenderContext, string>? Dynamic { get; set; }

    public TextStyle Style { get; set; } = TextStyle.Default;

    /// <summary>Set for hyperlink spans.</summary>
    public string? Url { get; set; }

    public ResolvedStyle? Resolved { get; set; }
}

/// <summary>
/// A text block of styled spans. A paragraph ends at each line feed. Lines break at spaces, after
/// hyphens, at soft hyphens (U+00AD, shown as a hyphen only where the line breaks) and at zero-width
/// spaces (U+200B); no-break spaces (U+00A0, U+2007, U+202F) never break. The block is split
/// across pages line by line.
/// </summary>
internal sealed class TextElement : Element
{
    private int currentLine;
    private (float Width, int Page, int Total, List<Line> Lines)? cache;

    public List<TextSpan> Spans { get; } = [];

    public TextStyle DefaultStyle { get; set; } = TextStyle.Default;

    /// <summary>0 = left, 0.5 = centre, 1 = right.</summary>
    public float Alignment { get; set; }

    /// <summary>Stretches every line to the full width, except the last line of each paragraph.</summary>
    public bool Justify { get; set; }

    /// <summary>Vertical space between paragraphs, dropped at the top of a page.</summary>
    public float ParagraphSpacing { get; set; }

    /// <summary>Indentation of the first line of each paragraph.</summary>
    public float FirstLineIndentation { get; set; }

    public override void ApplyTextStyle(TextStyle style)
    {
        TextStyle paragraph = DefaultStyle.InheritFrom(style);
        foreach (TextSpan span in Spans)
        {
            span.Resolved = ResolvedStyle.From(span.Style.InheritFrom(paragraph), span.Url);
        }
    }

    public override SpacePlan Measure(RenderContext context, Size available)
    {
        List<Line> lines = Layout(context, available.Width);
        if (lines.Count == 0)
        {
            return SpacePlan.Full(0, 0);
        }

        (int end, float height) = Fit(lines, available.Height);
        if (end == currentLine)
        {
            return SpacePlan.Wrap;
        }

        float width = lines.Skip(currentLine).Take(end - currentLine).Max(l => l.Width);
        return end == lines.Count ? SpacePlan.Full(width, height) : SpacePlan.Partial(width, height);
    }

    public override void Draw(RenderContext context, Size available)
    {
        List<Line> lines = Layout(context, available.Width);
        (int end, _) = Fit(lines, available.Height);
        float y = 0;
        for (int i = currentLine; i < end; i++)
        {
            Line line = lines[i];
            if (i > currentLine)
            {
                y += line.SpacingBefore;
            }

            float x = line.Indent + ((available.Width - line.Width) * Alignment);
            DrawLine(context.Canvas, line, x, y);
            y += line.Height;
        }

        currentLine = end >= lines.Count ? 0 : end;
    }

    /// <summary>Backgrounds first, then glyphs, then underline and strikethrough over them, then link areas.</summary>
    private static void DrawLine(Canvas canvas, Line line, float x, float y)
    {
        foreach (Run run in line.Runs)
        {
            ResolvedStyle style = run.Style;
            canvas.FillRectangle(x + run.X, y + line.Baseline - style.Ascent, run.Width, style.Ascent + style.Descent, style.Background);
        }

        foreach (Run run in line.Runs)
        {
            ResolvedStyle style = run.Style;
            canvas.DrawText(run.Font, style.Size, style.Color, x + run.X, y + line.Baseline + style.Shift, run.Glyphs, style.LetterSpacing);
            float scale = style.Size / run.Font.Font.UnitsPerEm;
            float baseline = y + line.Baseline + style.Shift;
            if (style.Underline)
            {
                canvas.FillRectangle(x + run.X, baseline - (run.Font.Font.UnderlinePosition * scale), run.Width, run.Font.Font.UnderlineThickness * scale, style.Color);
            }

            if (style.Strikethrough)
            {
                canvas.FillRectangle(x + run.X, baseline - (run.Font.Font.StrikeoutPosition * scale), run.Width, run.Font.Font.StrikeoutSize * scale, style.Color);
            }
        }

        // Consecutive runs of one hyperlink become a single link area covering the line height.
        for (int i = 0; i < line.Runs.Count; i++)
        {
            if (line.Runs[i].Style.Url is not string url)
            {
                continue;
            }

            int last = i;
            while (last + 1 < line.Runs.Count && line.Runs[last + 1].Style.Url == url)
            {
                last++;
            }

            float left = line.Runs[i].X;
            canvas.AddLink(x + left, y, line.Runs[last].X + line.Runs[last].Width - left, line.Height, url);
            i = last;
        }
    }

    private (int End, float Height) Fit(List<Line> lines, float available)
    {
        float height = 0;
        int i = currentLine;
        while (i < lines.Count)
        {
            float next = lines[i].Height + (i > currentLine ? lines[i].SpacingBefore : 0);
            if (height + next > available + Epsilon)
            {
                break;
            }

            height += next;
            i++;
        }

        return (i, height);
    }

    private List<Line> Layout(RenderContext context, float width)
    {
        bool dynamic = Spans.Any(s => s.Dynamic is not null);
        int page = dynamic ? context.PageNumber : 0;
        int total = dynamic ? context.TotalPages : 0;
        if (cache is { } hit && Math.Abs(hit.Width - width) < Epsilon && hit.Page == page && hit.Total == total)
        {
            return hit.Lines;
        }

        Tokenizer tokenizer = new();
        foreach (TextSpan span in Spans)
        {
            ResolvedStyle style = span.Resolved ?? throw new InvalidOperationException("Text styles were not resolved before layout.");
            tokenizer.Add(span.Dynamic?.Invoke(context) ?? span.Text, style);
        }

        List<Line> lines = Break(tokenizer.Finish(), width);
        cache = (width, page, total, lines);
        return lines;
    }

    /// <summary>Greedy line breaking over fragments; a fragment wider than a whole line is cut between glyphs.</summary>
    private List<Line> Break(List<Fragment> fragments, float width)
    {
        List<Line> lines = [];
        List<float> through = [];
        bool paragraphStart = true;
        int first = 0;
        while (first < fragments.Count)
        {
            float indent = paragraphStart ? FirstLineIndentation : 0;
            float available = width - indent;
            through.Clear();
            int end = first;
            while (end < fragments.Count)
            {
                Fragment fragment = fragments[end];
                float candidate = end == first ? fragment.Width : through[^1] + fragments[end - 1].GlueWidth + fragment.Width;
                if (end > first && candidate > available + Epsilon)
                {
                    break;
                }

                if (end == first && candidate > available + Epsilon && fragment.Pieces.Sum(p => p.Glyphs.Length) > 1)
                {
                    SplitIntoGlyphs(fragments, end);
                    continue;
                }

                through.Add(candidate);
                end++;
                if (fragment.HardBreak)
                {
                    break;
                }
            }

            // A soft hyphen is drawn where the line breaks: back off to an earlier break when it does not fit.
            while (end - first > 1 && end < fragments.Count && !fragments[end - 1].HardBreak
                && fragments[end - 1].Hyphen is Piece hyphen && through[end - 1 - first] + hyphen.Width > available + Epsilon)
            {
                end--;
            }

            float spacing = paragraphStart && lines.Count > 0 ? ParagraphSpacing : 0;
            lines.Add(BuildLine(fragments, first, end, available, indent, spacing));
            paragraphStart = fragments[end - 1].HardBreak;
            first = end;
        }

        return lines;
    }

    private static void SplitIntoGlyphs(List<Fragment> fragments, int index)
    {
        Fragment whole = fragments[index];
        List<Fragment> parts = [];
        foreach (Piece piece in whole.Pieces)
        {
            foreach (ShapedGlyph glyph in piece.Glyphs)
            {
                // Glyphs cut apart lose their kerning.
                Fragment part = new(piece.Style);
                part.Append(piece.Style.Piece(piece.Font, [glyph with { Kern = 0 }]));
                parts.Add(part);
            }
        }

        Fragment tail = parts[^1];
        tail.Glue.AddRange(whole.Glue);
        tail.GlueWidth = whole.GlueWidth;
        tail.Hyphen = whole.Hyphen;
        tail.HardBreak = whole.HardBreak;
        fragments.RemoveAt(index);
        fragments.InsertRange(index, parts);
    }

    private Line BuildLine(List<Fragment> fragments, int first, int end, float available, float indent, float spacing)
    {
        bool paragraphEnd = end == fragments.Count || fragments[end - 1].HardBreak;
        Piece? hyphen = paragraphEnd ? null : fragments[end - 1].Hyphen;
        float natural = hyphen?.Width ?? 0;
        int gaps = 0;
        for (int j = first; j < end; j++)
        {
            natural += fragments[j].Width;
            if (j < end - 1)
            {
                natural += fragments[j].GlueWidth;
                gaps += fragments[j].GlueWidth > 0 ? 1 : 0;
            }
        }

        float extra = Justify && !paragraphEnd && gaps > 0 ? Math.Max(0, (available - natural) / gaps) : 0;
        List<Run> runs = [];
        float x = 0;
        bool split = false;
        void Add(Piece piece)
        {
            if (!split && runs.Count > 0 && ReferenceEquals(runs[^1].Style, piece.Style) && runs[^1].Font == piece.Font)
            {
                // A piece starts with no kerning, so concatenating keeps the measured width.
                runs[^1].Glyphs.AddRange(piece.Glyphs);
                runs[^1].Width += piece.Width;
            }
            else
            {
                runs.Add(new Run(piece.Style, piece.Font, x) { Width = piece.Width, Glyphs = [.. piece.Glyphs] });
            }

            split = false;
            x += piece.Width;
        }

        for (int j = first; j < end; j++)
        {
            fragments[j].Pieces.ForEach(Add);
            if (j < end - 1)
            {
                fragments[j].Glue.ForEach(Add);
                if (extra > 0 && fragments[j].GlueWidth > 0)
                {
                    // Justification widens the gap without touching glyph advances: the next word starts a new run.
                    x += extra;
                    split = true;
                }
            }
        }

        if (hyphen is not null)
        {
            Add(hyphen);
        }

        IEnumerable<ResolvedStyle> styles = runs.Count > 0 ? runs.Select(r => r.Style) : [fragments[first].Style];
        ResolvedStyle tallest = styles.MaxBy(s => s.LineHeight)!;
        float height = tallest.LineHeight;
        float baseline = ((height - (tallest.Ascent + tallest.Descent)) / 2) + tallest.Ascent;
        return new Line(runs, indent + x, height, baseline, spacing, indent);
    }

    private sealed class Run(ResolvedStyle style, ResolvedFont font, float x)
    {
        public ResolvedStyle Style { get; } = style;

        public ResolvedFont Font { get; } = font;

        public float X { get; } = x;

        public float Width { get; set; }

        public List<ShapedGlyph> Glyphs { get; init; } = [];
    }

    /// <summary>A laid-out line; <see cref="Width"/> includes <see cref="Indent"/>.</summary>
    private sealed record Line(List<Run> Runs, float Width, float Height, float Baseline, float SpacingBefore, float Indent);

    /// <summary>
    /// The smallest unit of line breaking: glyphs that stay together, the spaces that follow them
    /// (dropped at the end of a line, widened by justification), and how the text continues.
    /// </summary>
    private sealed class Fragment(ResolvedStyle style)
    {
        public ResolvedStyle Style { get; private set; } = style;

        public List<Piece> Pieces { get; } = [];

        public float Width { get; private set; }

        public List<Piece> Glue { get; } = [];

        public float GlueWidth { get; set; }

        /// <summary>Drawn only when the line breaks after this fragment (soft hyphen).</summary>
        public Piece? Hyphen { get; set; }

        /// <summary>A line feed follows: the line and the paragraph end here.</summary>
        public bool HardBreak { get; set; }

        public void Append(Piece piece)
        {
            Pieces.Add(piece);
            Width += piece.Width;
            Style = piece.Style;
        }

        public void AppendGlue(IEnumerable<Piece> pieces)
        {
            foreach (Piece piece in pieces)
            {
                Glue.Add(piece);
                GlueWidth += piece.Width;
            }
        }
    }

    /// <summary>Turns spans into fragments. A word may cross spans, so it can mix styles and fonts.</summary>
    private sealed class Tokenizer
    {
        private readonly List<Fragment> fragments = [];
        private readonly StringBuilder pending = new();
        private Fragment? word;
        private ResolvedStyle style = null!;

        /// <summary>True when a fragment was added since the last line feed: leading spaces are dropped.</summary>
        private bool lineOpen;

        public void Add(string text, ResolvedStyle spanStyle)
        {
            style = spanStyle;
            foreach (char c in text)
            {
                switch (c)
                {
                    case '\n':
                        CloseWord(null);
                        if (lineOpen)
                        {
                            fragments[^1].HardBreak = true;
                        }
                        else
                        {
                            fragments.Add(new Fragment(style) { HardBreak = true });
                        }

                        lineOpen = false;
                        break;
                    case '\r':
                        break;
                    case '­':
                        // Invisible and never extracted; a break opportunity that shows a hyphen when taken.
                        CloseWord(style.Shape("-")[0]);
                        break;
                    case '​':
                        CloseWord(null);
                        break;
                    case '-' or '‐':
                        bool inWord = pending.Length > 0 || word is not null;
                        pending.Append(c);
                        if (inWord)
                        {
                            CloseWord(null);
                        }

                        break;
                    case ' ' or ' ' or ' ':
                        pending.Append(c);
                        break;
                    default:
                        if (char.IsWhiteSpace(c))
                        {
                            CloseWord(null);
                            if (lineOpen)
                            {
                                fragments[^1].AppendGlue(style.Shape(" "));
                            }
                        }
                        else
                        {
                            pending.Append(c);
                        }

                        break;
                }
            }

            ShapePending();
        }

        public List<Fragment> Finish()
        {
            CloseWord(null);
            return fragments;
        }

        private void ShapePending()
        {
            if (pending.Length == 0)
            {
                return;
            }

            word ??= new Fragment(style);
            foreach (Piece piece in style.Shape(pending.ToString()))
            {
                word.Append(piece);
            }

            pending.Clear();
        }

        private void CloseWord(Piece? hyphen)
        {
            ShapePending();
            if (word is null)
            {
                return;
            }

            word.Hyphen = hyphen;
            fragments.Add(word);
            word = null;
            lineOpen = true;
        }
    }
}
