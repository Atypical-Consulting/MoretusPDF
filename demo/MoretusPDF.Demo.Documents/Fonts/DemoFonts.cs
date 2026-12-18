using MoretusPDF.Drawing;

namespace MoretusPDF.Demo.Documents.Fonts;

/// <summary>
/// The fonts every demo document uses, registered once per process. MoretusPDF has no built-in font:
/// the first family registered is the default one, so Roboto goes first, then Source Sans 3 (which also
/// serves as the fallback for characters Roboto lacks).
/// </summary>
public static class DemoFonts
{
    /// <summary>The default family (Apache-2.0).</summary>
    public const string Roboto = "Roboto";

    /// <summary>The second family, a CFF (.otf) font (SIL OFL 1.1).</summary>
    public const string SourceSans3 = "Source Sans 3";

    private static readonly Lock Gate = new();
    private static bool registered;

    /// <summary>The font files, in registration order. The web app serves them from <c>wwwroot/fonts</c>.</summary>
    public static IReadOnlyList<string> FileNames { get; } =
    [
        "Roboto-Regular.ttf",
        "Roboto-Bold.ttf",
        "Roboto-Italic.ttf",
        "Roboto-Medium.ttf",
        "Roboto-Light.ttf",
        "SourceSans3-Regular.otf",
    ];

    /// <summary>Whether <see cref="Register(IReadOnlyDictionary{string, byte[]})"/> has completed.</summary>
    public static bool IsRegistered
    {
        get
        {
            lock (Gate)
            {
                return registered;
            }
        }
    }

    /// <summary>
    /// Registers every file of <see cref="FileNames"/>, reading each through <paramref name="load"/>.
    /// All files are read before the first registration, so a failing read registers nothing and can be retried.
    /// Later calls do nothing; returns <see langword="true"/> only for the call that registered the fonts.
    /// </summary>
    public static bool Register(Func<string, byte[]> load)
    {
        ArgumentNullException.ThrowIfNull(load);
        lock (Gate)
        {
            if (registered)
            {
                return false;
            }

            Dictionary<string, byte[]> files = FileNames.ToDictionary(name => name, load, StringComparer.Ordinal);
            return RegisterLocked(files);
        }
    }

    /// <summary>
    /// Registers fonts already loaded, keyed by file name (every name of <see cref="FileNames"/> is required).
    /// Later calls do nothing; returns <see langword="true"/> only for the call that registered the fonts.
    /// </summary>
    public static bool Register(IReadOnlyDictionary<string, byte[]> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        lock (Gate)
        {
            return !registered && RegisterLocked(files);
        }
    }

    private static bool RegisterLocked(IReadOnlyDictionary<string, byte[]> files)
    {
        string[] missing = [.. FileNames.Where(name => !files.TryGetValue(name, out byte[]? data) || data is not { Length: > 0 })];
        if (missing.Length > 0)
        {
            throw new ArgumentException($"Missing or empty font file(s): {string.Join(", ", missing)}.", nameof(files));
        }

        foreach (string name in FileNames)
        {
            FontManager.RegisterFontFromBinaryData(files[name]);
        }

        registered = true;
        return true;
    }
}
