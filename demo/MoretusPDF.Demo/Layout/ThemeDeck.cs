namespace MoretusPDF.Demo.Layout;

/// <summary>
/// The themes the app offers. They must match the daisyUI themes compiled in Styles/main.css and the
/// data-light, data-dark and data-themes attributes of the theme-init.js tag in wwwroot/index.html.
/// </summary>
public static class ThemeDeck
{
    public const string Light = "daisyblazor";
    public const string Dark = "daisyblazor-dark";

    public static IReadOnlyList<string> Themes { get; } = [Light, Dark, "corporate", "nord", "dim", "business"];

    public static IReadOnlyCollection<string> DarkThemes { get; } = [Dark, "dim", "business"];

    /// <summary>The name shown in the theme picker.</summary>
    public static string DisplayName(string theme) => theme switch
    {
        Light => "Light",
        Dark => "Dark",
        "corporate" => "Corporate",
        "nord" => "Nord",
        "dim" => "Dim",
        "business" => "Business",
        _ => theme,
    };
}
