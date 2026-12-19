using Microsoft.AspNetCore.Components;

namespace MoretusPDF.Demo.Services;

/// <summary>
/// The interface language of the current page, read from its URL (the first segment under the base: fr/ or nl/,
/// none for English), the links that keep a visitor in that language, and the way numbers, sizes and dates are
/// written in it. Every number, size or date shown in the UI goes through here; file names and PDF content never
/// depend on the interface language. The logic lives in <see cref="UiLanguages"/>, which the tests cover.
/// </summary>
/// <remarks>
/// Strings come from resx files read with <c>IStringLocalizer</c>. A component injects its own as <c>L</c>
/// (<c>@inject IStringLocalizer&lt;Merge&gt; L</c>, file Resources/Pages/Merge.resx for Pages/Merge.razor) and the
/// shared words as <c>S</c> (<c>@inject IStringLocalizer&lt;SharedText&gt; S</c>, file Resources/SharedText.resx),
/// always with literal keys. ResourceCompletenessTests explains the rules the files follow.
/// </remarks>
public sealed class Locale(NavigationManager navigation)
{
    /// <summary>The language of the current page.</summary>
    public UiLanguage Language => UiLanguages.FromPath(BaseRelativePath);

    /// <summary>"en", "fr" or "nl", for <c>lang</c> attributes and the like.</summary>
    public string Code => UiLanguages.Code(Language);

    /// <summary>The current page without its language prefix, query or fragment: "merge" for fr/merge?x=1.</summary>
    public string Page => UiLanguages.PagePath(BaseRelativePath);

    private string BaseRelativePath => navigation.ToBaseRelativePath(navigation.Uri);

    /// <summary>The link to a page (base-relative, no language prefix) in the current language: "merge", "fr/merge", "nl/".</summary>
    public string Href(string baseRelative) => UiLanguages.Href(Language, baseRelative);

    /// <summary>The current page in another language: "nl/merge" for fr/merge.</summary>
    public string Alternate(UiLanguage language) => UiLanguages.Alternate(BaseRelativePath, language);

    /// <inheritdoc cref="UiLanguages.Number(UiLanguage, decimal)"/>
    public string Number(decimal value) => UiLanguages.Number(Language, value);

    /// <inheritdoc cref="UiLanguages.Number(UiLanguage, double)"/>
    public string Number(double value) => UiLanguages.Number(Language, value);

    /// <inheritdoc cref="UiLanguages.Integer"/>
    public string Integer(long value) => UiLanguages.Integer(Language, value);

    /// <inheritdoc cref="UiLanguages.Bytes"/>
    public string Bytes(long size) => UiLanguages.Bytes(Language, size);

    /// <inheritdoc cref="UiLanguages.Date"/>
    public string Date(DateOnly date) => UiLanguages.Date(Language, date);

    /// <inheritdoc cref="UiLanguages.Milliseconds"/>
    public string Milliseconds(TimeSpan elapsed) => UiLanguages.Milliseconds(Language, elapsed);
}
