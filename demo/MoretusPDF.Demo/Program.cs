using System.Globalization;
using System.Resources;
using DaisyBlazor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using MoretusPDF.Demo;
using MoretusPDF.Demo.Services;

WebAssemblyHostBuilder builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddDaisyBlazor(options => options.DefaultButtonVariant = Variant.Filled);
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddScoped<PdfInterop>();
// Files handed from one tool to another ("Continue with..."): memory only, one per browser tab.
builder.Services.AddScoped<Workspace>();

// The interface language: strings from Resources/*.resx (IStringLocalizer), numbers and dates from Locale.
builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
builder.Services.AddScoped<Locale>();
// The tools' names, descriptions and keywords (Services/ToolTexts.cs): in the interface language, and in English, which
// the palette's search matches too. Read once the culture below is set.
builder.Services.AddScoped(_ =>
{
    ResourceManager resources = new("MoretusPDF.Demo.Resources.Services.ToolCatalog", typeof(App).Assembly);
    return new ToolTexts(
        key => resources.GetString(key, CultureInfo.CurrentUICulture) ?? key,
        key => resources.GetString(key, CultureInfo.InvariantCulture) ?? key);
});

// MoretusPDF has no built-in font: the app downloads its own. Nothing font-related runs before the first render:
// MainLayout starts the download once it is on screen, and pages wait for FontStatus before generating.
builder.Services.AddSingleton(services =>
    new FontStatus(new Uri(builder.HostEnvironment.BaseAddress), services.GetRequiredService<ILogger<FontStatus>>()));

WebAssemblyHost host = builder.Build();

// A French or Dutch page (fr/..., nl/...) runs in that culture. Blazor.start's applicationCulture (js/boot.js) does
// not set it under InvariantGlobalization, and Blazor fetches the satellite assembly (_framework/fr/...) of the
// current culture only, so it is set here, before RunAsync. English keeps the invariant culture: no satellite.
// The cultures carry invariant number data; Locale formats numbers with hand-built cultures instead.
NavigationManager navigation = host.Services.GetRequiredService<NavigationManager>();
UiLanguage language = UiLanguages.FromPath(navigation.ToBaseRelativePath(navigation.Uri));
if (language != UiLanguage.En)
{
    CultureInfo culture = CultureInfo.GetCultureInfo(UiLanguages.Code(language));
    CultureInfo.DefaultThreadCurrentCulture = culture;
    CultureInfo.DefaultThreadCurrentUICulture = culture;
}

await host.RunAsync();
