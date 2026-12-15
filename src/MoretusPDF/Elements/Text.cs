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
                context.Canvas.DrawText(run.Style.Font, run.Style.Size, run.Style.Color, x + run.X, y + line.Baseline, run.Text);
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

    private sealed record Run(string Text, ResolvedStyle Style, float X);

    private sealed record Line(List<Run> Runs, float Width, float Height, float Baseline);

    /// <summary>Greedy line breaking. Pieces of one word may carry different styles and never break apart.</summary>
    private sealed class LineBuilder(float maxWidth)
    {
        private readonly List<Line> lines = [];
        private readonly List<(string Text, ResolvedStyle Style)> line = [];
        private readonly List<(string Text, ResolvedStyle Style)> word = [];
        private readonly List<ResolvedStyle> spaces = [];
        private float lineWidth;
        private float wordWidth;
        private ResolvedStyle? lastStyle;

        public void AddWord(string text, ResolvedStyle style)
        {
            if (text.Length > 0)
            {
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

            float spaceWidth = spaces.Sum(s => s.Width(" "));
            if (line.Count > 0 && lineWidth + spaceWidth + wordWidth > maxWidth + Epsilon)
            {
                EndLine(line[^1].Style);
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
            foreach ((string text, ResolvedStyle style) in word)
            {
                StringRuneEnumerator runes = text.EnumerateRunes();
                foreach (Rune rune in runes)
                {
                    string piece = rune.ToString();
                    float width = style.Width(piece);
                    if (line.Count > 0 && lineWidth + width > maxWidth + Epsilon)
                    {
                        EndLine(style);
                    }

                    line.Add((piece, style));
                    lineWidth += width;
                }
            }
        }

        private void EndLine(ResolvedStyle fallback)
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
            lines.Add(new Line(runs, lineWidth, height, baseline));
            line.Clear();
            lineWidth = 0;
        }
    }
}
