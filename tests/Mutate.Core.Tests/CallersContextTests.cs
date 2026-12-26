using MutateNet.Testing;

namespace MutateNet.Core.Tests;

/// <summary>Whoever calls the library, such as a desktop app, never gets its work back on the caller's own thread.</summary>
public sealed class CallersContextTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Test projects whose answers all take a moment.</summary>
    private sealed class SlowRunner(string test, MutantStatus status) : ITestRunner
    {
        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) =>
            CallersContext.Unfinished(new CoverageResult([new TestCoverage(test, test, Passed: true, TimeSpan.FromMilliseconds(1), [1, 2]), new TestCoverage(test + "2", test, Passed: true, TimeSpan.FromMilliseconds(1), [1, 2])], []));

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
            CallersContext.Unfinished(mutantId < 1
                ? new MutantRunResult(MutantStatus.Survived, null, TimeSpan.Zero)
                : new MutantRunResult(status, status == MutantStatus.Killed ? testIds[0] : null, TimeSpan.FromMilliseconds(1)));

        public Task<IReadOnlyCollection<int>> FindDoubtfulVerdictsAsync(CancellationToken cancellationToken) => CallersContext.Unfinished<IReadOnlyCollection<int>>([1]);

        public ValueTask DisposeAsync() => new(CallersContext.Unfinished(true));
    }

    [Theory]
    [InlineData(MutantStatus.Killed)]
    [InlineData(MutantStatus.Survived)]
    public async Task Testing_mutants(MutantStatus status)
    {
        var caller = new CallersContext();
        Mutant[] mutants = [Sample.Mutant(1, MutantStatus.Pending), Sample.Mutant(2, MutantStatus.Pending)];

        SchedulerResult result = await caller.CheckAsync(() => MutantScheduler.RunAsync(mutants, new SlowRunner("t", status), new SchedulerOptions { Concurrency = 1, ConfirmKills = 1 }, null, Token));

        Assert.Multiple(
            () => result.Tested.ShouldBe(2),
            () => Assert.All(mutants, m => m.Status.ShouldBe(status)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Several_test_projects(int projects)
    {
        var caller = new CallersContext();
        ITestRunner runner = new CompositeTestRunner([.. Enumerable.Range(0, projects).Select(i => new SlowRunner("t" + i, MutantStatus.Survived))]);

        CoverageResult coverage = await caller.CheckAsync(() => runner.RunCoveragePassAsync(Token));
        MutantRunResult run = await caller.CheckAsync(() => runner.RunMutantAsync(1, [.. coverage.Tests.Select(t => t.TestId)], TimeSpan.FromSeconds(5), Token));
        StagedRunResult staged = await caller.CheckAsync(() => runner.RunMutantInStagesAsync(1, [new TestStage([.. coverage.Tests.Select(t => t.TestId)], TimeSpan.FromSeconds(5))], 0, Token));
        IReadOnlyCollection<int> doubtful = await caller.CheckAsync(() => runner.FindDoubtfulVerdictsAsync(Token));
        await caller.CheckAsync(() => runner.DisposeAsync().AsTask());

        Assert.Multiple(
            () => (coverage.Tests.Count, run.Status).ShouldBe((2 * projects, MutantStatus.Survived)),
            () => (staged.StagesRun, staged.Result.Status).ShouldBe((1, MutantStatus.Survived)),
            () => doubtful.ShouldContain(1));
    }

    [Fact]
    public async Task Starting_a_program()
    {
        using var program = new FakeCommand(new FakeAnswer { Output = "done", DelayMilliseconds = 50 });
        var caller = new CallersContext();

        ProcessResult result = await caller.CheckAsync(() => ProcessRunner.RunAsync(program.FilePath, [], Path.GetTempPath(), null, null, Token));

        result.Output.Trim().ShouldBe("done");
    }

    [Fact]
    public async Task Asking_dotnet_for_its_runtimes_and_a_projects_frameworks()
    {
        using var dotnet = new FakeCommand(new FakeAnswer { Output = "Microsoft.NETCore.App 11.0.1 [x]", DelayMilliseconds = 50 });
        var caller = new CallersContext();

        (await caller.CheckAsync(() => TargetFrameworks.RuntimesAsync(dotnet.FilePath, Token))).ShouldHaveSingleItem();
        (await caller.CheckAsync(() => TargetFrameworks.ReadAsync(dotnet.FilePath, Path.Combine(Path.GetTempPath(), "Shop.csproj"), new Dictionary<string, string>(), Token))).Frameworks.ShouldBeEmpty();
    }

    /// <summary>A report that comes in slowly, as over a network.</summary>
    private sealed class SlowStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => new(CallersContext.Unfinished(Read(buffer.Span)));
    }

    [Fact]
    public async Task Reading_a_report()
    {
        using var written = new MemoryStream();
        await Sample.Full().WriteAsync(written, Token);
        var caller = new CallersContext();
        await using var stream = new SlowStream(written.ToArray());

        MutationReport? report = await caller.CheckAsync(() => MutationReport.ReadAsync(stream, Token));

        report!.Score.ShouldBe(Sample.Full().Score);
    }

    [Fact]
    public async Task Confirming_kills_and_running_a_mutant_in_stages()
    {
        var caller = new CallersContext();
        var runner = new SlowRunner("t", MutantStatus.Survived);
        var test = new TestCoverage("t", "t", Passed: true, TimeSpan.FromMilliseconds(1), [1]);
        var job = new MutantScheduler.Job(Sample.Mutant(1, MutantStatus.Pending), ["t"], test.Duration, [test], [1], HitLimit: 0, FreshHost: false);

        await Should.NotThrowAsync(() => caller.CheckAsync(() => KillConfirmation.CheckAsync(runner, ["t"], _ => TimeSpan.FromSeconds(5), 1, Token)));
        (MutantRunResult result, _) = await caller.CheckAsync(() => MutantScheduler.RunJobAsync(job, runner, TimeSpan.Zero, new SchedulerOptions(), Token));

        result.Status.ShouldBe(MutantStatus.Survived);
    }

    [Fact]
    public async Task Keeping_verdicts()
    {
        var caller = new CallersContext();
        string file = Path.Combine(Directory.CreateTempSubdirectory("mutate-cache-").FullName, "cache.json");
        try
        {
            await caller.CheckAsync(() => ResultCache.Empty().SaveAsync(file, [], Token));
            (await caller.CheckAsync(() => ResultCache.LoadAsync(file, Token))).FileHashes.ShouldBeEmpty();
            // Long enough that reading it is not over at once.
            await File.WriteAllTextAsync(file, new string(' ', 50_000_000), Token);
            (await caller.CheckAsync(() => ResultCache.LoadAsync(file, Token))).FileHashes.ShouldBeEmpty();
            (await caller.CheckAsync(() => ResultCache.LoadAsync(file + ".gone", Token))).FileHashes.ShouldBeEmpty();
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        }
    }
}
