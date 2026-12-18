using System.Reflection;
using System.Runtime.Loader;
using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;

namespace MoretusPDF.Demo.Tests.Fonts;

/// <summary>
/// Runs <see cref="Probe"/> in a throwaway <see cref="AssemblyLoadContext"/> holding its own copy of the demo documents,
/// of MoretusPDF and of this test assembly. <c>DemoFonts</c> and <c>FontManager</c> keep process-wide statics, and the
/// assembly fixture has already registered the fonts in the default context; a fresh context starts with nothing
/// registered, so each test sees the first registration, deterministically and whatever ran before it. The code under
/// test is the real <c>DemoFonts</c> and <c>FontManager</c>, called through their public members.
/// </summary>
internal sealed class IsolatedDemoFonts() : AssemblyLoadContext("isolated-demo-fonts", isCollectible: true)
{
    private static readonly HashSet<string> Isolated =
        ["MoretusPDF", "MoretusPDF.Demo.Documents", "MoretusPDF.Demo.Tests"];

    /// <summary>What <see cref="Probe"/> reports. Only primitives and arrays cross the context boundary.</summary>
    public sealed record Outcome(bool BeforeCore, bool Registered, bool RegisteredAgain, string? ErrorType, string? ErrorMessage, byte[]? Pdf);

    /// <summary>Runs <see cref="Probe.Run"/> with <paramref name="files"/> in a fresh context and returns what it reported.</summary>
    public static Outcome Run(IReadOnlyDictionary<string, byte[]> files)
    {
        IsolatedDemoFonts context = new();
        try
        {
            Assembly tests = context.LoadFromAssemblyName(typeof(IsolatedDemoFonts).Assembly.GetName());
            MethodInfo run = tests.GetType(typeof(Probe).FullName!)!.GetMethod(nameof(Probe.Run))!;
            object?[] result = (object?[])run.Invoke(null, [files.ToDictionary(pair => pair.Key, pair => pair.Value)])!;
            return new Outcome((bool)result[0]!, (bool)result[1]!, (bool)result[2]!, (string?)result[3], (string?)result[4], (byte[]?)result[5]);
        }
        finally
        {
            context.Unload();
        }
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name is not { } name || !Isolated.Contains(name))
        {
            return null; // the default context: the framework, PdfPig and xunit are shared.
        }

        return LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, name + ".dll"));
    }

    /// <summary>The code that runs inside the isolated context: it must stay free of anything from the default one.</summary>
    public static class Probe
    {
        public static object?[] Run(Dictionary<string, byte[]> files)
        {
            bool before = DemoFonts.IsCoreRegistered;
            bool registered = false;
            bool again = false;
            string? errorType = null;
            string? errorMessage = null;
            byte[]? pdf = null;
            try
            {
                IReadOnlyDictionary<string, byte[]> core = files;
                registered = DemoFonts.RegisterCore(core);
                again = DemoFonts.RegisterCore(core);
                pdf = Document.Create(container => container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.DefaultTextStyle(style => style.FontSize(12).FontFamily(DemoFonts.Roboto));
                    page.Content().Text("Isolated registration works");
                })).GeneratePdf();
            }
            catch (Exception exception)
            {
                errorType = exception.GetType().FullName;
                errorMessage = exception.Message;
            }

            return [before, registered, again, errorType, errorMessage, pdf];
        }
    }
}
