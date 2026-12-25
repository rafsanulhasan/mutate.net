using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Cpp.Tests;

/// <summary><see cref="CppTestRunner"/> with fake test programs.</summary>
public sealed class CppTestRunnerTests : IDisposable
{
    private static readonly TimeSpan s_long = TimeSpan.FromMinutes(1);
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-cpp-runner-").FullName;
    private readonly FakeCommand _program = new(new FakeAnswer());

    private string Coverage => Path.Combine(_root, "coverage");

    public void Dispose()
    {
        _program.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private CTest Plain(string name, params string[] arguments) => new() { Name = name, Command = [_program.FilePath, .. arguments], Directory = _root };

    /// <summary>A script that starts the fake program, with the words in it that tell a GoogleTest program.</summary>
    private CTest Google(string name, string words = "gtest_list_tests fail_fast", params string[] arguments)
    {
        string script = Path.Combine(_root, "program" + (OperatingSystem.IsWindows() ? ".cmd" : ""));
        File.WriteAllText(script, OperatingSystem.IsWindows() ? $"@rem {words}\r\n@\"{_program.FilePath}\" %*\r\n" : $"#!/bin/sh\n# {words}\nexec '{_program.FilePath}' \"$@\"\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return new CTest { Name = name, Command = [script, .. arguments], Directory = _root };
    }

    private static FakeAnswer Lists(string output, int exitCode = 0) => new() { WhenArgument = "--gtest_list_tests", Output = output, ExitCode = exitCode };

    private CppTestRunnerOptions Options(CTest[] tests, string? filter = null, TimeSpan? coverageTimeout = null, int concurrency = 1) => new()
    {
        Setup = new CppTestSetup(tests, 7, "hash"),
        CoverageDirectory = Coverage,
        TestFilter = filter is null ? null : TestFilter.Parse(filter),
        CoverageTimeout = coverageTimeout ?? s_long,
        Concurrency = concurrency,
    };

    private async Task<(CppTestRunner Runner, CoverageResult Coverage)> CoverAsync(params CTest[] tests)
    {
        var runner = new CppTestRunner(Options(tests));
        return (runner, await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));
    }

    private static Task<MutantRunResult> RunAsync(CppTestRunner runner, string[] tests, TimeSpan? timeout = null, int hitLimit = 0) =>
        runner.RunMutantAsync(3, tests, timeout ?? s_long, freshHost: false, hitLimit, TestContext.Current.CancellationToken);

    [Fact]
    public void Options_are_required_and_have_defaults()
    {
        Assert.Throws<ArgumentNullException>("options", () => new CppTestRunner(null!));
        var options = new CppTestRunnerOptions { Setup = new CppTestSetup([], 0, ""), CoverageDirectory = "" };
        Assert.Equal((Environment.ProcessorCount, TimeSpan.FromMinutes(10), null), (options.Concurrency, options.CoverageTimeout, options.TestFilter));
    }

    [Fact]
    public async Task The_coverage_pass_runs_each_test_once()
    {
        Directory.CreateDirectory(Path.Combine(Coverage, "old"));
        _program.Answer(
            new FakeAnswer { WhenArgument = "one", FileVariable = "MUTATE_COVERAGE", FileText = "3 1\n3 4\n5 1\n" },
            new FakeAnswer { WhenArgument = "two", ExitCode = 1 },
            new FakeAnswer { WhenArgument = "three", Error = "done" });
        CTest two = Plain("two", "two") with { Environment = new Dictionary<string, string?> { ["OWN"] = "x" } };
        await using var runner = new CppTestRunner(Options([Plain("one", "one"), two, Plain("three", "three") with { PassPatterns = ["done"] }]));

        CoverageResult coverage = await new CallersContext().CheckAsync(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));

        Assert.Equal([("one", "one", true), ("two", "two", false), ("three", "three", true)], coverage.Tests.Select(t => (t.TestId, t.DisplayName, t.Passed)));
        Assert.Equal([3, 5], coverage.Tests[0].CoveredMutantIds);
        Assert.Equal([4, 1], coverage.Tests[0].HitCounts!);
        Assert.Empty(coverage.Tests[1].CoveredMutantIds);
        Assert.All(coverage.Tests, t => Assert.Equal("hash", t.Fingerprint));
        Assert.All(coverage.Tests, t => Assert.InRange(t.Duration, TimeSpan.FromTicks(1), s_long));
        Assert.Empty(coverage.StaticMutantIds);
        Assert.Equal(3, runner.ProcessesStarted);
        Assert.False(Directory.Exists(Path.Combine(Coverage, "old")));

        FakeCall call = _program.Calls[1];
        Assert.Equal(["two"], call.Arguments);
        Assert.Equal((Path.Combine(Coverage, "1.txt"), "7", "x"), (call.Variables["MUTATE_COVERAGE"], call.Variables["MUTATE_COUNT"], call.Variables["OWN"]));
        Assert.False(call.Variables.ContainsKey("MUTATE_ACTIVE"));
        Assert.False(call.Variables.ContainsKey("MUTATE_HIT_LIMIT"));
        Assert.Equal(Path.GetFileName(_root), Path.GetFileName(call.Directory));
    }

    [Fact]
    public async Task A_test_that_hangs_in_the_coverage_pass_failed()
    {
        _program.Answer(new FakeAnswer { DelayMilliseconds = 60_000 });
        await using var runner = new CppTestRunner(Options([Plain("hangs") with { WillFail = true }], coverageTimeout: TimeSpan.FromSeconds(0.3)));

        Assert.False(Assert.Single((await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken)).Tests).Passed);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    public async Task Test_programs_run_side_by_side(int concurrency, int expected)
    {
        _program.Answer(new FakeAnswer { DelayMilliseconds = 700 });
        await using var runner = new CppTestRunner(Options([Plain("a"), Plain("b"), Plain("c")], concurrency: concurrency));

        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        IReadOnlyList<FakeCall> calls = _program.Calls;
        Assert.Equal(expected == 1, calls.Max(c => calls.Count(o => o.Started <= c.Started && c.Started < o.Ended)) == 1);
    }

    [Fact]
    public async Task A_mutant_runs_its_tests_until_one_fails()
    {
        (CppTestRunner runner, _) = await CoverAsync(Plain("one", "one"), Plain("two", "two"), Plain("three", "three"));
        int before = _program.Calls.Count;
        _program.Answer(new FakeAnswer { WhenArgument = "two", ExitCode = 1 }, new FakeAnswer());

        MutantRunResult killed = await new CallersContext().CheckAsync(() => RunAsync(runner, ["one", "two", "three"], hitLimit: 9));

        Assert.Equal((MutantStatus.Killed, "two"), (killed.Status, killed.KillingTestId));
        Assert.InRange(killed.Duration, TimeSpan.FromTicks(1), s_long);
        FakeCall[] calls = [.. _program.Calls.Skip(before)];
        Assert.Equal(["one", "two"], calls.Select(c => c.Arguments[0]));
        Assert.Equal(("3", "9"), (calls[0].Variables["MUTATE_ACTIVE"], calls[0].Variables["MUTATE_HIT_LIMIT"]));
        Assert.False(calls[0].Variables.ContainsKey("MUTATE_COVERAGE"));
        Assert.False(calls[0].Variables.ContainsKey("MUTATE_COUNT"));

        MutantRunResult survived = await runner.RunMutantAsync(3, ["one", "three"], s_long, freshHost: true, TestContext.Current.CancellationToken);
        Assert.Equal((MutantStatus.Survived, null), (survived.Status, survived.KillingTestId));
        Assert.InRange(survived.Duration, TimeSpan.FromTicks(1), s_long);
        Assert.False(_program.Calls[^1].Variables.ContainsKey("MUTATE_HIT_LIMIT"));
    }

    [Theory]
    [InlineData(86, "mutate.net: hit limit reached", 5, MutantStatus.HitLimit)]
    [InlineData(86, "mutate.net: hit limit reached", 0, MutantStatus.Killed)]
    [InlineData(86, "own exit code", 5, MutantStatus.Killed)]
    [InlineData(1, "mutate.net: hit limit reached", 5, MutantStatus.Killed)]
    public async Task Exit_code_86_with_the_message_is_the_hit_limit(int exitCode, string error, int hitLimit, MutantStatus status)
    {
        (CppTestRunner runner, _) = await CoverAsync(Plain("one"));
        _program.Answer(new FakeAnswer { ExitCode = exitCode, Error = error });

        MutantRunResult result = await RunAsync(runner, ["one"], hitLimit: hitLimit);

        Assert.Equal((status, status == MutantStatus.HitLimit ? MutantRunResult.HitLimitReason(5) : null), (result.Status, result.Reason));
    }

    [Fact]
    public async Task All_tests_of_a_mutant_share_one_time_limit()
    {
        (CppTestRunner runner, _) = await CoverAsync(Plain("one", "one"), Plain("two", "two"));
        _program.Answer(new FakeAnswer { WhenArgument = "one", DelayMilliseconds = 60_000 }, new FakeAnswer());

        MutantRunResult late = await RunAsync(runner, ["one"], TimeSpan.FromSeconds(0.3));
        int before = _program.Starts.Count;
        MutantRunResult none = await RunAsync(runner, ["two"], TimeSpan.Zero);

        Assert.Equal((MutantStatus.Timeout, null, TimeSpan.FromSeconds(0.3)), (late.Status, late.KillingTestId, late.Duration));
        Assert.Equal((MutantStatus.Timeout, null, TimeSpan.Zero), (none.Status, none.KillingTestId, none.Duration));
        Assert.Equal(before, _program.Starts.Count);
    }

    [Fact]
    public async Task A_GoogleTest_program_is_split_into_its_tests_and_a_mutant_runs_them_together()
    {
        _program.Answer(Lists("Money.\n  Adds\n  Sums\n  Ends\n"), new FakeAnswer());
        (CppTestRunner runner, CoverageResult coverage) = await CoverAsync(Google("all", arguments: "-v"));

        Assert.Equal(["all > Money.Adds", "all > Money.Sums", "all > Money.Ends"], coverage.Tests.Select(t => t.TestId));
        // The list, three tests alone and one run of them together.
        Assert.Equal(
            ["-v --gtest_list_tests", "-v --gtest_filter=Money.Adds", "-v --gtest_filter=Money.Sums", "-v --gtest_filter=Money.Ends", "-v --gtest_filter=Money.Adds:Money.Sums:Money.Ends"],
            _program.Calls.Select(c => string.Join(' ', c.Arguments)));
        Assert.False(_program.Calls[^1].Variables.ContainsKey("MUTATE_COVERAGE"));

        _program.Answer(new FakeAnswer { ExitCode = 1, Output = "[ RUN      ] Money.Adds\n[       OK ] Money.Adds (0 ms)\n[ RUN      ] Money.Sums\n[  FAILED  ] Money.Sums (0 ms)\n" });
        MutantRunResult killed = await RunAsync(runner, ["all > Money.Adds", "all > Money.Sums"]);

        Assert.Equal((MutantStatus.Killed, "all > Money.Sums"), (killed.Status, killed.KillingTestId));
        Assert.Equal(["-v", "--gtest_fail_fast", "--gtest_filter=Money.Adds:Money.Sums"], _program.Calls[^1].Arguments);
        Assert.Equal("all > Money.Ends", (await RunAsync(runner, ["all > Money.Ends"])).KillingTestId);
        Assert.Equal(["-v", "--gtest_filter=Money.Ends"], _program.Calls[^1].Arguments);

        _program.Answer(new FakeAnswer { ExitCode = 1 });
        Assert.Null((await RunAsync(runner, ["all > Money.Adds", "all > Money.Sums"])).KillingTestId);
    }

    [Theory]
    [InlineData("gtest_list_tests", false, "--gtest_filter=S.A:S.B")]
    [InlineData("list_tests GTEST_ fail_fast", false, "--gtest_fail_fast --gtest_filter=S.A:S.B")]
    [InlineData("list_tests", true, "")]
    [InlineData("GTEST_", true, "")]
    public async Task The_words_in_a_program_say_whether_it_is_GoogleTest(string words, bool plain, string arguments)
    {
        _program.Answer(Lists("S.\n  A\n  B\n"), new FakeAnswer());
        (CppTestRunner runner, CoverageResult coverage) = await CoverAsync(Google("all", words));

        Assert.Equal(plain ? ["all"] : ["all > S.A", "all > S.B"], coverage.Tests.Select(t => t.TestId));
        await RunAsync(runner, [.. coverage.Tests.Select(t => t.TestId)]);
        Assert.Equal(arguments, string.Join(' ', _program.Calls[^1].Arguments));
    }

    [Fact]
    public async Task Tests_that_fail_together_run_alone()
    {
        _program.Answer(Lists("S.\n  A\n  B\n"), new FakeAnswer { WhenArgument = "--gtest_filter=S.A:S.B", ExitCode = 1 }, new FakeAnswer());
        (CppTestRunner runner, CoverageResult coverage) = await CoverAsync(Google("all"));
        int before = _program.Calls.Count;

        Assert.All(coverage.Tests, t => Assert.True(t.Passed));
        Assert.Equal(MutantStatus.Survived, (await RunAsync(runner, ["all > S.A", "all > S.B"])).Status);

        Assert.Equal(["--gtest_filter=S.A", "--gtest_filter=S.B"], _program.Calls.Skip(before).Select(c => c.Arguments.Single()));
    }

    [Fact]
    public async Task Tests_that_hang_together_run_alone()
    {
        _program.Answer(Lists("S.\n  A\n  B\n"), new FakeAnswer { WhenArgument = "--gtest_filter=S.A:S.B", DelayMilliseconds = 60_000 }, new FakeAnswer());
        await using var runner = new CppTestRunner(Options([Google("all")], coverageTimeout: TimeSpan.FromSeconds(3)));
        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        await RunAsync(runner, ["all > S.A", "all > S.B"]);

        Assert.Equal(["--gtest_filter=S.B"], _program.Calls[^1].Arguments);
    }

    [Fact]
    public async Task Tests_that_CTest_knows_one_by_one_share_a_process_too()
    {
        _program.Answer(new FakeAnswer());
        CTest a = Google("S.A", arguments: ["--gtest_filter=S.A", "-v"]);
        CTest b = Google("x.S.B", arguments: ["--gtest_filter=S.B", "-v"]);
        CTest elsewhere = Google("S.C", arguments: ["--gtest_filter=S.C", "-v"]) with { Environment = new Dictionary<string, string?> { ["A"] = "1" } };
        (CppTestRunner runner, CoverageResult coverage) = await CoverAsync(a, b, elsewhere);

        Assert.Equal(["S.A", "x.S.B", "S.C"], coverage.Tests.Select(t => t.TestId));
        int before = _program.Calls.Count;
        await RunAsync(runner, ["S.A", "x.S.B", "S.C"]);

        Assert.Equal(["-v --gtest_fail_fast --gtest_filter=S.A:S.B", "-v --gtest_filter=S.C"], _program.Calls.Skip(before).Select(c => string.Join(' ', c.Arguments)));
    }

    [Fact]
    public async Task A_filter_with_wildcards_is_listed()
    {
        _program.Answer(Lists("S.\n  A\n"), new FakeAnswer());

        (_, CoverageResult coverage) = await CoverAsync(Google("some", arguments: ["--gtest_filter=S.*"]));

        Assert.Equal(["some > S.A"], coverage.Tests.Select(t => t.TestId));
        Assert.Equal(["--gtest_list_tests", "--gtest_filter=S.*"], _program.Calls[0].Arguments);
        Assert.Equal(["--gtest_filter=S.A"], _program.Calls[1].Arguments);
        Assert.Equal(2, _program.Calls.Count);
    }

    [Theory]
    [InlineData("S.\n  A\n", 1)]
    [InlineData("", 0)]
    public async Task A_program_that_does_not_list_its_tests_is_one_test(string output, int exitCode)
    {
        _program.Answer(Lists(output, exitCode), new FakeAnswer());

        (_, CoverageResult coverage) = await CoverAsync(Google("all", arguments: ["--gtest_filter=S*"]));

        Assert.Equal(["all"], coverage.Tests.Select(t => t.TestId));
        Assert.Equal(["--gtest_filter=S*"], _program.Calls[^1].Arguments);
    }

    [Fact]
    public async Task A_test_that_more_than_the_exit_code_decides_stays_whole()
    {
        _program.Answer(new FakeAnswer { ExitCode = 1 });

        (_, CoverageResult coverage) = await CoverAsync(Google("all") with { WillFail = true });

        Assert.Equal([("all", true)], coverage.Tests.Select(t => (t.TestId, t.Passed)));
    }

    [Fact]
    public async Task Long_filters_are_split_over_processes()
    {
        string[] names = [.. Enumerable.Range(0, 3).Select(i => new string((char)('a' + i), 9_990))];
        _program.Answer(Lists("S.\n" + string.Concat(names.Select(n => $"  {n}\n"))), new FakeAnswer());
        (CppTestRunner runner, CoverageResult coverage) = await CoverAsync(Google("all"));
        int before = _program.Calls.Count;

        Assert.Equal(MutantStatus.Survived, (await RunAsync(runner, [.. coverage.Tests.Select(t => t.TestId)])).Status);

        Assert.Equal([$"--gtest_filter=S.{names[0]}:S.{names[1]}", $"--gtest_filter=S.{names[2]}"], _program.Calls.Skip(before).Select(c => c.Arguments[^1]));
        Assert.Equal(6, before);
    }

    [Theory]
    [InlineData("Category=slow", "one")]
    [InlineData("FullyQualifiedName=two", "two")]
    public async Task A_filter_selects_tests(string filter, string expected)
    {
        await using var runner = new CppTestRunner(Options([Plain("one") with { Labels = ["slow"] }, Plain("two")], filter));

        Assert.Equal([expected], (await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken)).Tests.Select(t => t.TestId));
        Assert.Single(_program.Calls);
    }

    [Fact]
    public async Task A_filter_without_a_match_is_an_error()
    {
        await using var runner = new CppTestRunner(Options([Plain("one"), Plain("two")], "Category=none"));

        Assert.Equal(2, (await Assert.ThrowsAsync<NoTestsSelectedException>(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken))).Discovered);
    }

    [Fact]
    public async Task Tests_are_needed()
    {
        await using var runner = new CppTestRunner(Options([]));

        await Assert.ThrowsAsync<ArgumentNullException>("testIds", () => RunAsync(runner, null!));
    }

    [Fact]
    public async Task A_program_that_is_not_there_is_no_GoogleTest_program()
    {
        await using var runner = new CppTestRunner(Options([new CTest { Name = "gone", Command = [Path.Combine(_root, "gone")], Directory = _root }]));

        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));
    }
}
