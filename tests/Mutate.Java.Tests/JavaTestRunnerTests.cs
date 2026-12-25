using MutateNet.Core;
using MutateNet.Testing;
using MutateNet.Tree;

namespace MutateNet.Java.Tests;

/// <summary><see cref="JavaTestRunner"/> with a fake Java that answers as mutate.net's runner does.</summary>
public sealed class JavaTestRunnerTests : IDisposable
{
    private const string Lines = """
        test	id-a	adds()	shop.CartTest	true	true	0.25	3:4 5:1	fast slow
        test	id-b	sums(int)	shop.CartTest$Inner	false	false	0.5		
        test	id-c	ends()	shop.TillTest	true	true	1	3:2	fast
        static	8:6 9:1
        state	3 5 
        """;

    private static readonly TimeSpan s_long = TimeSpan.FromMinutes(1);
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-java-runner-").FullName;
    private readonly FakeCommand _java = new();

    private string Work => Path.Combine(_root, "work");

    private string Classes => Path.Combine(_root, "test-classes");

    private string Source => Path.Combine(_root, "test", "shop", "CartTest.java");

    public JavaTestRunnerTests()
    {
        Directory.CreateDirectory(Classes);
        Directory.CreateDirectory(Path.GetDirectoryName(Source)!);
        File.WriteAllText(Source, "class CartTest {}");
        Java();
    }

    public void Dispose()
    {
        _java.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static FakeReply Says(string answer, string? when = null) => new() { WhenInput = when, Output = $"noise\n@@mutate {answer}\n" };

    private static FakeAnswer Covers(string lines = Lines) => new() { WhenArgument = "coverage", FileArgument = "coverage", FileText = lines };

    private void Java(params FakeReply[] replies) =>
        _java.Answer(Covers(), new FakeAnswer { WhenArgument = "serve", Output = "@@mutate ready\n", Replies = [.. replies, Says("survived")] });

    private JavaTestRunnerOptions Options(string? filter = null, bool preview = false, TimeSpan? startTimeout = null) => new()
    {
        Engine = new JavaEngine(new TreeEngine("core"), _java.FilePath),
        Setup = new JavaTestSetup(_root, ["a.jar", @"b\""c"], [Classes, Path.Combine(_root, "gone")], [Path.Combine(_root, "none"), Path.Combine(_root, "test")], "pattern", 12, preview),
        WorkDirectory = Work,
        TestFilter = filter is null ? null : TestFilter.Parse(filter),
        StartTimeout = startTimeout ?? s_long,
    };

    private async Task<JavaTestRunner> CoveredAsync(JavaTestRunnerOptions? options = null)
    {
        var runner = new JavaTestRunner(options ?? Options());
        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        return runner;
    }

    private static Task<MutantRunResult> RunAsync(JavaTestRunner runner, int mutant = 3, string[]? tests = null, TimeSpan? timeout = null, bool freshHost = false, int hitLimit = 0) =>
        runner.RunMutantAsync(mutant, tests ?? ["id-a"], timeout ?? s_long, freshHost, hitLimit, TestContext.Current.CancellationToken);

    private FakeCall[] Workers => [.. _java.Starts.Where(c => c.Arguments.Contains("serve"))];

    [Fact]
    public void Options_are_required_and_allow_half_an_hour()
    {
        Should.Throw<ArgumentNullException>(() => new JavaTestRunner(null!)).ParamName.ShouldBe("options");
        JavaTestRunnerOptions options = Options();
        new JavaTestRunnerOptions { Engine = options.Engine, Setup = options.Setup, WorkDirectory = "" }.StartTimeout.ShouldBe(TimeSpan.FromMinutes(30));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_coverage_pass_reads_what_each_test_reached(bool preview)
    {
        Directory.CreateDirectory(Work);
        File.WriteAllText(Path.Combine(Work, "classpath.args"), "old");
        await using var runner = new JavaTestRunner(Options(preview: preview));

        CoverageResult coverage = await new CallersContext().CheckAsync(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));

        Assert.Multiple(
            () => coverage.Tests.Select(t => (t.TestId, t.DisplayName)).ShouldBe([("id-a", "adds()"), ("id-b", "sums(int)"), ("id-c", "ends()")]),
            () => coverage.Tests.Select(t => (t.Passed, t.Repeatable)).ShouldBe([(true, true), (false, false), (true, true)]),
            () => coverage.Tests.Select(t => t.Duration.TotalSeconds).ShouldBe([0.25, 0.5, 1]),
            () => coverage.Tests[0].CoveredMutantIds.ShouldBe([3, 5]),
            () => coverage.Tests[0].HitCounts!.ShouldBe([4, 1]),
            // A nested class is in its outer class's file.
            () => coverage.Tests.Select(t => t.SourceFile).ShouldBe([Source, Source, null]));
        string hash = ResultCache.HashText("class CartTest {}");
        Assert.Multiple(
            () => coverage.Tests.Select(t => t.Fingerprint).ShouldBe([hash, hash, null]),
            () => coverage.StaticMutantIds.ShouldBe([8, 9]),
            () => coverage.StaticHitCounts!.ShouldBe([6, 1]),
            () => coverage.ProcessStateMutantIds.ShouldBe([3, 5]),
            () => File.ReadAllLines(Path.Combine(Work, "tests.txt")).ShouldBe(["id-a", "id-b", "id-c"]),
            () => File.ReadAllText(Path.Combine(Work, "classpath.args")).ShouldBe($"-cp\n\"a.jar{Path.PathSeparator}b\\\\\\\"c\"\n"));
        FakeCall call = _java.Calls.ShouldHaveSingleItem();
        Assert.Multiple(
            () => call.Arguments.ShouldBe([
                    "-XX:+UseSerialGC", "-XX:TieredStopAtLevel=1", "-ea", $"-Dbasedir={_root}", .. preview ? (string[])["--enable-preview"] : [], "@" + Path.Combine(Work, "classpath.args"), "MutateRunner",
                    "coverage", Path.Combine(Work, "coverage.txt"), "12", "pattern", Classes,
                ]),
            () => Path.GetFileName(call.Directory).ShouldBe(Path.GetFileName(_root)));
    }

    [Theory]
    [InlineData("CartTest.kt")]
    [InlineData("CartTest.groovy")]
    public async Task Tests_can_be_in_Kotlin_and_Groovy(string name)
    {
        string source = Path.Combine(_root, "test", "shop", name);
        File.Move(Source, source);
        await using var runner = new JavaTestRunner(Options());

        (await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken)).Tests[0].SourceFile.ShouldBe(source);
    }

    [Fact]
    public async Task Tests_that_do_not_run_are_an_error()
    {
        Directory.CreateDirectory(Work);
        File.WriteAllText(Path.Combine(Work, "coverage.txt"), Lines);
        _java.Answer(new FakeAnswer { ExitCode = 3, Output = "no ", Error = "class" });
        (await Should.ThrowAsync<TreeRunFailedException>(() => CoveredAsync())).Message.ShouldBe("The JUnit Platform could not run the tests (exit code 3): no class");

        _java.Answer(new FakeAnswer { DelayMilliseconds = 60_000 });
        (await Should.ThrowAsync<TreeRunFailedException>(() => CoveredAsync(Options(startTimeout: TimeSpan.FromSeconds(0.3))))).Message.ShouldBe("The tests did not finish within 0 minutes.");

        _java.Answer(Covers(string.Join('\n', Enumerable.Range(1, 11).Select(i => $"broken\tClass{i}\tmore"))));
        (await Should.ThrowAsync<TreeRunFailedException>(() => CoveredAsync())).Message.ShouldBe("Tests fail without a mutant, outside any test method. " + string.Join(Environment.NewLine, Enumerable.Range(1, 10).Select(i => $"Class{i}")));
    }

    [Theory]
    [InlineData("Category=slow", "id-a")]
    [InlineData("Category=fast", "id-a id-c")]
    [InlineData("FullyQualifiedName=sums", "id-b")]
    [InlineData("ClassName=shop.TillTest", "id-c")]
    public async Task A_filter_selects_tests(string filter, string expected)
    {
        await using var runner = new JavaTestRunner(Options(filter));

        string.Join(' ', (await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken)).Tests.Select(t => t.TestId)).ShouldBe(expected);
        File.ReadAllLines(Path.Combine(Work, "tests.txt")).ShouldBe(expected.Split(' '));
    }

    [Fact]
    public async Task A_filter_without_a_match_is_an_error() =>
        (await Should.ThrowAsync<NoTestsSelectedException>(() => CoveredAsync(Options("Category=none")))).Discovered.ShouldBe(3);

    [Fact]
    public async Task A_warm_JVM_runs_one_mutant_after_another()
    {
        Java(Says("killed 1", "3 0 "), Says("killed -1", "4 0 "), Says("hit-limit", "5 40 "));
        await using JavaTestRunner runner = await CoveredAsync();

        MutantRunResult killed = await new CallersContext().CheckAsync(() => RunAsync(runner, tests: ["id-c", "id-b"]));
        MutantRunResult outside = await new CallersContext().CheckAsync(() => RunAsync(runner, 4));
        MutantRunResult limited = await RunAsync(runner, 5, hitLimit: 40);
        MutantRunResult survived = await RunAsync(runner, 6);

        Assert.Multiple(
            () => (killed.Status, killed.KillingTestId).ShouldBe((MutantStatus.Killed, "id-b")),
            () => killed.Duration.ShouldBeInRange(TimeSpan.FromTicks(1), s_long),
            () => (outside.Status, outside.KillingTestId).ShouldBe((MutantStatus.Killed, null)),
            () => (limited.Status, limited.Reason).ShouldBe((MutantStatus.HitLimit, MutantRunResult.HitLimitReason(40))),
            () => (survived.Status, survived.KillingTestId).ShouldBe((MutantStatus.Survived, null)),
            () => _java.Inputs.ShouldBe(["3 0 2,1", "4 0 0", "5 40 0", "6 0 0"]),
            () => Workers.ShouldHaveSingleItem().Arguments[^3..].ShouldBe(["MutateRunner", "serve", Path.Combine(Work, "tests.txt")]));
    }

    [Fact]
    public async Task The_first_test_can_be_the_one_that_fails()
    {
        Java(Says("killed 0"));
        await using JavaTestRunner runner = await CoveredAsync();

        (await runner.RunMutantAsync(3, ["id-a"], s_long, freshHost: false, TestContext.Current.CancellationToken)).KillingTestId.ShouldBe("id-a");
        _java.Inputs.ShouldBe(["3 0 0"]);
    }

    [Fact]
    public async Task A_fresh_host_is_a_new_JVM_that_is_not_used_again()
    {
        await using JavaTestRunner runner = await CoveredAsync();

        await RunAsync(runner);
        (await RunAsync(runner, freshHost: true)).Status.ShouldBe(MutantStatus.Survived);
        await RunAsync(runner);

        Workers.Length.ShouldBe(2);
        (await FakeCommand.EndsAsync(Workers[1].ProcessId)).ShouldBeTrue();
    }

    [Fact]
    public async Task A_mutant_that_ends_the_JVM_is_killed_and_the_next_one_gets_a_new_JVM()
    {
        Java(new FakeReply { WhenInput = "3 0 ", ExitCode = 1 });
        await using JavaTestRunner runner = await CoveredAsync();

        MutantRunResult killed = await RunAsync(runner);

        (killed.Status, killed.KillingTestId).ShouldBe((MutantStatus.Killed, null));
        (await RunAsync(runner, 4)).Status.ShouldBe(MutantStatus.Survived);
        Workers.Length.ShouldBe(2);
    }

    [Fact]
    public async Task A_JVM_past_the_time_limit_is_stopped()
    {
        Java(new FakeReply { DelayMilliseconds = 60_000 });
        await using JavaTestRunner runner = await CoveredAsync();

        MutantRunResult result = await RunAsync(runner, timeout: TimeSpan.FromSeconds(0.3));

        (result.Status, result.KillingTestId, result.Duration).ShouldBe((MutantStatus.Timeout, null, TimeSpan.FromSeconds(0.3)));
        (await FakeCommand.EndsAsync(Workers.ShouldHaveSingleItem().ProcessId)).ShouldBeTrue();

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(1.5));
        await Should.ThrowAsync<OperationCanceledException>(() => runner.RunMutantAsync(3, ["id-a"], s_long, freshHost: false, cancellation.Token));
    }

    [Fact]
    public async Task A_JVM_that_does_not_start_shows_what_it_wrote()
    {
        _java.Answer(Covers(), new FakeAnswer { Output = "no memory\n", ExitCode = 1 });
        await using JavaTestRunner runner = await CoveredAsync();
        (await Should.ThrowAsync<TreeRunFailedException>(() => RunAsync(runner))).Message.ShouldBe("A JVM for the tests did not start: no memory");

        _java.Answer(Covers(), new FakeAnswer { Output = "slow\n", DelayMilliseconds = 60_000 });
        await using JavaTestRunner hurried = await CoveredAsync(Options(startTimeout: TimeSpan.FromSeconds(2)));
        (await Should.ThrowAsync<TreeRunFailedException>(() => RunAsync(hurried))).Message.ShouldBe("A JVM for the tests did not start: slow");
        (await FakeCommand.EndsAsync(Workers[^1].ProcessId)).ShouldBeTrue();
    }

    [Fact]
    public async Task Disposing_stops_the_JVMs()
    {
        JavaTestRunner runner = await CoveredAsync();
        await RunAsync(runner);

        await new CallersContext().CheckAsync(async () => await runner.DisposeAsync().ConfigureAwait(false));

        (await FakeCommand.EndsAsync(Workers.ShouldHaveSingleItem().ProcessId)).ShouldBeTrue();
    }

    [Fact]
    public async Task Tests_are_needed_and_without_one_a_mutant_survives()
    {
        await using var runner = new JavaTestRunner(Options());

        (await Should.ThrowAsync<ArgumentNullException>(() => RunNullAsync(runner))).ParamName.ShouldBe("testIds");
        MutantRunResult result = await runner.RunMutantAsync(1, [], s_long, freshHost: false, TestContext.Current.CancellationToken);

        Assert.Multiple(
            () => (result.Status, result.KillingTestId, result.Duration).ShouldBe((MutantStatus.Survived, null, TimeSpan.Zero)),
            () => _java.Starts.ShouldBeEmpty());

        static Task RunNullAsync(JavaTestRunner runner) => runner.RunMutantAsync(1, null!, s_long, freshHost: false, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_Java_file_of_a_test_comes_first()
    {
        File.WriteAllText(Path.ChangeExtension(Source, ".kt"), "");
        await using var runner = new JavaTestRunner(Options());

        (await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken)).Tests[0].SourceFile.ShouldBe(Source);
    }

    [Fact]
    public async Task The_classpath_is_written_once()
    {
        await using JavaTestRunner runner = await CoveredAsync();
        string classpath = Path.Combine(Work, "classpath.args");
        File.WriteAllText(classpath, "kept");

        (await RunAsync(runner)).Status.ShouldBe(MutantStatus.Survived);

        File.ReadAllText(classpath).ShouldBe("kept");
    }
}
