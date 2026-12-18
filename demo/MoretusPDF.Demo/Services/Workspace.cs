namespace MoretusPDF.Demo.Services;

/// <summary>A file held in memory by the Studio: a tool's result, or a file the visitor dropped.</summary>
/// <param name="Name">File name, e.g. "invoice-2027-001.pdf".</param>
/// <param name="Bytes">The content.</param>
/// <param name="MediaType">e.g. "application/pdf" (<see cref="ToolCatalog.Pdf"/>).</param>
public sealed record WorkFile(string Name, byte[] Bytes, string MediaType)
{
    /// <summary>Length of <see cref="Bytes"/>.</summary>
    public long Size => Bytes.LongLength;
}

/// <summary>
/// Hands files from one tool to another without a download: "Continue with..." <see cref="Send"/>s a result to a tool
/// that accepts its media type, and that tool's page <see cref="Receive"/>s it when it opens. Memory only (one per
/// browser tab, nothing is stored or uploaded), and capped at <see cref="Capacity"/> bytes.
/// </summary>
public sealed class Workspace
{
    /// <summary>The default cap: 100 MB of files waiting for their tool.</summary>
    public const long DefaultCapacity = 100L * 1024 * 1024;

    private readonly List<(WorkFile File, string ToolId)> waiting = [];

    public Workspace()
        : this(DefaultCapacity)
    {
    }

    public Workspace(long capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        Capacity = capacity;
    }

    /// <summary>Raised when a file is sent, received or cleared.</summary>
    public event EventHandler? Changed;

    /// <summary>The most bytes the workspace holds at once.</summary>
    public long Capacity { get; }

    /// <summary>The bytes it holds now.</summary>
    public long Size => waiting.Sum(entry => entry.File.Size);

    /// <summary>The files waiting for their tool, oldest first.</summary>
    public IReadOnlyList<WorkFile> Files => [.. waiting.Select(entry => entry.File)];

    /// <summary>
    /// Holds <paramref name="file"/> for <paramref name="tool"/>, which takes it with <see cref="Receive"/>. Returns false,
    /// and holds nothing, when the workspace has no room left for it.
    /// </summary>
    /// <exception cref="ArgumentException">The tool does not accept the file's media type.</exception>
    public bool Send(WorkFile file, ToolInfo tool)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(tool);
        if (!tool.AcceptsMediaType(file.MediaType))
        {
            throw new ArgumentException($"{tool.Title} does not take {file.MediaType} files.", nameof(tool));
        }

        if (Size + file.Size > Capacity)
        {
            return false;
        }

        waiting.Add((file, tool.Id));
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Takes the files sent to the tool with this id, oldest first: they leave the workspace.</summary>
    public IReadOnlyList<WorkFile> Receive(string toolId)
    {
        WorkFile[] received = [.. waiting.Where(entry => entry.ToolId == toolId).Select(entry => entry.File)];
        if (received.Length > 0)
        {
            waiting.RemoveAll(entry => entry.ToolId == toolId);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return received;
    }

    /// <summary>Drops every file.</summary>
    public void Clear()
    {
        if (waiting.Count > 0)
        {
            waiting.Clear();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
