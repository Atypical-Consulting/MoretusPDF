using MoretusPDF.Drawing;

namespace MoretusPDF.Demo.Documents.Fonts;

/// <summary>
/// The fonts every demo document uses, registered once per process. MoretusPDF has no built-in font:
/// the first family registered is the default one, so Roboto goes first, then Source Sans 3 (which also
/// serves as the fallback for characters Roboto lacks).
/// </summary>
/// <remarks>
/// The web app registers them in two stages so that it can show its first page before any font is downloaded:
/// <see cref="CoreFileNames"/> as soon as the page is up, <see cref="ExtraFileNames"/> only when a document asks
/// for them. Output must not depend on what the visitor opened first, so the split follows how
/// <c>FontManager</c> resolves fonts:
/// <list type="bullet">
/// <item>Characters missing from the requested families are looked up in every registered family, in
/// registration order. Source Sans 3 is that fallback for Roboto, so it is part of the core: registered later,
/// the same invoice text could come out differently before and after a visit to the gallery.</item>
/// <item>Within a family, a face is picked by CSS weight matching. Roboto Light (300) is only chosen for an
/// upright weight below 400, which only the Typography sample asks for; every other request keeps the face it
/// would get with all files registered. Registering it later therefore changes no other document, and the
/// Typography sample always registers it before it is generated (<see cref="SampleNeedsExtras"/>).</item>
/// </list>
/// </remarks>
public static class DemoFonts
{
    /// <summary>The default family (Apache-2.0).</summary>
    public const string Roboto = "Roboto";

    /// <summary>The second family, a CFF (.otf) font (SIL OFL 1.1).</summary>
    public const string SourceSans3 = "Source Sans 3";

    /// <summary>The files every document may need, in registration order: Roboto first, as the default family.</summary>
    public static IReadOnlyList<string> CoreFileNames { get; } =
    [
        "Roboto-Regular.ttf",
        "Roboto-Bold.ttf",
        "Roboto-Italic.ttf",
        "Roboto-Medium.ttf",
        "SourceSans3-Regular.otf",
    ];

    /// <summary>The files only some documents need (see <see cref="SampleNeedsExtras"/>), registered after the core ones.</summary>
    public static IReadOnlyList<string> ExtraFileNames { get; } =
    [
        "Roboto-Light.ttf",
    ];

    /// <summary>Every font file, in registration order. The web app serves them from <c>wwwroot/fonts</c>.</summary>
    public static IReadOnlyList<string> FileNames { get; } = [.. CoreFileNames, .. ExtraFileNames];

    // Declared after the file lists: static initializers run in textual order.
    private static readonly FontRegistration Registration = new(CoreFileNames, ExtraFileNames, FontManager.RegisterFontFromBinaryData);

    /// <summary>Whether the core files are registered, so every document but the ones needing extras can be generated.</summary>
    public static bool IsCoreRegistered => Registration.IsCoreRegistered;

    /// <summary>Whether every file, core and extras, is registered.</summary>
    public static bool IsRegistered => Registration.IsCoreRegistered && Registration.AreExtrasRegistered;

    /// <summary>Whether generating this gallery sample needs <see cref="ExtraFileNames"/>: only Typography uses Roboto Light.</summary>
    public static bool SampleNeedsExtras(string sampleId) => string.Equals(sampleId, "typography", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Registers every file not registered yet, reading each through <paramref name="load"/>.
    /// All the files needed are read before the first registration, so a failing read registers nothing and can be retried.
    /// Returns <see langword="true"/> only when this call registered something.
    /// </summary>
    public static bool Register(Func<string, byte[]> load) => Registration.RegisterAll(load);

    /// <summary>
    /// Registers the <see cref="CoreFileNames"/>, keyed by file name (each one is required).
    /// Later calls do nothing; returns <see langword="true"/> only for the call that registered them.
    /// </summary>
    public static bool RegisterCore(IReadOnlyDictionary<string, byte[]> files) => Registration.RegisterCore(files);

    /// <summary>
    /// Registers the <see cref="ExtraFileNames"/>, keyed by file name (each one is required), once the core files are.
    /// Later calls do nothing; returns <see langword="true"/> only for the call that registered them.
    /// </summary>
    public static bool RegisterExtras(IReadOnlyDictionary<string, byte[]> files) => Registration.RegisterExtras(files);
}
