namespace MoretusPDF.Pdf;

/// <summary>ICC profiles embedded in the assembly.</summary>
internal static class ColorProfiles
{
    private static readonly Lazy<byte[]> SRgbBytes = new(() =>
    {
        using Stream stream = typeof(ColorProfiles).Assembly.GetManifestResourceStream("MoretusPDF.sRGB2014.icc")
            ?? throw new InvalidOperationException("The embedded sRGB profile is missing.");
        using MemoryStream copy = new();
        stream.CopyTo(copy);
        return copy.ToArray();
    });

    /// <summary>The ICC sRGB2014 profile (licence: sRGB2014.LICENSE.txt).</summary>
    public static ReadOnlySpan<byte> SRgb => SRgbBytes.Value;
}
