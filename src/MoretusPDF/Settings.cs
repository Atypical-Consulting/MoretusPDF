using MoretusPDF.Infrastructure;

namespace MoretusPDF;

/// <summary>
/// Source-compatible stand-in for QuestPDF's global <c>Settings</c>, so that start-up code such as
/// <c>MoretusPDF.Settings.License = LicenseType.Community;</c> compiles. Except for
/// <see cref="CheckIfAllTextGlyphsAreAvailable"/>, every setter accepts and ignores its value, and every getter
/// returns the behaviour MoretusPDF actually has.
/// </summary>
public static class Settings
{
    private static volatile bool checkGlyphs;

    /// <summary>Ignored: MoretusPDF is MIT licensed and needs no licence key. Always null.</summary>
    public static LicenseType? License
    {
        get => null;
        set => _ = value;
    }

    /// <summary>Ignored. Always false: layout errors are reported by <see cref="Drawing.Exceptions.DocumentLayoutException"/>.</summary>
    public static bool EnableDebugging
    {
        get => false;
        set => _ = value;
    }

    /// <summary>Ignored. Always false: there is no cache to enable.</summary>
    public static bool EnableCaching
    {
        get => false;
        set => _ = value;
    }

    /// <summary>Ignored. Always false: fonts come only from <see cref="Drawing.FontManager"/>, never from the system.</summary>
    public static bool UseEnvironmentFonts
    {
        get => false;
        set => _ = value;
    }

    /// <summary>
    /// When true, generating a document whose text contains a character that no registered font can draw (neither
    /// the requested families nor the fallback fonts) throws <see cref="Drawing.Exceptions.DocumentDrawingException"/>
    /// naming the character, as in QuestPDF. When false (the default, also in a debugger), the character prints as
    /// the primary font's empty box. Control and format characters (line feeds, soft hyphens, zero-width spaces) are
    /// never drawn and never checked.
    /// </summary>
    public static bool CheckIfAllTextGlyphsAreAvailable
    {
        get => checkGlyphs;
        set => checkGlyphs = value;
    }

    /// <summary>Same as <see cref="UseEnvironmentFonts"/>; the name QuestPDF uses since 2026.9.0. Ignored, always false: register every font through <see cref="Drawing.FontManager"/>.</summary>
    public static bool UseSystemFonts
    {
        get => false;
        set => _ = value;
    }

    /// <summary>Same as <see cref="EnableDebugging"/>; the name QuestPDF uses since 2026.9.0. Ignored, always false.</summary>
    public static bool EnableDetailedLayoutErrors
    {
        get => false;
        set => _ = value;
    }

    /// <summary>
    /// Same as <see cref="CheckIfAllTextGlyphsAreAvailable"/> (one shared state); the name QuestPDF uses since 2026.9.0.
    /// Unlike QuestPDF 2026.9.0 it defaults to false.
    /// </summary>
    public static bool ThrowOnMissingTextGlyphs
    {
        get => CheckIfAllTextGlyphsAreAvailable;
        set => CheckIfAllTextGlyphsAreAvailable = value;
    }
}
