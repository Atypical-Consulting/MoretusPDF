using MoretusPDF.Demo.Documents.Fonts;

namespace MoretusPDF.Demo.Services;

/// <summary>Outcome of loading the PDF fonts at startup; the layout shows <see cref="Error"/> when it is set.</summary>
public sealed class FontStatus
{
    private FontStatus(string? error) => Error = error;

    /// <summary>Why the fonts are unavailable, or <see langword="null"/> when they are registered.</summary>
    public string? Error { get; }

    /// <summary>Whether the fonts are registered, so documents can be generated.</summary>
    public bool IsReady => Error is null;

    /// <summary>
    /// Downloads every font of <see cref="DemoFonts.FileNames"/> from <c>fonts/</c> (relative to the base address)
    /// and registers them. Never throws: a failure is reported in the returned status.
    /// </summary>
    public static async Task<FontStatus> LoadAsync(HttpClient http)
    {
        ArgumentNullException.ThrowIfNull(http);
        try
        {
            byte[][] data = await Task.WhenAll(DemoFonts.FileNames.Select(name => http.GetByteArrayAsync(new Uri($"fonts/{name}", UriKind.Relative))));
            Dictionary<string, byte[]> files = DemoFonts.FileNames
                .Select((name, index) => (name, index))
                .ToDictionary(file => file.name, file => data[file.index], StringComparer.Ordinal);
            DemoFonts.Register(files);
            return new FontStatus(null);
        }
        catch (HttpRequestException exception)
        {
            return new FontStatus($"The fonts could not be downloaded ({exception.Message}). Check your connection and reload the page.");
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or NotSupportedException or TaskCanceledException)
        {
            return new FontStatus($"The fonts could not be loaded ({exception.Message}). Reload the page to try again.");
        }
    }
}
