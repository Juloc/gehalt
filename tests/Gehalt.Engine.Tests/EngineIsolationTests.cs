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
    public void EveryEngineFileUsesOnlySystemNamespaces_AndNamesNoIoOrClock()
    {
        var files = Directory.GetFiles(EngineFolder(), "*.cs", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        foreach (var file in files)
            Assert.Empty(Violations(File.ReadAllText(file)).Select(v => $"{Path.GetFileName(file)}: {v}"));
    }

    [Theory]
    [InlineData("using X = Npgsql.NpgsqlConnection;")]
    [InlineData("using Npgsql;")]
    [InlineData("global using static Base.Data.Sql;")]
    [InlineData("using Gehalt.Data;")]
    [InlineData("var c = new Npgsql.NpgsqlConnection();")]
    [InlineData("var t = DateTime.UtcNow;")]
    [InlineData("var t = DateTimeOffset.Now;")]
    [InlineData("var t = DateTime.Today;")]
    [InlineData("var t = System.IO.File.ReadAllText(p);")]
    [InlineData("var c = new System.Net.Http.HttpClient();")]
    [InlineData("var b = Base.Sql.Quote(x);")]
    [InlineData("var o = new Microsoft.Extensions.Options.Options();")]
    public void TheGuardRejects(string line) => Assert.NotEmpty(Violations(line));

    [Theory]
    [InlineData("using System.Text.Json;")]
    [InlineData("using Json = System.Text.Json.JsonSerializer;")]
    [InlineData("var d = DateTime.DaysInMonth(2026, 2);")]
    [InlineData("var x = year.PensionBase.Value;")]
    [InlineData("// DateTime.UtcNow would be a clock in the engine")]
    public void TheGuardAccepts(string line) => Assert.Empty(Violations(line));

    // What in a file's text breaks "System namespaces only, no I/O, no clock": every using (also the alias form,
    // judged by its right side), and any forbidden name written out in full. Comment lines are not code.
    private static List<string> Violations(string text)
    {
        var found = new List<string>();
        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("//", StringComparison.Ordinal)) continue;
            var match = UsingLine().Match(line);
            if (match.Success)
            {
                var name = match.Groups[1].Value;
                if (name != "System" && !name.StartsWith("System.", StringComparison.Ordinal))
                    found.Add($"'{trimmed}' - the engine may use System namespaces only (no Base., Npgsql, Microsoft., other Gehalt.)");
            }
            if (ForbiddenName().IsMatch(line))
                found.Add($"'{trimmed}' - the engine does no I/O, no database and reads no clock");
        }
        return found;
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

    // "using X.Y;", "global using static X.Y;" and the alias form "using A = X.Y;" (not "using var" or "using (")
    [GeneratedRegex(@"^\s*(?:global\s+)?using\s+(?:static\s+)?(?:[A-Za-z_]\w*\s*=\s*)?([A-Za-z_][\w.]*)\s*;")]
    private static partial Regex UsingLine();

    // Names that are never written in the engine, also not in full (no database, no files, no network, no clock).
    [GeneratedRegex(@"(?<![\w.])(?:Microsoft\.|Base\.)|Npgsql|System\.IO|System\.Net|DateTime(?:Offset)?\.(?:Now|UtcNow|Today)")]
    private static partial Regex ForbiddenName();
}
