using System.ComponentModel;
using System.Runtime.InteropServices;
using MutateNet.Testing;

namespace MutateNet.Core.Tests;

public sealed class ProcessRunnerTests
{
    private static readonly string s_folder = Path.TrimEndingDirectorySeparator(Path.GetTempPath());

    [Fact]
    public async Task A_process_gets_its_arguments_folder_and_environment_and_gives_back_its_streams()
    {
        using var program = new FakeCommand(new FakeAnswer { Output = "out ✓", Error = "err ✗", ExitCode = 3 });
        var environment = new Dictionary<string, string?> { ["MUTATE_TEST_SET"] = "a value", ["PATH"] = null };

        ProcessResult result = await ProcessRunner.RunAsync(program.FilePath, ["one", "two words", "\"quoted\""], s_folder, environment, timeout: null, TestContext.Current.CancellationToken);

        Assert.Equal(new ProcessResult(3, "out ✓", "err ✗", TimedOut: false, result.Elapsed), result);
        Assert.True(result.Elapsed > TimeSpan.Zero);
        FakeCall call = Assert.Single(program.Calls);
        Assert.Equal(["one", "two words", "\"quoted\""], call.Arguments);
        // The temp folder may be a link (macOS), so only its name is compared.
        Assert.Equal(Path.GetFileName(s_folder), Path.GetFileName(call.Directory));
        Assert.Equal("a value", call.Variables["MUTATE_TEST_SET"]);
        Assert.DoesNotContain(call.Variables.Keys, name => name.Equals("PATH", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Without_an_environment_the_process_inherits_this_ones()
    {
        using var program = new FakeCommand(new FakeAnswer());

        ProcessResult result = await ProcessRunner.RunAsync(program.FilePath, [], s_folder, environment: null, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);

        Assert.Equal((0, "", "", false), (result.ExitCode, result.Output, result.Error, result.TimedOut));
        Assert.Contains(Assert.Single(program.Calls).Variables.Keys, name => name.Equals("PATH", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Standard_input_is_empty_so_a_program_that_reads_it_ends()
    {
        // sort reads all of its input before it writes; it is there on Windows too.
        ProcessResult result = await ProcessRunner.RunAsync("sort", [], s_folder, null, TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal((0, false), (result.ExitCode, result.TimedOut));
    }

    [Fact]
    public async Task A_process_past_its_time_limit_is_stopped()
    {
        using var program = new FakeCommand(new FakeAnswer { DelayMilliseconds = 4000 });

        ProcessResult result = await ProcessRunner.RunAsync(program.FilePath, [], s_folder, null, TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken);

        Assert.Equal((-1, true), (result.ExitCode, result.TimedOut));
        Assert.Empty(program.Calls); // it never came to its end
    }

    [Fact]
    public async Task What_the_process_started_is_stopped_with_it()
    {
        using var program = new FakeCommand(new FakeAnswer { DelayMilliseconds = 4000 });
        // A shell that stays while the program runs. It only returns once nobody holds its output any more.
        (string shell, string[] arguments) = OperatingSystem.IsWindows()
            ? ("cmd.exe", new[] { "/c", program.FilePath })
            : ("sh", ["-c", "\"$0\"; exit $?", program.FilePath]);

        ProcessResult result = await ProcessRunner.RunAsync(shell, arguments, s_folder, null, TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken);

        Assert.True(result.TimedOut);
        Assert.Empty(program.Calls);
    }

    [Fact]
    public async Task On_Windows_what_a_process_started_is_found_before_the_process_ends()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Other systems find the processes by themselves");
#pragma warning disable CA1416 // only on Windows
        CancellationToken token = TestContext.Current.CancellationToken;
        using var program = new FakeCommand(new FakeAnswer { DelayMilliseconds = 20_000 });
        using var outer = System.Diagnostics.Process.Start("cmd.exe", ["/c", "cmd.exe", "/c", program.FilePath]);
        List<System.Diagnostics.Process> below = [];
        for (int look = 0; look < 100 && below.Count < 2; look++)
        {
            await Task.Delay(50, token);
            below = ProcessTree.Below(outer);
        }

        ProcessRunner.Stop(outer);

        await Task.WhenAll([outer.WaitForExitAsync(token), .. below.Select(child => child.WaitForExitAsync(token))]).WaitAsync(TimeSpan.FromSeconds(10), token);
        below.Count.ShouldBeGreaterThanOrEqualTo(2, "the second shell and the program");
        below.ShouldAllBe(child => child.Id != outer.Id);
        program.Calls.ShouldBeEmpty();
#pragma warning restore CA1416
    }

    [Fact]
    public async Task A_cancelled_run_stops_the_process_and_throws()
    {
        using var program = new FakeCommand(new FakeAnswer { DelayMilliseconds = 4000 });
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancel.CancelAfter(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProcessRunner.RunAsync(program.FilePath, [], s_folder, null, timeout: null, cancel.Token));

        Assert.Empty(program.Calls);
    }

    [Fact]
    public async Task A_program_that_is_not_there_is_named()
    {
        string missing = Path.Combine(s_folder, "mutate-no-such-program");

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ProcessRunner.RunAsync(missing, [], s_folder, null, null, TestContext.Current.CancellationToken));

        Win32Exception cause = Assert.IsType<Win32Exception>(error.InnerException);
        Assert.Equal($"Could not start {missing}: {cause.Message}", error.Message);
    }

    [Fact]
    public async Task Stopping_a_process_that_is_gone_does_nothing()
    {
        using var program = new FakeCommand(new FakeAnswer());
        using var process = System.Diagnostics.Process.Start(program.FilePath);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        ProcessRunner.Stop(process);
        ProcessRunner.Stop(new System.Diagnostics.Process()); // never started
        Should.Throw<ArgumentNullException>(() => ProcessRunner.Stop(null!)).ParamName.ShouldBe("process");
    }
}

public sealed class NativeBinariesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-native-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Engine()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, "go", "native", RuntimeInformation.RuntimeIdentifier)).FullName;
        string path = Path.Combine(folder, "engine");
        File.WriteAllText(path, "");
        return path;
    }

    [Fact]
    public void The_engine_for_this_platform_is_found_next_to_the_tool()
    {
        string path = Engine();

        Assert.Equal(path, NativeBinaries.Bundled("go", "engine", _root));
        Assert.Null(NativeBinaries.Bundled("go", "other", _root));
        Assert.Null(NativeBinaries.Bundled("rust", "engine", _root));
        Assert.Null(NativeBinaries.Bundled("no-such-language", "engine"));
    }

    [Fact]
    public void The_running_tool_looks_in_its_own_folder()
    {
        string language = "mutate-test-" + Guid.NewGuid().ToString("n");
        string folder = Path.Combine(AppContext.BaseDirectory, language);
        string engine = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "native", RuntimeInformation.RuntimeIdentifier)).FullName, "engine");
        try
        {
            File.WriteAllText(engine, "");
            Assert.Equal(engine, NativeBinaries.Bundled(language, "engine"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void An_engine_without_its_execute_bit_gets_it_back()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no execute bit");
#pragma warning disable CA1416 // not on Windows
        string path = Engine();
        const UnixFileMode Read = UnixFileMode.UserRead | UnixFileMode.GroupRead;
        File.SetUnixFileMode(path, Read);

        NativeBinaries.Bundled("go", "engine", _root);

        Assert.Equal(Read | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute, File.GetUnixFileMode(path));
#pragma warning restore CA1416
    }

    [Fact]
    public void An_engine_whose_mode_cannot_change_is_given_as_it_is()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Uses a file that not even root can change");
        string path = Engine();
        File.Delete(path);
        File.CreateSymbolicLink(path, "/proc/version");

        NativeBinaries.Bundled("go", "engine", _root).ShouldBe(path);
    }

    [Fact]
    public void An_engine_its_owner_can_run_keeps_its_mode()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no execute bit");
#pragma warning disable CA1416 // not on Windows
        string path = Engine();
        const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserExecute;
        File.SetUnixFileMode(path, Private);

        NativeBinaries.Bundled("go", "engine", _root);

        Assert.Equal(Private, File.GetUnixFileMode(path));
#pragma warning restore CA1416
    }
}
