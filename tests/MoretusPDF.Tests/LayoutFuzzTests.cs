using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using PageSize = MoretusPDF.Infrastructure.PageSize;

namespace MoretusPDF.Tests;

/// <summary>
/// Property-based layout fuzzing: documents built from seeded random combinations of the public
/// API must either render or throw <see cref="DocumentLayoutException"/>; rendered ones must keep
/// every token exactly once, keep every glyph on the page, be byte-identical when regenerated and
/// pass <see cref="PdfValidation"/>. Reproduce one seed with MORETUS_FUZZ_SEEDS=123 (comma
/// separated); run more with MORETUS_FUZZ_COUNT=5000.
/// </summary>
public sealed class LayoutFuzzTests
{
    private const int DefaultSeeds = 500;

    [Fact]
    public void Random_layouts_keep_every_token_once_on_the_page_and_render_deterministically()
    {
        IReadOnlyList<int> seeds = Seeds();
        ConcurrentDictionary<int, string> failures = [];
        int rendered = 0;
        Parallel.ForEach(seeds, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, seed =>
        {
            Task<bool> run = Task.Run(() => RunSeed(seed));
            try
            {
                if (!run.Wait(TimeSpan.FromMinutes(2)))
                {
                    failures[seed] = "timed out after 2 minutes (layout does not converge?)";
                }
                else if (run.Result)
                {
                    Interlocked.Increment(ref rendered);
                }
            }
            catch (AggregateException exception)
            {
                failures[seed] = exception.InnerException!.ToString();
            }
        });

        Assert.True(failures.IsEmpty, $"{failures.Count} failing seed(s): {string.Join(", ", failures.Keys.Order())}. Reproduce with MORETUS_FUZZ_SEEDS=<seed>.\n\n"
            + string.Join("\n\n", failures.OrderBy(f => f.Key).Take(5).Select(f => $"seed {f.Key}: {f.Value}")));

        // The generator must mostly produce documents that render, or the invariants test nothing.
        Assert.True(rendered >= seeds.Count * 0.7, $"only {rendered} of {seeds.Count} seeds rendered");
    }

    [Fact]
    public void Generator_is_deterministic_and_covers_every_element()
    {
        FuzzDocument first = new(7);
        FuzzDocument second = new(7);
        Assert.Equal(first.Describe(), second.Describe());

        HashSet<string> kinds = [.. Enumerable.Range(1, 200).SelectMany(seed => new FuzzDocument(seed).Kinds)];
        string[] expected =
        [
            "Column", "Row", "Table", "TableHeader", "ColumnSpan", "Text", "Spans", "PageNumber", "TotalPages", "Padding", "Border", "Background", "Align", "Height", "MaxHeight", "MinHeight", "Width", "Image", "LineHorizontal", "LineVertical", "Layers", "ScaleToFit", "Header", "Footer",

            // Layout track
            "PageBreak", "AutoItem", "RowSpan", "TableFooter", "Rotate", "Flip", "Scale", "ShowEntire", "EnsureSpace", "ShowIf", "Extend", "AspectRatio",

            // Typography track
            "Justify", "ParagraphSpacing", "Indentation", "Underline", "Strikethrough", "SpanBackground", "LetterSpacing", "Superscript", "Subscript", "HyperlinkSpan", "Hyperlink", "PageNumberFormat", "BreakCharacters", "LongWord",

            // Images track
            "Jpeg", "SharedImage", "TranslucentText", "TranslucentFill",
        ];
        Assert.Empty(expected.Except(kinds));
    }

    /// <summary>
    /// Found by the fuzzer (seeds 225, 261): alignment draws a paragraph at its measured width, the
    /// widest line of the page; breaking the paragraph again at that width moved words of later
    /// lines, so the next page resumed at the wrong line and words were printed twice or lost.
    /// </summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void Aligned_paragraph_spanning_pages_prints_every_word_once(float alignment)
    {
        string[] words = [.. Enumerable.Range(0, 400).Select(i => $"W{i:D3}" + new string('x', (i * 7) % 11))];
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Margin(30);
            page.DefaultTextStyle(x => x.FontFamily("Roboto").FontSize(11));
            IContainer content = page.Content();
            content = alignment switch
            {
                0f => content.AlignLeft(),
                0.5f => content.AlignCenter().AlignMiddle(),
                _ => content.AlignRight().AlignBottom(),
            };
            content.Text(string.Join(' ', words));
        })).GeneratePdf();
        Assets.Save($"fuzz-regression-aligned-paragraph-{alignment}.pdf", pdf);

        IReadOnlyList<string> pages = Pdf.PageTexts(pdf);
        Assert.True(pages.Count >= 2);
        string all = string.Concat(pages);
        Assert.All(words, word => Assert.Single(System.Text.RegularExpressions.Regex.Matches(all, word + "(?!x)")));
    }

    /// <summary>
    /// Found by the fuzzer (seed 2588): a column shrunk to its widest item by alignment re-measured
    /// a paragraph at that narrower width while drawing it, so the paragraph resumed the next page
    /// at a line number of another layout. Pages now resume at a position in the text.
    /// </summary>
    [Fact]
    public void Paragraph_in_a_shrunk_column_resumes_at_the_right_word()
    {
        string[] words = [.. Enumerable.Range(0, 500).Select(i => $"W{i:D3}" + new string('x', (i * 5) % 9))];
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Margin(30);
            page.DefaultTextStyle(x => x.FontFamily("Roboto").FontSize(10));
            page.Content().AlignCenter().Column(column =>
            {
                column.Item().Text(string.Join(' ', words));
                column.Item().Text("fin");
            });
        })).GeneratePdf();
        Assets.Save("fuzz-regression-shrunk-column.pdf", pdf);

        string all = string.Concat(Pdf.PageTexts(pdf));
        Assert.Equal(string.Concat(words) + "fin", all.Replace(" ", string.Empty, StringComparison.Ordinal));
    }

    /// <summary>
    /// Found by the fuzzer (seed 225): in a column narrower than one glyph, a paragraph measured
    /// wider than the space it was given, and was drawn at that wider width with other line breaks.
    /// A glyph wider than its box now does not fit at all (as in QuestPDF), so such a column is a
    /// layout error; a column narrower than every word but wider than every glyph keeps each letter
    /// once, in order, inside the column.
    /// </summary>
    [Theory]
    [InlineData(0.5f)]
    [InlineData(14f)]
    public void Paragraph_narrower_than_its_words_keeps_every_letter_once_in_order(float width)
    {
        const string Source = "KAAAAX naive KAAABX KAAACX la KAAADX KAAAEX KAAAFX oeuvre KAAAGX";
        string text = string.Join(' ', Enumerable.Repeat(Source, 4));
        Document document = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Margin(30);
            page.DefaultTextStyle(x => x.FontFamily("Roboto").FontSize(14));
            page.Content().Row(row =>
            {
                row.ConstantItem(width).AlignLeft().AlignMiddle().Text(text);
                row.RelativeItem().Text("à droite");
            });
        }));
        if (width < 1)
        {
            Assert.Throws<DocumentLayoutException>(() => document.GeneratePdf());
            return;
        }

        byte[] pdf = document.GeneratePdf();
        Assets.Save($"fuzz-regression-narrow-column-{width}.pdf", pdf);

        List<UglyToad.PdfPig.Content.Letter> column = [.. Pdf.Letters(pdf).Where(l => l.StartBaseLine.X < 30 + width)];
        Assert.All(column, l => Assert.True(l.EndBaseLine.X <= 30 + width + 0.01, $"'{l.Value}' ends at {l.EndBaseLine.X}"));
        Assert.Equal(text.Replace(" ", string.Empty, StringComparison.Ordinal), string.Concat(column.Select(l => l.Value)).Replace(" ", string.Empty, StringComparison.Ordinal));
    }

    /// <summary>
    /// Found by the fuzzer (seed 2274): Height(195) then MaxHeight(76) on the same container planned
    /// 76 pt, below its own minimum, so drawing it at its plan wrapped and the text vanished.
    /// </summary>
    [Fact]
    public void Minimum_height_above_maximum_keeps_the_content()
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Margin(30);
            page.DefaultTextStyle(x => x.FontFamily("Roboto").FontSize(12));
            page.Content().Column(column =>
            {
                column.Item().Text("avant");
                column.Item().AlignRight().AlignBottom().Height(195).MaxHeight(76).Text("contenu contraint");
                column.Item().Text("après");
            });
        })).GeneratePdf();
        Assets.Save("fuzz-regression-min-above-max.pdf", pdf);

        string text = Pdf.PageTexts(pdf).Single();
        Assert.Contains("contenu contraint", text, StringComparison.Ordinal);
        UglyToad.PdfPig.Content.Letter before = Pdf.Letters(pdf).First(l => l.Value == "v");
        UglyToad.PdfPig.Content.Letter after = Pdf.Letters(pdf).First(l => l.Value == "è");
        Assert.InRange(before.StartBaseLine.Y - after.StartBaseLine.Y, 195, 230); // the minimum height wins
    }

    /// <summary>Runs one seed; true when it rendered, false when it threw DocumentLayoutException.</summary>
    private static bool RunSeed(int seed)
    {
        FuzzDocument fuzz = new(seed);
        byte[] pdf;
        try
        {
            pdf = fuzz.Build().GeneratePdf();
        }
        catch (DocumentLayoutException)
        {
            return false;
        }

        Assert.Equal(pdf, new FuzzDocument(seed).Build().GeneratePdf());
        Assets.Save($"fuzz-{seed:D4}.pdf", pdf);

        // Each text element has its own colour, so every upper-case letter (tokens are the only
        // upper-case text) is attributed to the element that drew it.
        Dictionary<int, StringBuilder> drawn = [];
        using PdfDocument document = PdfDocument.Open(pdf);
        foreach (Page page in document.GetPages())
        {
            foreach (Letter letter in page.Letters.Where(l => !string.IsNullOrWhiteSpace(l.Value)))
            {
                PdfRectangle box = letter.BoundingBox;
                bool inside = box.Left >= -0.5 && box.Bottom >= -0.5 && box.Right <= page.Width + 0.5 && box.Top <= page.Height + 0.5;
                Assert.True(inside, $"glyph '{letter.Value}' at {box} outside page {page.Number} ({page.Width} x {page.Height})");
                if (letter.Value.Any(char.IsAsciiLetterUpper))
                {
                    (double r, double g, double b) = letter.Color.ToRGBValues();
                    int element = FuzzDocument.ElementOf((int)Math.Round(r * 255), (int)Math.Round(g * 255), (int)Math.Round(b * 255));
                    Assert.True(element >= 0, $"upper-case '{letter.Value}' on page {page.Number} drawn in a colour of no text element");
                    (drawn.TryGetValue(element, out StringBuilder? text) ? text : drawn[element] = new StringBuilder()).Append(letter.Value);
                }
            }
        }

        // Per element, in drawing order across pages: exactly its tokens, each once, none lost.
        for (int element = 0; element < fuzz.TextTokens.Count; element++)
        {
            string expected = string.Concat(fuzz.TextTokens[element]);
            string actual = drawn.TryGetValue(element, out StringBuilder? text) ? text.ToString() : string.Empty;
            Assert.True(expected == actual, $"text element {element} drew \"{actual}\" instead of \"{expected}\"\npages:\n{string.Join("\n---\n", document.GetPages().Select(p => p.Text))}\ndocument:\n{fuzz.Describe()}");
        }

        return true;
    }

    private static IReadOnlyList<int> Seeds()
    {
        if (Environment.GetEnvironmentVariable("MORETUS_FUZZ_SEEDS") is { Length: > 0 } list)
        {
            return [.. list.Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture))];
        }

        int count = int.TryParse(Environment.GetEnvironmentVariable("MORETUS_FUZZ_COUNT"), CultureInfo.InvariantCulture, out int value) ? value : DefaultSeeds;
        return [.. Enumerable.Range(1, count)];
    }
}

/// <summary>
/// A random document for one seed. Every random choice is made in the constructor, so composing
/// the document again (for the byte-identical check) rebuilds exactly the same tree.
/// </summary>
internal sealed class FuzzDocument
{
    private static readonly string[] Palette = [Colors.Black, Colors.Grey.Darken2, Colors.Blue.Darken2, Colors.Red.Medium, Colors.Green.Darken2, "#7B1FA2"];
    private static readonly string[] Filler = ["de", "la", "vol", "passager", "siège", "départ", "été", "œuvre", "naïve", "über", "and", "the"];

    // Break opportunities of the typography track: soft hyphen, hyphens, zero-width space, no-break spaces, LB25.
    private static readonly string[] Breaking = ["porte\u00ADmanteau", "rendez-vous", "zéro\u200Blargeur", "2020-2021", "(-12345)", "non\u00A0sécable", "trait\u2010d'union"];
    private static readonly byte[] Logo = Assets.Read("Images/logo-rgba.png");
    private static readonly byte[] Palette2 = Assets.Read("Images/palette-2bit.png");
    private static readonly byte[] Jpeg = Assets.Read("Images/jpeg-rgb-progressive.jpg");
    private static readonly Image Shared = MoretusPDF.Infrastructure.Image.FromBinaryData(Assets.Read("Images/png-rgba-16-adam7.png"));

    private readonly Random random;
    private readonly List<string> tokens = [];
    private readonly List<List<string>> textTokens = [];
    private readonly HashSet<string> kinds = [];
    private readonly StringBuilder description = new();
    private readonly Action<PageDescriptor> page;
    private int nodes;

    public FuzzDocument(int seed)
    {
        random = new Random(seed);
        page = Page();
    }

    /// <summary>Upper-case tokens placed once in the content, in generation order.</summary>
    public IReadOnlyList<string> Tokens => tokens;

    /// <summary>Tokens of each text element, indexed by element (see <see cref="ElementOf"/>).</summary>
    public IReadOnlyList<IReadOnlyList<string>> TextTokens => textTokens;

    public IReadOnlyCollection<string> Kinds => kinds;

    public string Describe() => description.ToString();

    /// <summary>The element whose colour is (r, g, b), or -1.</summary>
    public static int ElementOf(int r, int g, int b) => b == 0x40 ? r + (g * 256) : -1;

    public Document Build() => Document.Create(container => container.Page(page));

    private Action<PageDescriptor> Page()
    {
        PageSize size = Pick([PageSizes.A4, PageSizes.A5, PageSizes.A5.Landscape(), PageSizes.Letter, new PageSize(Range(150, 700), Range(150, 900))]);
        float margin = Range(10, 50);
        float fontSize = Range(6, 16);
        Action<IContainer>? header = Chance(0.4) ? Decoration("Header", pageNumber: false) : null;
        Action<IContainer>? footer = Chance(0.4) ? Decoration("Footer", pageNumber: true) : null;
        Action<IContainer> content = Node(0);
        Note($"page {size} margin {margin} font {fontSize}");
        return page =>
        {
            page.Size(size);
            page.Margin(margin);
            page.DefaultTextStyle(x => x.FontFamily("Roboto").FontSize(fontSize));
            header?.Invoke(page.Header());
            content(page.Content());
            footer?.Invoke(page.Footer());
        };
    }

    /// <summary>Lower-case text, repeated on every page, so it carries no token.</summary>
    private Action<IContainer> Decoration(string kind, bool pageNumber)
    {
        kinds.Add(kind);
        string label = string.Join(' ', Enumerable.Range(0, Int(1, 4)).Select(_ => Pick(Filler)));
        float size = Range(6, 10);
        return container => container.PaddingVertical(2).Text(text =>
        {
            text.Span(label).FontSize(size);
            if (pageNumber)
            {
                text.Span(" page ").FontSize(size);
                text.CurrentPageNumber().FontSize(size);
                text.Span(" / ").FontSize(size);
                text.TotalPages().FontSize(size);
            }
        });
    }

    private Action<IContainer> Node(int depth)
    {
        nodes++;
        bool leaf = depth >= 4 || nodes > 60 || Chance(depth * 0.18);
        int choice = leaf ? Int(0, 4) : Int(0, 20);
        return choice switch
        {
            0 or 1 => Text(),
            2 => Image(),
            3 => Line(),
            4 or 5 or 6 => Column(depth),
            7 or 8 => Row(depth),
            9 or 10 => Table(depth),
            11 => Layers(depth),
            _ => Decorated(depth),
        };
    }

    private Action<IContainer> Decorated(int depth)
    {
        Action<IContainer> child = Node(depth + 1);
        int which = Int(0, 27);
        float a = Range(0, 20);
        float b = Range(10, 260);
        string colour = Pick(Palette);
        Note($"decorator {which} {a} {b} {colour}");
        Func<IContainer, IContainer> modifier = which switch
        {
            0 => Kind("Padding", c => c.Padding(a)),
            1 => Kind("Padding", c => c.PaddingHorizontal(a).PaddingTop(a / 2)),
            2 => Kind("Border", c => c.Border(a / 8).BorderColor(colour)),
            3 => Kind("Background", c => c.Background(colour == Colors.Black ? Colors.Grey.Lighten3 : Colors.Blue.Lighten4)),
            4 => Kind("Align", c => c.AlignCenter()),
            5 => Kind("Align", c => c.AlignRight().AlignBottom()),
            6 => Kind("Align", c => c.AlignLeft().AlignMiddle()),
            7 => Kind("Height", c => c.Height(b)),
            8 => Kind("MaxHeight", c => c.MaxHeight(b)),
            9 => Kind("MinHeight", c => c.MinHeight(b / 2)),
            10 => Kind("Width", c => c.Width(b)),
            11 => Kind("ScaleToFit", c => c.Height(b).ScaleToFit()),
            12 => Kind("Border", c => c.BorderBottom(a / 10).BorderLeft(a / 10)),
            13 => Kind("Padding", c => c.PaddingVertical(a).DefaultTextStyle(x => x.FontColor(colour))),
            14 => Kind("Rotate", c => c.RotateRight()),
            15 => Kind("Rotate", c => c.RotateLeft()),
            16 => Kind("Flip", c => c.FlipHorizontal()),
            17 => Kind("Flip", c => c.FlipVertical()),
            18 => Kind("Scale", c => c.Scale(0.6f + (a / 25))),
            19 => Kind("ShowEntire", c => c.ShowEntire()),
            20 => Kind("EnsureSpace", c => c.EnsureSpace(b)),
            21 => Kind("ShowIf", c => c.ShowIf(true)),
            22 => Kind("Extend", c => c.ExtendHorizontal()),
            23 => Kind("AspectRatio", c => c.AspectRatio(0.5f + (a / 10))),
            24 => Kind("Hyperlink", c => c.Hyperlink($"https://example.org/fuzz/{nodes}")),
            25 => Kind("TranslucentFill", c => c.Background("#40" + colour.TrimStart('#'))),
            _ => Kind("TranslucentFill", c => c.Border(a / 8).BorderColor("#80" + colour.TrimStart('#'))),
        };
        return container => child(modifier(container));
    }

    private Func<IContainer, IContainer> Kind(string kind, Func<IContainer, IContainer> modifier)
    {
        kinds.Add(kind);
        return modifier;
    }

    private Action<IContainer> Text()
    {
        List<string> own = [];
        string colour = string.Create(CultureInfo.InvariantCulture, $"#{textTokens.Count % 256:X2}{textTokens.Count / 256:X2}40");
        if (Chance(0.15))
        {
            // Partial alpha: the RGB still identifies the element (ExtGState opacity around the text).
            kinds.Add("TranslucentText");
            colour = "#B3" + colour.TrimStart('#');
        }

        textTokens.Add(own);
        float? size = Chance(0.5) ? Range(5, 20) : null;
        float? lineHeight = Chance(0.3) ? Range(0.8f, 2f) : null;
        int align = Int(0, 4);
        float paragraphSpacing = Chance(0.2) ? Range(0, 12) : 0;
        float indentation = Chance(0.2) ? Range(0, 30) : 0;
        if (align == 3)
        {
            kinds.Add("Justify");
        }

        if (paragraphSpacing > 0)
        {
            kinds.Add("ParagraphSpacing");
        }

        if (indentation > 0)
        {
            kinds.Add("Indentation");
        }

        if (Chance(0.5))
        {
            kinds.Add("Text");
            string words = Words(own);
            bool bold = Chance(0.3);
            Note($"text '{words}'");
            return container =>
            {
                TextBlockDescriptor text = container.Text(words).Bold(bold).LineHeight(lineHeight).FontColor(colour);
                _ = size is float value ? text.FontSize(value) : text;
                _ = align switch
                {
                    0 => text.AlignLeft(),
                    1 => text.AlignCenter(),
                    2 => text.AlignRight(),
                    _ => text.Justify(),
                };
                text.ParagraphSpacing(paragraphSpacing).ParagraphFirstLineIndentation(indentation);
            };
        }

        kinds.Add("Spans");
        List<Action<TextDescriptor>> spans = [];
        for (int i = Int(1, 6); i > 0; i--)
        {
            string words = Words(own);
            int style = Int(0, 17);
            float spanSize = Range(6, 18);
            float spacing = Range(-0.05f, 0.25f);
            string url = $"https://example.org/span/{tokens.Count}?q=é";
            Note($"span {style} '{words}'");
            spans.Add(style switch
            {
                0 => t => t.Span(words).Bold(),
                1 => t => t.Span(words).Italic(),
                2 => t => t.Line(words).FontSize(spanSize),
                3 => t =>
                {
                    t.Span(words);
                    t.EmptyLine();
                },
                4 => Kind("PageNumber", t =>
                {
                    t.Span(words + " ");
                    t.CurrentPageNumber().FontSize(spanSize);
                }),
                5 => Kind("TotalPages", t =>
                {
                    t.TotalPages();
                    t.Span(" " + words);
                }),
                6 => Kind("Underline", t => t.Span(words + " ").Underline()),
                7 => Kind("Strikethrough", t => t.Span(words + " ").Strikethrough()),
                8 => Kind("SpanBackground", t => t.Span(words + " ").BackgroundColor(Colors.Yellow.Lighten3)),
                9 => Kind("LetterSpacing", t => t.Span(words + " ").LetterSpacing(spacing)),
                10 => Kind("Superscript", t => t.Span(words).Superscript()),
                11 => Kind("Subscript", t => t.Span(words + " ").Subscript()),
                12 => Kind("HyperlinkSpan", t => t.Hyperlink(words + " ", url).Underline()),
                13 => Kind("PageNumberFormat", t =>
                {
                    t.Span(words + " ");
                    t.CurrentPageNumber().Format(n => n is int value && value % 2 == 0 ? $"p.{value}" : null);
                    t.Span(" ");
                }),
                _ => t => t.Span(words + " "),
            });
        }

        return container => container.Text(text =>
        {
            if (align == 1)
            {
                text.AlignCenter();
            }
            else if (align == 2)
            {
                text.AlignRight();
            }
            else if (align == 3)
            {
                text.Justify();
            }

            text.ParagraphSpacing(paragraphSpacing);
            text.ParagraphFirstLineIndentation(indentation);

            text.DefaultTextStyle(x => (size is float value ? x.FontSize(value) : x).LineHeight(lineHeight).FontColor(colour));

            spans.ForEach(span => span(text));
        });
    }

    private Action<TextDescriptor> Kind(string kind, Action<TextDescriptor> span)
    {
        kinds.Add(kind);
        return span;
    }

    private Action<IContainer> Image()
    {
        kinds.Add("Image");
        int source = Int(0, 4);
        kinds.Add(source switch { 2 => "Jpeg", 3 => "SharedImage", _ => "Image" });
        byte[] image = source switch { 0 => Logo, 2 => Jpeg, _ => Palette2 };
        int fit = Int(0, 4);
        float box = Range(10, 120);
        Note($"image {fit} {box}");
        return container =>
        {
            // FitWidth fills the width, so its box limits the width; the other modes fill a height.
            IContainer sized = fit == 0 ? container.Width(box * 2) : container.Height(box);
            ImageDescriptor descriptor = source == 3 ? sized.Image(Shared) : sized.Image(image);
            _ = fit switch
            {
                0 => descriptor.FitWidth(),
                1 => descriptor.FitHeight(),
                2 => descriptor.FitArea(),
                _ => descriptor.FitUnproportionally(),
            };
        };
    }

    private Action<IContainer> Line()
    {
        bool horizontal = Chance(0.6);
        kinds.Add(horizontal ? "LineHorizontal" : "LineVertical");
        float thickness = Range(0.25f, 4);
        string colour = Pick(Palette);
        float height = Range(5, 40);
        Note($"line {horizontal} {thickness} {height}");
        return horizontal
            ? container => container.LineHorizontal(thickness).LineColor(colour)
            : container => container.Height(height).LineVertical(thickness).LineColor(colour);
    }

    private Action<IContainer> Column(int depth)
    {
        kinds.Add("Column");
        float spacing = Chance(0.5) ? Range(0, 15) : 0;
        List<Action<IContainer>> items = [.. Enumerable.Range(0, Int(1, 7)).Select(_ => Node(depth + 1))];
        if (items.Count > 1 && Chance(0.15))
        {
            kinds.Add("PageBreak");
            items.Insert(Int(1, items.Count), container => container.PageBreak());
        }

        Note($"column {items.Count} {spacing}");
        return container => container.Column(column =>
        {
            column.Spacing(spacing);
            items.ForEach(item => item(column.Item()));
        });
    }

    private Action<IContainer> Row(int depth)
    {
        kinds.Add("Row");
        float spacing = Chance(0.5) ? Range(0, 12) : 0;
        // Size 0 marks an AutoItem (as wide as its content).
        List<(bool Relative, float Size, Action<IContainer> Content)> items = [.. Enumerable.Range(0, Int(1, 5)).Select(_ => Int(0, 10) switch
        {
            < 6 => (true, Range(0.5f, 3), Node(depth + 1)),
            < 8 => (false, Range(20, 160), Node(depth + 1)),
            _ => (false, 0f, Node(depth + 1)),
        })];
        if (items.Exists(i => !i.Relative && i.Size == 0))
        {
            kinds.Add("AutoItem");
        }

        Note($"row [{string.Join(", ", items.Select(i => i.Relative ? $"{i.Size}*" : $"{i.Size}pt"))}] spacing {spacing}");
        return container => container.Row(row =>
        {
            row.Spacing(spacing);
            foreach ((bool relative, float size, Action<IContainer> content) in items)
            {
                content(relative ? row.RelativeItem(size) : size == 0 ? row.AutoItem() : row.ConstantItem(size));
            }
        });
    }

    private Action<IContainer> Table(int depth)
    {
        kinds.Add("Table");
        List<(bool Relative, float Size)> columns = [.. Enumerable.Range(0, Int(1, 6)).Select(_ => Chance(0.7) ? (true, Range(0.5f, 3)) : (false, Range(20, 120)))];
        List<string> header = Chance(0.5) ? [.. columns.Select(_ => Pick(Filler))] : [];
        if (header.Count > 0)
        {
            kinds.Add("TableHeader");
        }

        List<string> footer = Chance(0.25) ? [.. columns.Select(_ => Pick(Filler))] : [];
        if (footer.Count > 0)
        {
            kinds.Add("TableFooter");
        }

        List<(uint Span, uint Rows, Action<IContainer> Content)> cells = [];
        for (int i = Int(1, 16); i > 0; i--)
        {
            uint span = Chance(0.2) ? (uint)Int(2, 4) : 1;
            uint rows = Chance(0.15) ? (uint)Int(2, 4) : 1;
            if (span > 1)
            {
                kinds.Add("ColumnSpan");
            }

            if (rows > 1)
            {
                kinds.Add("RowSpan");
            }

            cells.Add((span, rows, Node(depth + 1)));
        }

        Note($"table columns [{string.Join(", ", columns.Select(c => c.Relative ? $"{c.Size}*" : $"{c.Size}pt"))}] header {header.Count} cells [{string.Join(", ", cells.Select(c => c.Span))}]");
        return container => container.Table(table =>
        {
            table.ColumnsDefinition(definition =>
            {
                foreach ((bool relative, float size) in columns)
                {
                    if (relative)
                    {
                        definition.RelativeColumn(size);
                    }
                    else
                    {
                        definition.ConstantColumn(size);
                    }
                }
            });
            if (header.Count > 0)
            {
                table.Header(cell => header.ForEach(title => cell.Cell().Background(Colors.Grey.Lighten3).Padding(2).Text(title)));
            }

            if (footer.Count > 0)
            {
                table.Footer(cell => footer.ForEach(title => cell.Cell().BorderTop(0.5f).Padding(2).Text(title)));
            }

            foreach ((uint span, uint rows, Action<IContainer> content) in cells)
            {
                content(table.Cell().ColumnSpan(span).RowSpan(rows).BorderBottom(0.5f).Padding(1));
            }
        });
    }

    private Action<IContainer> Layers(int depth)
    {
        kinds.Add("Layers");
        string watermark = Pick(Filler);
        float size = Range(10, 40);
        Action<IContainer> primary = Node(depth + 1);
        bool before = Chance(0.5);
        Note($"layers {watermark} {before}");
        return container => container.Layers(layers =>
        {
            if (before)
            {
                layers.Layer().AlignCenter().AlignMiddle().Text(watermark).FontSize(size).FontColor(Colors.Grey.Lighten2);
            }

            primary(layers.PrimaryLayer());
            if (!before)
            {
                layers.Layer().AlignRight().Text(watermark).FontColor(Colors.Grey.Medium);
            }
        });
    }

    /// <summary>Lower-case filler words around upper-case tokens such as KABCDX, recorded in <paramref name="own"/>.</summary>
    private string Words(List<string> own)
    {
        List<string> words = [];
        for (int i = Int(1, 12); i > 0; i--)
        {
            if (Chance(0.08))
            {
                kinds.Add("BreakCharacters");
                words.Add(Pick(Breaking));
            }
            else if (Chance(0.02))
            {
                // A word wider than most lines, around a token: cut between glyphs as it is read.
                kinds.Add("LongWord");
                string token = "K" + string.Concat(tokens.Count.ToString("D4", CultureInfo.InvariantCulture).Select(d => (char)('A' + (d - '0')))) + "X";
                tokens.Add(token);
                own.Add(token);
                words.Add(new string('m', Int(60, 400)) + token + new string('w', Int(0, 200)));
            }
            else if (Chance(0.6))
            {
                string token = "K" + string.Concat(tokens.Count.ToString("D4", CultureInfo.InvariantCulture).Select(d => (char)('A' + (d - '0')))) + "X";
                tokens.Add(token);
                own.Add(token);
                words.Add(token);
            }
            else
            {
                words.Add(Pick(Filler));
            }
        }

        return string.Join(' ', words);
    }

    private void Note(string text) => description.Append(text).Append('\n');

    private bool Chance(double probability) => random.NextDouble() < probability;

    private int Int(int min, int max) => random.Next(min, max);

    private float Range(float min, float max) => MathF.Round(min + ((float)random.NextDouble() * (max - min)), 2);

    private T Pick<T>(T[] values) => values[random.Next(values.Length)];
}
