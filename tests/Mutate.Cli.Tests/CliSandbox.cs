using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using MutateNet.Core;
using MutateNet.CSharp.Il;
using MutateNet.Mtp;
using MutateNet.Testing;

namespace MutateNet.Cli.Tests;

/// <summary>
/// A folder to run commands in, with a host whose builds, engines, test processes, clock and environment are fakes. The
/// command's own code is the real one.
/// </summary>
internal sealed partial class CliSandbox : IDisposable
{
    public CliSandbox()
    {
        Host = new CliHost
        {
            CurrentDirectory = Root,
            Variable = name => Variables.GetValueOrDefault(name),
            Processors = 8,
            Time = Time,
            Components = new InstalledComponents(Root),
            BuildTests = (project, properties, _, log) =>
            {
                log?.Invoke($"dotnet build {Path.GetFileName(project)}");
                BuiltTests.Add((project, properties));
                return TestBuildFailures.TryGetValue(Path.GetFileNameWithoutExtension(project), out string? failure)
                    ? throw new InvalidOperationException(failure)
                    : Task.FromResult(ApplicationOf(project));
            },
            BuildSolution = (_, _, _, _) => throw new InvalidOperationException("No solution build was expected."),
            BuiltTargetPath = (_, _, _) => throw new InvalidOperationException("No target path was expected."),
            ProjectRunSettings = (project, _, _) => Task.FromResult(NamedRunSettings.GetValueOrDefault(Path.GetFileNameWithoutExtension(project), ProjectRunSettings.None)),
            CSharp = options =>
            {
                ModuleOptions.Add(options);
                return Module;
            },
            FSharp = options =>
            {
                ModuleOptions.Add(options);
                return new FakeModule("fsharp") { Build = Module.Build };
            },
            Node = _ => throw new InvalidOperationException("No Node.js here."),
            Rust = () => throw new InvalidOperationException("No cargo here."),
            Go = () => throw new InvalidOperationException("No go here."),
            Python = _ => throw new InvalidOperationException("No python here."),
            Java = () => throw new InvalidOperationException("No Java here."),
            Cpp = () => throw new InvalidOperationException("No CMake here."),
            Php = () => throw new InvalidOperationException("No PHP here."),
            Compiled = kind => throw new InvalidOperationException($"No {kind.Title} engine here."),
            DotnetRunner = options =>
            {
                RunnerOptions.Enqueue(options);
                return Runners.TryGetValue(Path.GetFileNameWithoutExtension(options.TestApplicationPath), out ITestRunner? runner) ? runner : Runner;
            },
            CodeCoverage = (request, token) =>
            {
                CoverageRequests.Enqueue(request);
                return Coverage(request, token);
            },
            LanguageCoverage = (request, token) =>
            {
                LanguageCoverageRequests.Enqueue(request);
                return LanguageCoverage(request, token);
            },
            ArchitectureRunner = _ => throw new InvalidOperationException("No architecture tests were expected."),
            JavaScriptRunner = _ => Runner,
            RustRunner = _ => Runner,
            GoRunner = _ => Runner,
            PythonRunner = _ => Runner,
            CompiledRunner = _ => Runner,
            Http = () => throw new InvalidOperationException("No upload was expected."),
            Suggester = _ => throw new InvalidOperationException("No model was expected."),
        };
    }

    public string Root { get; } = Directory.CreateTempSubdirectory("mutate-cli-").FullName;

    public CliHost Host { get; set; }

    public Dictionary<string, string> Variables { get; } = [];

    public FakeTime Time { get; } = new();

    public FakeModule Module { get; } = new("csharp");

    public FakeRunner Runner { get; } = new();

    /// <summary>Runners of their own for some test applications, by name.</summary>
    public Dictionary<string, ITestRunner> Runners { get; } = [];

    public List<(string Project, IReadOnlyDictionary<string, string> Properties)> BuiltTests { get; } = [];

    /// <summary>What building a test project fails with, by its name.</summary>
    public Dictionary<string, string> TestBuildFailures { get; } = [];

    /// <summary>The .runsettings files that test projects name, by the project's name.</summary>
    public Dictionary<string, ProjectRunSettings> NamedRunSettings { get; } = [];

    public List<DotnetModuleOptions> ModuleOptions { get; } = [];

    public ConcurrentQueue<MtpTestRunnerOptions> RunnerOptions { get; } = [];

    public ConcurrentQueue<DotnetCoverageRequest> CoverageRequests { get; } = [];

    /// <summary>What a run of the tests over the original code covers: nothing is known, unless a test says so.</summary>
    public Func<DotnetCoverageRequest, CancellationToken, Task<IReadOnlyDictionary<string, CodeCoverage>>> Coverage { get; set; } =
        (_, _) => Task.FromResult<IReadOnlyDictionary<string, CodeCoverage>>(new Dictionary<string, CodeCoverage>());

    public ConcurrentQueue<LanguageCoverageRequest> LanguageCoverageRequests { get; } = [];

    /// <summary>The same for the other languages.</summary>
    public Func<LanguageCoverageRequest, CancellationToken, Task<CodeCoverage>> LanguageCoverage { get; set; } = (_, _) => Task.FromResult(new CodeCoverage());

    public string PathOf(params string[] parts) => Path.Combine([Root, .. parts]);

    /// <summary>Writes a file under the folder and returns its path.</summary>
    public string Write(string path, string text = "")
    {
        string full = PathOf(path.Split('/'));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return full;
    }

    public string Read(string path) => File.ReadAllText(PathOf(path.Split('/')));

    /// <summary>src/Shop/Shop.csproj with Shop.cs, and tests/Shop.Tests/Shop.Tests.csproj, which references it.</summary>
    public string WriteShop()
    {
        Write("src/Shop/Shop.cs", "class Shop\n{\n    bool Less(int a, int b) => a < b;\n}\n");
        WriteTestProject("Shop.Tests", "Shop");
        return Write("src/Shop/Shop.csproj", "<Project />");
    }

    /// <summary>tests/{name}/{name}.csproj with references to projects in src, and its built assembly.</summary>
    public string WriteTestProject(string name, params string[] references)
    {
        string project = Write($"tests/{name}/{name}.csproj", $"<Project><ItemGroup>{string.Concat(references.Select(r => $"<ProjectReference Include=\"../../src/{r}/{r}.csproj\" />"))}</ItemGroup></Project>");
        Write($"tests/{name}/bin/{name}.dll");
        return project;
    }

    public static string ApplicationOf(string testProject) =>
        Path.Combine(Path.GetDirectoryName(testProject)!, "bin", Path.GetFileNameWithoutExtension(testProject) + ".dll");

    /// <summary>
    /// Runs a command line; the output comes back with everything that differs between machines replaced. The command runs
    /// on a caller's context, which each call to the host and each line of output puts back in place, and nothing may come back to it.
    /// </summary>
    public async Task<(int Exit, string Output, string Error)> RunAsync(params string[] args)
    {
        var context = new CallersContext();
        var output = new ContextWriter(context);
        var error = new ContextWriter(context);
        Module.Context = context;
        Runner.Context = context;
        int exit = await context.CheckAsync(() => CliApp.RunAsync(args, "mutate", output, error, On(context), TestContext.Current.CancellationToken));
        Module.Context = null;
        Runner.Context = null;
        return (exit, Plain(output.ToString()), Plain(error.ToString()));
    }

    /// <summary>The host with everything that takes time ending a moment later, seen on <paramref name="context"/>.</summary>
    private CliHost On(CallersContext context)
    {
        CliHost host = Host;
        return host with
        {
            Variable = name =>
            {
                context.Enter();
                return host.Variable(name);
            },
            BuildTests = (project, properties, token, log) => context.Later(host.BuildTests(project, properties, token, log)).Unwrap(),
            TestFrameworks = (project, properties, token) => context.Later(host.TestFrameworks(project, properties, token)).Unwrap(),
            BuildSolution = (solution, properties, token, log) => context.Later(host.BuildSolution(solution, properties, token, log)).Unwrap(),
            BuiltTargetPath = (project, properties, token) => context.Later(host.BuiltTargetPath(project, properties, token)).Unwrap(),
            ProjectRunSettings = (project, properties, token) => context.Later(host.ProjectRunSettings(project, properties, token)).Unwrap(),
        };
    }

    /// <summary>
    /// The text with the folder as ~, the version as V, forward slashes, and # for the time since the tool started and
    /// for what the process and the scheduler measured.
    /// </summary>
    public string Plain(string text)
    {
        if (OperatingSystem.IsWindows())
        {
            // The separators of a path in JSON.
            text = text.Replace(@"\\", @"\", StringComparison.Ordinal);
        }

        text = text.Replace(Root, "~", StringComparison.Ordinal).Replace(CliApp.Version, "V", StringComparison.Ordinal).Replace('\\', '/').ReplaceLineEndings("\n");
        text = Stamp().Replace(text, "[#] ");
        text = Used().Replace(text, "cpu # alloc #");
        text = Measured().Replace(text, "  $1 #");
        return Process().Replace(text, "  Tool process: #");
    }

    [GeneratedRegex(@"^\[ *\d+\.\d+s\] ", RegexOptions.Multiline)]
    private static partial Regex Stamp();

    [GeneratedRegex(@"cpu +\d+ ms +alloc +-?\d+\.\d MB")]
    private static partial Regex Used();

    [GeneratedRegex(@"^  (coverage|mutants) +\d+ ms +cpu # alloc #", RegexOptions.Multiline)]
    private static partial Regex Measured();

    [GeneratedRegex(@"^  Tool process: .*$", RegexOptions.Multiline)]
    private static partial Regex Process();

    public void Dispose() => TestSandbox.TryDeleteDirectory(Root);
}

/// <summary>Output that puts a caller's context back in place each time something is written.</summary>
internal sealed class ContextWriter(CallersContext context) : StringWriter(CultureInfo.InvariantCulture)
{
    public override void Write(char value)
    {
        context.Enter();
        base.Write(value);
    }

    public override void Write(string? value)
    {
        context.Enter();
        base.Write(value);
    }

    public override void WriteLine(string? value)
    {
        context.Enter();
        base.WriteLine(value);
    }
}

/// <summary>Mutants, build results and coverage for the fakes.</summary>
internal static class Fakes
{
    public static Mutant Mutant(int id, MutantStatus status = MutantStatus.Pending, string mutator = "rel.lt-to-le", string file = "Shop.cs", int line = 3, string original = "a < b", string replacement = "a <= b", string? origin = null) => new()
    {
        Id = id,
        Key = new MutantKey((ulong)id),
        MutatorId = mutator,
        Description = "< to <=",
        FilePath = file,
        Location = new SourceLocation(line, 5, line, 10, 0, 5),
        OriginalText = original,
        ReplacementText = replacement,
        Status = status,
        Origin = origin,
    };

    public static PhaseTimings Timings(params (string Phase, int Milliseconds)[] phases)
    {
        var timings = new PhaseTimings();
        foreach ((string phase, int milliseconds) in phases)
        {
            timings.Add(phase, TimeSpan.FromMilliseconds(milliseconds));
        }

        return timings;
    }

    public static MutationBuildResult Result(MutationBuildRequest request, string language, params Mutant[] mutants) => new()
    {
        ProjectName = Path.GetFileNameWithoutExtension(request.ProjectPath),
        ProjectPath = request.ProjectPath,
        Language = language,
        Mutants = mutants,
        ArtifactPath = Path.Combine(request.OutputDirectory, Path.GetFileNameWithoutExtension(request.ProjectPath) + ".dll"),
        Timings = Timings(("load", 120), ("emit", 30)),
    };

    /// <summary>A report of some projects, whose files are in /repo/{name}.</summary>
    public static MutationReport Report(params (string Project, Mutant[] Mutants)[] projects) => Report([], projects);

    /// <summary>The same, with the errors of the last project.</summary>
    public static MutationReport Report(string[] errors, params (string Project, Mutant[] Mutants)[] projects) =>
        MutationReport.Create("1.0.0", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, [.. projects.Select((p, i) => new MutationBuildResult
        {
            ProjectName = p.Project,
            ProjectPath = Path.GetFullPath($"/repo/{p.Project}/{p.Project}.csproj"),
            Language = "csharp",
            Mutants = p.Mutants,
            Errors = i == projects.Length - 1 ? errors : [],
            Timings = Timings(),
        })]);

    public static TestCoverage Test(string id, params int[] mutants) => new(id, id, Passed: true, TimeSpan.FromMilliseconds(10), mutants);
}

/// <summary>A language module that returns what a test tells it to.</summary>
internal sealed class FakeModule(string language) : ILanguageModule
{
    public string Language => language;

    public IReadOnlyList<MutatorDescriptor> Mutators { get; set; } = [];

    /// <summary>By default: one mutant, 1.</summary>
    public Func<MutationBuildRequest, MutationBuildResult> Build { get; set; } = request => Fakes.Result(request, "csharp", Fakes.Mutant(1));

    public List<MutationBuildRequest> Requests { get; } = [];

    /// <summary>When set, a build ends a moment later, seen on this context.</summary>
    public CallersContext? Context { get; set; }

    public Task<MutationBuildResult> BuildAsync(MutationBuildRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        cancellationToken.ThrowIfCancellationRequested();
        MutationBuildResult result = Build(request);
        return Context?.Later(result) ?? Task.FromResult(result);
    }
}

/// <summary>A test runner with a fixed coverage pass and verdicts.</summary>
internal sealed class FakeRunner : ITestRunner
{
    /// <summary>By default: ShopTests.Compares, which reaches mutant 1.</summary>
    public Func<CoverageResult> Coverage { get; set; } = () => new CoverageResult([Fakes.Test("ShopTests.Compares", 1)], []);

    /// <summary>By default every mutant is killed by the first test asked for.</summary>
    public Func<int, IReadOnlyList<string>, MutantRunResult> Verdict { get; set; } = (_, tests) => new MutantRunResult(MutantStatus.Killed, tests[0], TimeSpan.FromMilliseconds(3));

    public ConcurrentQueue<(int Mutant, TimeSpan Timeout)> Runs { get; } = [];

    /// <summary>When set, the runs end a moment later, seen on this context.</summary>
    public CallersContext? Context { get; set; }

    public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) => End(Coverage());

    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken)
    {
        Runs.Enqueue((mutantId, timeout));
        return End(Verdict(mutantId, testIds));
    }

    public ValueTask DisposeAsync() => new(End(true));

    private Task<T> End<T>(T result) => Context?.Later(result) ?? Task.FromResult(result);
}

/// <summary>The assembly with the architecture mutant 2, which no fake runner asks for.</summary>
internal sealed class FakeVariants : IAssemblyVariants
{
    public string AssemblyFileName => "Shop.dll";

    public IReadOnlyCollection<int> MutantIds => [2];

    public (byte[] Assembly, byte[]? Symbols) Create(int mutantId, string assemblyPath) => throw new NotSupportedException();
}

/// <summary>A clock that stands still until a test moves it, with timers that go off when it does.</summary>
internal sealed class FakeTime : TimeProvider
{
    private readonly Lock _lock = new();
    private readonly List<FakeTimer> _timers = [];
    private TimeSpan _now;

    /// <summary>How far the clock moves each time it is read.</summary>
    public TimeSpan Step { get; set; }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp()
    {
        lock (_lock)
        {
            long now = _now.Ticks;
            _now += Step;
            return now;
        }
    }

    public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero) + TimeSpan.FromTicks(GetTimestamp());

    public void Advance(TimeSpan by)
    {
        FakeTimer[] due;
        lock (_lock)
        {
            _now += by;
            due = [.. _timers.Where(t => t.Due <= _now)];
        }

        foreach (FakeTimer timer in due)
        {
            timer.Fire(_now);
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        lock (_lock)
        {
            var timer = new FakeTimer(this, callback, state, period) { Due = _now + dueTime };
            _timers.Add(timer);
            return timer;
        }
    }

    private sealed class FakeTimer(FakeTime owner, TimerCallback callback, object? state, TimeSpan period) : ITimer
    {
        public TimeSpan Due { get; set; }

        public void Fire(TimeSpan now)
        {
            Due = now + period;
            callback(state);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException(dueTime.ToString(null, CultureInfo.InvariantCulture));

        public void Dispose()
        {
            lock (owner._lock)
            {
                owner._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
