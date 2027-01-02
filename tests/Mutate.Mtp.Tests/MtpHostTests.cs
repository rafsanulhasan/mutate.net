using System.Diagnostics;
using System.Globalization;
using MutateNet.Testing;

namespace MutateNet.Mtp.Tests;

/// <summary>Server mode as Microsoft.Testing.Platform speaks it, with tests/FakeTestApp: the ids of its tests say what they do.</summary>
public sealed class MtpHostTests : IDisposable
{
    private static readonly TimeSpan s_long = TimeSpan.FromMinutes(5);
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-server-").FullName;

    public MtpHostTests()
    {
        foreach (string file in (string[])["FakeTestApp.dll", "FakeTestApp.runtimeconfig.json", "FakeTestApp.deps.json", "Microsoft.Testing.Platform.dll"])
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, file), Path.Combine(_root, file));
        }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Application => Path.Combine(_root, "FakeTestApp.dll");

    public void Dispose() => TestSandbox.TryDeleteDirectory(_root);

    private ControlPage NewPage() => ControlPage.Create(Path.Combine(_root, "host.ctl"), 3);

    private async Task<MtpHost> StartAsync() => await MtpHost.StartAsync(Application, NewPage(), null, Token);

    [Fact]
    public async Task Discovery_returns_the_tests_in_order_with_what_the_framework_says_of_them()
    {
        await using MtpHost host = await StartAsync();

        IReadOnlyList<DiscoveredTest> tests = await host.DiscoverAsync(Token);

        Assert.Equal(["a-fails", "b-passes", "c-passes", "crashes", "environment", "errors", "ignores-cancel", "skipped", "times-out", "waits-for-cancel"], tests.Select(t => t.Id));
        DiscoveredTest first = tests[0];
        Assert.Equal(("a-fails", "Tests.cs", 3, 5), (first.DisplayName, first.FilePath, first.LineStart, first.LineEnd));
        Assert.Equal(("Shop.Cart", "Adds", "Adds(System.Int32)"), (first.ClassName, first.MethodName, first.MethodSignature));
        Assert.Equal([new("Category", "Fast")], first.Traits!);
        Assert.Equal(Application, host.TestApplication);
        // The host is free again.
        Assert.Equal(10, (await host.DiscoverAsync(Token).WaitAsync(TimeSpan.FromMinutes(1), Token)).Count);
    }

    [Fact]
    public async Task A_run_returns_the_outcome_of_each_test()
    {
        await using MtpHost host = await StartAsync();

        HostRunResult run = await host.RunAsync(["b-passes", "a-fails", "skipped", "errors", "times-out"], stopAtFirstFailure: false, s_long, Token);

        TimeSpan seven = TimeSpan.FromMilliseconds(7);
        Assert.Equal(
            [new("a-fails", TestOutcome.Failed, seven, "no"), new("b-passes", TestOutcome.Passed, seven, null), new("errors", TestOutcome.Failed, seven, "broken"),
                new("skipped", TestOutcome.Skipped, seven, "later"), new("times-out", TestOutcome.Failed, seven, "late")],
            run.Tests.OrderBy(t => t.Id, StringComparer.Ordinal));
        Assert.False(run.StoppedEarly);
    }

    [Fact]
    public void An_application_is_started_without_reports_and_without_leftovers_of_this_process()
    {
        // mutate.net starts the hosts of its own tests with these two already set, and then ServerOptions leaves them alone.
        string[] limits = ["DOTNET_GCgen0size", "DOTNET_Thread_DefaultStackSize"];
        string?[] before = [.. limits.Select(Environment.GetEnvironmentVariable)];
        Microsoft.Testing.Platform.ServerMode.Client.MtpServerClientOptions options;
        try
        {
            Array.ForEach(limits, name => Environment.SetEnvironmentVariable(name, null));
            options = MtpHost.ServerOptions("page.ctl");
        }
        finally
        {
            for (int i = 0; i < limits.Length; i++)
            {
                Environment.SetEnvironmentVariable(limits[i], before[i]);
            }
        }

        Assert.Equal("mutate.net", options.ClientName);
        Assert.Equal(TimeSpan.FromSeconds(60), options.ConnectionTimeout);
        Assert.Equal(
            new Dictionary<string, string?>
            {
                ["MUTATE_CONTROL_FILE"] = "page.ctl",
                ["MUTATE_TEST_CLASSES_FILE"] = "page.ctl.classes",
                ["MUTATE_ACTIVE_MUTANT"] = null,
                ["MUTATE_CAPTURE_COVERAGE"] = null,
                ["DOTNET_TieredPGO"] = "0",
                ["DOTNET_GCgen0size"] = "0x1000000",
                ["DOTNET_Thread_DefaultStackSize"] = "0x800000",
                ["TUNIT_DISABLE_HTML_REPORTER"] = "true",
                ["TUNIT_DISABLE_JSON_REPORT"] = "true",
                ["TUNIT_DISABLE_GITHUB_REPORTER"] = "true",
                ["TUNIT_DISABLE_JUNIT_REPORTER"] = "true",
                ["TUNIT_DISABLE_ARTIFACT_UPLOAD"] = "true",
            },
            options.EnvironmentVariables.ToDictionary(p => p.Key, p => p.Value));
    }

    [Fact]
    public async Task The_process_gets_the_page_and_no_leftovers_of_this_one()
    {
        await using MtpHost host = await StartAsync();

        TestResult result = Assert.Single((await host.RunAsync(["environment"], stopAtFirstFailure: false, s_long, Token)).Tests);

        Assert.Equal(
            $"MUTATE_CONTROL_FILE={host.Page.Path};MUTATE_ACTIVE_MUTANT=;MUTATE_CAPTURE_COVERAGE=;DOTNET_TieredPGO=0;DOTNET_GCgen0size=0x1000000;DOTNET_Thread_DefaultStackSize=0x800000;TUNIT_DISABLE_HTML_REPORTER=true;TUNIT_DISABLE_JSON_REPORT=true;"
            + "TUNIT_DISABLE_GITHUB_REPORTER=true;TUNIT_DISABLE_JUNIT_REPORTER=true;TUNIT_DISABLE_ARTIFACT_UPLOAD=true",
            result.Message);
    }

    [Fact]
    public async Task A_failure_cancels_the_rest_and_the_host_takes_the_next_run()
    {
        await using MtpHost host = await StartAsync();
        // The request to cancel is not always the first.
        await host.RunAsync(["b-passes"], stopAtFirstFailure: true, s_long, Token);

        HostRunResult run = await host.RunAsync(["a-fails", "waits-for-cancel"], stopAtFirstFailure: true, s_long, Token);
        Assert.True(run.StoppedEarly);
        Assert.Equal("a-fails", Assert.Single(run.Tests).Id);
        Assert.True(host.IsReusable);
        HostRunResult next = await host.RunAsync(["c-passes"], stopAtFirstFailure: true, s_long, Token);

        Assert.Equal("c-passes", Assert.Single(next.Tests).Id);
        Assert.False(next.StoppedEarly);
    }

    [Fact]
    public async Task A_failure_of_the_only_test_leaves_the_host_ready()
    {
        await using MtpHost host = await StartAsync();

        for (int i = 0; i < 5; i++)
        {
            Assert.True((await host.RunAsync(["a-fails"], stopAtFirstFailure: true, s_long, Token)).StoppedEarly);
            Assert.True(host.IsReusable);
            Assert.False((await host.RunAsync(["b-passes"], stopAtFirstFailure: true, s_long, Token)).StoppedEarly);
        }
    }

    [Fact]
    public async Task A_request_does_not_wait_for_delayed_acknowledgements()
    {
        await using MtpHost host = await StartAsync();
        TimeSpan fastest = TimeSpan.MaxValue;
        for (int i = 0; i < 20; i++)
        {
            TimeSpan elapsed = (await host.RunAsync(["b-passes", "c-passes"], stopAtFirstFailure: true, s_long, Token)).Elapsed;
            fastest = elapsed < fastest ? elapsed : fastest;
        }

        // Linux delays an acknowledgement by at least 40 ms. The fastest run counts, so a busy machine does not matter.
        Assert.True(fastest < TimeSpan.FromMilliseconds(35), $"The fastest of 20 runs took {fastest.TotalMilliseconds:0} ms.");
    }

    [Fact]
    public async Task A_host_that_does_not_stop_is_not_used_again_and_can_be_killed()
    {
        await using MtpHost host = await StartAsync();
        using Process process = Process.GetProcessById(host.ProcessId);

        HostRunResult run = await host.RunAsync(["a-fails", "ignores-cancel"], stopAtFirstFailure: true, s_long, Token);

        Assert.True(run.StoppedEarly);
        Assert.False(host.IsReusable);
        Assert.False(process.HasExited);
        await host.KillAsync();
        Assert.True(process.WaitForExit(30_000));
        Assert.Throws<ObjectDisposedException>(() => host.Page.ActiveMutant);
    }

    [Fact]
    public async Task A_busy_host_ends_when_it_is_disposed()
    {
        MtpHost host = await StartAsync();
        using Process process = Process.GetProcessById(host.ProcessId);
        await host.RunAsync(["a-fails", "ignores-cancel"], stopAtFirstFailure: true, s_long, Token);

        await host.DisposeAsync();

        Assert.True(process.WaitForExit(20_000));
    }

    [Fact]
    public async Task A_crash_fails_the_run_and_every_later_request()
    {
        await using MtpHost host = await StartAsync();

        HostFailedException ex = await Assert.ThrowsAsync<HostFailedException>(() => host.RunAsync(["crashes"], stopAtFirstFailure: true, s_long, Token));
        await Assert.ThrowsAsync<HostFailedException>(() => host.DiscoverAsync(Token));

        Assert.StartsWith("The test host stopped responding: ", ex.Message, StringComparison.Ordinal);
        Assert.NotNull(ex.InnerException);
    }

    [Fact]
    public async Task A_run_past_its_limit_kills_the_process()
    {
        await using MtpHost host = await StartAsync();
        using Process process = Process.GetProcessById(host.ProcessId);

        await Assert.ThrowsAsync<HostTimeoutException>(() => host.RunAsync(["ignores-cancel"], stopAtFirstFailure: true, TimeSpan.FromMilliseconds(100), Token));

        Assert.True(process.WaitForExit(30_000));
        // What counts the processes that run has to know which one ended.
        host.ProcessId.ShouldBe(process.Id);
    }

    [Fact]
    public async Task Disposing_the_host_ends_the_process()
    {
        MtpHost host = await StartAsync();
        using Process process = Process.GetProcessById(host.ProcessId);

        await host.DisposeAsync();
        await host.DisposeAsync();

        Assert.True(process.WaitForExit(30_000));
        Assert.Throws<ObjectDisposedException>(() => host.Page.ActiveMutant);
    }

    [Fact]
    public async Task An_application_that_does_not_connect_back_did_not_start()
    {
        using var program = new FakeCommand(new FakeAnswer { ExitCode = 4, Error = "no server mode" });
        ControlPage page = NewPage();

        HostFailedException ex = await Assert.ThrowsAsync<HostFailedException>(() => MtpHost.StartAsync(program.FilePath, page, null, Token));

        Assert.StartsWith($"The test application {program.FilePath} did not start in server mode: ", ex.Message, StringComparison.Ordinal);
        Assert.Contains("no server mode", ex.Message, StringComparison.Ordinal);
        Assert.NotNull(ex.InnerException);
        Assert.Throws<ObjectDisposedException>(() => page.ActiveMutant);
    }

    [Fact]
    public async Task An_application_that_hangs_up_did_not_start()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "hangs-up"), "", Token);
        ControlPage page = NewPage();

        HostFailedException ex = await Assert.ThrowsAsync<HostFailedException>(() => MtpHost.StartAsync(Application, page, null, Token));

        Assert.StartsWith($"The test application {Application} did not start in server mode: ", ex.Message, StringComparison.Ordinal);
        Assert.NotNull(ex.InnerException);
        Assert.Throws<ObjectDisposedException>(() => page.ActiveMutant);
        // It would go on for a minute.
        AssertEnded(int.Parse(await File.ReadAllTextAsync(Path.Combine(_root, "process"), Token), CultureInfo.InvariantCulture));
    }

    private static void AssertEnded(int processId)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            Assert.True(process.WaitForExit(20_000));
        }
        catch (ArgumentException)
        {
            // Gone already.
        }
    }

    [Fact]
    public async Task Giving_up_the_start_is_no_failure()
    {
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        using ControlPage page = NewPage();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MtpHost.StartAsync(Application, page, null, cancel.Token));
        await Assert.ThrowsAsync<ArgumentException>(() => MtpHost.StartAsync("", page, null, Token));
        await Assert.ThrowsAsync<ArgumentNullException>(() => MtpHost.StartAsync(Application, null!, null, Token));
    }

    [Fact]
    public async Task The_platforms_start_the_real_hosts()
    {
        var platforms = new TestPlatforms();
        await using (TestHost host = await platforms.StartMtpAsync(Application, NewPage(), null, Token))
        {
            Assert.IsType<MtpHost>(host);
            Assert.True(platforms.CpuTime(host.ProcessId) > TimeSpan.Zero);
        }

        Assert.False(platforms.HasVsTestHost(Application));
        await File.WriteAllTextAsync(Path.Combine(_root, "testhost.dll"), "", Token);
        Assert.True(platforms.HasVsTestHost(Application));
        Assert.False(platforms.IsVsTestProject(Application));
        await Assert.ThrowsAsync<HostFailedException>(() => platforms.StartVsTestAsync(Application, NewPage(), new(), null, Token));

        // The program stands in for testhost.dll too.
        File.Copy(Application, Path.Combine(_root, "testhost.dll"), overwrite: true);
        await File.WriteAllTextAsync(Path.Combine(_root, "speaks-vstest"), "", Token);
        await File.WriteAllTextAsync(Path.Combine(_root, "Fake.TestAdapter.dll"), "", Token);
        await using TestHost vsTest = await new CallersContext().CheckAsync(() => platforms.StartVsTestAsync(Application, NewPage(), new(), null, Token));
        Assert.IsType<VsTestHost>(vsTest);
    }

    [Fact]
    public async Task A_host_does_not_come_back_to_the_callers_context()
    {
        var context = new CallersContext();
        MtpHost host = await context.CheckAsync(() => MtpHost.StartAsync(Application, NewPage(), null, Token));

        (await context.CheckAsync(() => host.DiscoverAsync(Token))).Count.ShouldBe(10);
        (await context.CheckAsync(() => host.RunAsync(["a-fails", "waits-for-cancel"], stopAtFirstFailure: true, s_long, Token))).StoppedEarly.ShouldBeTrue();
        await context.CheckAsync(() => host.DisposeAsync().AsTask());
    }

    [Fact]
    public async Task Killing_a_host_does_not_come_back_to_the_callers_context()
    {
        MtpHost host = await StartAsync();

        await new CallersContext().CheckAsync(host.KillAsync);
    }

    [Fact]
    public async Task Discoveries_that_wait_for_each_other_do_not_come_back_to_the_callers_context()
    {
        await using MtpHost host = await StartAsync();

        IReadOnlyList<DiscoveredTest>[] tests = await new CallersContext().CheckAsync(() => Task.WhenAll(host.DiscoverAsync(Token), host.DiscoverAsync(Token)));

        Assert.All(tests, t => t.Count.ShouldBe(10));
    }

    [Fact]
    public async Task The_platforms_do_not_come_back_to_the_callers_context()
    {
        await using TestHost host = await new CallersContext().CheckAsync(() => new TestPlatforms().StartMtpAsync(Application, NewPage(), null, Token));

        host.TestApplication.ShouldBe(Application);
    }

    [Fact]
    public async Task Each_request_names_the_classes_to_look_in()
    {
        ControlPage page = NewPage();
        string file = XunitClassSelection.FileFor(page.Path);
        await using MtpHost host = await MtpHost.StartAsync(Application, page, null, Token);
        await host.RunAsync(["b-passes"], stopAtFirstFailure: false, s_long, Token);
        File.Exists(file).ShouldBeFalse();

        var classes = new XunitClassSelection();
        classes.Learn([new DiscoveredTest("b-passes", "b") { ClassName = "Shop.B" }, new DiscoveredTest("c-passes", "c") { ClassName = "Shop.C" }]);
        host.Classes = classes;
        await host.RunAsync(["c-passes", "b-passes"], stopAtFirstFailure: false, s_long, Token);
        (await File.ReadAllTextAsync(file, Token)).ShouldBe("Shop.B\nShop.C");

        // The same again is not written again.
        await File.WriteAllTextAsync(file, "as it was", Token);
        await host.RunAsync(["b-passes", "c-passes"], stopAtFirstFailure: false, s_long, Token);
        (await File.ReadAllTextAsync(file, Token)).ShouldBe("as it was");

        await host.RunAsync(["b-passes", "skipped"], stopAtFirstFailure: false, s_long, Token);
        (await File.ReadAllTextAsync(file, Token)).ShouldBe("");
        await host.RunAsync(["b-passes"], stopAtFirstFailure: false, s_long, Token);
        (await File.ReadAllTextAsync(file, Token)).ShouldBe("Shop.B");
        await host.DiscoverAsync(Token);
        (await File.ReadAllTextAsync(file, Token)).ShouldBe("");
    }
}
