namespace MoretusPDF.Demo.Services;

/// <summary>Whether the PDF fonts can be used yet.</summary>
public enum FontState
{
    /// <summary>The core fonts are not registered yet (the download starts after the first render).</summary>
    Loading,

    /// <summary>The core fonts are registered: documents can be generated.</summary>
    Ready,

    /// <summary>The core fonts could not be downloaded or read; <see cref="FontStatus.Error"/> says why.</summary>
    Failed,
}
