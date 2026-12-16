using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using MoretusPDF.Drawing;
using MoretusPDF.Drawing.Exceptions;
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

    /// <summary>Target of a section link span.</summary>
    public string? Section { get; init; }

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

    public static ResolvedStyle From(TextStyle style, string? url, string? section = null)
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
            Section = section,
        };
    }

    // Shaped once per style: every space and soft hyphen of the text reuses them (pieces are immutable).
    private Piece[]? space;
    private Piece? hyphen;

    /// <summary>A space shaped in this style.</summary>
    public Piece[] Space => space ??= Shape(" ");

    /// <summary>A hyphen-minus shaped in this style, shown where a line breaks at a soft hyphen.</summary>
    public Piece Hyphen => hyphen ??= Shape("-")[0];

    /// <summary>
    /// Splits <paramref name="text"/> into pieces of the font that renders each character (fallback
    /// chain), kerning consecutive glyphs of the same piece. Widths are final: drawing reuses them.
    /// </summary>
    public Piece[] Shape(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return [];
        }

        // Glyphs and the index where each font run starts, without intermediate collections.
        const int Stack = 128;
        Span<ShapedGlyph> glyphs = text.Length <= Stack ? stackalloc ShapedGlyph[text.Length] : new ShapedGlyph[text.Length];
        Span<int> starts = text.Length <= Stack ? stackalloc int[text.Length + 1] : new int[text.Length + 1];
        int count = 0;
        int runs = 0;
        ResolvedFont current = default;
        foreach (Rune rune in text.EnumerateRunes())
        {
            ResolvedFont font = Fonts.For(rune.Value);
            if (Settings.CheckIfAllTextGlyphsAreAvailable && !font.Font.HasGlyph(rune.Value) && !IsInvisible(rune))
            {
                throw new DocumentDrawingException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"No registered font has a glyph for U+{rune.Value:X4} '{rune}'. Register a font that has it (FontManager.RegisterFont) or set Settings.CheckIfAllTextGlyphsAreAvailable to false to print an empty box."));
            }

            if (runs == 0 || current != font)
            {
                starts[runs++] = count;
                current = font;
            }

            ushort id = font.Font.GetGlyph(rune.Value);
            int kern = count > starts[runs - 1] ? font.Font.GetKerning(glyphs[count - 1].Id, id) : 0;
            glyphs[count++] = new ShapedGlyph(id, rune.Value, kern);
        }

        starts[runs] = count;
        Piece[] pieces = new Piece[runs];
        for (int i = 0; i < runs; i++)
        {
            ReadOnlySpan<ShapedGlyph> run = glyphs[starts[i]..starts[i + 1]];
            pieces[i] = Piece(Fonts.For(run[0].CodePoint), run);
        }

        return pieces;
    }

    private static bool IsInvisible(Rune rune) =>
        Rune.IsControl(rune) || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format;

    /// <summary>A piece made of glyphs already shaped; its width includes their kerning and letter spacing.</summary>
    public Piece Piece(ResolvedFont font, ReadOnlySpan<ShapedGlyph> glyphs)
    {
        int units = 0;
        foreach (ShapedGlyph glyph in glyphs)
        {
            units += font.Font.GetAdvance(glyph.Id) + glyph.Kern;
        }

        return new Piece(this, font, glyphs.ToArray(), (units * Size / font.Font.UnitsPerEm) + (glyphs.Length * LetterSpacing));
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

    /// <summary>Set for section link spans.</summary>
    public string? Section { get; set; }

    public ResolvedStyle? Resolved { get; set; }
}
/// <summary>
/// A text block of styled spans. A paragraph ends at each line feed. Lines break at spaces, after
/// hyphens, at soft hyphens (U+00AD, shown as a hyphen only where the line breaks) and at zero-width
/// spaces (U+200B); no-break spaces (U+00A0, U+2007, U+202F) never break. The block is split
/// across pages line by line. The page break is remembered as a position in the text, not as a line
/// number: a parent may draw the block narrower than it measured it (alignment, a row's AutoItem),
/// and breaking the text again at another width must not shift where the next page resumes. Each
/// layout reads the text from that position and stops after the first line that does not fit, so a
/// page costs only its own text and a long paragraph stays linear.
/// </summary>
internal sealed class TextElement : Element
{
    // Resume point: the first character not drawn yet, and whether it starts a paragraph (first-line
    // indentation). Not a character offset in the whole block, because a page number span changes length.
    private Resume resume;
    private (float Width, int Page, int Total, Resume Resume, float Height, bool Complete, List<Line> Lines)? cache;

    // Lines of static text by width and resume point, kept across the layout passes of one generation
    // (Reset clears the cache but not this): a second pass lays out the same text at the same widths.
    // Only layout data, never pagination state. Text with a page number span depends on the page
    // context and never uses it. Both are set by ApplyTextStyle, which runs after the spans are final.
    private Dictionary<(float Width, Resume Resume), (float Height, bool Complete, List<Line> Lines)>? memo;
    private bool hasDynamic;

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
        hasDynamic = false;
        memo = null;
        foreach (TextSpan span in Spans)
        {
            hasDynamic |= span.Dynamic is not null;
            span.Resolved = ResolvedStyle.From(span.Style.InheritFrom(paragraph), span.Url, span.Section);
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

        // A glyph wider than the box would be drawn outside it: it does not fit (as in QuestPDF).
        float width = 0;
        for (int i = 0; i < end; i++)
        {
            width = Math.Max(width, lines[i].Width);
        }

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
            if (i > 0)
            {
                y += line.SpacingBefore;
            }

            float x = line.Indent + ((available.Width - line.Width) * Alignment);
            DrawLine(context.Canvas, line, x, y);
            y += line.Height;
        }

        resume = end < lines.Count ? lines[end].Start : default;
    }

    /// <summary>Lines are placed by <see cref="Alignment"/> in the width offered, so the measured box moves with them.</summary>
    public override Box? ContentBox(RenderContext context, Size available)
    {
        SpacePlan plan = Measure(context, available);
        return plan.IsWrap ? null : new Box((available.Width - plan.Width) * Alignment, 0, plan.Width, plan.Height);
    }

    private static (int End, float Height) Fit(List<Line> lines, float available)
    {
        float height = 0;
        int i = 0;
        while (i < lines.Count)
        {
            float next = lines[i].Height + (i > 0 ? lines[i].SpacingBefore : 0);
            if (height + next > available + Epsilon)
            {
                break;
            }

            height += next;
            i++;
        }

        return (i, height);
    }

    /// <summary>
    /// Lines of the text not drawn yet, broken at <paramref name="width"/>, stopping after the first line
    /// that ends below <paramref name="height"/>. Greedy breaking never looks back, so stopping early
    /// changes none of the lines laid out.
    /// </summary>
    private List<Line> Layout(RenderContext context, float width, float height)
    {
        bool dynamic = hasDynamic;
        int page = dynamic ? context.PageNumber : 0;
        int total = dynamic ? context.TotalPages : 0;
        if (cache is { } hit && Math.Abs(hit.Width - width) < Epsilon && hit.Page == page && hit.Total == total && hit.Resume == resume
            && (hit.Complete || height <= hit.Height))
        {
            return hit.Lines;
        }

        if (!dynamic && memo is not null && memo.TryGetValue((width, resume), out (float Height, bool Complete, List<Line> Lines) kept) && (kept.Complete || height <= kept.Height))
        {
            cache = (width, page, total, resume, kept.Height, kept.Complete, kept.Lines);
            return kept.Lines;
        }

        List<(string Text, ResolvedStyle Style)> spans = new(Spans.Count);
        foreach (TextSpan span in Spans)
        {
            spans.Add((span.Dynamic?.Invoke(context) ?? span.Text, span.Resolved ?? throw new InvalidOperationException("Text styles were not resolved before layout.")));
        }

        Tokenizer tokenizer = new(spans, resume.At, width);
        (List<Line> lines, bool complete) = Break(tokenizer, width, height);
        cache = (width, page, total, resume, height, complete, lines);
        if (!dynamic)
        {
            (memo ??= [])[(width, resume)] = (height, complete, lines);
        }

        return lines;
    }

    /// <summary>
    /// Greedy line breaking over fragments; a fragment wider than a whole line is cut between glyphs.
    /// Stops after the first line that ends below <paramref name="height"/> (complete = false).
    /// </summary>
    private (List<Line> Lines, bool Complete) Break(Tokenizer tokenizer, float width, float height)
    {
        List<Fragment> fragments = tokenizer.Fragments;
        List<Line> lines = [];
        List<float> through = [];
        bool paragraphStart = !resume.MidParagraph;
        float total = 0;
        int first = 0;
        while (tokenizer.Has(first))
        {
            if (total > height + Epsilon)
            {
                return (lines, false);
            }

            float indent = paragraphStart ? FirstLineIndentation : 0;
            float available = width - indent;
            through.Clear();
            int end = first;
            while (tokenizer.Has(end))
            {
                Fragment fragment = fragments[end];
                if (end > first && fragment.BreakBefore)
                {
                    break;
                }

                float candidate = end == first ? fragment.Width : through[^1] + fragments[end - 1].GlueWidth + Join(fragments[end - 1], fragment) + fragment.Width;
                if (end > first && candidate > available + Epsilon)
                {
                    break;
                }

                if (end == first && candidate > available + Epsilon && fragment.GlyphCount > 1)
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
            while (end - first > 1 && tokenizer.Has(end) && through[end - 1 - first] + HyphenWidth(fragments[end - 1]) > available + Epsilon)
            {
                end--;
            }

            // A word alone on its line that fits only without its hyphen is cut between glyphs, like a word too long.
            if (end - first == 1 && tokenizer.Has(end) && through[0] + HyphenWidth(fragments[first]) > available + Epsilon
                && fragments[first].GlyphCount > 1)
            {
                SplitIntoGlyphs(fragments, first);
                continue;
            }

            float spacing = paragraphStart && lines.Count > 0 ? ParagraphSpacing : 0;
            Line line = BuildLine(fragments, first, end, !tokenizer.Has(end), available, indent, spacing) with
            {
                Start = new Resume(fragments[first].Start, !paragraphStart),
            };
            total += line.Height + (lines.Count > 0 ? spacing : 0);
            lines.Add(line);
            paragraphStart = fragments[end - 1].HardBreak;
            first = end;
        }

        return (lines, true);
    }

    private static void SplitIntoGlyphs(List<Fragment> fragments, int index)
    {
        Fragment whole = fragments[index];
        List<Fragment> parts = [];
        int glyph = 0;
        foreach (Piece piece in whole.Pieces)
        {
            foreach (ShapedGlyph shaped in piece.Glyphs)
            {
                // Kerning between the parts comes back through Join where they share a line.
                Fragment part = new(piece.Style, whole.GlyphStarts[glyph]) { BreakBefore = glyph == 0 && whole.BreakBefore };
                part.Append(piece.Style.Piece(piece.Font, [shaped with { Kern = 0 }]), whole.GlyphStarts[glyph]);
                parts.Add(part);
                glyph++;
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

            // Decorations follow the primary font, so one span stays straight under fallback characters.
            ResolvedFont primary = style.Fonts.Primary;
            float scale = style.Size / primary.Font.UnitsPerEm;
            float baseline = y + line.Baseline + style.Shift;
            if (style.Underline)
            {
                canvas.FillRectangle(x + run.X, baseline - (primary.Font.UnderlinePosition * scale), run.Width, primary.Font.UnderlineThickness * scale, style.Color);
            }

            if (style.Strikethrough)
            {
                canvas.FillRectangle(x + run.X, baseline - (primary.Font.StrikeoutPosition * scale), run.Width, primary.Font.StrikeoutSize * scale, style.Color);
            }
        }

        // Consecutive runs of one hyperlink become a single link area covering the line height.
        for (int i = 0; i < line.Runs.Count; i++)
        {
            string? url = line.Runs[i].Style.Url;
            string? section = line.Runs[i].Style.Section;
            if (url is null && section is null)
            {
                continue;
            }

            int last = i;
            while (last + 1 < line.Runs.Count && line.Runs[last + 1].Style.Url == url && line.Runs[last + 1].Style.Section == section)
            {
                last++;
            }

            float left = line.Runs[i].X;
            float width = line.Runs[last].X + line.Runs[last].Width - left;
            if (url is not null)
            {
                canvas.AddLink(x + left, y, width, line.Height, url);
            }
            else
            {
                canvas.AddSectionLink(x + left, y, width, line.Height, section!);
            }

            i = last;
        }
    }

    /// <summary>Kerning, in font units, between two pieces that touch; 0 across styles or fonts.</summary>
    private static int Kerning(Piece? before, Piece after) =>
        before is not null && ReferenceEquals(before.Style, after.Style) && before.Font == after.Font && before.Glyphs.Length > 0 && after.Glyphs.Length > 0
            ? before.Font.Font.GetKerning(before.Glyphs[^1].Id, after.Glyphs[0].Id)
            : 0;

    private static float Points(Piece after, int kern) => kern * after.Style.Size / after.Font.Font.UnitsPerEm;

    /// <summary>
    /// Kerning, in points, where <paramref name="next"/> follows <paramref name="fragment"/> on the same line:
    /// across the spaces between them ("space T" pairs), or where they touch (after a hyphen, a soft hyphen,
    /// a zero-width space or a cut).
    /// </summary>
    private static float Join(Fragment fragment, Fragment next)
    {
        if (fragment.HardBreak || next.Pieces.Count == 0)
        {
            return 0;
        }

        float kern = 0;
        Piece? before = (fragment.Pieces.Count > 0 ? fragment.Pieces[^1] : null);
        foreach (Piece glue in fragment.Glue)
        {
            kern += Points(glue, Kerning(before, glue));
            before = glue;
        }

        return kern + Points(next.Pieces[0], Kerning(before, next.Pieces[0]));
    }

    /// <summary>Width a line ending after <paramref name="fragment"/> gains from its soft hyphen, kerning included.</summary>
    private static float HyphenWidth(Fragment fragment) =>
        fragment.HardBreak || fragment.Hyphen is not Piece hyphen
            ? 0
            : hyphen.Width + (fragment.Pieces.Count > 0 ? Points(hyphen, Kerning(fragment.Pieces[^1], hyphen)) : 0);

    /// <summary><paramref name="after"/> with the kerning against <paramref name="before"/> applied to its first glyph.</summary>
    private static Piece Kerned(Piece? before, Piece after)
    {
        int kern = before is null ? 0 : Kerning(before, after);
        if (kern == 0)
        {
            return after;
        }

        ShapedGlyph[] glyphs = [.. after.Glyphs];
        glyphs[0] = glyphs[0] with { Kern = kern };
        return after with { Glyphs = glyphs, Width = after.Width + Points(after, kern) };
    }

    private Line BuildLine(List<Fragment> fragments, int first, int end, bool atEnd, float available, float indent, float spacing)
    {
        bool paragraphEnd = atEnd || fragments[end - 1].HardBreak;
        Piece? hyphen = paragraphEnd ? null : fragments[end - 1].Hyphen;
        float natural = paragraphEnd ? 0 : HyphenWidth(fragments[end - 1]);
        int gaps = 0;
        for (int j = first; j < end; j++)
        {
            natural += fragments[j].Width;
            if (j < end - 1)
            {
                natural += fragments[j].GlueWidth + Join(fragments[j], fragments[j + 1]);
                gaps += fragments[j].GlueWidth > 0 ? 1 : 0;
            }
        }

        float extra = Justify && !paragraphEnd && gaps > 0 ? Math.Max(0, (available - natural) / gaps) : 0;

        // Glyphs left to place on the line: a new run reserves room for all of them, so its list never grows.
        int left = hyphen?.Glyphs.Length ?? 0;
        for (int j = first; j < end; j++)
        {
            left += fragments[j].GlyphCount;
            if (j < end - 1)
            {
                foreach (Piece glue in fragments[j].Glue)
                {
                    left += glue.Glyphs.Length;
                }
            }
        }

        List<Run> runs = [];
        float x = 0;
        bool split = false;
        void Add(Piece piece)
        {
            int count = left;
            left -= piece.Glyphs.Length;
            if (!split && runs.Count > 0 && ReferenceEquals(runs[^1].Style, piece.Style) && runs[^1].Font == piece.Font)
            {
                // The piece carries its kerning against the run's last glyph, so concatenating keeps the measured width.
                runs[^1].Glyphs.AddRange(piece.Glyphs);
                runs[^1].Width += piece.Width;
            }
            else
            {
                // Text shows kerning only between glyphs: kerning carried by the first glyph of a run moves the run.
                float lead = piece.Glyphs.Length > 0 ? Points(piece, piece.Glyphs[0].Kern) : 0;
                List<ShapedGlyph> glyphs = new(Math.Max(count, piece.Glyphs.Length));
                glyphs.AddRange(piece.Glyphs);
                runs.Add(new Run(piece.Style, piece.Font, x + lead) { Width = piece.Width - lead, Glyphs = glyphs });
            }

            split = false;
            x += piece.Width;
        }

        for (int j = first; j < end; j++)
        {
            for (int k = 0; k < fragments[j].Pieces.Count; k++)
            {
                // The first piece is kerned against what precedes it on the line: the spaces after the previous
                // fragment, or that fragment itself where they touch (break opportunity not taken).
                Piece piece = fragments[j].Pieces[k];
                Fragment? previous = k == 0 && j > first ? fragments[j - 1] : null;
                Add(previous is null ? piece : Kerned(previous.Glue.Count > 0 ? previous.Glue[^1] : (previous.Pieces.Count > 0 ? previous.Pieces[^1] : null), piece));
            }

            if (j < end - 1)
            {
                Piece? before = (fragments[j].Pieces.Count > 0 ? fragments[j].Pieces[^1] : null);
                foreach (Piece glue in fragments[j].Glue)
                {
                    Add(Kerned(before, glue));
                    before = glue;
                }

                if (extra > 0 && fragments[j].GlueWidth > 0)
                {
                    // Justification widens the gap without touching glyph advances: the next word starts a new run,
                    // and the run of the gap grows so its underline and background stay continuous.
                    x += extra;
                    runs[^1].Width += extra;
                    split = true;
                }
            }
        }

        if (hyphen is not null)
        {
            Add(Kerned((fragments[end - 1].Pieces.Count > 0 ? fragments[end - 1].Pieces[^1] : null), hyphen));
        }

        // The first style with the largest line height (the tie-break of MaxBy).
        ResolvedStyle tallest = runs.Count > 0 ? runs[0].Style : fragments[first].Style;
        for (int i = 1; i < runs.Count; i++)
        {
            if (runs[i].Style.LineHeight > tallest.LineHeight)
            {
                tallest = runs[i].Style;
            }
        }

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

    /// <summary>A place in the text: the span index and the UTF-16 offset in that span's text.</summary>
    private readonly record struct SourcePosition(int Span, int Char);

    /// <summary>Where a page resumes: a line start, and whether that line continues a paragraph (no indentation).</summary>
    private readonly record struct Resume(SourcePosition At, bool MidParagraph);

    /// <summary>A laid-out line; <see cref="Width"/> includes <see cref="Indent"/>. <see cref="Start"/> is where a page starting with it resumes.</summary>
    private sealed record Line(List<Run> Runs, float Width, float Height, float Baseline, float SpacingBefore, float Indent)
    {
        public Resume Start { get; init; }
    }

    /// <summary>
    /// The smallest unit of line breaking: glyphs that stay together, the spaces that follow them
    /// (dropped at the end of a line, widened by justification), and how the text continues.
    /// </summary>
    private sealed class Fragment(ResolvedStyle style, SourcePosition start)
    {
        public ResolvedStyle Style { get; private set; } = style;

        /// <summary>Where the fragment starts in the text (its first glyph, or the line feed of an empty line).</summary>
        public SourcePosition Start { get; } = start;

        public List<Piece> Pieces { get; } = new(1);

        /// <summary>Where each glyph of <see cref="Pieces"/> starts in the text, in order.</summary>
        public List<SourcePosition> GlyphStarts { get; } = [];

        public int GlyphCount => GlyphStarts.Count;

        public float Width { get; private set; }

        public List<Piece> Glue { get; } = new(1);

        public float GlueWidth { get; set; }

        /// <summary>Drawn only when the line breaks after this fragment (soft hyphen).</summary>
        public Piece? Hyphen { get; set; }

        /// <summary>A line feed follows: the line and the paragraph end here.</summary>
        public bool HardBreak { get; set; }

        /// <summary>
        /// First part of a word wider than any line, cut between glyphs as it is read: like a word cut by
        /// <see cref="SplitIntoGlyphs"/>, it starts a new line.
        /// </summary>
        public bool BreakBefore { get; set; }

        public void Append(Piece piece, ReadOnlySpan<SourcePosition> starts)
        {
            Pieces.Add(piece);
            GlyphStarts.AddRange(starts);
            Width += piece.Width;
            Style = piece.Style;
        }

        public void Append(Piece piece, SourcePosition start) => Append(piece, [start]);

        public void AppendGlue(Piece[] pieces)
        {
            // A line that ends here breaks at the space (UAX #14 LB7: no break before a space), not at a soft
            // hyphen just before it, so no hyphen is shown.
            Hyphen = null;
            foreach (Piece piece in pieces)
            {
                Glue.Add(piece);
                GlueWidth += piece.Width;
            }
        }
    }

    /// <summary>
    /// Turns spans into fragments, lazily from a position in the text: <see cref="Has"/> reads only as
    /// far as the line breaker asks. A word may cross spans, so it can mix styles and fonts. A word
    /// wider than any line is cut between glyphs as it is read, so a text without break opportunities
    /// also costs only what is laid out.
    /// </summary>
    private sealed class Tokenizer(List<(string Text, ResolvedStyle Style)> spans, SourcePosition start, float width)
    {
        /// <summary>Length (UTF-16) at which a growing word is first measured against the line width; doubled after each check.</summary>
        private const int FirstCheck = 64;

        /// <summary>Characters shaped at a time once a word is known to be wider than any line.</summary>
        private const int Chunk = 64;

        // The characters of the word being read, not shaped yet, and where each starts in the text.
        private readonly List<char> pending = [];
        private readonly List<SourcePosition> pendingStarts = [];
        private Fragment? word;
        private ResolvedStyle style = null!;
        private int span = start.Span;
        private int index = start.Char;
        private bool done;
        private int check = FirstCheck;

        /// <summary>True while the current word is wider than any line: its glyphs become fragments as they are read.</summary>
        private bool cutting;

        /// <summary>True once the first glyph of the word being cut was added (it starts a new line).</summary>
        private bool cutStarted;

        /// <summary>True when a fragment was added since the last line feed: leading spaces are dropped.</summary>
        private bool lineOpen;

        /// <summary>A hyphen inside a word was just added: whether the word ends after it depends on the next character.</summary>
        private char hyphenEnd;

        public List<Fragment> Fragments { get; } = [];

        /// <summary>
        /// True when fragment <paramref name="i"/> exists. It is then final: the text is read until the
        /// fragment after it exists too, or to the end.
        /// </summary>
        public bool Has(int i)
        {
            while (!done && Fragments.Count <= i + 1)
            {
                Step();
            }

            return Fragments.Count > i;
        }

        private void Step()
        {
            if (span >= spans.Count)
            {
                CloseWord(null);
                done = true;
                return;
            }

            (string text, ResolvedStyle spanStyle) = spans[span];
            style = spanStyle;
            if (index >= text.Length)
            {
                ShapePending();
                span++;
                index = 0;
                return;
            }

            Add(text[index], new SourcePosition(span, index));
            index++;
        }

        private void Add(char c, SourcePosition at)
        {
            if (hyphenEnd != '\0')
            {
                // UAX #14 LB25 (HY x NU): no break between a hyphen-minus and a digit, as in "(-12345)" or "2020-2021".
                if (hyphenEnd != '-' || !char.IsDigit(c))
                {
                    CloseWord(null);
                }

                hyphenEnd = '\0';
            }

            switch (c)
            {
                case '\n':
                    CloseWord(null);
                    if (lineOpen)
                    {
                        Fragments[^1].HardBreak = true;
                    }
                    else
                    {
                        Fragments.Add(new Fragment(style, at) { HardBreak = true });
                    }

                    lineOpen = false;
                    break;
                case '\r':
                    break;
                case '­':
                    // Invisible and never extracted; a break opportunity that shows a hyphen when taken.
                    CloseWord(style.Hyphen);
                    break;
                case '​':
                    CloseWord(null);
                    break;
                case '-' or '‐':
                    // A break opportunity after a hyphen inside a word, decided by the character that follows.
                    if (pending.Count > 0 || word is not null || cutting)
                    {
                        hyphenEnd = c;
                    }

                    Append(c, at);
                    break;
                case ' ' or ' ' or ' ':
                    Append(c, at);
                    break;
                default:
                    if (char.IsWhiteSpace(c))
                    {
                        CloseWord(null);
                        if (lineOpen)
                        {
                            Fragments[^1].AppendGlue(style.Space);
                        }
                    }
                    else
                    {
                        Append(c, at);
                    }

                    break;
            }
        }

        private void Append(char c, SourcePosition at)
        {
            pending.Add(c);
            pendingStarts.Add(at);
            if (char.IsHighSurrogate(c))
            {
                return;
            }

            if (cutting && pending.Count >= Chunk)
            {
                ShapePending();
            }
            else if (!cutting && pending.Count >= check)
            {
                // Measured at doubling lengths, so a long word is shaped a bounded number of times.
                check *= 2;
                float measured = word?.Width ?? 0;
                foreach (Piece piece in style.Shape(CollectionsMarshal.AsSpan(pending)))
                {
                    measured += piece.Width;
                }

                if (measured > width + Epsilon)
                {
                    cutting = true;
                    ShapePending();
                }
            }
        }

        private void ShapePending()
        {
            if (pending.Count == 0)
            {
                return;
            }

            ReadOnlySpan<char> chars = CollectionsMarshal.AsSpan(pending);
            Piece[] pieces = style.Shape(chars);

            // One start per glyph: the low half of a surrogate pair has none.
            List<SourcePosition> starts = pendingStarts;
            if (chars.ContainsAnyInRange('\uD800', '\uDFFF'))
            {
                starts = [];
                for (int i = 0; i < chars.Length; i += char.IsSurrogatePair(chars[i], i + 1 < chars.Length ? chars[i + 1] : '\0') ? 2 : 1)
                {
                    starts.Add(pendingStarts[i]);
                }
            }

            if (cutting)
            {
                Cut(pieces, starts);
            }
            else
            {
                word ??= new Fragment(style, starts[0]);
                int glyph = 0;
                foreach (Piece piece in pieces)
                {
                    word.Append(piece, CollectionsMarshal.AsSpan(starts).Slice(glyph, piece.Glyphs.Length));
                    glyph += piece.Glyphs.Length;
                }
            }

            pending.Clear();
            pendingStarts.Clear();
        }

        /// <summary>Adds the glyphs of a word wider than any line as one fragment each, after the part of the word read before.</summary>
        private void Cut(Piece[] pieces, List<SourcePosition> starts)
        {
            if (word is not null)
            {
                word.BreakBefore = !cutStarted;
                cutStarted = true;
                Fragments.Add(word);
                SplitIntoGlyphs(Fragments, Fragments.Count - 1);
                word = null;
            }

            bool first = !cutStarted;
            cutStarted = true;
            int glyph = 0;
            foreach (Piece piece in pieces)
            {
                foreach (ShapedGlyph shaped in piece.Glyphs)
                {
                    Fragment part = new(piece.Style, starts[glyph]) { BreakBefore = first };
                    part.Append(piece.Style.Piece(piece.Font, [shaped with { Kern = 0 }]), starts[glyph]);
                    Fragments.Add(part);
                    first = false;
                    glyph++;
                }
            }

            lineOpen = true;
        }

        private void CloseWord(Piece? hyphen)
        {
            ShapePending();
            check = FirstCheck;
            if (cutting)
            {
                cutting = false;
                cutStarted = false;
                Fragments[^1].Hyphen = hyphen;
                return;
            }

            if (word is null)
            {
                return;
            }

            word.Hyphen = hyphen;
            Fragments.Add(word);
            word = null;
            lineOpen = true;
        }
    }

    public override void Reset()
    {
        resume = default;
        cache = null;
    }

    // The layout cache is keyed on the resume position, so the position is the whole pagination state.
    public override object? SaveState() => resume;

    public override void RestoreState(object? state) => resume = (Resume)state!;
}
