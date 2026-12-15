using System.Text;
using MoretusPDF.Drawing;
using MoretusPDF.Infrastructure;
using MoretusPDF.Rendering;

namespace MoretusPDF.Elements;

internal sealed record ResolvedStyle(FontSet Fonts, float Size, PdfColor Color, float? LineHeightFactor)
{
    private ResolvedFont Primary => Fonts.Primary;

    private float Scale => Size / Primary.Font.UnitsPerEm;

    public float Ascent => Primary.Font.Ascender * Scale;

    public float Descent => -Primary.Font.Descender * Scale;

    public float LineHeight => LineHeightFactor is float factor
        ? factor * Size
        : (Primary.Font.Ascender - Primary.Font.Descender + Primary.Font.LineGap) * Scale;

    public static ResolvedStyle From(TextStyle style)
    {
        FontSet fonts = FontManager.Resolve(style.Families, (int)(style.Weight ?? FontWeight.Normal), style.IsItalic ?? false);
        return new ResolvedStyle(fonts, style.Size ?? 12, PdfColor.Parse(style.Color ?? "#000000"), style.LineHeightFactor);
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

    /// <summary>A piece made of glyphs already shaped; its width includes their kerning.</summary>
    public Piece Piece(ResolvedFont font, IReadOnlyList<ShapedGlyph> glyphs)
    {
        int units = 0;
        foreach (ShapedGlyph glyph in glyphs)
        {
            units += font.Font.GetAdvance(glyph.Id) + glyph.Kern;
        }

        return new Piece(this, font, [.. glyphs], units * Size / font.Font.UnitsPerEm);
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

    public ResolvedStyle? Resolved { get; set; }
}

/// <summary>A paragraph of styled spans, wrapped on spaces, split across pages line by line.</summary>
internal sealed class TextElement : Element
{
    private int currentLine;
    private (float Width, int Page, int Total, List<Line> Lines)? cache;

    public List<TextSpan> Spans { get; } = [];

    public TextStyle DefaultStyle { get; set; } = TextStyle.Default;

    public float Alignment { get; set; }

    public override void ApplyTextStyle(TextStyle style)
    {
        TextStyle paragraph = DefaultStyle.InheritFrom(style);
        foreach (TextSpan span in Spans)
        {
            span.Resolved = ResolvedStyle.From(span.Style.InheritFrom(paragraph));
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
            float x = (available.Width - line.Width) * Alignment;
            foreach (Run run in line.Runs)
            {
                context.Canvas.DrawText(run.Font, run.Style.Size, run.Style.Color, x + run.X, y + line.Baseline, run.Glyphs);
            }

            y += line.Height;
        }

        currentLine = end >= lines.Count ? 0 : end;
    }

    private (int End, float Height) Fit(List<Line> lines, float available)
    {
        float height = 0;
        int i = currentLine;
        while (i < lines.Count && height + lines[i].Height <= available + Epsilon)
        {
            height += lines[i].Height;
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

        LineBuilder builder = new(width);
        foreach (TextSpan span in Spans)
        {
            ResolvedStyle style = span.Resolved ?? throw new InvalidOperationException("Text styles were not resolved before layout.");
            string text = span.Dynamic?.Invoke(context) ?? span.Text;
            StringBuilder word = new();
            foreach (char c in text)
            {
                if (c == '\n' || (char.IsWhiteSpace(c) && c is not '\u00A0' and not '\u202F'))
                {
                    builder.AddWord(word.ToString(), style);
                    word.Clear();
                    if (c == '\n')
                    {
                        builder.Break(style);
                    }
                    else if (c != '\r')
                    {
                        builder.Space(style);
                    }
                }
                else
                {
                    word.Append(c);
                }
            }

            builder.AddWord(word.ToString(), style);
        }

        List<Line> lines = builder.Finish();
        cache = (width, page, total, lines);
        return lines;
    }

    private sealed record Run(ResolvedStyle Style, ResolvedFont Font, List<ShapedGlyph> Glyphs, float X);

    private sealed record Line(List<Run> Runs, float Width, float Height, float Baseline);

    /// <summary>Greedy line breaking. Pieces of one word may carry different styles or fonts and never break apart.</summary>
    private sealed class LineBuilder(float maxWidth)
    {
        private readonly List<Line> lines = [];
        private readonly List<Piece> line = [];
        private readonly List<Piece> word = [];
        private readonly List<Piece> spaces = [];
        private float lineWidth;
        private float wordWidth;
        private ResolvedStyle? lastStyle;

        public void AddWord(string text, ResolvedStyle style)
        {
            if (text.Length > 0)
            {
                foreach (Piece piece in style.Shape(text))
                {
                    word.Add(piece);
                    wordWidth += piece.Width;
                }

                lastStyle = style;
            }
        }

        public void Space(ResolvedStyle style)
        {
            FlushWord();
            if (line.Count > 0)
            {
                spaces.AddRange(style.Shape(" "));
            }
        }

        public void Break(ResolvedStyle style)
        {
            FlushWord();
            EndLine(style);
        }

        public List<Line> Finish()
        {
            FlushWord();
            if (line.Count > 0)
            {
                EndLine(lastStyle!);
            }

            return lines;
        }

        private void FlushWord()
        {
            if (word.Count == 0)
            {
                return;
            }

            float spaceWidth = spaces.Sum(s => s.Width);
            if (line.Count > 0 && lineWidth + spaceWidth + wordWidth > maxWidth + Epsilon)
            {
                EndLine(line[^1].Style);
            }

            if (line.Count > 0)
            {
                line.AddRange(spaces);
                lineWidth += spaceWidth;
            }

            spaces.Clear();
            if (line.Count == 0 && wordWidth > maxWidth + Epsilon)
            {
                SplitLongWord();
            }
            else
            {
                line.AddRange(word);
                lineWidth += wordWidth;
            }

            word.Clear();
            wordWidth = 0;
        }

        /// <summary>A word wider than the line is cut between glyphs; glyphs cut apart lose their kerning.</summary>
        private void SplitLongWord()
        {
            foreach (Piece piece in word)
            {
                foreach (ShapedGlyph glyph in piece.Glyphs)
                {
                    Piece single = piece.Style.Piece(piece.Font, [glyph with { Kern = 0 }]);
                    if (line.Count > 0 && lineWidth + single.Width > maxWidth + Epsilon)
                    {
                        EndLine(piece.Style);
                    }

                    line.Add(single);
                    lineWidth += single.Width;
                }
            }
        }

        private void EndLine(ResolvedStyle fallback)
        {
            List<Run> runs = [];
            float x = 0;
            foreach (Piece piece in line)
            {
                if (runs.Count > 0 && ReferenceEquals(runs[^1].Style, piece.Style) && runs[^1].Font == piece.Font)
                {
                    // A piece starts with no kerning, so concatenating keeps the measured width.
                    runs[^1].Glyphs.AddRange(piece.Glyphs);
                }
                else
                {
                    runs.Add(new Run(piece.Style, piece.Font, [.. piece.Glyphs], x));
                }

                x += piece.Width;
            }

            IEnumerable<ResolvedStyle> styles = runs.Count > 0 ? runs.Select(r => r.Style) : [fallback];
            ResolvedStyle tallest = styles.MaxBy(s => s.LineHeight)!;
            float height = tallest.LineHeight;
            float baseline = ((height - (tallest.Ascent + tallest.Descent)) / 2) + tallest.Ascent;
            lines.Add(new Line(runs, lineWidth, height, baseline));
            line.Clear();
            lineWidth = 0;
        }
    }
}
