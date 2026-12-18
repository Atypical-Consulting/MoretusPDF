using MoretusPDF.Demo.Documents.Fonts;

namespace MoretusPDF.Demo.Services;

/// <summary>
/// The PDF fonts of <see cref="DemoFonts"/>, downloaded off the critical path: the layout starts the download after
/// its first render, so the page shows before any font arrives. Components read <see cref="State"/>, re-render on
/// <see cref="Changed"/> and wait with <see cref="WaitAsync"/>. The extra fonts are only downloaded when a document
/// needs them. Nothing here throws: a failure is reported through <see cref="State"/> and <see cref="Error"/>.
/// </summary>
public sealed class FontStatus : IDisposable
{
    private readonly HttpClient http;
    private readonly ILogger<FontStatus> logger;
    private Task? core;
    private Task<bool>? extras;

    /// <param name="baseAddress">The app's base address; the fonts are under <c>fonts/</c>, the same URLs as the UI's @font-face rules.</param>
    /// <param name="logger">Receives the details of a failure.</param>
    public FontStatus(Uri baseAddress, ILogger<FontStatus> logger)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        ArgumentNullException.ThrowIfNull(logger);
        http = new HttpClient { BaseAddress = baseAddress };
        this.logger = logger;
    }

    /// <summary>Raised when <see cref="State"/> changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Where the core fonts are: loading, ready or failed.</summary>
    public FontState State { get; private set; } = FontState.Loading;

    /// <summary>Why the fonts are unavailable when <see cref="State"/> is <see cref="FontState.Failed"/>, otherwise <see langword="null"/>.</summary>
    public string? Error { get; private set; }

    /// <summary>Whether the core fonts are registered, so documents can be generated.</summary>
    public bool IsReady => State == FontState.Ready;

    /// <summary>Whether the core fonts are still on their way.</summary>
    public bool IsLoading => State == FontState.Loading;

    /// <summary>Starts downloading and registering the core fonts; later calls return the same task, which never faults.</summary>
    public Task LoadAsync() => core ??= LoadCoreAsync();

    /// <summary>
    /// Waits for the core fonts, starting their download if needed, then for <see cref="DemoFonts.ExtraFileNames"/>
    /// when <paramref name="needsExtras"/>. Returns whether the fonts can be used. A failed extra download can be retried.
    /// </summary>
    public async Task<bool> WaitAsync(bool needsExtras = false)
    {
        await LoadAsync();
        if (!IsReady)
        {
            return false;
        }

        if (!needsExtras)
        {
            return true;
        }

        Task<bool> pending = extras ??= LoadExtrasAsync();
        bool loaded = await pending;
        if (!loaded && extras == pending)
        {
            extras = null; // the next request tries again
        }

        return loaded;
    }

    private async Task LoadCoreAsync()
    {
        try
        {
            DemoFonts.RegisterCore(await DownloadAsync(DemoFonts.CoreFileNames));
            Set(FontState.Ready, null);
        }
        catch (HttpRequestException exception)
        {
            AppLog.FontsFailed(logger, exception);
            Set(FontState.Failed, $"The fonts could not be downloaded ({exception.Message}). Check your connection and reload the page.");
        }
#pragma warning disable CA1031 // The page must keep working: any failure becomes the layout's message; the details go to the console.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            AppLog.FontsFailed(logger, exception);
            Set(FontState.Failed, $"The fonts could not be loaded ({exception.Message}). Reload the page to try again.");
        }
    }

    private async Task<bool> LoadExtrasAsync()
    {
        try
        {
            DemoFonts.RegisterExtras(await DownloadAsync(DemoFonts.ExtraFileNames));
            return true;
        }
#pragma warning disable CA1031 // The caller shows its own message; the details go to the console.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            AppLog.FontsFailed(logger, exception);
            return false;
        }
    }

    private async Task<Dictionary<string, byte[]>> DownloadAsync(IReadOnlyList<string> names)
    {
        byte[][] data = await Task.WhenAll(names.Select(name => http.GetByteArrayAsync(new Uri($"fonts/{name}", UriKind.Relative))));
        return names
            .Select((name, index) => (name, index))
            .ToDictionary(file => file.name, file => data[file.index], StringComparer.Ordinal);
    }

    private void Set(FontState state, string? error)
    {
        State = state;
        Error = error;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc/>
    public void Dispose() => http.Dispose();
}
