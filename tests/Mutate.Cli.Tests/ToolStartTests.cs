using System.Reflection;
using System.Text;
using MutateNet.Tool;

namespace MutateNet.Cli.Tests;

/// <summary>
/// The start of the tool inside the test process. <see cref="ToolProcessTests"/> starts it as a program; a mutation tool that looks only
/// at its own process, such as Mutato, sees nothing of that.
/// </summary>
[Collection(nameof(ToolStartTests))]
public sealed class ToolStartTests : IDisposable
{
    private const string Extensions = "MSBuildExtensionsPath", Sdks = "MSBuildSDKsPath", NoReuse = "MSBUILDDISABLENODEREUSE";

    private readonly Encoding _encoding = Console.OutputEncoding;
    private readonly (TextWriter Output, TextWriter Error) _console = (Console.Out, Console.Error);
    private readonly Dictionary<string, string?> _variables = new[] { Extensions, Sdks, NoReuse }.ToDictionary(n => n, Environment.GetEnvironmentVariable);

    public void Dispose()
    {
        Console.OutputEncoding = _encoding;
        Console.SetOut(_console.Output);
        Console.SetError(_console.Error);
        foreach ((string name, string? value) in _variables)
        {
            Environment.SetEnvironmentVariable(name, value);
        }
    }

    private static async Task<(int Exit, string Output, string Error, string Variables)> RunAsync(string? processPath, bool littleMemory, params string[] args)
    {
        using StringWriter output = new(), error = new();
        List<string> variables = [];
        int exit = await ToolStart.RunAsync(args, processPath, littleMemory, (name, value) => variables.Add($"{name}={value}"), output, error, TestContext.Current.CancellationToken);
        return (exit, output.ToString().ReplaceLineEndings("\n"), error.ToString().ReplaceLineEndings("\n"), string.Join(';', variables));
    }

    [Theory]
    [InlineData("dotnet-mutate", "\nUsage: dotnet mutate [command]")]
    [InlineData("dotnet", "\nUsage: mutate [command]")]
    [InlineData("mutate", "\nUsage: mutate [command]")]
    [InlineData(null, "\nUsage: mutate [command]")]
    public async Task The_help_shows_the_command_that_was_typed(string? program, string usage)
    {
        string? path = program is null ? null : Path.Combine(Path.GetTempPath(), program + ".exe");
        (int exit, string output, string error, _) = await RunAsync(path, littleMemory: false, "--help");

        Assert.Multiple(
            () => exit.ShouldBe(CliApp.Success),
            () => error.ShouldBeEmpty(),
            () => output.ShouldContain(usage));
    }

    [Theory]
    [InlineData(true, NoReuse + "=1")]
    [InlineData(false, "")]
    public async Task MSBuild_keeps_no_processes_when_memory_is_short(bool littleMemory, string expected) =>
        (await RunAsync("mutate", littleMemory, "--help")).Variables.ShouldBe(expected);

    [Fact]
    public async Task The_variables_of_the_sdk_that_started_the_tool_are_taken_out()
    {
        string folder = Path.GetTempPath();
        Environment.SetEnvironmentVariable(Extensions, folder);
        Environment.SetEnvironmentVariable(Sdks, Path.Combine(folder, "Sdks"));

        await RunAsync("mutate", littleMemory: false, "--help");

        Assert.Multiple(
            () => Environment.GetEnvironmentVariable(Extensions).ShouldBeNull(),
            () => Environment.GetEnvironmentVariable(Sdks).ShouldBeNull());
    }

    [Fact]
    public async Task The_program_writes_UTF_8_to_the_console_and_gives_the_exit_code()
    {
        Console.OutputEncoding = Encoding.Latin1;
        using StringWriter output = new(), error = new();
        Console.SetOut(output);
        Console.SetError(error);

        // The compiled Main waits for the run itself, so it gets a thread of its own.
        MethodInfo main = typeof(ToolStart).Assembly.EntryPoint!;
        object? exit = await Task.Run(() => main.Invoke(null, [new[] { "--é漢" }]), TestContext.Current.CancellationToken);

        Assert.Multiple(
            () => exit.ShouldBe(2),
            () => Console.OutputEncoding.CodePage.ShouldBe(Encoding.UTF8.CodePage),
            () => output.ToString().ShouldBeEmpty(),
            () => error.ToString().ShouldStartWith("Unknown option --é漢."));
    }
}

/// <summary>These tests change the console and the environment of the process, so no other test runs beside them.</summary>
[CollectionDefinition(nameof(ToolStartTests), DisableParallelization = true)]
public sealed class ToolStartAlone;
