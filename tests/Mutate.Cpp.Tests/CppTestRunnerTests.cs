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

    /// <summary>The fake program with the words in it that tell a GoogleTest program.</summary>
    private CTest Google(string name, string words = "gtest_list_tests fail_fast", params string[] arguments)
    {
        string program = Path.Combine(_root, "program");
        if (OperatingSystem.IsWindows())
        {
            // A copy with the words at its end; a script would not take a long filter.
            program = Path.Combine(Path.GetDirectoryName(_program.FilePath)!, "program.exe");
            File.Copy(_program.FilePath, program, overwrite: true);
            File.AppendAllText(program, words);
        }
        else
        {
            File.WriteAllText(program, $"#!/bin/sh\n# {words}\nexec '{_program.FilePath}' \"$@\"\n");
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return new CTest { Name = name, Command = [program, .. arguments], Directory = _root };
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
        Should.Throw<ArgumentNullException>(() => new CppTestRunner(null!)).ParamName.ShouldBe("options");
        var options = new CppTestRunnerOptions { Setup = new CppTestSetup([], 0, ""), CoverageDirectory = "" };
        (options.Concurrency, options.CoverageTimeout, options.TestFilter).ShouldBe((Environment.ProcessorCount, TimeSpan.FromMinutes(10), null));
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

        Assert.Multiple(
            () => coverage.Tests.Select(t => (t.TestId, t.DisplayName, t.Passed)).ShouldBe([("one", "one", true), ("two", "two", false), ("three", "three", true)]),
            () => coverage.Tests[0].CoveredMutantIds.ShouldBe([3, 5]),
            () => coverage.Tests[0].HitCounts!.ShouldBe([4, 1]),
            () => coverage.Tests[1].CoveredMutantIds.ShouldBeEmpty(),
            () => Assert.All(coverage.Tests, t => t.Fingerprint.ShouldBe("hash")),
            () => Assert.All(coverage.Tests, t => t.Duration.ShouldBeInRange(TimeSpan.FromTicks(1), s_long)),
            () => coverage.StaticMutantIds.ShouldBeEmpty(),
            () => runner.ProcessesStarted.ShouldBe(3),
            () => Directory.Exists(Path.Combine(Coverage, "old")).ShouldBeFalse());

        FakeCall call = _program.Calls[1];
        Assert.Multiple(
            () => call.Arguments.ShouldBe(["two"]),
            () => (call.Variables["MUTATE_COVERAGE"], call.Variables["MUTATE_COUNT"], call.Variables["OWN"]).ShouldBe((Path.Combine(Coverage, "1.txt"), "7", "x")),
            () => call.Variables.ContainsKey("MUTATE_ACTIVE").ShouldBeFalse(),
            () => call.Variables.ContainsKey("MUTATE_HIT_LIMIT").ShouldBeFalse(),
            () => Path.GetFileName(call.Directory).ShouldBe(Path.GetFileName(_root)));
    }

    [Fact]
    public async Task A_test_that_hangs_in_the_coverage_pass_failed()
    {
        _program.Answer(new FakeAnswer { DelayMilliseconds = 60_000 });
        await using var runner = new CppTestRunner(Options([Plain("hangs") with { WillFail = true }], coverageTimeout: TimeSpan.FromSeconds(0.3)));

        (await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken)).Tests.ShouldHaveSingleItem().Passed.ShouldBeFalse();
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
        (calls.Max(c => calls.Count(o => o.Started <= c.Started && c.Started < o.Ended)) == 1).ShouldBe(expected == 1);
    }

    [Fact]
    public async Task A_mutant_runs_its_tests_until_one_fails()
    {
        (CppTestRunner runner, _) = await CoverAsync(Plain("one", "one"), Plain("two", "two"), Plain("three", "three"));
        int before = _program.Calls.Count;
        _program.Answer(new FakeAnswer { WhenArgument = "two", ExitCode = 1 }, new FakeAnswer());

        MutantRunResult killed = await new CallersContext().CheckAsync(() => RunAsync(runner, ["one", "two", "three"], hitLimit: 9));

        Assert.Multiple(
            () => (killed.Status, killed.KillingTestId).ShouldBe((MutantStatus.Killed, "two")),
            () => killed.Duration.ShouldBeInRange(TimeSpan.FromTicks(1), s_long));
        FakeCall[] calls = [.. _program.Calls.Skip(before)];
        Assert.Multiple(
            () => calls.Select(c => c.Arguments[0]).ShouldBe(["one", "two"]),
            () => (calls[0].Variables["MUTATE_ACTIVE"], calls[0].Variables["MUTATE_HIT_LIMIT"]).ShouldBe(("3", "9")),
            () => calls[0].Variables.ContainsKey("MUTATE_COVERAGE").ShouldBeFalse(),
            () => calls[0].Variables.ContainsKey("MUTATE_COUNT").ShouldBeFalse());

        MutantRunResult survived = await runner.RunMutantAsync(3, ["one", "three"], s_long, freshHost: true, TestContext.Current.CancellationToken);
        Assert.Multiple(
            () => (survived.Status, survived.KillingTestId).ShouldBe((MutantStatus.Survived, null)),
            () => survived.Duration.ShouldBeInRange(TimeSpan.FromTicks(1), s_long),
            () => _program.Calls[^1].Variables.ContainsKey("MUTATE_HIT_LIMIT").ShouldBeFalse());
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

        (result.Status, result.Reason).ShouldBe((status, status == MutantStatus.HitLimit ? MutantRunResult.HitLimitReason(5) : null));
    }

    [Fact]
    public async Task All_tests_of_a_mutant_share_one_time_limit()
    {
        (CppTestRunner runner, _) = await CoverAsync(Plain("one", "one"), Plain("two", "two"));
        _program.Answer(new FakeAnswer { WhenArgument = "one", DelayMilliseconds = 60_000 }, new FakeAnswer());

        MutantRunResult late = await RunAsync(runner, ["one"], TimeSpan.FromSeconds(0.3));
        int before = _program.Starts.Count;
        MutantRunResult none = await RunAsync(runner, ["two"], TimeSpan.Zero);

        Assert.Multiple(
            () => (late.Status, late.KillingTestId, late.Duration).ShouldBe((MutantStatus.Timeout, null, TimeSpan.FromSeconds(0.3))),
            () => (none.Status, none.KillingTestId, none.Duration).ShouldBe((MutantStatus.Timeout, null, TimeSpan.Zero)),
            () => _program.Starts.Count.ShouldBe(before),
            () => runner.ProcessesStarted.ShouldBe(3));
    }

    [Fact]
    public async Task A_GoogleTest_program_is_split_into_its_tests_and_a_mutant_runs_them_together()
    {
        _program.Answer(Lists("Money.\n  Adds\n  Sums\n  Ends\n"), new FakeAnswer());
        (CppTestRunner runner, CoverageResult coverage) = await CoverAsync(Google("all", arguments: "-v"));

        Assert.Multiple(
            () => coverage.Tests.Select(t => t.TestId).ShouldBe(["all > Money.Adds", "all > Money.Sums", "all > Money.Ends"]),
            // The list, three tests alone and one run of them together.
            () => _program.Calls.Select(c => string.Join(' ', c.Arguments)).ShouldBe(["-v --gtest_list_tests", "-v --gtest_filter=Money.Adds", "-v --gtest_filter=Money.Sums", "-v --gtest_filter=Money.Ends", "-v --gtest_filter=Money.Adds:Money.Sums:Money.Ends"]),
            () => _program.Calls[^1].Variables.ContainsKey("MUTATE_COVERAGE").ShouldBeFalse());

        _program.Answer(new FakeAnswer { ExitCode = 1, Output = "[ RUN      ] Money.Adds\n[       OK ] Money.Adds (0 ms)\n[ RUN      ] Money.Sums\n[  FAILED  ] Money.Sums (0 ms)\n" });
        MutantRunResult killed = await RunAsync(runner, ["all > Money.Adds", "all > Money.Sums"]);

        Assert.Multiple(
            () => (killed.Status, killed.KillingTestId).ShouldBe((MutantStatus.Killed, "all > Money.Sums")),
            () => _program.Calls[^1].Arguments.ShouldBe(["-v", "--gtest_fail_fast", "--gtest_filter=Money.Adds:Money.Sums"]));
        (await RunAsync(runner, ["all > Money.Ends"])).KillingTestId.ShouldBe("all > Money.Ends");
        _program.Calls[^1].Arguments.ShouldBe(["-v", "--gtest_filter=Money.Ends"]);

        _program.Answer(new FakeAnswer { ExitCode = 1 });
        (await RunAsync(runner, ["all > Money.Adds", "all > Money.Sums"])).KillingTestId.ShouldBeNull();
    }

    [Theory]
    [InlineData("a test that failed before one that passed", "[ RUN      ] S.A\n[  FAILED  ] S.A (0 ms)\n[ RUN      ] S.B\n[       OK ] S.B (0 ms)\n", "all > S.A")]
    [InlineData("a crash after a failure", "[ RUN      ] S.A\n[  FAILED  ] S.A (0 ms)\n[ RUN      ] S.B\n", "all > S.B")]
    [InlineData("a test nobody asked for", "[ RUN      ] S.C\n", null)]
    public async Task The_last_test_that_began_and_did_not_pass_is_the_killer(string what, string output, string? killer)
    {
        _program.Answer(Lists("S.\n  A\n  B\n"), new FakeAnswer());
        (CppTestRunner runner, _) = await CoverAsync(Google("all"));
        _program.Answer(new FakeAnswer { ExitCode = 1, Output = output });

        MutantRunResult result = await ShouldSucceed.NotThrowAsync(() => RunAsync(runner, ["all > S.A", "all > S.B"]));

        (result.Status, result.KillingTestId).ShouldBe((MutantStatus.Killed, killer), what);
    }

    [Fact]
    public async Task What_the_first_tests_took_is_taken_from_the_limit()
    {
        (CppTestRunner runner, _) = await CoverAsync(Plain("one", "one"), Plain("two", "two"));
        _program.Answer(new FakeAnswer { WhenArgument = "one", DelayMilliseconds = 3_000 }, new FakeAnswer { DelayMilliseconds = 9_000 });

        MutantRunResult result = await ShouldSucceed.NotThrowAsync(() => RunAsync(runner, ["one", "two"], TimeSpan.FromSeconds(9)));

        result.Status.ShouldBe(MutantStatus.Timeout);
    }

    [Fact]
    public async Task Each_program_says_for_itself_whether_its_tests_run_together()
    {
        _program.Answer(Lists("S.\n  A\n  B\n"), new FakeAnswer());
        (CppTestRunner runner, _) = await CoverAsync(Google("first", arguments: "-1"), Google("second", arguments: "-2"));
        int before = _program.Calls.Count;

        await Should.NotThrowAsync(() => RunAsync(runner, ["first > S.A", "first > S.B", "second > S.A", "second > S.B"]));

        _program.Calls.Skip(before).Select(c => string.Join(' ', c.Arguments)).ShouldBe(["-1 --gtest_fail_fast --gtest_filter=S.A:S.B", "-2 --gtest_fail_fast --gtest_filter=S.A:S.B"]);
    }

    [Fact]
    public async Task Tests_with_other_variables_run_in_a_process_of_their_own()
    {
        _program.Answer(new FakeAnswer());
        CTest With(string name, string value) => Google(name, arguments: "--gtest_filter=" + name) with { Environment = new Dictionary<string, string?> { ["A"] = value } };
        (CppTestRunner runner, _) = await CoverAsync(With("S.A", "1"), With("S.B", "2"));
        int before = _program.Calls.Count;

        await Should.NotThrowAsync(() => RunAsync(runner, ["S.A", "S.B"]));

        _program.Calls.Skip(before).Select(c => c.Variables["A"]).ShouldBe(["1", "2"]);
    }

    [Fact]
    public async Task The_last_filter_counts_as_in_GoogleTest()
    {
        _program.Answer(new FakeAnswer());

        (_, CoverageResult coverage) = await CoverAsync(Google("twice", arguments: ["--gtest_filter=S.A", "--gtest_filter=S.B"]));

        Assert.Multiple(
            () => coverage.Tests.Select(t => t.TestId).ShouldBe(["twice > S.B"]),
            () => _program.Calls.ShouldHaveSingleItem().Arguments.ShouldBe(["--gtest_filter=S.B"]));
    }

    private async Task<string[]> OnceAsync(params CTest[] tests)
    {
        var runner = new CppTestRunner(Options(tests));
        await Should.NotThrowAsync(() => new CallersContext().CheckAsync(() => runner.RunOnceAsync(TestContext.Current.CancellationToken)));
        return [.. _program.Calls.Select(c => string.Join(' ', c.Arguments)).Where(a => a != "--gtest_list_tests")];
    }

    [Fact]
    public async Task Without_mutants_every_program_runs_once() =>
        (await OnceAsync(Plain("one", "one"), Plain("two", "two"))).ShouldBe(["one", "two"]);

    [Theory]
    [InlineData("S.\n  A\n  B\n", 1, "--gtest_filter=S.A:S.B")]
    [InlineData("S.\n  A\n  B\n", 139, "--gtest_filter=S.A:S.B | --gtest_filter=S.A | --gtest_filter=S.B")]
    [InlineData("S.\n  A\n", 139, "--gtest_filter=S.A")]
    public async Task Only_after_a_crash_the_tests_run_one_by_one(string list, int exitCode, string expected)
    {
        _program.Answer(Lists(list), new FakeAnswer { ExitCode = exitCode });

        string.Join(" | ", await OnceAsync(Google("all"))).ShouldBe(expected);
    }

    [Fact]
    public async Task A_program_that_cannot_start_fails_the_run()
    {
        var runner = new CppTestRunner(Options([new CTest { Name = "gone", Command = [Path.Combine(_root, "gone")], Directory = _root }]));

        await Should.ThrowAsync<InvalidOperationException>(() => runner.RunOnceAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("gtest_list_tests", "gtest")]
    [InlineData("list_tests GTEST_", "gtest")]
    [InlineData("GTEST_ list_tests", "gtest")]
    [InlineData("fail_fast gtest_list_tests", "gtest-fast")]
    [InlineData("fail_fast", "")]
    [InlineData(null, "")]
    public void The_kind_of_a_program_is_read_from_its_bytes(string? words, string expected)
    {
        string program = Path.Combine(_root, "bytes");
        if (words is not null)
        {
            File.WriteAllText(program, words);
        }

        CppTestRunner.GoogleTestKind(program).ShouldBe(expected);
    }

    [Theory]
    [InlineData("S.\n  A\n  B  # GetParam() = 1\nT/0.  # TypeParam = int\n  C\n", "S.A S.B T/0.C")]
    [InlineData("  X\nS.\n  A\n", "S.A")]
    [InlineData("Running main() from gtest_main.cc\n  X\nword\n  Y\nTwo words.\n  Z\nS.\n  A\n", "S.A")]
    [InlineData("S.\n  DISABLED_A\n  B\n", "S.B")]
    public void A_list_of_tests_is_read(string output, string expected) =>
        string.Join(' ', CppTestRunner.ReadTestList(output)).ShouldBe(expected);

    [Theory]
    [InlineData("gtest_list_tests", false, "--gtest_filter=S.A:S.B")]
    [InlineData("list_tests GTEST_ fail_fast", false, "--gtest_fail_fast --gtest_filter=S.A:S.B")]
    [InlineData("list_tests", true, "")]
    [InlineData("GTEST_", true, "")]
    public async Task The_words_in_a_program_say_whether_it_is_GoogleTest(string words, bool plain, string arguments)
    {
        _program.Answer(Lists("S.\n  A\n  B\n"), new FakeAnswer());
        (CppTestRunner runner, CoverageResult coverage) = await CoverAsync(Google("all", words));

        coverage.Tests.Select(t => t.TestId).ShouldBe(plain ? ["all"] : ["all > S.A", "all > S.B"]);
        await RunAsync(runner, [.. coverage.Tests.Select(t => t.TestId)]);
        string.Join(' ', _program.Calls[^1].Arguments).ShouldBe(arguments);
    }

    [Fact]
    public async Task Tests_that_fail_together_run_alone()
    {
        _program.Answer(Lists("S.\n  A\n  B\n"), new FakeAnswer { WhenArgument = "--gtest_filter=S.A:S.B", ExitCode = 1 }, new FakeAnswer());
        (CppTestRunner runner, CoverageResult coverage) = await CoverAsync(Google("all"));
        int before = _program.Calls.Count;

        Assert.All(coverage.Tests, t => t.Passed.ShouldBeTrue());
        (await RunAsync(runner, ["all > S.A", "all > S.B"])).Status.ShouldBe(MutantStatus.Survived);

        _program.Calls.Skip(before).Select(c => c.Arguments.Single()).ShouldBe(["--gtest_filter=S.A", "--gtest_filter=S.B"]);
    }

    [Fact]
    public async Task Tests_that_hang_together_run_alone()
    {
        _program.Answer(Lists("S.\n  A\n  B\n"), new FakeAnswer { WhenArgument = "--gtest_filter=S.A:S.B", DelayMilliseconds = 60_000 }, new FakeAnswer());
        await using var runner = new CppTestRunner(Options([Google("all")], coverageTimeout: TimeSpan.FromSeconds(3)));
        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        await RunAsync(runner, ["all > S.A", "all > S.B"]);

        _program.Calls[^1].Arguments.ShouldBe(["--gtest_filter=S.B"]);
    }

    [Fact]
    public async Task Tests_that_CTest_knows_one_by_one_share_a_process_too()
    {
        _program.Answer(new FakeAnswer());
        CTest a = Google("S.A", arguments: ["--gtest_filter=S.A", "-v"]);
        CTest b = Google("x.S.B", arguments: ["--gtest_filter=S.B", "-v"]);
        CTest elsewhere = Google("S.C", arguments: ["--gtest_filter=S.C", "-v"]) with { Environment = new Dictionary<string, string?> { ["A"] = "1" } };
        (CppTestRunner runner, CoverageResult coverage) = await CoverAsync(a, b, elsewhere);

        coverage.Tests.Select(t => t.TestId).ShouldBe(["S.A", "x.S.B", "S.C"]);
        int before = _program.Calls.Count;
        await RunAsync(runner, ["S.A", "x.S.B", "S.C"]);

        _program.Calls.Skip(before).Select(c => string.Join(' ', c.Arguments)).ShouldBe(["-v --gtest_fail_fast --gtest_filter=S.A:S.B", "-v --gtest_filter=S.C"]);
    }

    [Fact]
    public async Task A_filter_with_wildcards_is_listed()
    {
        _program.Answer(Lists("S.\n  A\n"), new FakeAnswer());

        (_, CoverageResult coverage) = await CoverAsync(Google("some", arguments: ["--gtest_filter=S.*"]));

        Assert.Multiple(
            () => coverage.Tests.Select(t => t.TestId).ShouldBe(["some > S.A"]),
            () => _program.Calls[0].Arguments.ShouldBe(["--gtest_list_tests", "--gtest_filter=S.*"]),
            () => _program.Calls[1].Arguments.ShouldBe(["--gtest_filter=S.A"]),
            () => _program.Calls.Count.ShouldBe(2));
    }

    [Theory]
    [InlineData("S.\n  A\n", 1)]
    [InlineData("", 0)]
    public async Task A_program_that_does_not_list_its_tests_is_one_test(string output, int exitCode)
    {
        _program.Answer(Lists(output, exitCode), new FakeAnswer());

        (_, CoverageResult coverage) = await CoverAsync(Google("all", arguments: ["--gtest_filter=S*"]));

        Assert.Multiple(
            () => coverage.Tests.Select(t => t.TestId).ShouldBe(["all"]),
            () => _program.Calls[^1].Arguments.ShouldBe(["--gtest_filter=S*"]));
    }

    [Fact]
    public async Task A_test_that_more_than_the_exit_code_decides_stays_whole()
    {
        _program.Answer(new FakeAnswer { ExitCode = 1 });

        (_, CoverageResult coverage) = await CoverAsync(Google("all") with { WillFail = true });

        coverage.Tests.Select(t => (t.TestId, t.Passed)).ShouldBe([("all", true)]);
    }

    [Fact]
    public async Task Long_filters_are_split_over_processes()
    {
        // Two of them, with the suite's name, are as long as a filter may be.
        string[] names = [.. Enumerable.Range(0, 3).Select(i => new string((char)('a' + i), 9_998))];
        _program.Answer(Lists("S.\n" + string.Concat(names.Select(n => $"  {n}\n"))), new FakeAnswer());
        (CppTestRunner runner, CoverageResult coverage) = await CoverAsync(Google("all"));
        int before = _program.Calls.Count;

        (await RunAsync(runner, [.. coverage.Tests.Select(t => t.TestId)])).Status.ShouldBe(MutantStatus.Survived);

        Assert.Multiple(
            () => _program.Calls.Skip(before).Select(c => c.Arguments[^1]).ShouldBe([$"--gtest_filter=S.{names[0]}:S.{names[1]}", $"--gtest_filter=S.{names[2]}"]),
            () => before.ShouldBe(6));
    }

    [Fact]
    public async Task A_name_longer_than_a_filter_may_be_has_a_process_of_its_own()
    {
        string longest = new('a', 20_001);
        _program.Answer(Lists($"S.\n  {longest}\n  B\n"), new FakeAnswer());

        (await OnceAsync(Google("all"))).ShouldBe([$"--gtest_filter=S.{longest}", "--gtest_filter=S.B"]);
    }

    [Fact]
    public async Task The_first_of_two_tests_with_the_same_filter_is_the_killer()
    {
        _program.Answer(new FakeAnswer());
        (CppTestRunner runner, _) = await CoverAsync(Google("first", arguments: ["--gtest_filter=S.A"]), Google("second", arguments: ["--gtest_filter=S.A"]));
        _program.Answer(new FakeAnswer { ExitCode = 1, Output = "[ RUN      ] S.A\n" });

        (await RunAsync(runner, ["first > S.A", "second > S.A"])).KillingTestId.ShouldBe("first > S.A");
    }

    [Theory]
    [InlineData("Category=slow", "one")]
    [InlineData("FullyQualifiedName=two", "two")]
    [InlineData("Name=two", "two")]
    public async Task A_filter_selects_tests(string filter, string expected)
    {
        await using var runner = new CppTestRunner(Options([Plain("one") with { Labels = ["slow"] }, Plain("two")], filter));

        (await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken)).Tests.Select(t => t.TestId).ShouldBe([expected]);
        _program.Calls.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_GoogleTest_test_is_selected_by_its_own_name()
    {
        _program.Answer(Lists("S.\n  A\n  B\n"), new FakeAnswer());
        await using var runner = new CppTestRunner(Options([Google("all")], "FullyQualifiedName=S.B"));

        CoverageResult coverage = await ShouldSucceed.NotThrowAsync(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));

        coverage.Tests.Select(t => t.TestId).ShouldBe(["all > S.B"]);
    }

    [Fact]
    public async Task A_filter_without_a_match_is_an_error()
    {
        await using var runner = new CppTestRunner(Options([Plain("one"), Plain("two")], "Category=none"));

        (await Should.ThrowAsync<NoTestsSelectedException>(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken))).Discovered.ShouldBe(2);
    }

    [Fact]
    public async Task Tests_are_needed()
    {
        await using var runner = new CppTestRunner(Options([]));

        (await Should.ThrowAsync<ArgumentNullException>(() => RunAsync(runner, null!))).ParamName.ShouldBe("testIds");
    }

    [Fact]
    public async Task A_program_that_is_not_there_is_no_GoogleTest_program()
    {
        await using var runner = new CppTestRunner(Options([new CTest { Name = "gone", Command = [Path.Combine(_root, "gone")], Directory = _root }]));

        await Should.ThrowAsync<InvalidOperationException>(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));
    }
}
