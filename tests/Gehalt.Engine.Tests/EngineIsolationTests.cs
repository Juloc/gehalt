using System.Text.RegularExpressions;

namespace Gehalt.Engine.Tests;

/// <summary>
/// The engine is the one German payroll formula and its statutory parameters. Base allows no library project under src/,
/// so it lives in the app (src/Gehalt/Logic/Engine) and stays pure by this test: its files use only System namespaces,
/// and nothing outside the folder joins the namespace (ported from FullWorth's isolation test).
/// </summary>
public sealed partial class EngineIsolationTests
{
    [Fact]
    public void EveryEngineFileUsesOnlySystemNamespaces()
    {
        var files = Directory.GetFiles(EngineFolder(), "*.cs", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            foreach (var line in File.ReadAllLines(file))
            {
                var match = UsingLine().Match(line);
                if (!match.Success) continue;
                var name = match.Groups[1].Value;
                Assert.True(name == "System" || name.StartsWith("System.", StringComparison.Ordinal),
                    $"{Path.GetFileName(file)}: '{line.Trim()}' - the engine may use System namespaces only (no Base., Npgsql, Microsoft., other Gehalt.)");
            }
        }
    }

    [Fact]
    public void NoFileOutsideTheEngineFolderIsInTheEngineNamespace()
    {
        var engine = EngineFolder();
        var app = Path.Combine(Root(), "src", "Gehalt");
        foreach (var file in Directory.GetFiles(app, "*.cs", SearchOption.AllDirectories))
        {
            if (file.StartsWith(engine + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
            if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
            Assert.DoesNotContain(
                File.ReadAllLines(file),
                line => Regex.IsMatch(line, @"^\s*namespace\s+Gehalt\.Engine\b"));
        }
    }

    private static string EngineFolder()
    {
        var path = Path.Combine(Root(), "src", "Gehalt", "Logic", "Engine");
        Assert.True(Directory.Exists(path), "The engine moved; update this guard deliberately.");
        return path;
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Gehalt.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    // "using X.Y;" and "global using X.Y;" (not "using var" or "using (")
    [GeneratedRegex(@"^\s*(?:global\s+)?using\s+(?:static\s+)?([A-Za-z_][\w.]*)\s*;")]
    private static partial Regex UsingLine();
}
