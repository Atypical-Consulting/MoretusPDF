using MoretusPDF.Infrastructure;

namespace MoretusPDF.Rendering;

/// <summary>
/// State shared by the layout passes of one document generation. The document is composed once per
/// pass, but a forward-only stream can be read only once: the images read from such streams in the
/// first pass are replayed, in call order per stream, by the later passes.
/// </summary>
internal sealed class ComposeScope
{
    // Flow-local, not shared: each generation (and each thread or async flow) sees only its own scope.
    private static readonly AsyncLocal<ComposeScope?> CurrentScope = new();

    private readonly Dictionary<Stream, List<Image>> streamImages = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<Stream, int> streamCalls = new(ReferenceEqualityComparer.Instance);

    /// <summary>Runs <paramref name="compose"/> as one layout pass of this generation.</summary>
    public void Compose(Action compose)
    {
        ComposeScope? previous = CurrentScope.Value;
        CurrentScope.Value = this;
        streamCalls.Clear();
        try
        {
            compose();
        }
        finally
        {
            CurrentScope.Value = previous;
        }
    }

    /// <summary>
    /// Reads an image from a non-seekable stream once per generation: the n-th call with a stream
    /// in a pass returns the image read by the n-th call with that stream in the first pass.
    /// </summary>
    public static Image ReadOnce(Stream stream)
    {
        ComposeScope? scope = CurrentScope.Value;
        if (scope is null)
        {
            return Image.FromStream(stream);
        }

        int call = scope.streamCalls.GetValueOrDefault(stream);
        scope.streamCalls[stream] = call + 1;
        if (!scope.streamImages.TryGetValue(stream, out List<Image>? images))
        {
            images = [];
            scope.streamImages[stream] = images;
        }

        if (call < images.Count)
        {
            return images[call];
        }

        Image image = Image.FromStream(stream);
        images.Add(image);
        return image;
    }
}
