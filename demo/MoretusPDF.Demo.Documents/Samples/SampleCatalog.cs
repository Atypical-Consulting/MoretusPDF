namespace MoretusPDF.Demo.Documents.Samples;

/// <summary>The gallery samples, in display order, and their C# source (each sample's .cs file is embedded).</summary>
public static class SampleCatalog
{
    private const string ResourcePrefix = "MoretusPDF.Demo.Documents.Samples.";

    public static IReadOnlyList<ISample> All { get; } =
    [
        new ReportWithTocSample(),
        new NewsletterSample(),
        new CatalogueSample(),
        new SvgVectorsSample(),
        new PdfALetterSample(),
        new TypographySample(),
    ];

    /// <summary>The sample with this id, or null.</summary>
    public static ISample? Find(string? id) => All.FirstOrDefault(sample => string.Equals(sample.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>The full text of the sample's own .cs file, as shown in the gallery.</summary>
    public static string GetSource(ISample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        Type type = sample.GetType();
        if (!All.Any(known => known.GetType() == type))
        {
            throw new ArgumentException($"{type.Name} is not a gallery sample.", nameof(sample));
        }

        string name = ResourcePrefix + type.Name + ".cs";
        using Stream stream = typeof(SampleCatalog).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The source of {type.Name} is not embedded (resource {name}).");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }
}
