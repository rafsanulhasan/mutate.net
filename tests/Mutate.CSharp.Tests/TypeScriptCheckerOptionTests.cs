using System.Text.Json;
using MutateNet.Cli;

namespace MutateNet.CSharp.Tests;

/// <summary>--ts-checker, --checker and the checker key of mutate.json, end to end on tests/fixtures/js-calculator.</summary>
public sealed class TypeScriptCheckerOptionTests : IDisposable
{
    private readonly string _output = Path.Combine(Path.GetTempPath(), "mutate-tschecker-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_output))
        {
            Directory.Delete(_output, recursive: true);
        }
    }

    private static string Sample => Path.Combine(RepositoryRoot(), "tests", "fixtures", "js-calculator");

    [Theory]
    [InlineData("--ts-checker")]
    [InlineData("--checker", "typescript")]
    public void Both_spellings_parse(params string[] option)
    {
        CommandLine commandLine = CommandLine.Parse(["run", .. option]);

        Assert.Empty(commandLine.Errors);
        Assert.True(commandLine.Has("--ts-checker") || commandLine.Value("--checker") == "typescript");
    }

    [Fact]
    public async Task An_unknown_checker_is_a_usage_error()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        int exit = await CliApp.RunAsync(["run", "--project", Sample, "--output", _output, "--no-test", "--checker", "flow"], "dotnet mutate", output, error, TestContext.Current.CancellationToken);

        Assert.Equal(CliApp.UsageError, exit);
        Assert.Contains("Unknown checker 'flow'", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--ts-checker")]
    [InlineData("--checker", "typescript")]
    public async Task The_checker_marks_compile_errors_and_reports_them(params string[] option)
    {
        Assert.SkipUnless(Directory.Exists(Path.Combine(Sample, "node_modules", "typescript")), "Run 'npm ci' in tests/fixtures/js-calculator first.");
        using var output = new StringWriter();
        using var error = new StringWriter();

        int exit = await CliApp.RunAsync(
            ["run", "--project", Sample, "--output", _output, "--no-test", "--reporter", "json", "--js-engine", "babel", .. option],
            "dotnet mutate",
            output,
            error,
            TestContext.Current.CancellationToken);

        Assert.True(exit == CliApp.Success, error.ToString() + output);
        string text = output.ToString();
        Assert.Contains("TypeScript checker (typescript ", text, StringComparison.Ordinal);
        Assert.Contains(": 7 of 46 mutants do not compile and are not tested;", text, StringComparison.Ordinal);
        Assert.Contains("Mutants   39 placed (not counted: 7 compile errors, 0 ignored)", text, StringComparison.Ordinal);
        Assert.Contains("  typecheck ", text, StringComparison.Ordinal);

        using JsonDocument report = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(_output, "mutate-report.json"), TestContext.Current.CancellationToken));
        JsonElement[] mutants = [.. report.RootElement.GetProperty("projects")[0].GetProperty("files").EnumerateArray().SelectMany(f => f.GetProperty("mutants").EnumerateArray())];
        Assert.Equal(7, mutants.Count(m => m.GetProperty("status").GetString() == "CompileError"));
    }

    [Theory]
    [InlineData(new string[0], 7)]
    [InlineData(new[] { "--checker", "none" }, 0)]
    public async Task Mutate_json_turns_the_checker_on_and_the_command_line_off(string[] option, int compileErrors)
    {
        Assert.SkipUnless(Directory.Exists(Path.Combine(Sample, "node_modules", "typescript")), "Run 'npm ci' in tests/fixtures/js-calculator first.");
        Directory.CreateDirectory(_output);
        string config = Path.Combine(_output, "mutate.json");
        await File.WriteAllTextAsync(config, $$"""{ "project": {{JsonSerializer.Serialize(Path.Combine(Sample, "package.json"))}}, "jsEngine": "babel", "checker": "typescript" }""", TestContext.Current.CancellationToken);
        using var output = new StringWriter();
        using var error = new StringWriter();

        int exit = await CliApp.RunAsync(
            ["run", "--config", config, "--output", Path.Combine(_output, "out"), "--no-test", .. option],
            "dotnet mutate",
            output,
            error,
            TestContext.Current.CancellationToken);

        Assert.True(exit == CliApp.Success, error.ToString() + output);
        Assert.Contains($"Mutants   {46 - compileErrors} placed (not counted: {compileErrors} compile errors, 0 ignored)", output.ToString(), StringComparison.Ordinal);
        Assert.Equal(compileErrors > 0, output.ToString().Contains("TypeScript checker", StringComparison.Ordinal));
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "mutate.net.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the repository root.");
    }
}
