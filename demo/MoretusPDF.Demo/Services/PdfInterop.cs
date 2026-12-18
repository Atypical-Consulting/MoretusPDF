using Microsoft.JSInterop;

namespace MoretusPDF.Demo.Services;

/// <summary>Typed access to <c>wwwroot/js/pdf.js</c>: object URLs, downloads, clipboard and localStorage.</summary>
public sealed class PdfInterop(IJSRuntime js) : IAsyncDisposable
{
    /// <summary>MIME type of a PDF.</summary>
    public const string PdfMime = "application/pdf";

    // Relative to the base href, so the app also works under a sub-path (GitHub Pages).
    private readonly Lazy<Task<IJSObjectReference>> module =
        new(() => js.InvokeAsync<IJSObjectReference>("import", "./js/pdf.js").AsTask());

    /// <summary>Returns an object URL for <paramref name="bytes"/>; release it with <see cref="RevokeObjectUrlAsync"/>.</summary>
    public async ValueTask<string> CreateObjectUrlAsync(byte[] bytes, string mime = PdfMime)
    {
        IJSObjectReference script = await module.Value;
        return await script.InvokeAsync<string>("createObjectUrl", bytes, mime);
    }

    /// <summary>Releases a URL made by <see cref="CreateObjectUrlAsync"/>.</summary>
    public async ValueTask RevokeObjectUrlAsync(string? url)
    {
        if (string.IsNullOrEmpty(url))
        {
            return;
        }

        IJSObjectReference script = await module.Value;
        await script.InvokeVoidAsync("revokeObjectUrl", url);
    }

    /// <summary>Offers <paramref name="bytes"/> as a file download named <paramref name="fileName"/>.</summary>
    public async ValueTask DownloadAsync(string fileName, byte[] bytes, string mime = PdfMime)
    {
        IJSObjectReference script = await module.Value;
        await script.InvokeVoidAsync("downloadBytes", fileName, bytes, mime);
    }

    /// <summary>Copies <paramref name="text"/> to the clipboard; <see langword="false"/> when the browser refuses.</summary>
    public async ValueTask<bool> CopyTextAsync(string text)
    {
        IJSObjectReference script = await module.Value;
        return await script.InvokeAsync<bool>("copyText", text);
    }

    /// <summary>Reads a localStorage entry; <see langword="null"/> when absent or storage is unavailable.</summary>
    public async ValueTask<string?> StorageGetAsync(string key)
    {
        IJSObjectReference script = await module.Value;
        return await script.InvokeAsync<string?>("storageGet", key);
    }

    /// <summary>Writes a localStorage entry; <see langword="false"/> when it could not be stored.</summary>
    public async ValueTask<bool> StorageSetAsync(string key, string value)
    {
        IJSObjectReference script = await module.Value;
        return await script.InvokeAsync<bool>("storageSet", key, value);
    }

    /// <summary>Removes a localStorage entry.</summary>
    public async ValueTask StorageRemoveAsync(string key)
    {
        IJSObjectReference script = await module.Value;
        await script.InvokeVoidAsync("storageRemove", key);
    }

    /// <summary>Focuses the element with this id; <see langword="false"/> when it is not in the page.</summary>
    public async ValueTask<bool> FocusAsync(string id, bool preventScroll = false)
    {
        IJSObjectReference script = await module.Value;
        return await script.InvokeAsync<bool>("focusById", id, preventScroll);
    }

    /// <summary>Scrolls the element with this id into view when it is off screen.</summary>
    public async ValueTask RevealAsync(string id)
    {
        IJSObjectReference script = await module.Value;
        await script.InvokeVoidAsync("revealById", id);
    }

    public async ValueTask DisposeAsync()
    {
        if (module.IsValueCreated)
        {
            try
            {
                IJSObjectReference script = await module.Value;
                await script.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
                // The runtime is already gone: nothing left to release.
            }
        }
    }
}
