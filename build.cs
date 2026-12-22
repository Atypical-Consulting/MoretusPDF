#!/usr/bin/env dotnet
#:package Isotope.DotNet
#:property GenerateDocumentationFile=true
// MoretusPDF's build: `dotnet run build.cs` lists the targets, `dotnet run build.cs -- test` runs one.
// The workflows run these targets; they only add what a runner needs (tools, artifacts, deployment).
using System.Globalization;
using System.Xml.Linq;
using Isotope;

return await new MoretusBuild(args).Run();

internal sealed partial class MoretusBuild(string[] args) : IsotopeBuild(args)
{
    private const string Solution = "MoretusPDF.slnx";
    private const string Library = "src/MoretusPDF";
    private const string Tests = "tests/MoretusPDF.Tests";
    private const string DemoSolution = "demo/MoretusPDF.Demo.slnx";
    private const string DemoApp = "demo/MoretusPDF.Demo/MoretusPDF.Demo.csproj";
    private const string CoverageResults = "artifacts/coverage";
    private const string ContainerApp = "artifacts/container-tests";
    private const double MinLineRate = 0.92;
    private const double MinBranchRate = 0.79;

    private string Configuration => Option("Release"); // --configuration

    private string SourceBranch => Option(""); // --source-branch: the branch named in the site's footer

    [Target]
    private static Cmd Restore() => DotNet.Restore(Solution);

    [Target, After(nameof(Restore))]
    private Cmd Compile() => DotNet.Build(Solution, Configuration, noRestore: true);

    [Target, After(nameof(Compile))]
    private Cmd Test() => RunTests(Tests);

    // The tests, then the coverage of the library, which must not fall below the two rates above.
    [Target, After(nameof(Compile))]
    private async Task<Step> Coverage(CancellationToken ct)
    {
        // Report names carry a timestamp: an old report would be checked with the new ones.
        if (Directory.Exists(CoverageResults))
        {
            Directory.Delete(CoverageResults, recursive: true);
        }

        Step run = await Sh.Run(
            RunTests(
                Tests,
                "--results-directory", Path.GetFullPath(CoverageResults),
                "--", "--coverlet", "--coverlet-output-format", "cobertura", "--coverlet-include", "[MoretusPDF]*"),
            ct);
        return run is Ok ? CheckCoverage() : run;
    }

    // The classes that hand their PDF/A output to veraPDF. The pdfa job of ci.yml puts it on PATH and requires it.
    [Target, After(nameof(Compile))]
    private Cmd TestPdfA() => RunTests(
        Tests,
        "--",
        "--filter-class", "MoretusPDF.Tests.OutputPdfATests",
        "--filter-class", "MoretusPDF.Tests.HelpersPortingTests",
        "--filter-class", "MoretusPDF.Tests.SignatureFieldTests",
        "--filter-class", "MoretusPDF.Tests.PdfSignerPdfATests");

    // Production runs in Linux x64 containers whose root filesystem is read-only; only /tmp is writable.
    // It publishes for another runtime, so it restores and builds on its own, after any target that uses the same obj.
    [Target, RunsAfter(nameof(Test), nameof(Coverage), nameof(TestPdfA), nameof(Pack))]
    private Cmd[] TestReadOnlyContainer() =>
    [
        DotNet.Publish(Tests, Configuration, output: ContainerApp, extra: ["-f", "net11.0", "-r", "linux-x64", "--self-contained", "false"]),
        new(
            "docker", "run", "--rm", "--platform", "linux/amd64", "--read-only", "--tmpfs", "/tmp", "-e", "HOME=/tmp", "-w", "/tmp",
            "-v", $"{Path.GetFullPath(ContainerApp)}:/app:ro",
            "mcr.microsoft.com/dotnet/runtime:11.0", "dotnet", "/app/MoretusPDF.Tests.dll"),
    ];

    // Also validates the package: its two frameworks against each other and against the last release (ADR 0044).
    [Target, After(nameof(Compile))]
    private Cmd Pack() => DotNet.Pack(Library, Configuration, noBuild: true, output: "artifacts/pkg");

    // The demo has its own solution but builds the library too: never beside a target that uses the library's obj.
    [Target, RunsAfter(nameof(Test), nameof(Coverage), nameof(TestPdfA), nameof(TestReadOnlyContainer), nameof(Pack))]
    private Cmd DemoCompile() => DotNet.Build(DemoSolution, Configuration);

    [Target, After(nameof(DemoCompile))]
    private Cmd DemoTest() => new("dotnet", "test", "--solution", DemoSolution, "-c", Configuration, "--no-build");

    // The static site, in publish/wwwroot.
    [Target, RunsAfter(nameof(DemoTest))]
    private Cmd DemoPublish() => DotNet.Publish(DemoApp, Configuration, output: "publish", extra: [$"-p:SourceBranch={SourceBranch}"]);

    // Microsoft.Testing.Platform (global.json) wants the project named by --project.
    private Cmd RunTests(string project, params string[] extra) =>
        new("dotnet", ["test", "--project", project, "-c", Configuration, "--no-build", .. extra]);

    private static Step CheckCoverage()
    {
        string[] reports = Directory.GetFiles(CoverageResults, "coverage.cobertura.*.xml", SearchOption.AllDirectories);
        if (reports.Length == 0)
        {
            return new CheckFailed($"no coverage report in {CoverageResults}");
        }

        List<string> low = [];
        foreach (string report in reports)
        {
            XElement root = XDocument.Load(report).Root!;
            double lines = Rate(root, "line-rate");
            double branches = Rate(root, "branch-rate");
            string summary = string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(report)}: lines {lines:P1}, branches {branches:P1}");
            Console.WriteLine(summary);
            if (lines < MinLineRate || branches < MinBranchRate)
            {
                low.Add(summary);
            }
        }

        return low.Count == 0
            ? new Ok()
            : new CheckFailed(string.Create(CultureInfo.InvariantCulture, $"coverage below {MinLineRate:P0} of lines or {MinBranchRate:P0} of branches: {string.Join("; ", low)}"));
    }

    private static double Rate(XElement report, string name) => double.Parse(report.Attribute(name)!.Value, CultureInfo.InvariantCulture);
}
