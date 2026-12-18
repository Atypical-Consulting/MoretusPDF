using MoretusPDF.Demo.Documents.Fonts;

[assembly: AssemblyFixture(typeof(MoretusPDF.Demo.Tests.FontFixture))]

namespace MoretusPDF.Demo.Tests;

/// <summary>Registers the app's fonts (linked from the web app's wwwroot/fonts) once for the test assembly.</summary>
public sealed class FontFixture
{
    public FontFixture() =>
        DemoFonts.Register(name => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", name)));
}
