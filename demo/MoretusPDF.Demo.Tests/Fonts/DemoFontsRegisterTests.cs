using MoretusPDF.Demo.Documents.Fonts;

namespace MoretusPDF.Demo.Tests.Fonts;

/// <summary>
/// <c>DemoFonts.RegisterCore</c> through the real <c>FontManager</c>, once per process, so each case runs in its own
/// <see cref="IsolatedDemoFonts"/> context instead of sharing the fonts the assembly fixture registered.
/// </summary>
public sealed class DemoFontsRegisterTests
{
    private static Dictionary<string, byte[]> CoreFiles() =>
        DemoFonts.CoreFileNames.ToDictionary(
            name => name,
            name => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", name)),
            StringComparer.Ordinal);

    [Fact]
    public void The_dictionary_overload_registers_fonts_a_document_can_use()
    {
        IsolatedDemoFonts.Outcome outcome = IsolatedDemoFonts.Run(CoreFiles());

        Assert.False(outcome.BeforeCore);
        Assert.Null(outcome.ErrorMessage);
        Assert.True(outcome.Registered);
        Assert.False(outcome.RegisteredAgain);
        Assert.NotNull(outcome.Pdf);
        PdfValidation.Validate(outcome.Pdf, "demo-fonts-isolated");
        Assert.Contains("Isolated registration works", PdfText.All(outcome.Pdf));
        Assert.True(PdfText.ContainsBytes(outcome.Pdf, "Roboto"), "the Roboto font must be embedded");
    }

    [Fact]
    public void A_missing_file_throws_an_ArgumentException_naming_it()
    {
        Dictionary<string, byte[]> files = CoreFiles();
        files.Remove("SourceSans3-Regular.otf");
        files["Roboto-Bold.ttf"] = [];

        IsolatedDemoFonts.Outcome outcome = IsolatedDemoFonts.Run(files);

        Assert.Equal(typeof(ArgumentException).FullName, outcome.ErrorType);
        Assert.Equal(
            "Missing or empty font file(s): Roboto-Bold.ttf, SourceSans3-Regular.otf. (Parameter 'files')",
            outcome.ErrorMessage);
        Assert.False(outcome.Registered);
        Assert.Null(outcome.Pdf);
    }
}
