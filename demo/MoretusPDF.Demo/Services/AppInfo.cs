using System.Reflection;
using MoretusPDF.Fluent;

namespace MoretusPDF.Demo.Services;

/// <summary>Facts about the app shown in the shell.</summary>
public static class AppInfo
{
    public const string RepositoryUrl = "https://github.com/Atypical-Consulting/MoretusPDF";
    public const string NuGetUrl = "https://www.nuget.org/packages/MoretusPDF";

    /// <summary>The MoretusPDF library version (its informational version without the "+commit" suffix).</summary>
    public static string MoretusPdfVersion { get; } = ReadVersion(typeof(Document).Assembly);

    private static string ReadVersion(Assembly assembly)
    {
        string? version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString(3);
        if (string.IsNullOrEmpty(version))
        {
            return "unknown";
        }

        int plus = version.IndexOf('+', StringComparison.Ordinal);
        return plus >= 0 ? version[..plus] : version;
    }
}
