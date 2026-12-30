using MutateNet.Core;
using MutateNet.Java;
using MutateNet.Mtp;
using MutateNet.Tree;

namespace MutateNet.Cli.Tests;

/// <summary>Compiled code reads what the source says about its mutants: comments, blocks and .editorconfig, at the lines of the debug information.</summary>
public sealed class CompiledLeavesOutTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-out-").FullName;

    public void Dispose() => TestSandbox.TryDeleteDirectory(_root);

    [Theory]
    [InlineData("wasm")]
    [InlineData("native")]
    [InlineData("llvm")]
    public async Task Compiled_C_leaves_out_what_its_source_says(string kind)
    {
        Assert.SkipWhen(kind == "native" && !OperatingSystem.IsWindows() && !OperatingSystem.IsLinux(), "The program is for Linux and Windows.");
        Assert.SkipWhen(kind == "llvm" && ToolPath.Find("clang", null, Environment.GetEnvironmentVariable) is null, "clang was not found.");
        Copy("compiled-calculator");
        string product = kind == "native" ? "mul-to-add" : "mul-to-div"; // no change of one instruction makes a division
        string[] ignored = [$"{kind}.compare.", $"{kind}.arith.{product}"];
        string[] lines = await File.ReadAllLinesAsync(Path.Combine(_root, "src", "calculator.c"), TestContext.Current.CancellationToken);
        // The programs are built already, so no line may move.
        lines[1] = "// #START MUTATE_DISABLE_LINES";
        lines[6] = "// #END MUTATE_DISABLE_LINES";
        lines[10] += $" // mutate-disable-line {kind}.arith.{product} -- slow";
        await File.WriteAllLinesAsync(Path.Combine(_root, "src", "calculator.c"), lines, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(_root, ".editorconfig"), $"root = true\n[*.c]\nmutate_mutator.{kind}.compare.severity = none\n", TestContext.Current.CancellationToken);
        string[] what = kind switch
        {
            "wasm" => ["--wasm", Path.Combine(_root, "calculator.wasm")],
            "native" => ["--native", Path.Combine(_root, OperatingSystem.IsWindows() ? "calculator.exe" : "calculator")],
            _ => ["--llvm", "clang -g -O0 src/calculator.c tests/main.c -o built", "--llvm-program", "built"],
        };

        (int exit, Mutant[] mutants, string error) = await RunAsync(what);

        exit.ShouldBe(0, error);
        Mutant[] code = [.. mutants.Where(m => m.FilePath.EndsWith("calculator.c", StringComparison.Ordinal))];
        Assert.Multiple(
            () => code.Where(m => m.Location.StartLine < 7).ShouldNotBeEmpty(),
            () => code.Where(m => m.Location.StartLine < 7).ShouldAllBe(m => m.Status == MutantStatus.Ignored && m.StatusReason!.Contains("MUTATE_DISABLE_LINES")),
            () => code.Single(m => m.Location.StartLine == 11 && m.MutatorId == $"{kind}.arith.{product}").StatusReason.ShouldBe("Left out by mutate-disable-line (src/calculator.c:11): slow"),
            () => code.Where(m => m.Location.StartLine > 7 && m.MutatorId.StartsWith($"{kind}.compare.", StringComparison.Ordinal)).ShouldNotBeEmpty(),
            () => code.Where(m => m.Location.StartLine > 7 && m.MutatorId.StartsWith($"{kind}.compare.", StringComparison.Ordinal)).ShouldAllBe(m => m.StatusReason!.Contains(".editorconfig")),
            () => code.Where(m => m.Location.StartLine > 7 && !ignored.Any(i => m.MutatorId.StartsWith(i, StringComparison.Ordinal))).ShouldNotBeEmpty(),
            () => code.Where(m => m.Location.StartLine > 7 && !ignored.Any(i => m.MutatorId.StartsWith(i, StringComparison.Ordinal))).ShouldAllBe(m => m.Status == MutantStatus.Pending));

        lines[10] = lines[10].Replace(product, "mul-to", StringComparison.Ordinal);
        await File.WriteAllLinesAsync(Path.Combine(_root, "src", "calculator.c"), lines, TestContext.Current.CancellationToken);

        (exit, _, error) = await RunAsync(what);

        exit.ShouldNotBe(0);
        error.Replace('\\', '/').ShouldContain($"src/calculator.c:11: ");
        error.ShouldContain($"{kind}.arith.{product}");
    }

    [Fact]
    public async Task Java_bytecode_leaves_out_what_Java_and_Kotlin_say()
    {
        try
        {
            JavaEngine.Locate();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
        }

        Copy("java-bytecode");
        // Lombok's code is at the line of its annotation.
        Replace("src/main/java/shop/Item.java", "@Data", "// mutate-disable-next-line bytecode.compare.*, bytecode.boolean.*\n@Data");
        Replace("src/main/kotlin/shop/Prices.kt", "fun flags(", "/* mutate-disable-line */ fun flags(");

        (int exit, Mutant[] mutants, string error) = await RunAsync("--project", Path.Combine(_root, "pom.xml"), "--bytecode", "generated");

        exit.ShouldBe(0, error);
        Mutant[] item = [.. mutants.Where(m => m.FilePath.EndsWith("Item.java", StringComparison.Ordinal) && m.MutatorId.StartsWith("bytecode.", StringComparison.Ordinal))];
        Mutant[] kotlin = [.. mutants.Where(m => m.FilePath.EndsWith("Prices.kt", StringComparison.Ordinal))];
        Assert.Multiple(
            () => item.Where(m => m.Status == MutantStatus.Ignored).Select(m => m.MutatorId[..m.MutatorId.LastIndexOf('.')]).Distinct().ShouldBe(["bytecode.compare", "bytecode.boolean"], ignoreOrder: true),
            () => item.Where(m => m.Status != MutantStatus.Ignored).Select(m => m.MutatorId).Distinct().ShouldBe(["bytecode.condition.negate"]),
            () => kotlin.Where(m => m.Status == MutantStatus.Ignored).Select(m => m.Location.StartLine).Distinct().ShouldBe([25]),
            () => kotlin.Where(m => m.Location.StartLine != 25).ShouldAllBe(m => m.Status == MutantStatus.Pending));
    }

    private async Task<(int Exit, Mutant[] Mutants, string Error)> RunAsync(params string[] arguments)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        string folder = Path.Combine(_root, ".mutate");
        string[] project = arguments.Contains("--project") ? [] : ["--project", _root];
        int exit = await CliApp.RunAsync(["run", .. project, .. arguments, "--output", folder, "--no-test", "--reporter", "json"], "mutate", output, error, TestContext.Current.CancellationToken);
        string report = Path.Combine(folder, "mutate-report.json");
        if (exit != 0)
        {
            return (exit, [], error.ToString());
        }

        await using FileStream stream = File.OpenRead(report);
        MutationReport read = (await MutationReport.ReadAsync(stream, TestContext.Current.CancellationToken))!;
        return (exit, [.. read.Projects.SelectMany(p => p.Files).SelectMany(f => f.Mutants)], error.ToString());
    }

    private void Replace(string file, string old, string @new)
    {
        string path = Path.Combine(_root, file);
        string text = File.ReadAllText(path);
        text.ShouldContain(old);
        File.WriteAllText(path, text.Replace(old, @new, StringComparison.Ordinal));
    }

    private void Copy(string fixture)
    {
        DirectoryInfo directory = new(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory.FullName, "mutate.net.slnx")))
        {
            directory = directory.Parent ?? throw new InvalidOperationException("The repository was not found.");
        }

        string source = Path.Combine(directory.FullName, "tests", "fixtures", fixture);
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, file);
            if (relative.Split(Path.DirectorySeparatorChar)[0] is not ("target" or ".mutate"))
            {
                string to = Path.Combine(_root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
        }
    }
}
