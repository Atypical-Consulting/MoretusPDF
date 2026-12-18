using MoretusPDF.Demo.Documents.Hello;

namespace MoretusPDF.Demo.Tests.Hello;

/// <summary>
/// The home page shows <see cref="HelloSample.Source"/> and runs <see cref="HelloSample.Create"/>. Create's own text is
/// embedded from its .cs file, so these tests compare what is shown with what runs.
/// </summary>
public sealed class HelloSampleTests
{
    private const string Prefix = "byte[] pdf = ";
    private const string CreateHead = "public static byte[] Create() => ";

    [Fact]
    public void The_shown_source_is_the_code_Create_runs()
    {
        string[] file = Lines(ReadSampleFile());

        // Create's expression body, from after "=>" to the closing ";", dedented by the class's 4 spaces.
        int start = Array.FindIndex(file, line => line.Contains(CreateHead, StringComparison.Ordinal));
        Assert.True(start >= 0, "Create() is not an expression-bodied member of HelloSample.cs.");
        List<string> body = [file[start][(file[start].IndexOf(CreateHead, StringComparison.Ordinal) + CreateHead.Length)..]];
        // The member's last line is the first one at the member's own indent (4 spaces) that ends the statement.
        bool ended = false;
        for (int i = start + 1; i < file.Length && !ended; i++)
        {
            body.Add(file[i].StartsWith("    ", StringComparison.Ordinal) ? file[i][4..] : file[i]);
            if (file[i].StartsWith("    ", StringComparison.Ordinal) && !file[i].StartsWith("     ", StringComparison.Ordinal) && file[i].EndsWith(';'))
            {
                ended = true;
            }
        }

        Assert.True(ended, "Could not find the end of Create() in HelloSample.cs: expected a line at 4 spaces of indent ending in ';'.");

        string[] shown = Lines(HelloSample.Source);
        int code = Array.FindIndex(shown, line => line.StartsWith(Prefix, StringComparison.Ordinal));
        Assert.True(code >= 0, $"Source has no '{Prefix}' statement.");
        string[] shownBody = [shown[code][Prefix.Length..], .. shown[(code + 1)..]];

        Assert.Equal(body, shownBody);
    }

    [Fact]
    public void The_shown_source_has_the_usings_of_the_file()
    {
        static string[] Usings(string[] lines) => [.. lines.TakeWhile(line => line.StartsWith("using ", StringComparison.Ordinal))];

        string[] fromFile = Usings(Lines(ReadSampleFile()));

        Assert.NotEmpty(fromFile);
        Assert.Equal(fromFile, Usings(Lines(HelloSample.Source)));
    }

    private static string[] Lines(string text) =>
        [.. text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(line => line.TrimEnd())];

    private static string ReadSampleFile()
    {
        const string name = "MoretusPDF.Demo.Documents.Hello.HelloSample.cs";
        using Stream stream = typeof(HelloSample).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"HelloSample.cs is not embedded (resource {name}).");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }
}
