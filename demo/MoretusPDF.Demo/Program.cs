using DaisyBlazor;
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

// MoretusPDF has no built-in font: the app downloads its own. Nothing font-related runs before the first render:
// MainLayout starts the download once it is on screen, and pages wait for FontStatus before generating.
builder.Services.AddSingleton(services =>
    new FontStatus(new Uri(builder.HostEnvironment.BaseAddress), services.GetRequiredService<ILogger<FontStatus>>()));

await builder.Build().RunAsync();
