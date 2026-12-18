using MoretusPDF.Demo.Services;

namespace MoretusPDF.Demo.Tests.Shell;

public sealed class WorkspaceTests
{
    private static readonly ToolInfo Merge = ToolCatalog.Find("merge")!;

    private static WorkFile Pdf(string name, int size) => new(name, new byte[size], ToolCatalog.Pdf);

    [Fact]
    public void A_sent_file_is_received_once_by_its_tool_only()
    {
        Workspace workspace = new();
        int changes = 0;
        workspace.Changed += (_, _) => changes++;
        WorkFile invoice = Pdf("invoice.pdf", 10);

        Assert.True(workspace.Send(invoice, Merge));

        Assert.Equal([invoice], workspace.Files);
        Assert.Empty(workspace.Receive("gallery"));
        Assert.Equal([invoice], workspace.Receive("merge"));
        Assert.Empty(workspace.Receive("merge"));
        Assert.Empty(workspace.Files);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Files_are_received_oldest_first()
    {
        Workspace workspace = new();
        WorkFile first = Pdf("first.pdf", 1);
        WorkFile second = Pdf("second.pdf", 2);

        workspace.Send(first, Merge);
        workspace.Send(second, Merge);

        Assert.Equal([first, second], workspace.Receive("merge"));
    }

    [Fact]
    public void A_tool_that_does_not_accept_the_media_type_is_refused()
    {
        Workspace workspace = new();
        ToolInfo invoice = ToolCatalog.Find("invoice")!;

        Assert.Throws<ArgumentException>(() => workspace.Send(Pdf("a.pdf", 1), invoice));
        Assert.Throws<ArgumentException>(() => workspace.Send(new WorkFile("a.png", new byte[1], "image/png"), Merge));
        Assert.Empty(workspace.Files);
    }

    [Fact]
    public void A_file_that_does_not_fit_under_the_cap_is_not_held()
    {
        Workspace workspace = new(capacity: 100);
        int changes = 0;
        workspace.Changed += (_, _) => changes++;

        Assert.True(workspace.Send(Pdf("sixty.pdf", 60), Merge));
        Assert.False(workspace.Send(Pdf("fifty.pdf", 50), Merge));
        Assert.True(workspace.Send(Pdf("forty.pdf", 40), Merge));

        Assert.Equal(100, workspace.Size);
        Assert.Equal(["sixty.pdf", "forty.pdf"], workspace.Files.Select(file => file.Name));
        Assert.Equal(2, changes);
        Assert.Throws<ArgumentOutOfRangeException>(() => new Workspace(0));
    }

    [Fact]
    public void Clear_drops_every_file()
    {
        Workspace workspace = new();
        workspace.Send(Pdf("a.pdf", 5), Merge);

        workspace.Clear();

        Assert.Equal(0, workspace.Size);
        Assert.Empty(workspace.Receive("merge"));
    }
}
