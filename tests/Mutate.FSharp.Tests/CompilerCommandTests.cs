using System.Text.Json;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.FSharp.Tests;

/// <summary>How the fsc command line is read from MSBuild and used again, with a fake dotnet.</summary>
public sealed class CompilerCommandTests : IDisposable
{
    private static readonly Dictionary<string, string> s_release = new() { ["Configuration"] = "Release", ["TargetFramework"] = "net10.0" };

    private readonly FakeProject _project = new();

    public void Dispose() => _project.Dispose();

    private Task<CompilerCommand> ReadAsync(IReadOnlyDictionary<string, string>? properties = null) =>
        CompilerCommand.ReadAsync(_project.FilePath, properties ?? s_release, _project.Dotnet.FilePath, TestContext.Current.CancellationToken);

    private async Task<string> ErrorAsync() => (await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAsync())).Message;

    [Fact]
    public async Task Reads_options_sources_and_compiler_with_one_design_time_build()
    {
        _project.Answer("A.fs", "sub/B.fs", "--optimize-", "-r:x.dll", "@more.rsp");

        CompilerCommand command = await new CallersContext().CheckAsync(() => ReadAsync());

        Assert.Equal(_project.Folder, command.ProjectDirectory);
        Assert.Equal(_project.Compiler, command.Compiler);
        Assert.Equal(_project.Fsc.FilePath, command.Dotnet);
        Assert.Equal("Calc.dll", command.TargetFileName);
        Assert.Equal(["--optimize-", "-r:x.dll", "@more.rsp"], command.Options);
        Assert.Equal([_project.PathOf("A.fs"), _project.PathOf("sub", "B.fs")], command.Sources);
        FakeCall call = Assert.Single(_project.Dotnet.Calls);
        Assert.Equal(Path.GetFileName(_project.Folder), Path.GetFileName(call.Directory));
        Assert.Equal(
            [
                "msbuild", _project.FilePath, "-nologo", "-t:Compile", "-p:ProvideCommandLineArgs=true", "-p:SkipCompilerExecution=true",
                "-p:BuildProjectReferences=false", "-p:NonExistentFile=__mutate_net_nonexistent__", "-getItem:FscCommandLineArgs",
                "-getProperty:TargetPath", "-getProperty:TargetFileName", "-getProperty:TargetFrameworks",
                "-getProperty:DotnetFscCompilerPath", "-getProperty:DOTNET_HOST_PATH", "-p:Configuration=Release", "-p:TargetFramework=net10.0",
            ],
            call.Arguments);
    }

    [Fact]
    public async Task Text_before_the_answer_and_quotes_around_the_compiler_are_ignored()
    {
        _project.Properties["DotnetFscCompilerPath"] = $" \"{_project.Compiler}\" ";
        _project.Properties.Remove("DOTNET_HOST_PATH");
        _project.Properties["TargetFileName"] = "Other.dll";
        _project.Dotnet.Answer(new FakeAnswer { Output = "Welcome!\n" + _project.Json("A.fs") });

        CompilerCommand command = await new CallersContext().CheckAsync(() => ReadAsync());

        Assert.Equal(_project.Compiler, command.Compiler);
        Assert.Equal(_project.Dotnet.FilePath, command.Dotnet);
        Assert.Equal("Other.dll", command.TargetFileName);
    }

    [Fact]
    public async Task A_project_without_output_is_built_first()
    {
        string built = _project.Json("A.fs");
        _project.Properties["TargetPath"] = _project.PathOf("missing.dll");
        _project.Dotnet.Answer(
            new FakeAnswer { WhenArgument = "msbuild", Times = 1, Output = _project.Json("A.fs") },
            new FakeAnswer { WhenArgument = "build" },
            new FakeAnswer { WhenArgument = "msbuild", Output = built });

        CompilerCommand command = await new CallersContext().CheckAsync(() => ReadAsync());

        Assert.Equal([_project.PathOf("A.fs")], command.Sources);
        Assert.Equal(["msbuild", "build", "msbuild"], _project.Dotnet.Calls.Select(c => c.Arguments[0]));
        Assert.Equal(
            ["build", _project.FilePath, "-nologo", "-v:q", "-p:Configuration=Release", "-f", "net10.0"],
            _project.Dotnet.Calls[1].Arguments);
        Assert.Equal(Path.GetFileName(_project.Folder), Path.GetFileName(_project.Dotnet.Calls[1].Directory));
    }

    [Theory]
    [InlineData("no answer")]
    [InlineData("{ broken")]
    [InlineData("{}")]
    [InlineData("{\"Properties\": {}, \"Items\": {}}")]
    public async Task An_unusable_first_answer_builds_the_project(string answer)
    {
        _project.Dotnet.Answer(
            new FakeAnswer { WhenArgument = "msbuild", Times = 1, Output = answer },
            new FakeAnswer { WhenArgument = "build" },
            new FakeAnswer { WhenArgument = "msbuild", Output = _project.Json("A.fs") });

        Assert.Equal([_project.PathOf("A.fs")], (await ReadAsync()).Sources);
    }

    [Fact]
    public async Task An_answer_without_items_builds_the_project()
    {
        _project.Dotnet.Answer(
            new FakeAnswer { WhenArgument = "msbuild", Times = 1, Output = JsonSerializer.Serialize(new { _project.Properties }) },
            new FakeAnswer { WhenArgument = "build" },
            new FakeAnswer { WhenArgument = "msbuild", Output = _project.Json("A.fs") });

        Assert.Equal([_project.PathOf("A.fs")], (await ReadAsync()).Sources);
        Assert.Equal(3, _project.Dotnet.Calls.Count);
    }

    [Fact]
    public async Task A_command_line_without_arguments_builds_the_project()
    {
        _project.Dotnet.Answer(
            new FakeAnswer { WhenArgument = "msbuild", Times = 1, Output = _project.Json() },
            new FakeAnswer { WhenArgument = "build" },
            new FakeAnswer { WhenArgument = "msbuild", Output = _project.Json("A.fs") });

        Assert.Equal([_project.PathOf("A.fs")], (await ReadAsync()).Sources);
    }

    [Fact]
    public async Task A_build_that_fails_says_why()
    {
        _project.Dotnet.Answer(
            new FakeAnswer { WhenArgument = "msbuild", Output = "nothing" },
            new FakeAnswer { WhenArgument = "build", Output = "\nerror FS0001: no\n", Error = "stopped\n", ExitCode = 3 });

        Assert.Equal($"Building Calc.fsproj failed (exit code 3):{Environment.NewLine}error FS0001: no\nstopped", await ErrorAsync());
        Assert.Equal(2, _project.Dotnet.Calls.Count);
    }

    [Fact]
    public async Task An_answer_that_stays_unreadable_is_an_error()
    {
        _project.Dotnet.Answer(new FakeAnswer { Output = "nothing" });

        Assert.Equal("MSBuild could not read the compiler command line of Calc.fsproj.", await ErrorAsync());
    }

    [Theory]
    [InlineData("net8.0;net10.0", "Calc.fsproj targets several frameworks (net8.0;net10.0). Pick one with --framework <name>.")]
    [InlineData("net10.0", "MSBuild gave no fsc command line for Calc.fsproj.")]
    [InlineData("", "MSBuild gave no fsc command line for Calc.fsproj.")]
    public async Task No_command_line_is_an_error(string frameworks, string message)
    {
        _project.Properties["TargetFrameworks"] = frameworks;
        _project.Answer();

        Assert.Equal(message, await ErrorAsync());
    }

    [Theory]
    [InlineData("/nowhere/fsc.dll")]
    [InlineData("")]
    public async Task A_missing_compiler_is_an_error(string compiler)
    {
        _project.Properties["DotnetFscCompilerPath"] = compiler;
        _project.Answer("A.fs");

        Assert.Equal($"The F# compiler (fsc.dll) of Calc.fsproj was not found: DotnetFscCompilerPath is '{compiler}'.", await ErrorAsync());
    }

    [Fact]
    public async Task Compiles_with_the_projects_options_except_its_outputs()
    {
        _project.Fsc.Answer(new FakeAnswer { Output = "compiled", ExitCode = 4 });
        _project.Answer(
            "-o:obj/Calc.dll", "--out:obj/Calc.dll", "--refout:ref/Calc.dll", "--refonly", "--refonly+", "--doc:Calc.xml", "--pdb:Calc.pdb", "--warnaserror+:3239", "--warnaserror",
            "-g", "--define:A B", "--quoted:\"a b\"", "A.fs", "B.fs", "C D.fs");
        CompilerCommand command = await new CallersContext().CheckAsync(() => ReadAsync());
        string response = _project.PathOf("work", "new", "fsc.rsp");
        string output = _project.PathOf("out", "Calc.dll");

        ProcessResult result = await new CallersContext().CheckAsync(() => command.CompileAsync(
            output,
            _project.PathOf("Control.fs"),
            new Dictionary<string, string> { [_project.PathOf("B.fs")] = "/mutated/B.fs" },
            response,
            TestContext.Current.CancellationToken));

        Assert.Equal((4, "compiled"), (result.ExitCode, result.Output));
        FakeCall call = Assert.Single(_project.Fsc.Calls);
        Assert.Equal([_project.Compiler, "@" + response], call.Arguments);
        Assert.Equal(Path.GetFileName(_project.Folder), Path.GetFileName(call.Directory));
        Assert.Equal(
            [
                "-g", "--define:A B", "--quoted:\"a b\"", "--out:" + output, "--pdb:" + _project.PathOf("out", "Calc.pdb"),
                _project.PathOf("Control.fs"), _project.PathOf("A.fs"), "/mutated/B.fs", _project.PathOf("C D.fs"),
            ],
            await File.ReadAllLinesAsync(response, TestContext.Current.CancellationToken));
    }
}
