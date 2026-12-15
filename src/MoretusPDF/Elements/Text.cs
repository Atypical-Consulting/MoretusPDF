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

/// <summary>
/// A paragraph of styled spans, wrapped on spaces, split across pages line by line. The page break
/// is remembered as a position in the text, not as a line number: a parent may draw the paragraph
/// narrower than it measured it (alignment, a column shrunk to its widest item), and breaking the
/// text again at another width must not shift where the next page resumes.
/// </summary>
internal sealed class TextElement : Element
{
    private TextPosition resume;
    private (float Width, int Page, int Total, TextPosition Start, List<Line> Lines, bool Complete)? cache;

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
        List<Line> lines = Layout(context, available);
        if (lines.Count == 0)
        {
            return SpacePlan.Full(0, 0);
        }

        (int end, float height) = Fit(lines, available.Height);
        if (end == 0)
        {
            return SpacePlan.Wrap;
        }

        // A glyph wider than the column overflows it, but the plan never exceeds the space given:
        // a parent drawing the text at its measured width must get the same line breaks.
        float width = Math.Min(available.Width, lines.Take(end).Max(l => l.Width));
        return end == lines.Count ? SpacePlan.Full(width, height) : SpacePlan.Partial(width, height);
    }

    public override void Draw(RenderContext context, Size available)
    {
        List<Line> lines = Layout(context, available);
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

        resume = end < lines.Count ? lines[end].Start : default;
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
    /// Lines of the text not drawn yet, broken at the available width. Layout stops once the lines
    /// overflow the available height (the overflowing line tells the caller the text continues), so
    /// a page costs the lines it shows, not the rest of the paragraph.
    /// </summary>
    private List<Line> Layout(RenderContext context, Size available)
    {
        float width = available.Width;
        bool dynamic = Spans.Any(s => s.Dynamic is not null);
        int page = dynamic ? context.PageNumber : 0;
        int total = dynamic ? context.TotalPages : 0;
        if (cache is { } hit && Math.Abs(hit.Width - width) < Epsilon && hit.Page == page && hit.Total == total && hit.Start == resume
            && (hit.Complete || hit.Lines.Sum(l => l.Height) > available.Height + Epsilon))
        {
            return hit.Lines;
        }

        LineBuilder builder = new(width);
        for (int s = resume.Span; s < Spans.Count; s++)
        {
            TextSpan span = Spans[s];
            ResolvedStyle style = span.Resolved ?? throw new InvalidOperationException("Text styles were not resolved before layout.");
            string text = span.Dynamic?.Invoke(context) ?? span.Text;
            StringBuilder word = new();
            TextPosition wordStart = default;
            int check = SplitCheck;
            for (int c = s == resume.Span ? Math.Min(resume.Char, text.Length) : 0; c < text.Length; c++)
            {
                char character = text[c];
                if (character == '\n' || (char.IsWhiteSpace(character) && character is not '\u00A0' and not '\u202F'))
                {
                    builder.AddWord(word.ToString(), style, wordStart);
                    word.Clear();
                    check = SplitCheck;
                    if (builder.Height > available.Height + Epsilon)
                    {
                        cache = (width, page, total, resume, builder.Lines, false);
                        return builder.Lines;
                    }

                    if (character == '\n')
                    {
                        builder.Break(style, new TextPosition(s, c));
                    }
                    else if (character != '\r')
                    {
                        builder.Space(style);
                    }
                }
                else
                {
                    if (word.Length == 0)
                    {
                        wordStart = new TextPosition(s, c);
                    }

                    word.Append(character);

                    // A word with no space for a long stretch (URL, hash, CJK) is split into lines as
                    // it grows, so the page stops at the height it can show instead of buffering the
                    // whole remainder. Checked at doubling lengths to stay linear; never inside a
                    // surrogate pair. Splitting early gives the same lines as splitting at the end.
                    if (word.Length >= check && !char.IsHighSurrogate(character))
                    {
                        check *= 2;
                        string pending = word.ToString();
                        if (builder.Splitting || builder.PendingWidth + style.Width(pending) > width + Epsilon)
                        {
                            builder.AddWord(pending, style, wordStart);
                            word.Clear();
                            builder.SplitWord();
                            check = SplitCheck;
                            if (builder.Height > available.Height + Epsilon)
                            {
                                cache = (width, page, total, resume, builder.Lines, false);
                                return builder.Lines;
                            }
                        }
                    }
                }
            }

            builder.AddWord(word.ToString(), style, wordStart);
        }

        List<Line> lines = builder.Finish();
        cache = (width, page, total, resume, lines, true);
        return lines;
    }

    /// <summary>Word length (UTF-16 units) at which a growing word is first checked for splitting.</summary>
    private const int SplitCheck = 64;

    /// <summary>A place in the text: span index and UTF-16 index in the span's text.</summary>
    private readonly record struct TextPosition(int Span, int Char);

    private sealed record Run(string Text, ResolvedStyle Style, float X);

    /// <summary>A laid-out line; <paramref name="Start"/> is where a page starting with it resumes.</summary>
    private sealed record Line(List<Run> Runs, float Width, float Height, float Baseline, TextPosition Start);

    private readonly record struct Piece(string Text, ResolvedStyle Style, TextPosition Start);

    /// <summary>Greedy line breaking. Pieces of one word may carry different styles and never break apart.</summary>
    private sealed class LineBuilder(float maxWidth)
    {
        private readonly List<Line> lines = [];
        private readonly List<Piece> line = [];
        private readonly List<Piece> word = [];
        private readonly List<ResolvedStyle> spaces = [];
        private float lineWidth;
        private float wordWidth;
        private ResolvedStyle? lastStyle;
        private bool splitting;

        /// <summary>Lines finished so far.</summary>
        public List<Line> Lines => lines;

        /// <summary>Total height of <see cref="Lines"/>.</summary>
        public float Height { get; private set; }

        /// <summary>Width of the word pieces added since the last space.</summary>
        public float PendingWidth => wordWidth;

        /// <summary>True while the current word was already split by <see cref="SplitWord"/>.</summary>
        public bool Splitting => splitting;

        public void AddWord(string text, ResolvedStyle style, TextPosition start)
        {
            if (text.Length > 0)
            {
                word.Add(new Piece(text, style, start));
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

        /// <summary>Explicit line break at <paramref name="position"/> (the '\n' itself starts an empty line).</summary>
        public void Break(ResolvedStyle style, TextPosition position)
        {
            FlushWord();
            EndLine(style, position);
        }

        /// <summary>
        /// Splits the pending part of a word wider than the line before the word ends. The caller
        /// guarantees <see cref="Splitting"/> or <see cref="PendingWidth"/> above the line width, so
        /// the word would be split character by character anyway; the rest of the word continues it.
        /// </summary>
        public void SplitWord()
        {
            FlushWord();
            splitting = true;
        }

        public List<Line> Finish()
        {
            FlushWord();
            if (line.Count > 0)
            {
                EndLine(lastStyle!, default);
            }

            return lines;
        }

        private void FlushWord()
        {
            bool continued = splitting;
            splitting = false;
            if (word.Count == 0)
            {
                return;
            }

            if (continued)
            {
                SplitLongWord();
                word.Clear();
                wordWidth = 0;
                return;
            }

            float spaceWidth = spaces.Sum(s => s.Width(" "));
            if (line.Count > 0 && lineWidth + spaceWidth + wordWidth > maxWidth + Epsilon)
            {
                EndLine(line[^1].Style, default);
            }

            if (line.Count > 0)
            {
                line.AddRange(spaces.Select(s => new Piece(" ", s, default)));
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
            foreach (Piece piece in word)
            {
                int offset = 0;
                foreach (Rune rune in piece.Text.EnumerateRunes())
                {
                    string text = rune.ToString();
                    float width = piece.Style.Width(text);
                    if (line.Count > 0 && lineWidth + width > maxWidth + Epsilon)
                    {
                        EndLine(piece.Style, default);
                    }

                    line.Add(new Piece(text, piece.Style, piece.Start with { Char = piece.Start.Char + offset }));
                    lineWidth += width;
                    offset += rune.Utf16SequenceLength;
                }
            }
        }

        /// <summary>Closes the current line. An empty line (consecutive breaks) starts at <paramref name="emptyStart"/>.</summary>
        private void EndLine(ResolvedStyle fallback, TextPosition emptyStart)
        {
            List<Run> runs = [];
            float x = 0;
            StringBuilder text = new();
            ResolvedStyle? style = null;
            float start = 0;
            foreach (Piece piece in line)
            {
                if (style is not null && !ReferenceEquals(style, piece.Style))
                {
                    runs.Add(new Run(text.ToString(), style, start));
                    text.Clear();
                    start = x;
                }

                style = piece.Style;
                text.Append(piece.Text);
                x += piece.Style.Width(piece.Text);
            }

            if (style is not null)
            {
                runs.Add(new Run(text.ToString(), style, start));
            }

            IEnumerable<ResolvedStyle> styles = runs.Count > 0 ? runs.Select(r => r.Style) : [fallback];
            ResolvedStyle tallest = styles.MaxBy(s => s.LineHeight)!;
            float height = tallest.LineHeight;
            float baseline = ((height - (tallest.Ascent + tallest.Descent)) / 2) + tallest.Ascent;
            lines.Add(new Line(runs, lineWidth, height, baseline, line.Count > 0 ? line[0].Start : emptyStart));
            Height += height;
            line.Clear();
            lineWidth = 0;
        }
    }
}
