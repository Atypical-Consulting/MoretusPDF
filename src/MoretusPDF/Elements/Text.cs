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
    // Words are handed to the line builder in pieces of at most this many characters, so that a paragraph
    // without whitespace still stops being laid out once the page is full.
    private const int Chunk = 64;

    // Resume point: the first character not drawn yet, as a span and an offset in that span's text. Not a
    // line index, because the remaining text may be laid out at another width on the next page; not an offset
    // in the whole paragraph, because a page number span changes length from page to page.
    private Position resume;
    private (float Width, int Page, int Total, Position Resume, float Height, bool Complete, List<Line> Lines)? cache;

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

        resume = end >= lines.Count ? default : lines[end - 1].End;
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
        for (int index = 0; index < Spans.Count; index++)
        {
            TextSpan span = Spans[index];
            ResolvedStyle style = span.Resolved ?? throw new InvalidOperationException("Text styles were not resolved before layout.");
            string text = span.Dynamic?.Invoke(context) ?? span.Text;

            // Characters before the resume point were drawn on earlier pages: jump over them.
            int skip = index < resume.Span ? text.Length : index == resume.Span ? Math.Clamp(resume.Char, 0, text.Length) : 0;
            int wordStart = skip;
            for (int i = skip; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\n' || (char.IsWhiteSpace(c) && c is not '\u00A0' and not '\u202F'))
                {
                    builder.AddWord(text[wordStart..i], style, new Position(index, wordStart));
                    wordStart = i + 1;
                    if (c == '\n')
                    {
                        builder.Break(style, new Position(index, i + 1));
                    }
                    else if (c != '\r')
                    {
                        builder.Space(style);
                    }
                }
                else if (i + 1 - wordStart >= Chunk && !char.IsHighSurrogate(c))
                {
                    builder.AddWord(text[wordStart..(i + 1)], style, new Position(index, wordStart));
                    wordStart = i + 1;
                }
                else
                {
                    continue;
                }

                if (builder.Height > height + Epsilon)
                {
                    cache = (width, page, total, resume, height, false, builder.Lines);
                    return builder.Lines;
                }
            }

            builder.AddWord(text[wordStart..], style, new Position(index, wordStart));
        }

        List<Line> lines = builder.Finish(new Position(Spans.Count, 0));
        cache = (width, page, total, resume, height, true, lines);
        return lines;
    }

    /// <summary>A place in the text: the span index and the character offset in that span's text.</summary>
    private readonly record struct Position(int Span, int Char);

    private sealed record Run(string Text, ResolvedStyle Style, float X);

    /// <summary>A laid-out line; <paramref name="End"/> is where the next line starts.</summary>
    private sealed record Line(List<Run> Runs, float Width, float Height, float Baseline, Position End);

    /// <summary>
    /// Greedy line breaking. Pieces of one word may carry different styles and never break apart, unless the
    /// word is wider than a line: it is then split between characters, and the rest of it is placed character
    /// by character as it arrives (<see cref="splitting"/>), so a word of any length costs only what is laid out.
    /// </summary>
    private sealed class LineBuilder(float maxWidth)
    {
        private readonly List<Line> lines = [];
        private readonly List<(string Text, ResolvedStyle Style)> line = [];
        private readonly List<(string Text, ResolvedStyle Style, Position Start)> word = [];
        private readonly List<ResolvedStyle> spaces = [];
        private float lineWidth;
        private float wordWidth;
        private bool splitting;
        private ResolvedStyle? lastStyle;

        /// <summary>Gets the lines ended so far; they never change afterwards.</summary>
        public List<Line> Lines => lines;

        /// <summary>Gets the total height of <see cref="Lines"/>.</summary>
        public float Height { get; private set; }

        public void AddWord(string text, ResolvedStyle style, Position start)
        {
            if (text.Length == 0)
            {
                return;
            }

            lastStyle = style;
            if (splitting)
            {
                Split(text, style, start);
                return;
            }

            // Consecutive pieces of one span are joined, so a word is measured as a whole, as before chunking.
            if (word.Count > 0 && word[^1].Start.Span == start.Span && ReferenceEquals(word[^1].Style, style))
            {
                word[^1] = (word[^1].Text + text, style, word[^1].Start);
            }
            else
            {
                word.Add((text, style, start));
            }

            wordWidth = word.Sum(w => w.Style.Width(w.Text));

            if (wordWidth > maxWidth + Epsilon)
            {
                // Too wide for any line: it is split whatever comes next, so place it now.
                FlushWord();
                splitting = true;
            }
        }

        public void Space(ResolvedStyle style)
        {
            splitting = false;
            FlushWord();
            if (line.Count > 0)
            {
                spaces.Add(style);
            }
        }

        public void Break(ResolvedStyle style, Position end)
        {
            splitting = false;
            FlushWord();
            EndLine(style, end);
        }

        public List<Line> Finish(Position end)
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
                EndLine(line[^1].Style, word[0].Start);
            }

            if (line.Count > 0)
            {
                line.AddRange(spaces.Select(s => (" ", s)));
                lineWidth += spaceWidth;
            }

            spaces.Clear();
            if (line.Count == 0 && wordWidth > maxWidth + Epsilon)
            {
                foreach ((string text, ResolvedStyle style, Position start) in word)
                {
                    Split(text, style, start);
                }
            }
            else
            {
                line.AddRange(word.Select(w => (w.Text, w.Style)));
                lineWidth += wordWidth;
            }

            word.Clear();
            wordWidth = 0;
        }

        /// <summary>Places a piece of a word too wide for a line, ending lines between characters.</summary>
        private void Split(string text, ResolvedStyle style, Position start)
        {
            int position = start.Char;
            foreach (Rune rune in text.EnumerateRunes())
            {
                string piece = rune.ToString();
                float width = style.Width(piece);
                if (line.Count > 0 && lineWidth + width > maxWidth + Epsilon)
                {
                    EndLine(style, start with { Char = position });
                }

                line.Add((piece, style));
                lineWidth += width;
                position += piece.Length;
            }
        }

        private void EndLine(ResolvedStyle fallback, Position end)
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
