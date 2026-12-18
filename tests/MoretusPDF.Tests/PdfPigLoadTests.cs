using System.Reflection;
using System.Runtime.Loader;
using MoretusPDF.Drawing;
using MoretusPDF.Fluent;

namespace MoretusPDF.Tests;

/// <summary>
/// Generating a document that imports no PDF page must not load PdfPig (issue #49): on the Mono runtime of
/// Blazor WebAssembly a method that names a PdfPig type loads the assembly as soon as it runs, which stops
/// PdfPig from being lazy-loaded. The probe runs in an isolated context that refuses PdfPig, because the
/// default context of this process has already loaded it.
/// </summary>
public sealed class PdfPigLoadTests
{
    [Fact]
    public void Document_without_imported_page_does_not_load_PdfPig()
    {
        using IsolatedContext context = new();

        byte[] pdf = context.Run(nameof(PdfPigLoadProbe.RenderText), null);

        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5), StringComparison.Ordinal);
        Assert.Empty(context.Refused);
        Assert.DoesNotContain(context.Assemblies, a => a.GetName().Name!.StartsWith("UglyToad", StringComparison.Ordinal));
    }

    [Fact]
    public void Probe_notices_PdfPig_when_a_page_is_imported()
    {
        using IsolatedContext context = new();

        Assert.ThrowsAny<Exception>(() => context.Run(nameof(PdfPigLoadProbe.RenderImportedPage), Assets.Read("Corpus/fw9.pdf")));

        Assert.NotEmpty(context.Refused);
    }

    [Fact]
    public void Document_with_imported_page_renders_in_default_context()
    {
        byte[] pdf = PdfPigLoadProbe.RenderImportedPage(Assets.Path("Fonts/Roboto-Regular.ttf"), Assets.Read("Corpus/fw9.pdf"));

        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5), StringComparison.Ordinal);
    }

    private sealed class IsolatedContext : AssemblyLoadContext, IDisposable
    {
        private readonly List<string> refused = [];

        public IsolatedContext()
            : base(isCollectible: true)
        {
        }

        public IReadOnlyList<string> Refused => refused;

        public byte[] Run(string method, byte[]? argument)
        {
            Assembly tests = LoadFromAssemblyPath(typeof(PdfPigLoadTests).Assembly.Location);
            MethodInfo probe = tests.GetType(typeof(PdfPigLoadProbe).FullName!)!.GetMethod(method)!;
            try
            {
                return (byte[])probe.Invoke(null, [Assets.Path("Fonts/Roboto-Regular.ttf"), argument])!;
            }
            catch (TargetInvocationException e) when (e.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }

        public void Dispose() => Unload();

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            string name = assemblyName.Name ?? string.Empty;
            if (name.StartsWith("UglyToad", StringComparison.Ordinal))
            {
                refused.Add(name);
                throw new FileNotFoundException("PdfPig is refused in this context.", name);
            }

            // MoretusPDF itself is loaded here, so the library under test is this context's own copy.
            if (name == "MoretusPDF")
            {
                return LoadFromAssemblyPath(typeof(Document).Assembly.Location);
            }

            return null;
        }
    }
}

/// <summary>Entry points run inside the isolated context; they reference only MoretusPDF.</summary>
public static class PdfPigLoadProbe
{
    public static byte[] RenderText(string font, byte[]? unused) => Prepare(font, () => Document.Create(container => container.Page(page =>
    {
        page.Size(200, 200);
        page.Content().Text("No imported page here");
    })).GeneratePdf());

    public static byte[] RenderImportedPage(string font, byte[] template) => Prepare(font, () => Document.Create(container => container.Page(page =>
    {
        page.Size(200, 200);
        page.Background().PdfPage(template);
    })).GeneratePdf());

    private static byte[] Prepare(string font, Func<byte[]> render)
    {
        FontManager.RegisterFontFromFile(font);
        return render();
    }
}
