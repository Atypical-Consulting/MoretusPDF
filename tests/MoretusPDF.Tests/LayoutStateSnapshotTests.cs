using System.Reflection;
using MoretusPDF.Elements;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using MoretusPDF.Rendering;

namespace MoretusPDF.Tests;

/// <summary>
/// The internal pagination snapshot: restoring a state taken after a page and drawing again gives the same page.
/// MultiColumn relies on it to advance its content column after column and roll it back.
/// </summary>
public sealed class LayoutStateSnapshotTests
{
    private static readonly Size Area = new(260, 360);

    private static IEnumerable<string> Lines(int count) => Enumerable.Range(0, count).Select(i => $"line {i}");

    private static readonly Dictionary<string, Action<IContainer>> Trees = new()
    {
        ["column"] = c => c.Column(column =>
        {
            foreach (string line in Lines(90))
            {
                column.Item().Text(line);
            }
        }),
        ["row"] = c => c.Row(row =>
        {
            row.RelativeItem().Column(column => Lines(60).ToList().ForEach(line => column.Item().Text(line)));
            row.RelativeItem().Column(column => Lines(80).ToList().ForEach(line => column.Item().Text(line)));
        }),
        ["table"] = c => c.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.RelativeColumn();
                columns.RelativeColumn();
            });
            table.Header(header => header.Cell().ColumnSpan(2).Text("HEAD"));
            foreach (string line in Lines(160))
            {
                table.Cell().Text(line);
            }
        }),
        ["text"] = c => c.Text(string.Join(" ", Lines(500))),
        ["pagebreak"] = c => c.Column(column =>
        {
            column.Item().Text("one");
            column.Item().PageBreak();
            column.Item().Text("two");
            column.Item().PageBreak();
            column.Item().Text("three");
        }),
        ["ensurespace"] = c => c.Column(column =>
        {
            column.Item().Height(300);
            column.Item().EnsureSpace(100).Column(inner => Lines(60).ToList().ForEach(line => inner.Item().Text(line)));
        }),
        ["showonce-skiponce"] = c => c.Column(column =>
        {
            column.Item().ShowOnce().Text("first page only");
            column.Item().SkipOnce().Text("after the first page");
            foreach (string line in Lines(70))
            {
                column.Item().Text(line);
            }
        }),
        ["inlined"] = c => c.Inlined(inlined =>
        {
            inlined.Spacing(5);
            foreach (string line in Lines(200))
            {
                inlined.Item().Text(line);
            }
        }),
        ["decoration"] = c => c.Decoration(decoration =>
        {
            decoration.Before().Text("TOP");
            decoration.Content().Column(column => Lines(90).ToList().ForEach(line => column.Item().Text(line)));
        }),
        ["multicolumn"] = c => c.MultiColumn(columns =>
        {
            columns.BalanceHeight();
            columns.Content().Column(column => Lines(130).ToList().ForEach(line => column.Item().Text(line)));
        }),
    };

    public static TheoryData<string> TreeNames() => [.. Trees.Keys];

    private static byte[] DrawPage(ContainerElement root, RenderContext context, int page)
    {
        context.PageNumber = page;
        context.Canvas = new Canvas(context.Resources, 400);
        if (!root.Measure(context, Area).IsWrap)
        {
            root.Draw(context, Area);
        }

        return context.Canvas.ToBytes();
    }

    [Theory]
    [MemberData(nameof(TreeNames))]
    public void Restoring_a_snapshot_draws_the_same_page_again(string tree)
    {
        ContainerElement root = new();
        Trees[tree](root);
        root.ApplyTextStyle(TextStyle.Default);
        RenderContext context = new(new DocumentResources());

        byte[] first = DrawPage(root, context, 1);
        object? state = root.SaveState();
        byte[] second = DrawPage(root, context, 2);
        byte[] third = DrawPage(root, context, 3);
        Assert.NotEqual(first, second);

        root.RestoreState(state);
        Assert.Equal(second, DrawPage(root, context, 2));
        Assert.Equal(third, DrawPage(root, context, 3));

        root.RestoreState(state);
        Assert.Equal(second, DrawPage(root, context, 2));
    }

    [Fact]
    public void Every_element_that_keeps_pagination_state_snapshots_it()
    {
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        List<Type> stateful = [.. typeof(Element).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(Element)) && t.GetMethod(nameof(Element.Reset), Declared) is not null)];

        Assert.NotEmpty(stateful);
        Assert.All(stateful, type =>
        {
            Assert.True(type.GetMethod(nameof(Element.SaveState), Declared) is not null, $"{type.Name} overrides Reset but not SaveState.");
            Assert.True(type.GetMethod(nameof(Element.RestoreState), Declared) is not null, $"{type.Name} overrides Reset but not RestoreState.");
        });
    }

    [Theory]
    [MemberData(nameof(TreeNames))]
    public void Restoring_a_snapshot_taken_before_the_first_page_draws_it_again(string tree)
    {
        ContainerElement root = new();
        Trees[tree](root);
        root.ApplyTextStyle(TextStyle.Default);
        RenderContext context = new(new DocumentResources());

        object? state = root.SaveState();
        byte[] first = DrawPage(root, context, 1);
        byte[] second = DrawPage(root, context, 2);

        root.RestoreState(state);
        Assert.Equal(first, DrawPage(root, context, 1));
        Assert.Equal(second, DrawPage(root, context, 2));
    }
}
