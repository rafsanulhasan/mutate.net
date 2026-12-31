using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using MutateNet.Testing;

namespace MutateNet.Mtp.Tests;

/// <summary>The VSTest protocol, spoken with <see cref="FakeVsTestHost"/>.</summary>
public sealed class VsTestHostTests
{
    private const string Done = """{"MessageType":"TestExecution.Completed","Payload":{"TestRunCompleteArgs":{"IsAborted":false},"LastRunTests":null}}""";
    private static readonly TimeSpan s_long = TimeSpan.FromMinutes(5);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string TestCase(string id, string name = "Shop.Cart.Adds", string more = "") =>
        $$$"""{"Id":"{{{id}}}","FullyQualifiedName":"{{{name}}}","DisplayName":"{{{name}}}","CodeFilePath":null,"LineNumber":-1{{{more}}}}""";

    private static string Result(string id, int outcome, string more = "", string duration = "00:00:00.0070000") =>
        $$$"""{"TestCase":{"Id":"{{{id}}}"},"Outcome":{{{outcome}}},"Duration":"{{{duration}}}"{{{more}}}}""";

    private static string Stats(params string[] results) =>
        $$$"""{"MessageType":"TestExecution.StatsChange","Payload":{"NewTestResults":[{{{string.Join(',', results)}}}]}}""";

    /// <summary>Knows the tests, so runs need no discovery.</summary>
    private static void Know(FakeVsTestHost fake, params string[] ids)
    {
        foreach (string id in ids)
        {
            fake.TestCases[id] = JsonElement.Parse(TestCase(id));
        }
    }

    private static string[] Requested(JsonElement payload) => [.. payload.GetProperty("Tests").EnumerateArray().Select(t => t.GetProperty("Id").GetString()!)];

    private static string[] PassAll(JsonElement payload) => [Stats([.. Requested(payload).Select(id => Result(id, 1))]), Done];

    [Fact]
    public async Task The_host_agrees_on_a_version_and_ends_when_asked()
    {
        await using var fake = new FakeVsTestHost { Version = ["""{"MessageType":"TestSession.Message","Payload":5}""", """{"Other":1}""", """{"MessageType":"ProtocolVersion","Payload":4}"""] };

        VsTestHost host = await fake.StartAsync(Token);
        Assert.Equal(fake.Process!.Id, host.ProcessId);
        Assert.Equal(fake.Application, host.TestApplication);
        Assert.Same(fake.Page, host.Page);
        // Nobody writes to it, so a test that reads its input goes on.
        Assert.Throws<ObjectDisposedException>(() => fake.Launched!.StandardInput.WriteLine());
        await host.DisposeAsync();
        await host.DisposeAsync();

        Assert.True(fake.HasEnded());
        Assert.Equal(
            ["""{"Version":7,"MessageType":"ProtocolVersion","Payload":7}""", """{"Version":4,"MessageType":"TestSession.Terminate","Payload":null}"""],
            fake.Received);
        Assert.False(fake.EndedFirst);
        Assert.Throws<ObjectDisposedException>(() => fake.Page.ActiveMutant);
        Assert.Throws<InvalidOperationException>(() => fake.Launched!.Id);
    }

    [Fact]
    public async Task A_host_that_stays_although_it_is_asked_to_end_is_killed()
    {
        await using var fake = new FakeVsTestHost { StaysOn = true };
        VsTestHost host = await fake.StartAsync(Token);

        await host.DisposeAsync();

        Assert.True(fake.HasEnded());
        Assert.Contains("TestSession.Terminate", fake.Received.Last(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Killing_a_host_does_not_wait_for_it()
    {
        await using var fake = new FakeVsTestHost { StaysOn = true };
        VsTestHost host = await fake.StartAsync(Token);

        await host.KillAsync();

        Assert.True(fake.HasEnded());
        await fake.Serving.WaitAsync(TimeSpan.FromSeconds(30), Token);
        Assert.True(fake.EndedFirst);
        Assert.Throws<ObjectDisposedException>(() => fake.Page.ActiveMutant);
    }

    private static async Task<string> FailureAsync(FakeVsTestHost fake, TimeSpan? timeout = null)
    {
        HostFailedException ex = await Assert.ThrowsAsync<HostFailedException>(() => fake.StartAsync(Token, timeout));
        Assert.NotNull(ex.InnerException);
        Assert.Throws<ObjectDisposedException>(() => fake.Page.ActiveMutant);
        await fake.Serving.WaitAsync(TimeSpan.FromSeconds(30), Token);
        if (fake.Launched is { } process)
        {
            Assert.Throws<InvalidOperationException>(() => process.Id);
        }

        string start = $"The VSTest host for {fake.Application} did not start: ";
        Assert.StartsWith(start, ex.Message, StringComparison.Ordinal);
        return ex.Message[start.Length..];
    }

    [Fact]
    public async Task An_old_host_is_refused()
    {
        await using var fake = new FakeVsTestHost { Version = ["""{"MessageType":"ProtocolVersion","Payload":3}"""] };

        Assert.Equal("its Microsoft.NET.Test.Sdk is too old. Update the package to 17.0 or later.", await FailureAsync(fake));
        Assert.True(fake.HasEnded());
    }

    [Fact]
    public async Task A_host_that_hangs_up_did_not_start()
    {
        await using var fake = new FakeVsTestHost { Version = null };

        Assert.Equal("testhost closed the connection.", await FailureAsync(fake));
        Assert.True(fake.HasEnded());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_host_that_says_nothing_did_not_connect_in_time(bool connects)
    {
        await using var fake = new FakeVsTestHost { Version = [], Connects = connects };

        Assert.Equal("it did not connect back within 1 s", await FailureAsync(fake, TimeSpan.FromSeconds(1)));
        Assert.True(fake.HasEnded());
    }

    [Fact]
    public async Task A_host_that_does_not_connect_takes_its_children_with_it()
    {
        using var app = new FakeParent();
        await using var fake = new FakeVsTestHost();
        Process Launch(int port)
        {
            Process started = Process.Start(new ProcessStartInfo(app.FilePath) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            app.WaitForChild();
            return started;
        }

        await Assert.ThrowsAsync<HostFailedException>(() => VsTestHost.StartAsync(fake.Application, fake.Page, fake.TestCases, null, Launch, TimeSpan.FromMilliseconds(100), Token));

        app.AssertEnded();
    }

    [Fact]
    public async Task A_host_that_ends_at_once_is_explained_by_the_end_of_what_it_wrote()
    {
        string[] lines = [.. Enumerable.Range(1, 25).Select(i => $"line {i}")];
        await using var fake = new FakeVsTestHost(new FakeAnswer { ExitCode = 5, Output = new string('x', 100_000), Error = "\n" + string.Join("\n\n", lines) + "\n" }) { Connects = false };

        Assert.Equal($"testhost exited with code 5 before connecting back. {string.Join(Environment.NewLine, lines[5..])}", await FailureAsync(fake));
    }

    [Fact]
    public async Task Without_an_adapter_nothing_starts()
    {
        await using var fake = new FakeVsTestHost(adapters: ["TestAdapter.txt", "xunit.dll"]);

        Assert.Equal("there is no VSTest adapter in its output. Reference the framework's adapter package (xunit.runner.visualstudio, NUnit3TestAdapter or MSTest.TestAdapter).", await FailureAsync(fake));
        Assert.Null(fake.Process);
    }

    [Fact]
    public async Task Giving_up_the_start_is_no_failure()
    {
        // The wait for the connection and the wait for the exit end in either order, so once does not show both.
        for (int i = 0; i < 20; i++)
        {
            using var cancel = new CancellationTokenSource();
            await using var fake = new FakeVsTestHost { Connects = false };
            Task<VsTestHost> start = fake.StartAsync(cancel.Token);
            await cancel.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start);
            Assert.True(fake.HasEnded());
            Assert.Throws<ObjectDisposedException>(() => fake.Page.ActiveMutant);
        }
    }

    [Fact]
    public async Task The_real_command_is_started_with_the_page()
    {
        await using var fake = new FakeVsTestHost();

        // No testhost.dll there, so dotnet ends at once.
        HostFailedException ex = await Assert.ThrowsAsync<HostFailedException>(() => VsTestHost.StartAsync(fake.Application, fake.Page, fake.TestCases, null, Token));
        Assert.Contains("testhost exited with code", ex.Message, StringComparison.Ordinal);

        await Assert.ThrowsAsync<ArgumentException>(() => VsTestHost.StartAsync("", fake.Page, fake.TestCases, null, Token));
        Assert.Equal("page", (await Assert.ThrowsAsync<ArgumentNullException>(() => VsTestHost.StartAsync("a", null!, fake.TestCases, null, Token))).ParamName);
        Assert.Equal("testCases", (await Assert.ThrowsAsync<ArgumentNullException>(() => VsTestHost.StartAsync("a", fake.Page, null!, null, Token))).ParamName);
    }

    [Theory]
    [InlineData(null, "dotnet")]
    [InlineData("", "dotnet")]
    [InlineData("/opt/dotnet", "/opt/dotnet")]
    public void The_command_runs_testhost_as_vstest_console_does(string? hostPath, string program)
    {
        string directory = Path.Combine(Path.GetTempPath(), "out");
        string application = Path.Combine(directory, "Shop.Tests.dll");

        ProcessStartInfo info = VsTestHost.StartInfo(application, 4711, "page.ctl", name => name == "DOTNET_HOST_PATH" ? hostPath : "other");

        Assert.Equal(program, info.FileName);
        Assert.Equal(directory, info.WorkingDirectory);
        Assert.True(info is { RedirectStandardInput: true, RedirectStandardOutput: true, RedirectStandardError: true, UseShellExecute: false, CreateNoWindow: true });
        Assert.Equal(
            ["exec", "--runtimeconfig", Path.Combine(directory, "Shop.Tests.runtimeconfig.json"), "--depsfile", Path.Combine(directory, "Shop.Tests.deps.json"),
                Path.Combine(directory, "testhost.dll"), "--port", "4711", "--endpoint", "127.0.0.1:4711", "--role", "client",
                "--parentprocessid", Environment.ProcessId.ToString(CultureInfo.InvariantCulture), "--telemetryoptedin", "false"],
            info.ArgumentList);
        Assert.Equal("page.ctl", info.Environment["MUTATE_CONTROL_FILE"]);
        Assert.Equal("0", info.Environment["DOTNET_TieredPGO"]);
        Assert.False(info.Environment.ContainsKey("MUTATE_ACTIVE_MUTANT"));
        Assert.False(info.Environment.ContainsKey("MUTATE_CAPTURE_COVERAGE"));
    }

    [Fact]
    public void Leftovers_of_this_process_do_not_reach_the_host()
    {
        var environment = new Dictionary<string, string?> { ["MUTATE_CONTROL_FILE"] = "old", ["MUTATE_ACTIVE_MUTANT"] = "3", ["MUTATE_CAPTURE_COVERAGE"] = "1", ["PATH"] = "x" };

        VsTestHost.SetEnvironment(environment, "page.ctl");

        Assert.Equal(new Dictionary<string, string?> { ["MUTATE_CONTROL_FILE"] = "page.ctl", ["PATH"] = "x", ["DOTNET_TieredPGO"] = "0", ["DOTNET_GCgen0size"] = "0x1000000", ["DOTNET_Thread_DefaultStackSize"] = "0x800000" }, environment);
    }

    [Theory]
    [InlineData("DOTNET_GCgen0size", "0x4000000", "0x4000000")]
    [InlineData("COMPlus_GCgen0size", "4000000", null)]
    [InlineData("DOTNET_GCgen0size", "", "0x1000000")]
    public void A_limit_for_garbage_that_the_user_set_stays(string name, string value, string? expected)
    {
        var environment = new Dictionary<string, string?> { [name] = value };

        Should.NotThrow(() => VsTestHost.SetEnvironment(environment, "page.ctl"));

        environment.GetValueOrDefault("DOTNET_GCgen0size").ShouldBe(expected);
    }

    [Theory]
    [InlineData("DOTNET_Thread_DefaultStackSize", "100000", "100000")]
    [InlineData("COMPlus_Thread_DefaultStackSize", "100000", null)]
    [InlineData("DOTNET_Thread_DefaultStackSize", "", "0x800000")]
    public void A_stack_size_that_the_user_set_stays(string name, string value, string? expected)
    {
        var environment = new Dictionary<string, string?> { [name] = value };

        Should.NotThrow(() => VsTestHost.SetEnvironment(environment, "page.ctl"));

        environment.GetValueOrDefault("DOTNET_Thread_DefaultStackSize").ShouldBe(expected);
    }

    [Fact]
    public async Task The_last_word_on_a_test_case_counts()
    {
        await using var fake = new FakeVsTestHost
        {
            Answers = (type, _) => type != "TestDiscovery.Start" ? [] :
            [
                $$"""{"MessageType":"TestDiscovery.TestFound","Payload":[{{TestCase("a", "Shop.Cart.Old")}}]}""",
                $$$"""{"MessageType":"TestDiscovery.Completed","Payload":{"LastDiscoveredTests":[{{{TestCase("a", "Shop.Cart.New")}}}],"IsAborted":false}}""",
            ],
        };
        await using VsTestHost host = await fake.StartAsync(Token);

        Assert.Equal("New", Assert.Single(await host.DiscoverAsync(Token)).MethodName);
    }

    [Fact]
    public async Task Discovery_asks_for_every_test_and_leaves_out_explicit_ones()
    {
        const string Explicit = ""","Properties":[{"Key":{"Id":"NUnit.Explicit"},"Value":true}]""";
        string longName = "Shop.Cart." + new string('x', 20_000);
        await using var fake = new FakeVsTestHost
        {
            Answers = (type, _) => type != "TestDiscovery.Start" ? [] :
            [
                """{"MessageType":"TestDiscovery.TestFound"}""",
                """{"MessageType":"TestSession.Message","Payload":{}}""",
                $$"""{"MessageType":"TestDiscovery.TestFound","Payload":[{{TestCase("c")}},{{TestCase("b", longName)}}]}""",
                $$$"""{"MessageType":"TestDiscovery.Completed","Payload":{"LastDiscoveredTests":[{{{TestCase("a")}}},{{{TestCase("d", more: Explicit)}}}],"IsAborted":false}}""",
            ],
        };
        Know(fake, "old");
        await using VsTestHost host = await fake.StartAsync(Token);

        IReadOnlyList<DiscoveredTest> tests = await host.DiscoverAsync(Token);

        Assert.Equal(["a", "b", "c"], tests.Select(t => t.Id));
        Assert.Equal(longName, tests[1].DisplayName);
        Assert.Equal(["a", "b", "c", "d"], fake.TestCases.Keys.Order(StringComparer.Ordinal));
        string[] sent = [.. fake.Received];
        string application = JsonSerializer.Serialize(fake.Application);
        string adapters = $"[{JsonSerializer.Serialize(Path.Combine(fake.Folder, "A.testadapter.dll"))},{JsonSerializer.Serialize(Path.Combine(fake.Folder, "b.TestAdapter.dll"))}]";
        Assert.Equal($$$"""{"Version":7,"MessageType":"TestDiscovery.Initialize","Payload":{{{adapters}}}}""", sent[1]);
        AssertJson(
            $$$"""
            {"Version":7,"MessageType":"TestDiscovery.Start","Payload":{"Package":{{{application}}},"AdapterSourceMap":{"_none_":[{{{application}}}]},"FrequencyOfDiscoveredTestsEvent":1000,
            "DiscoveredTestEventTimeout":"00:00:30","RunSettings":{{{JsonSerializer.Serialize(RunSettings(fake, forDiscovery: true))}}},"TestCaseFilter":null}}
            """, sent[2]);
        // The host is free again.
        Assert.Equal(3, (await host.DiscoverAsync(Token).WaitAsync(TimeSpan.FromMinutes(1), Token)).Count);
    }

    private static string RunSettings(FakeVsTestHost fake, bool forDiscovery) =>
        $"<RunSettings><RunConfiguration><ResultsDirectory>{Path.Combine(fake.Folder, "TestResults")}</ResultsDirectory><DesignMode>True</DesignMode><CollectSourceInformation>{forDiscovery}</CollectSourceInformation></RunConfiguration></RunSettings>";

    private static void AssertJson(string expected, string actual) =>
        Assert.True(JsonElement.DeepEquals(JsonElement.Parse(expected), JsonElement.Parse(actual)), actual);

    [Fact]
    public async Task A_discovery_given_up_by_the_host_fails()
    {
        await using var fake = new FakeVsTestHost
        {
            Answers = (type, _) => type != "TestDiscovery.Start" ? [] : ["""{"MessageType":"TestDiscovery.Completed","Payload":{"LastDiscoveredTests":null,"IsAborted":true}}"""],
        };
        await using VsTestHost host = await fake.StartAsync(Token);

        Assert.Equal("The test host gave up finding the tests.", (await Assert.ThrowsAsync<HostFailedException>(() => host.DiscoverAsync(Token))).Message);
    }

    [Fact]
    public async Task A_run_sends_whole_test_cases_and_reads_every_kind_of_result()
    {
        await using var fake = new FakeVsTestHost
        {
            Answers = (type, _) => type != "TestExecution.StartWithTests" ? [] :
            [
                """{"MessageType":"TestExecution.Completed"}""",
                """{"MessageType":"TestExecution.StatsChange","Payload":{}}""",
                """{"MessageType":"TestExecution.StatsChange","Payload":{"NewTestResults":null}}""",
                Stats(Result("passed", 1), Result("failed", 2, ""","ErrorMessage":"no" """)),
                Stats(Result("none", 0), Result("skipped", 3, duration: "soon"), Result("not found", 4)),
                $$$$"""{"MessageType":"TestExecution.Completed","Payload":{"TestRunCompleteArgs":{"IsAborted":false},"LastRunTests":{"NewTestResults":[{{{{Result("last", 1)}}}}]}}}""",
            ],
        };
        Know(fake, "passed", "failed");
        await using VsTestHost host = await fake.StartAsync(Token);
        string[] ids = ["passed", "failed", "none", "skipped", "not found", "last"];

        HostRunResult run = await host.RunAsync(ids, stopAtFirstFailure: false, s_long, Token);

        TimeSpan seven = TimeSpan.FromMilliseconds(7);
        Assert.Equal(
            [new("failed", TestOutcome.Failed, seven, "no"), new("last", TestOutcome.Passed, seven, null), new("none", TestOutcome.Skipped, seven, null),
                new("passed", TestOutcome.Passed, seven, null), new("skipped", TestOutcome.Skipped, TimeSpan.Zero, null)],
            run.Tests.OrderBy(t => t.Id, StringComparer.Ordinal));
        string[] sent = [.. fake.Received];
        Assert.StartsWith("""{"Version":7,"MessageType":"TestExecution.Initialize","Payload":[""", sent[1], StringComparison.Ordinal);
        AssertJson(
            $$$$"""
            {"Version":7,"MessageType":"TestExecution.StartWithTests","Payload":{"Tests":[{{{{TestCase("passed")}}}},{{{{TestCase("failed")}}}}],"Package":null,"RunSettings":{{{{JsonSerializer.Serialize(RunSettings(fake, forDiscovery: false))}}}},
            "TestExecutionContext":{"FrequencyOfRunStatsChangeEvent":1,"RunStatsChangeEventTimeout":"00:00:01","InIsolation":false,"KeepAlive":true,"AreTestCaseLevelEventsRequired":false,"IsDebug":false,
            "TestCaseFilter":null,"FilterOptions":null}}}
            """, sent[2]);

        // The adapters are named once.
        await host.RunAsync(ids, stopAtFirstFailure: false, s_long, Token);
        Assert.Equal(4, fake.Received.Count);
    }

    [Fact]
    public async Task A_run_that_may_stop_is_sent_in_growing_parts()
    {
        var parts = new List<string[]>();
        await using var fake = new FakeVsTestHost
        {
            Answers = (type, payload) =>
            {
                if (type != "TestExecution.StartWithTests")
                {
                    return [];
                }

                parts.Add(Requested(payload));
                return PassAll(payload);
            },
        };
        string[] ids = [.. Enumerable.Range(0, 57).Select(i => i.ToString("00", CultureInfo.InvariantCulture))];
        Know(fake, ids);
        await using VsTestHost host = await fake.StartAsync(Token);

        HostRunResult run = await host.RunAsync(ids, stopAtFirstFailure: true, s_long, Token);

        Assert.Equal([ids[..8], ids[8..24], ids[24..56], ids[56..]], parts);
        Assert.Equal(57, run.Tests.Count);
        Assert.False(run.StoppedEarly);
        parts.Clear();

        await host.RunAsync(ids[..24], stopAtFirstFailure: true, s_long, Token);
        Assert.Equal([ids[..8], ids[8..24]], parts);
        parts.Clear();

        await host.RunAsync(ids, stopAtFirstFailure: false, s_long, Token);
        Assert.Equal([ids], parts);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, false)]
    public async Task Tests_that_NUnit_does_not_find_with_its_filter_run_without_it(int mutant, bool remembers)
    {
        var requests = new List<(bool Filter, string Tests)>();
        await using var fake = new FakeVsTestHost
        {
            Answers = (type, payload) =>
            {
                if (type != "TestExecution.StartWithTests")
                {
                    return [];
                }

                bool filter = payload.GetProperty("RunSettings").GetString()!.Contains("<PreFilter>true</PreFilter>", StringComparison.Ordinal);
                string[] ids = Requested(payload);
                requests.Add((filter, string.Join(',', ids)));
                // "custom" is only found without the filter, and "gone" never.
                return [Stats([.. ids.Where(id => id != "gone" && !(filter && id == "custom")).Select(id => Result(id, 1))]), Done];
            },
        };
        Know(fake, "a", "custom", "gone");
        await using VsTestHost host = await fake.StartAsync(Token);
        host.NUnit = new NUnitSelection();
        host.Page.Activate(mutant, 0);

        HostRunResult first = await host.RunAsync(["a", "custom", "gone"], stopAtFirstFailure: false, s_long, Token);
        HostRunResult second = await host.RunAsync(["a"], stopAtFirstFailure: true, s_long, Token);
        HostRunResult third = await host.RunAsync(["custom"], stopAtFirstFailure: true, s_long, Token);

        (bool, string)[] expected = [(true, "a,custom,gone"), (false, "custom,gone"), (true, "a"), .. remembers ? [] : ((bool, string)[])[(true, "custom")], (false, "custom")];
        Assert.Multiple(
            () => requests.ShouldBe(expected),
            () => first.Tests.Select(t => t.Id).Order().ShouldBe(["a", "custom"]),
            () => second.Tests.ShouldHaveSingleItem().Id.ShouldBe("a"),
            () => third.Tests.ShouldHaveSingleItem().Id.ShouldBe("custom"));
    }

    [Fact]
    public async Task What_the_filter_missed_does_not_run_after_a_failure()
    {
        int requests = 0;
        await using var fake = new FakeVsTestHost
        {
            Answers = (type, _) =>
            {
                requests += type == "TestExecution.StartWithTests" ? 1 : 0;
                return type == "TestExecution.StartWithTests" ? [Stats(Result("a", 2)), Done] : [];
            },
        };
        Know(fake, "a", "custom");
        await using VsTestHost host = await fake.StartAsync(Token);
        host.NUnit = new NUnitSelection();

        HostRunResult run = await host.RunAsync(["a", "custom"], stopAtFirstFailure: true, s_long, Token);

        Assert.Multiple(
            () => run.Tests.ShouldHaveSingleItem().Outcome.ShouldBe(TestOutcome.Failed),
            () => requests.ShouldBe(1));
    }

    [Fact]
    public async Task No_part_is_sent_after_a_failure()
    {
        int parts = 0;
        await using var fake = new FakeVsTestHost
        {
            Answers = (type, _) =>
            {
                parts += type == "TestExecution.StartWithTests" ? 1 : 0;
                return type == "TestExecution.StartWithTests" ? [Stats(Result("3", 2)), Done] : [];
            },
        };
        string[] ids = [.. Enumerable.Range(0, 30).Select(i => i.ToString(CultureInfo.InvariantCulture))];
        Know(fake, ids);
        await using VsTestHost host = await fake.StartAsync(Token);

        HostRunResult run = await host.RunAsync(ids, stopAtFirstFailure: true, s_long, Token);

        Assert.True(run.StoppedEarly);
        Assert.True(host.IsReusable);
        Assert.Equal("3", Assert.Single(run.Tests).Id);
        Assert.Equal(1, parts);
    }

    [Fact]
    public async Task A_host_still_busy_after_a_failure_is_not_used_again()
    {
        await using var fake = new FakeVsTestHost { Answers = (type, _) => type == "TestExecution.StartWithTests" ? [Stats(Result("a", 2))] : [] };
        Know(fake, "a");
        await using VsTestHost host = await fake.StartAsync(Token);

        HostRunResult run = await host.RunAsync(["a"], stopAtFirstFailure: true, s_long, Token);

        Assert.True(run.StoppedEarly);
        Assert.False(host.IsReusable);
    }

    [Fact]
    public async Task A_host_gone_after_a_failure_is_not_used_again()
    {
        FakeVsTestHost? running = null;
        await using var fake = new FakeVsTestHost
        {
            Answers = (type, _) =>
            {
                if (type != "TestExecution.StartWithTests")
                {
                    return [];
                }

                running!.SendAsync(Stats(Result("a", 2))).Wait(Token);
                return null;
            },
        };
        running = fake;
        Know(fake, "a");
        await using VsTestHost host = await fake.StartAsync(Token);

        // Whether the end arrives before or after the failure, the run does not count as a sound one.
        try
        {
            Assert.True((await host.RunAsync(["a"], stopAtFirstFailure: true, s_long, Token)).StoppedEarly);
            Assert.False(host.IsReusable);
        }
        catch (HostFailedException)
        {
        }
    }

    [Fact]
    public async Task An_aborted_run_fails()
    {
        await using var fake = new FakeVsTestHost
        {
            Answers = (type, _) => type == "TestExecution.StartWithTests" ? ["""{"MessageType":"TestExecution.Completed","Payload":{"TestRunCompleteArgs":{"IsAborted":true}}}"""] : [],
        };
        await using VsTestHost host = await fake.StartAsync(Token);

        Assert.Equal("The test host aborted the run.", (await Assert.ThrowsAsync<HostFailedException>(() => host.RunAsync(["a"], stopAtFirstFailure: true, s_long, Token))).Message);
    }

    [Fact]
    public async Task A_host_that_dies_fails_this_run_and_every_later_one()
    {
        await using var fake = new FakeVsTestHost(new FakeAnswer { Error = "out of memory\nreally\nend\n", DelayMilliseconds = 60_000 }) { Answers = (type, _) => type == "TestExecution.StartWithTests" ? null : [] };
        await using VsTestHost host = await fake.StartAsync(Token);

        await fake.ErrorLines(3).WaitAsync(TimeSpan.FromSeconds(30), Token);
        string first = (await Assert.ThrowsAsync<HostFailedException>(() => host.RunAsync(["a"], stopAtFirstFailure: true, s_long, Token))).Message;
        await Assert.ThrowsAsync<HostFailedException>(() => host.RunAsync(["a"], stopAtFirstFailure: true, s_long, Token).WaitAsync(TimeSpan.FromMinutes(1), Token));

        Assert.StartsWith($"The test host stopped responding: it closed the connection.{Environment.NewLine}out of memory{Environment.NewLine}really", first, StringComparison.Ordinal);
    }

    public static TheoryData<string, byte[]> Malformed => new()
    {
        { "The test host sent a malformed message.", [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x01] },
        // Longer than any message, and negative.
        { "The test host sent a malformed message.", [0x81, 0x80, 0x80, 0x80, 0x04] },
        { "The test host sent a malformed message.", [0x80, 0x80, 0x80, 0x80, 0x08] },
        { "The test host sent a malformed message.", [0x80, 0x80, 0x80, 0x80, 0x80, 0x00] },
        { "The input does not contain any JSON tokens. Expected the input to start with a valid JSON token, when isFinalBlock is true. LineNumber: 0 | BytePositionInLine: 0.", [0] },
        { "Unable to read beyond the end of the stream.", [5, 1] },
        { "it closed the connection.", [] },
    };

    [Theory]
    [MemberData(nameof(Malformed))]
    public async Task What_is_no_message_ends_the_run(string reason, byte[] bytes)
    {
        FakeVsTestHost? running = null;
        await using var fake = new FakeVsTestHost
        {
            Answers = (type, _) =>
            {
                if (type != "TestExecution.StartWithTests")
                {
                    return [];
                }

                running!.SendBytesAsync(bytes).Wait(Token);
                return null;
            },
        };
        running = fake;
        await using VsTestHost host = await fake.StartAsync(Token);

        Assert.Equal("The test host stopped responding: " + reason, (await Assert.ThrowsAsync<HostFailedException>(() => host.RunAsync(["a"], stopAtFirstFailure: true, s_long, Token))).Message);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("""{"MessageType":"TestDiscovery.Completed","Payload":{}}""")]
    [InlineData("""{"MessageType":"TestDiscovery.Completed","Payload":5}""")]
    [InlineData("""{"MessageType":"TestExecution.StatsChange","Payload":{"NewTestResults":[{"Outcome":99999999999}]}}""")]
    public async Task What_makes_no_sense_ends_the_run_with_what_the_host_wrote(string message)
    {
        await using var fake = new FakeVsTestHost { Answers = (type, _) => type == "TestExecution.StartWithTests" ? [message] : [] };
        await using VsTestHost host = await fake.StartAsync(Token);

        Assert.StartsWith("The test host stopped responding: ", (await Assert.ThrowsAsync<HostFailedException>(() => host.RunAsync(["a"], stopAtFirstFailure: true, s_long, Token))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_run_past_its_limit_kills_the_process()
    {
        await using var fake = new FakeVsTestHost { StaysOn = true };
        await using VsTestHost host = await fake.StartAsync(Token);

        await Assert.ThrowsAsync<HostTimeoutException>(() => host.RunAsync(["a"], stopAtFirstFailure: true, TimeSpan.FromMilliseconds(50), Token));

        Assert.True(fake.HasEnded());
    }

    [Fact]
    public async Task A_request_to_a_disposed_host_fails()
    {
        await using var fake = new FakeVsTestHost();
        VsTestHost host = await fake.StartAsync(Token);
        await host.DisposeAsync();

        HostFailedException ex = await Assert.ThrowsAsync<HostFailedException>(() => host.DiscoverAsync(Token));
        Assert.StartsWith("The test host stopped responding: ", ex.Message, StringComparison.Ordinal);
        Assert.NotNull(ex.InnerException);
    }

    [Theory]
    [InlineData("Shop.Tests.CartTests.Adds", "Adds", "Shop.Tests.CartTests", "Adds", "Shop.Tests.CartTests.Adds")]
    [InlineData("Shop.Tests.CartTests.Adds(1.5,\"a.b\")", "Adds(1.5,\"a.b\")", "Shop.Tests.CartTests", "Adds", "Shop.Tests.CartTests.Adds(1.5,\"a.b\")")]
    [InlineData("Shop.Tests.CartTests.Adds (1.5)", "Adds", "Shop.Tests.CartTests", "Adds", "Shop.Tests.CartTests.Adds")]
    [InlineData("Shop.Tests.CartTests.Adds", "Shop.Tests.CartTests.Adds(x: 1)", "Shop.Tests.CartTests", "Adds", "Shop.Tests.CartTests.Adds(x: 1)")]
    [InlineData("C.A", "", "C", "A", "C.A")]
    [InlineData("C.A", null, "C", "A", "C.A")]
    [InlineData("Shop.Cart.Adds(f(1.5))", "x", "Shop.Cart", "Adds", "Shop.Cart.x")]
    [InlineData("C.A(", "x", "C", "A", "C.x")]
    [InlineData("(odd).A", "x", "(odd)", "A", "(odd).x")]
    [InlineData("Adds", "Adds", null, null, "Adds")]
    [InlineData(".Adds", "x", null, null, "x")]
    public void A_test_case_gives_class_method_and_a_name_for_reports(string fullName, string? displayName, string? type, string? method, string reportName)
    {
        JsonElement testCase = JsonSerializer.SerializeToElement(new { Id = "1", FullyQualifiedName = fullName, DisplayName = displayName, CodeFilePath = (string?)null, LineNumber = -1 });

        DiscoveredTest test = VsTestHost.ReadTest(testCase);

        Assert.Equal("1", test.Id);
        Assert.Equal(string.IsNullOrEmpty(displayName) ? fullName : displayName, test.DisplayName);
        Assert.Equal(type, test.ClassName);
        Assert.Equal(method, test.MethodName);
        Assert.Equal(reportName, test.ReportName);
        Assert.Null(test.FilePath);
        Assert.Null(test.LineStart);
        Assert.Null(test.LineEnd);
        Assert.Empty(test.Traits!);
    }

    [Theory]
    [InlineData("Cart.cs", 1, "Cart.cs", 1)]
    [InlineData("", 0, null, null)]
    public void A_test_case_may_say_where_the_test_is(string file, int line, string? expectedFile, int? expectedLine)
    {
        DiscoveredTest test = VsTestHost.ReadTest(JsonSerializer.SerializeToElement(new { Id = "1", FullyQualifiedName = "A.B", DisplayName = "B", CodeFilePath = file, LineNumber = line }));

        Assert.Equal(expectedFile, test.FilePath);
        Assert.Equal(expectedLine, test.LineStart);
    }

    [Fact]
    public void Traits_and_categories_come_from_the_properties()
    {
        const string Properties = """
            ,"Properties":[
              {"Key":{"Id":"Other"},"Value":["x"]},
              {"Key":{"Id":"TestObject.Traits"},"Value":[{"Key":"Owner","Value":"me"},{"Key":null,"Value":null}]},
              {"Key":{"Id":"TestObject.Traits"},"Value":null},
              {"Key":{"Id":"MSTestDiscoverer.TestCategory"},"Value":["Slow",null]},
              {"Key":{"Id":"NUnit.TestCategory"},"Value":["Fast"]},
              {"Key":{"Id":"NUnit.TestCategory"},"Value":"x"}]
            """;

        Assert.Equal(
            [new("Owner", "me"), new("", ""), new("TestCategory", "Slow"), new("TestCategory", ""), new("TestCategory", "Fast")],
            VsTestHost.ReadTest(JsonElement.Parse(TestCase("1", more: Properties))).Traits!);
        Assert.Empty(VsTestHost.ReadTest(JsonElement.Parse(TestCase("1", more: ""","Properties":null"""))).Traits!);
    }

    [Theory]
    [InlineData("""{"Properties":[{"Key":{"Id":"NUnit.Explicit"},"Value":true}]}""", true)]
    [InlineData("""{"Properties":[{"Key":{"Id":"Other"},"Value":1},{"Key":{"Id":"XunitTestCaseExplicit"},"Value":"True"}]}""", true)]
    [InlineData("""{"Properties":[{"Key":{"Id":"XunitTestCaseExplicit"},"Value":"False"}]}""", false)]
    [InlineData("""{"Properties":[{"Key":{"Id":"XunitTestCaseExplicit"},"Value":"maybe"}]}""", false)]
    [InlineData("""{"Properties":[{"Key":{"Id":"XunitTestCaseExplicit"},"Value":1}]}""", false)]
    [InlineData("""{"Properties":[{"Key":{"Id":"NUnit.Explicit"},"Value":false}]}""", false)]
    [InlineData("""{"Properties":[{"Key":{"Id":"NUnit.Seed"},"Value":true}]}""", false)]
    [InlineData("""{"Properties":[]}""", false)]
    [InlineData("""{"Properties":null}""", false)]
    [InlineData("{}", false)]
    public void Explicit_tests_are_recognized_by_their_properties(string test, bool expected)
    {
        Assert.Equal(expected, VsTestHost.IsExplicit(JsonElement.Parse(test)));
    }

    [Theory]
    [InlineData("static class AutoGeneratedProgram { static void Main() { } }", true)]
    [InlineData("static class Program { static void Main() { } }", false)]
    [InlineData("static class Cart { }", true)]
    [InlineData(null, false)]
    public void A_VSTest_project_has_testhost_and_no_program_of_its_own(string? source, bool expected)
    {
        using var output = new FakeOutput();
        if (source is not null)
        {
            StandIns.Compile(output.Application, source, program: source.Contains("Main", StringComparison.Ordinal));
        }

        Assert.False(VsTestHost.IsAvailable(output.Application));
        Assert.False(VsTestHost.IsVsTestProject(output.Application));
        File.WriteAllText(Path.Combine(output.Output, "testhost.dll"), "");

        Assert.True(VsTestHost.IsAvailable(output.Application));
        Assert.Equal(expected, VsTestHost.IsVsTestProject(output.Application));
        File.Delete(output.Application);
        Assert.False(VsTestHost.IsVsTestProject(output.Application));
    }

    [Fact]
    public void A_native_program_is_no_VSTest_project()
    {
        using var output = new FakeOutput();
        File.WriteAllText(Path.Combine(output.Output, "testhost.dll"), "");
        // The smallest program Windows accepts: no .NET header.
        File.WriteAllBytes(output.Application, StandIns.NativeProgram());

        Assert.False(VsTestHost.IsVsTestProject(output.Application));
    }

    [Fact]
    public async Task A_host_does_not_come_back_to_the_callers_context()
    {
        var context = new CallersContext();
        await using var fake = new FakeVsTestHost
        {
            Answers = (type, payload) => type switch
            {
                "TestDiscovery.Start" => [$$$"""{"MessageType":"TestDiscovery.Completed","Payload":{"TotalTests":1,"LastDiscoveredTests":[{{{TestCase("a")}}}],"IsAborted":false}}"""],
                "TestExecution.StartWithTests" => PassAll(payload),
                _ => [],
            },
        };
        VsTestHost host = await context.CheckAsync(() => fake.StartAsync(Token));

        (await context.CheckAsync(() => host.DiscoverAsync(Token))).ShouldHaveSingleItem();
        (await context.CheckAsync(() => host.RunAsync(["a"], stopAtFirstFailure: false, s_long, Token))).Tests.ShouldHaveSingleItem();
        (await context.CheckAsync(() => host.RunAsync(["a"], stopAtFirstFailure: true, s_long, Token))).Tests.ShouldHaveSingleItem();
        // The second waits for the first.
        await context.CheckAsync(() => Task.WhenAll(host.DiscoverAsync(Token), host.DiscoverAsync(Token)));
        await context.CheckAsync(() => host.DisposeAsync().AsTask());
    }

    [Fact]
    public async Task Killing_a_host_does_not_come_back_to_the_callers_context()
    {
        await using var fake = new FakeVsTestHost();
        VsTestHost host = await fake.StartAsync(Token);

        await new CallersContext().CheckAsync(host.KillAsync);
    }

    [Fact]
    public async Task A_host_that_connected_and_then_ended_did_connect()
    {
        await using var fake = new FakeVsTestHost(new FakeAnswer());
        TcpClient? client = null;
        Process Launch(int port)
        {
            client = new TcpClient();
            client.Connect(IPAddress.Loopback, port);
            Process process = fake.StartProgram();
            process.WaitForExit();
            client.Close();
            return process;
        }

        HostFailedException ex = await Should.ThrowAsync<HostFailedException>(
            () => VsTestHost.StartAsync(fake.Application, fake.Page, fake.TestCases, null, Launch, TimeSpan.FromMinutes(1), Token));

        ex.Message.ShouldNotContain("before connecting back");
    }

    [Fact]
    public async Task A_host_is_asked_to_end_once()
    {
        await using var fake = new FakeVsTestHost();
        VsTestHost host = await fake.StartAsync(Token);

        await Task.WhenAll(host.DisposeAsync().AsTask(), host.DisposeAsync().AsTask());
        await host.DisposeAsync();

        fake.Received.Count(m => m.Contains("TestSession.Terminate", StringComparison.Ordinal)).ShouldBe(1);
    }
}
