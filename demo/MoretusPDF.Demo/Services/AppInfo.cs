using System.Reflection;
using MoretusPDF.Fluent;

namespace MoretusPDF.Demo.Services;

/// <summary>Facts about the app shown in the shell.</summary>
public static class AppInfo
{
    public const string RepositoryUrl = "https://github.com/Atypical-Consulting/MoretusPDF";
    public const string NuGetUrl = "https://www.nuget.org/packages/MoretusPDF";

    // The library's informational version, e.g. "0.1.0+ec84ca47e26aa8ef7b3f84115efd865cb8318f52": the SDK appends the
    // commit the build was made from. Declared first: the properties below read it during type initialization.
    private static readonly (string Version, string? Commit) LibraryVersion = ReadVersion(typeof(Document).Assembly);

    /// <summary>The MoretusPDF library version (its informational version without the "+commit" suffix).</summary>
    public static string MoretusPdfVersion => LibraryVersion.Version;

    /// <summary>The full id of the commit the site was built from, or null when the build did not record one.</summary>
    public static string? Commit => LibraryVersion.Commit;

    /// <summary>
    /// The branch the site was built from: the SourceBranch MSBuild property, which the Pages workflow passes to
    /// <c>dotnet publish</c>. Null for a local build, where nothing says which branch it is.
    /// </summary>
    public static string? Branch { get; } = typeof(AppInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(attribute => attribute.Key == "SourceBranch")?.Value is { Length: > 0 } branch ? branch : null;

    /// <summary>
    /// What the footer shows: "main · ec84ca4" for the published site, "0.1.0 · ec84ca4" when the branch is unknown,
    /// and the bare version when there is no commit.
    /// </summary>
    public static string BuildLabel => Commit is null
        ? MoretusPdfVersion
        : $"{Branch ?? MoretusPdfVersion} · {Commit[..7]}";

    /// <summary>The commit on GitHub, or null when the build did not record one.</summary>
    public static Uri? CommitUrl => Commit is null ? null : new Uri($"{RepositoryUrl}/commit/{Commit}");

    // Splits "0.1.0+ec84ca4…" into the version and the commit. A suffix that is not a commit id (a hand-set
    // "+local", say) is left out rather than shown as one.
    private static (string Version, string? Commit) ReadVersion(Assembly assembly)
    {
        string? version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString(3);
        if (string.IsNullOrEmpty(version))
        {
            return ("unknown", null);
        }

        int plus = version.IndexOf('+', StringComparison.Ordinal);
        if (plus < 0)
        {
            return (version, null);
        }

        string suffix = version[(plus + 1)..];
        bool isCommit = suffix.Length >= 7 && suffix.All(char.IsAsciiHexDigit);
        return (version[..plus], isCommit ? suffix : null);
    }
}
