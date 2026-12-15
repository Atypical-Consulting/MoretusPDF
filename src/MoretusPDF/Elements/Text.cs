using System.Text;
using MoretusPDF.Drawing;
using MoretusPDF.Infrastructure;
using MoretusPDF.Rendering;

namespace MoretusPDF.Elements;

internal sealed record ResolvedStyle(ResolvedFont Font, float Size, PdfColor Color, float? LineHeightFactor)
{
    private float Scale => Size / Font.Font.UnitsPerEm;

    public float Ascent => Font.Font.Ascender * Scale;

    public float Descent => -Font.Font.Descender * Scale;

    public float LineHeight => LineHeightFactor is float factor
        ? factor * Size
        : (Font.Font.Ascender - Font.Font.Descender + Font.Font.LineGap) * Scale;

    public float Width(string text)
    {
        int units = 0;
        foreach (Rune rune in text.EnumerateRunes())
        {
            units += Font.Font.GetAdvance(Font.Font.GetGlyph(rune.Value));
        }

        return units * Scale;
    }

    public static ResolvedStyle From(TextStyle style)
    {
        ResolvedFont font = FontManager.Resolve(style.Family, style.IsBold ?? false, style.IsItalic ?? false);
        return new ResolvedStyle(font, style.Size ?? 12, PdfColor.Parse(style.Color ?? "#000000"), style.LineHeightFactor);
    }
}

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
    // Resume point: offset in the paragraph's characters of the first one not drawn yet. An offset, not a
    // line index, because the remaining text may be laid out at another width on the next page.
    private int resume;
    private (float Width, int Page, int Total, int Resume, float Height, bool Complete, List<Line> Lines)? cache;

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
        List<Line> lines = Layout(context, available.Width, available.Height);
        if (lines.Count == 0)
        {
            return SpacePlan.Full(0, 0);
        }

        (int end, float height) = Fit(lines, available.Height);
        if (end == 0)
        {
            return SpacePlan.Wrap;
        }

        // A glyph wider than the box would be drawn outside it: report that it does not fit.
        float width = lines.Take(end).Max(l => l.Width);
        if (width > available.Width + Epsilon)
        {
            return SpacePlan.Wrap;
        }

        return end == lines.Count ? SpacePlan.Full(width, height) : SpacePlan.Partial(width, height);
    }

    public override void Draw(RenderContext context, Size available)
    {
        List<Line> lines = Layout(context, available.Width, available.Height);
        (int end, _) = Fit(lines, available.Height);
        float y = 0;
        for (int i = 0; i < end; i++)
        {
            Line line = lines[i];
            float x = (available.Width - line.Width) * Alignment;
            foreach (Run run in line.Runs)
            {
                context.Canvas.DrawText(run.Style.Font, run.Style.Size, run.Style.Color, x + run.X, y + line.Baseline, run.Text);
            }

            y += line.Height;
        }

        resume = end >= lines.Count ? 0 : lines[end - 1].End;
    }

    private static (int End, float Height) Fit(List<Line> lines, float available)
    {
        float height = 0;
        int i = 0;
        while (i < lines.Count && height + lines[i].Height <= available + Epsilon)
        {
            height += lines[i].Height;
            i++;
        }

        return (i, height);
    }

    /// <summary>
    /// Lays out the text from the resume point, stopping after the first line that ends below
    /// <paramref name="height"/>: each page costs only its own text, so a long paragraph stays linear.
    /// Lines are final once ended (greedy breaking never looks ahead), so stopping early changes none of them.
    /// </summary>
    private List<Line> Layout(RenderContext context, float width, float height)
    {
        bool dynamic = Spans.Any(s => s.Dynamic is not null);
        int page = dynamic ? context.PageNumber : 0;
        int total = dynamic ? context.TotalPages : 0;
        if (cache is { } hit && Math.Abs(hit.Width - width) < Epsilon && hit.Page == page && hit.Total == total && hit.Resume == resume
            && (hit.Complete || height <= hit.Height))
        {
            return hit.Lines;
        }

        LineBuilder builder = new(width);
        int offset = 0;
        foreach (TextSpan span in Spans)
        {
            ResolvedStyle style = span.Resolved ?? throw new InvalidOperationException("Text styles were not resolved before layout.");
            string text = span.Dynamic?.Invoke(context) ?? span.Text;
            StringBuilder word = new();

            // Characters before the resume point were drawn on earlier pages: jump over them.
            int skip = Math.Clamp(resume - offset, 0, text.Length);
            offset += skip;
            int wordStart = offset;
            for (int i = skip; i < text.Length; i++)
            {
                char c = text[i];
                offset++;
                if (c == '\n' || (char.IsWhiteSpace(c) && c is not '\u00A0' and not '\u202F'))
                {
                    builder.AddWord(word.ToString(), style, wordStart);
                    word.Clear();
                    wordStart = offset;
                    if (c == '\n')
                    {
                        builder.Break(style, offset);
                    }
                    else if (c != '\r')
                    {
                        builder.Space(style);
                    }

                    if (builder.Height > height + Epsilon)
                    {
                        cache = (width, page, total, resume, height, false, builder.Lines);
                        return builder.Lines;
                    }
                }
                else
                {
                    word.Append(c);
                }
            }

            builder.AddWord(word.ToString(), style, wordStart);
        }

        List<Line> lines = builder.Finish(offset);
        cache = (width, page, total, resume, height, true, lines);
        return lines;
    }

    private sealed record Run(string Text, ResolvedStyle Style, float X);

    /// <summary>A laid-out line; <paramref name="End"/> is the character offset where the next line starts.</summary>
    private sealed record Line(List<Run> Runs, float Width, float Height, float Baseline, int End);

    /// <summary>Greedy line breaking. Pieces of one word may carry different styles and never break apart.</summary>
    private sealed class LineBuilder(float maxWidth)
    {
        private readonly List<Line> lines = [];
        private readonly List<(string Text, ResolvedStyle Style)> line = [];
        private readonly List<(string Text, ResolvedStyle Style)> word = [];
        private readonly List<ResolvedStyle> spaces = [];
        private float lineWidth;
        private float wordWidth;
        private int wordStart;
        private ResolvedStyle? lastStyle;

        /// <summary>Gets the lines ended so far; they never change afterwards.</summary>
        public List<Line> Lines => lines;

        /// <summary>Gets the total height of <see cref="Lines"/>.</summary>
        public float Height { get; private set; }

        public void AddWord(string text, ResolvedStyle style, int start)
        {
            if (text.Length > 0)
            {
                if (word.Count == 0)
                {
                    wordStart = start;
                }

                word.Add((text, style));
                wordWidth += style.Width(text);
                lastStyle = style;
            }
        }

        public void Space(ResolvedStyle style)
        {
            FlushWord();
            if (line.Count > 0)
            {
                spaces.Add(style);
            }
        }

        public void Break(ResolvedStyle style, int end)
        {
            FlushWord();
            EndLine(style, end);
        }

        public List<Line> Finish(int end)
        {
            FlushWord();
            if (line.Count > 0)
            {
                EndLine(lastStyle!, end);
            }

            return lines;
        }

        private void FlushWord()
        {
            if (word.Count == 0)
            {
                return;
            }

            float spaceWidth = spaces.Sum(s => s.Width(" "));
            if (line.Count > 0 && lineWidth + spaceWidth + wordWidth > maxWidth + Epsilon)
            {
                EndLine(line[^1].Style, wordStart);
            }

            if (line.Count > 0)
            {
                line.AddRange(spaces.Select(s => (" ", s)));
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

        private void SplitLongWord()
        {
            int position = wordStart;
            foreach ((string text, ResolvedStyle style) in word)
            {
                StringRuneEnumerator runes = text.EnumerateRunes();
                foreach (Rune rune in runes)
                {
                    string piece = rune.ToString();
                    float width = style.Width(piece);
                    if (line.Count > 0 && lineWidth + width > maxWidth + Epsilon)
                    {
                        EndLine(style, position);
                    }

                    line.Add((piece, style));
                    lineWidth += width;
                    position += piece.Length;
                }
            }
        }

        private void EndLine(ResolvedStyle fallback, int end)
        {
            List<Run> runs = [];
            float x = 0;
            StringBuilder text = new();
            ResolvedStyle? style = null;
            float start = 0;
            foreach ((string piece, ResolvedStyle pieceStyle) in line)
            {
                if (style is not null && !ReferenceEquals(style, pieceStyle))
                {
                    runs.Add(new Run(text.ToString(), style, start));
                    text.Clear();
                    start = x;
                }

                style = pieceStyle;
                text.Append(piece);
                x += pieceStyle.Width(piece);
            }

            if (style is not null)
            {
                runs.Add(new Run(text.ToString(), style, start));
            }

            IEnumerable<ResolvedStyle> styles = runs.Count > 0 ? runs.Select(r => r.Style) : [fallback];
            ResolvedStyle tallest = styles.MaxBy(s => s.LineHeight)!;
            float height = tallest.LineHeight;
            float baseline = ((height - (tallest.Ascent + tallest.Descent)) / 2) + tallest.Ascent;
            lines.Add(new Line(runs, lineWidth, height, baseline, end));
            Height += height;
            line.Clear();
            lineWidth = 0;
        }
    }
}
