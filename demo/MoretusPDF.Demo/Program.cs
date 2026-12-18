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

// MoretusPDF has no built-in font: fetch the app's own font files and register them before the first render.
// A failure does not stop the app; the layout shows the error instead.
using (HttpClient http = new() { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) })
{
    builder.Services.AddSingleton(await FontStatus.LoadAsync(http));
}

await builder.Build().RunAsync();
