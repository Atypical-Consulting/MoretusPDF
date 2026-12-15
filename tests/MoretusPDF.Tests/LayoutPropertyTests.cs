using System.Text;
using MoretusPDF.Drawing.Exceptions;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;

namespace MoretusPDF.Tests;

/// <summary>
/// Seeded random layout trees mixing every layout element. Each one must render or throw
/// <see cref="DocumentLayoutException"/>, render to identical bytes twice, keep q/Q balanced and
/// show every character of its body exactly once (content hidden by ShowIf(false) or SkipOnce excepted).
/// </summary>
public sealed class LayoutPropertyTests
{
    private const int Seeds = 400;

    /// <summary>Body text alphabet (lowercase, digits); repeated header/footer text is uppercase and not counted.</summary>
    private const string Alphabet = "abcdehkmnorstuvwxz0123456789";

    private const string RepeatedAlphabet = "ABCDEHKMNORSTUVWXZ";

    public static TheoryData<int> Batches() => [.. Enumerable.Range(0, 8)];

    [Theory]
    [MemberData(nameof(Batches))]
    public void Random_layout_trees_render_deterministically_or_report_a_layout_error(int batch)
    {
        int rendered = 0;
        int seedsPerBatch = Seeds / 8;
        List<string> failures = [];
        for (int seed = batch * seedsPerBatch; seed < (batch + 1) * seedsPerBatch; seed++)
        {
            try
            {
                rendered += Check(seed) ? 1 : 0;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                failures.Add($"seed {seed}: {exception.GetType().Name}: {exception.Message}\n{Describe(new Generator((ulong)seed, seed % 2 == 0).Content(), 1)}");
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));

        // The generator must mostly build documents that fit, or the properties above prove little.
        Assert.True(rendered >= seedsPerBatch * 0.6, $"only {rendered}/{seedsPerBatch} seeds rendered in batch {batch}");
    }

    /// <summary>Checks one seed; false when it legitimately reports a layout error.</summary>
    private static bool Check(int seed)
    {
        Generator generator = new((ulong)seed, contained: seed % 2 == 0);
        Node tree = generator.Content();
        byte[] pdf;
        try
        {
            pdf = Placed.Page(content => Compose(content, tree));
        }
        catch (DocumentLayoutException exception) when (!exception.Message.Contains("converge", StringComparison.Ordinal))
        {
            return false;
        }

        Assert.True(pdf.AsSpan().SequenceEqual(Placed.Page(content => Compose(content, tree))), "output is not deterministic");
        Placed.AssertBalancedGraphicsState(pdf);
        Assert.Equal(Expected(tree), Extracted(pdf));
        if (generator.Contained)
        {
            Placed.AssertInsideContentArea(pdf);
        }

        if (seed % 50 == 0)
        {
            Assets.Save($"layout-random-{seed}.pdf", pdf);
        }

        return true;
    }

    /// <summary>The tree as indented text, printed with a failing seed.</summary>
    private static string Describe(Node node, int depth)
    {
        string indent = new(' ', depth * 2);
        string self = node switch
        {
            TextNode t => $"Text({t.Text.Length} chars, {t.Size:0.#}pt) \"{t.Text.Replace("\n", "\\n", StringComparison.Ordinal)}\"",
            ColumnNode c => $"Column(spacing {c.Spacing:0.#})",
            RowNode r => $"Row(spacing {r.Spacing:0.#}; {string.Join(", ", r.Items.Select(i => i.Kind switch { 0 => $"relative {i.Size:0.#}", 1 => $"constant {i.Size:0.#}", _ => "auto" }))})",
            TableNode t => $"Table(widths {string.Join('/', t.Widths.Select(w => w.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)))}, header {t.Header.Count}, footer {t.Footer.Count}, extend {t.Extend}; cells {string.Join(", ", t.Body.Select(c => $"r{c.Row}c{c.Column} span {c.RowSpan}x{c.ColumnSpan}"))})",
            ModifierNode m => $"{m.Kind}({m.A:0.##}, {m.B:0.##})",
            _ => node.GetType().Name,
        };
        return string.Concat(new[] { indent + self }.Concat(node.Children.Select(c => "\n" + Describe(c, depth + 1))));
    }

    private static string Extracted(byte[] pdf)
    {
        using PdfDocument document = PdfDocument.Open(pdf);
        IEnumerable<string> letters = document.GetPages().SelectMany(p => p.Letters).Select(l => l.Value);
        return Sorted(string.Concat(letters));
    }

    private static string Expected(Node tree)
    {
        StringBuilder text = new();
        Collect(tree, text);
        return Sorted(text.ToString());
    }

    private static string Sorted(string text) => new([.. text.Where(c => Alphabet.Contains(c, StringComparison.Ordinal)).Order()]);

    private static void Collect(Node node, StringBuilder text)
    {
        switch (node)
        {
            case TextNode t:
                text.Append(t.Text);
                break;
            case ModifierNode { Kind: Modifier.SkipOnce }:
            case ModifierNode { Kind: Modifier.ShowIf, A: 0 }:
                break;
            default:
                foreach (Node child in node.Children)
                {
                    Collect(child, text);
                }

                break;
        }
    }

    private static void Compose(IContainer container, Node node)
    {
        switch (node)
        {
            case TextNode t:
                container.Text(t.Text).FontSize(t.Size);
                break;
            case PageBreakNode:
                container.PageBreak();
                break;
            case ColumnNode c:
                container.Column(column =>
                {
                    column.Spacing(c.Spacing);
                    foreach (Node item in c.Children)
                    {
                        Compose(column.Item(), item);
                    }
                });
                break;
            case RowNode r:
                container.Row(row =>
                {
                    row.Spacing(r.Spacing);
                    foreach ((int kind, float size, Node child) in r.Items)
                    {
                        Compose(kind switch { 0 => row.RelativeItem(size), 1 => row.ConstantItem(size), _ => row.AutoItem() }, child);
                    }
                });
                break;
            case TableNode t:
                container.Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        foreach (float width in t.Widths)
                        {
                            if (width > 0)
                            {
                                columns.ConstantColumn(width);
                            }
                            else
                            {
                                columns.RelativeColumn(-width);
                            }
                        }
                    });
                    if (t.Extend)
                    {
                        table.ExtendLastCellsToTableBottom();
                    }

                    if (t.Header.Count > 0)
                    {
                        table.Header(header => t.Header.ForEach(cell => Compose(Cell(header.Cell(), cell), cell.Child)));
                    }

                    if (t.Footer.Count > 0)
                    {
                        table.Footer(footer => t.Footer.ForEach(cell => Compose(Cell(footer.Cell(), cell), cell.Child)));
                    }

                    t.Body.ForEach(cell => Compose(Cell(table.Cell(), cell), cell.Child));
                });
                break;
            case ModifierNode m:
                Compose(Apply(container, m), m.Child);
                break;
            default:
                throw new InvalidOperationException(node.GetType().Name);
        }
    }

    private static ITableCellContainer Cell(ITableCellContainer cell, CellNode node)
    {
        cell = cell.RowSpan(node.RowSpan).ColumnSpan(node.ColumnSpan);
        if (node.Column > 0)
        {
            cell = cell.Column(node.Column);
        }

        return node.Row > 0 ? cell.Row(node.Row) : cell;
    }

    private static IContainer Apply(IContainer container, ModifierNode m) => m.Kind switch
    {
        Modifier.ShowEntire => container.ShowEntire(),
        Modifier.ShowOnce => container.ShowOnce(),
        Modifier.SkipOnce => container.SkipOnce(),
        Modifier.EnsureSpace => container.EnsureSpace(m.A),
        Modifier.ShowIf => container.ShowIf(m.A != 0),
        Modifier.Extend => container.Extend(),
        Modifier.ExtendVertical => container.ExtendVertical(),
        Modifier.ExtendHorizontal => container.ExtendHorizontal(),
        Modifier.Unconstrained => container.Unconstrained(),
        Modifier.AspectRatio => container.AspectRatio(m.A, (AspectRatioOption)(int)m.B),
        Modifier.RotateLeft => container.RotateLeft(),
        Modifier.RotateRight => container.RotateRight(),
        Modifier.Rotate => container.Rotate(m.A),
        Modifier.Scale => container.Scale(m.A),
        Modifier.ScaleHorizontal => container.ScaleHorizontal(m.A),
        Modifier.ScaleVertical => container.ScaleVertical(m.A),
        Modifier.FlipHorizontal => container.FlipHorizontal(),
        Modifier.FlipVertical => container.FlipVertical(),
        Modifier.TranslateX => container.TranslateX(m.A),
        Modifier.TranslateY => container.TranslateY(m.A),
        Modifier.Padding => container.Padding(m.A),
        Modifier.Background => container.Background("#EEEEEE"),
        Modifier.Border => container.Border(1),
        Modifier.Height => container.Height(m.A),
        Modifier.Width => container.Width(m.A),
        Modifier.MinHeight => container.MinHeight(m.A),
        Modifier.MaxHeight => container.MaxHeight(m.A),
        Modifier.AlignCenter => container.AlignCenter(),
        Modifier.AlignBottom => container.AlignBottom(),
        _ => throw new InvalidOperationException(m.Kind.ToString()),
    };

    private enum Modifier
    {
        ShowEntire,
        ShowOnce,
        SkipOnce,
        EnsureSpace,
        ShowIf,
        Extend,
        ExtendVertical,
        ExtendHorizontal,
        AspectRatio,
        RotateLeft,
        RotateRight,
        Scale,
        ScaleHorizontal,
        ScaleVertical,
        FlipHorizontal,
        FlipVertical,
        Padding,
        Background,
        Border,
        Height,
        Width,
        MinHeight,
        MaxHeight,
        AlignCenter,
        AlignBottom,

        // Visual-only: the drawing may leave its box.
        Unconstrained,
        Rotate,
        TranslateX,
        TranslateY,
    }

    private abstract record Node
    {
        public virtual IEnumerable<Node> Children => [];
    }

    private sealed record TextNode(string Text, float Size) : Node;

    private sealed record PageBreakNode : Node;

    private sealed record ColumnNode(float Spacing, List<Node> Items) : Node
    {
        public override IEnumerable<Node> Children => Items;
    }

    private sealed record RowNode(float Spacing, List<(int Kind, float Size, Node Child)> Items) : Node
    {
        public override IEnumerable<Node> Children => Items.Select(i => i.Child);
    }

    private sealed record CellNode(uint Row, uint Column, uint RowSpan, uint ColumnSpan, Node Child);

    /// <summary>Column widths: positive = constant points, negative = relative weight.</summary>
    private sealed record TableNode(List<float> Widths, List<CellNode> Header, List<CellNode> Body, List<CellNode> Footer, bool Extend) : Node
    {
        public override IEnumerable<Node> Children => Body.Select(c => c.Child);
    }

    private sealed record ModifierNode(Modifier Kind, float A, float B, Node Child) : Node
    {
        public override IEnumerable<Node> Children => [Child];
    }

    /// <summary>SplitMix64: a tiny seeded generator, identical on every runtime.</summary>
    private sealed class Generator(ulong seed, bool contained)
    {
        private ulong state = seed;

        public bool Contained => contained;

        public ColumnNode Content() => Column(depth: 0, repeated: false, items: Int(2, 7));

        private ulong Next()
        {
            ulong z = state += 0x9E3779B97F4A7C15;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
            return z ^ (z >> 31);
        }

        private int Int(int min, int max) => min + (int)(Next() % (ulong)(max - min + 1));

        private float Float(float min, float max) => min + ((max - min) * (float)(Next() % 10_000) / 10_000);

        private bool Chance(int percent) => Int(1, 100) <= percent;

        private Node Any(int depth, bool repeated)
        {
            if (depth >= 4)
            {
                return Text(repeated);
            }

            return Int(0, 9) switch
            {
                0 or 1 or 2 => Text(repeated),
                3 => Column(depth, repeated, Int(1, 5)),
                4 => Row(depth, repeated),
                5 when !repeated && depth <= 2 => Table(depth),
                _ => Modified(depth, repeated),
            };
        }

        private TextNode Text(bool repeated)
        {
            StringBuilder text = new();
            int count = Int(1, Chance(6) ? 30 : 6);
            for (int i = 0; i < count; i++)
            {
                text.Append(i == 0 ? string.Empty : Chance(10) ? "\n" : " ");
                int length = Int(1, Chance(3) ? 30 : 7);
                for (int c = 0; c < length; c++)
                {
                    text.Append(repeated ? RepeatedAlphabet[Int(0, RepeatedAlphabet.Length - 1)] : Alphabet[Int(0, Alphabet.Length - 1)]);
                }
            }

            return new TextNode(text.ToString(), Float(6, 16));
        }

        private ColumnNode Column(int depth, bool repeated, int items) =>
            new(Chance(50) ? 0 : Float(0, 10), [.. Enumerable.Range(0, items).Select(_ => !repeated && Chance(8) ? new PageBreakNode() : Any(depth + 1, repeated))]);

        private RowNode Row(int depth, bool repeated) =>
            new(Chance(50) ? 0 : Float(0, 8), [.. Enumerable.Range(0, Int(1, 3)).Select(_ =>
            {
                int kind = Int(0, 2);
                return (kind, kind == 1 ? Float(20, 60) : Float(1, 3), kind == 2 ? Word(repeated) : Any(depth + 1, repeated));
            })]);

        private TextNode Word(bool repeated)
        {
            TextNode text = Text(repeated);
            return text with { Text = text.Text.Split(' ', '\n')[0] };
        }

        private TableNode Table(int depth)
        {
            int columns = Int(1, 4);
            List<float> widths = [.. Enumerable.Range(0, columns).Select(_ => depth == 0 && Chance(25) ? Float(20, 40) : -Float(1, 3))];
            List<CellNode> Cells(int count, bool repeated, bool explicitPositions) => [.. Enumerable.Range(0, count).Select(_ =>
            {
                uint span = (uint)Int(1, columns);
                uint column = explicitPositions && Chance(25) ? (uint)Int(1, columns - (int)span + 1) : 0;
                uint row = column > 0 && Chance(60) ? (uint)Int(1, 6) : 0;
                return new CellNode(row, column, (uint)(Chance(25) ? Int(2, 4) : 1), span, repeated ? Text(repeated) : Any(depth + 1, repeated));
            })];

            return new TableNode(
                widths,
                Chance(40) ? Cells(Int(1, 3), repeated: true, explicitPositions: false) : [],
                Cells(Int(1, 10), repeated: false, explicitPositions: true),
                Chance(30) ? Cells(Int(1, 2), repeated: true, explicitPositions: false) : [],
                Chance(30));
        }

        private ModifierNode Modified(int depth, bool repeated)
        {
            int last = contained ? (int)Modifier.AlignBottom : (int)Modifier.TranslateY;
            Modifier kind = (Modifier)Int(0, last);
            if (repeated && kind is Modifier.EnsureSpace or Modifier.ShowEntire)
            {
                kind = Modifier.Padding;
            }

            (float a, float b) = kind switch
            {
                Modifier.EnsureSpace => (Float(0, 300), 0f),
                Modifier.ShowIf => (Chance(70) ? 1f : 0f, 0f),
                Modifier.AspectRatio => (Float(0.3f, 4), Int(0, 2)),
                Modifier.Rotate => (Float(-180, 180), 0f),
                Modifier.Scale => (Float(0.3f, 2) * (Chance(20) ? -1 : 1), 0f),
                Modifier.ScaleHorizontal or Modifier.ScaleVertical => (Float(0.3f, 2), 0f),
                Modifier.TranslateX or Modifier.TranslateY => (Float(-30, 30), 0f),
                Modifier.Padding => (Float(0, 6), 0f),
                Modifier.Height or Modifier.MinHeight or Modifier.MaxHeight => (Float(30, 200), 0f),
                Modifier.Width => (Float(40, 250), 0f),
                _ => (0f, 0f),
            };

            return new ModifierNode(kind, a, b, Any(depth + 1, repeated));
        }
    }
}
