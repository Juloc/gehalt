namespace Gehalt.Engine.Tests;

/// <summary>
/// Gehalt.Engine is the one German payroll formula and its statutory parameters. It stays a pure library: a single
/// PackageReference, ProjectReference or the web SDK would drag a server into it (ported from FullWorth's isolation test).
/// </summary>
public sealed class EngineIsolationTests
{
    [Fact]
    public void TheEngineHasNoDependencies()
    {
        var path = Path.Combine(Root(), "src", "Gehalt.Engine", "Gehalt.Engine.csproj");
        Assert.True(File.Exists(path), "Gehalt.Engine moved; update this guard deliberately.");
        var csproj = File.ReadAllText(path);

        Assert.DoesNotContain("<PackageReference", csproj, StringComparison.Ordinal);
        Assert.DoesNotContain("<ProjectReference", csproj, StringComparison.Ordinal);
        Assert.DoesNotContain("Microsoft.NET.Sdk.Web", csproj, StringComparison.Ordinal);
    }

    // The Dockerfile copies projects one by one: a referenced project that is not listed fails the image build after CI is green.
    [Fact]
    public void TheDockerfileCopiesTheEngine()
    {
        var content = File.ReadAllText(Path.Combine(Root(), "Dockerfile"));
        Assert.Contains("COPY src/Gehalt.Engine src/Gehalt.Engine", content, StringComparison.Ordinal);
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Gehalt.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
