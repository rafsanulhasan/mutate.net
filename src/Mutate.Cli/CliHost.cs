using MutateNet.Core;
using MutateNet.Cpp;
using MutateNet.CSharp;
using MutateNet.CSharp.Il;
using MutateNet.CSharp.Loading;
using MutateNet.FSharp;
using MutateNet.Go;
using MutateNet.Java;
using MutateNet.JavaScript;
using MutateNet.Php;
using MutateNet.Mtp;
using MutateNet.Python;
using MutateNet.Rust;
using MutateNet.Compiled;

namespace MutateNet.Cli;

/// <summary>What the C# and F# modules take from a run's options.</summary>
/// <param name="Properties">MSBuild properties used to load the project.</param>
/// <param name="UseInputsCache">Reuse cached compiler inputs while they are valid.</param>
/// <param name="IlMutation">What is mutated in IL.</param>
/// <param name="Session">The workspace that the projects of a solution share.</param>
internal sealed record DotnetModuleOptions(
    IReadOnlyDictionary<string, string> Properties,
    bool UseInputsCache = true,
    IlMutationMode IlMutation = IlMutationMode.Off,
    ProjectLoadSession? Session = null);

/// <summary>
/// Everything the commands reach outside their own code: the current folder and environment variables, the clock, builds,
/// language engines, test processes, the network and the model. By default it is the real thing; the tests put their own
/// in its place.
/// </summary>
internal sealed record CliHost
{
    /// <summary>The folder that relative paths on the command line start from.</summary>
    public string CurrentDirectory { get; init; } = Directory.GetCurrentDirectory();

    /// <summary>Reads an environment variable.</summary>
    public Func<string, string?> Variable { get; init; } = Environment.GetEnvironmentVariable;

    /// <summary>The logical processors of the machine.</summary>
    public int Processors { get; init; } = Environment.ProcessorCount;

    /// <summary>The clock.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>What this install has.</summary>
    public InstalledComponents Components { get; init; } = InstalledComponents.Current;

    /// <summary>Builds a test project and returns its assembly.</summary>
    public Func<string, IReadOnlyDictionary<string, string>, CancellationToken, Action<string>?, Task<string>> BuildTests { get; init; } = TestProjects.BuildAsync;

    /// <summary>Reads the target frameworks of a test project.</summary>
    public Func<string, IReadOnlyDictionary<string, string>, CancellationToken, Task<TestProjectFrameworks>> TestFrameworks { get; init; } = TestProjects.FrameworksAsync;

    /// <summary>Builds a solution.</summary>
    public Func<string, IReadOnlyDictionary<string, string>, CancellationToken, Action<string>?, Task<(int ExitCode, string Output)>> BuildSolution { get; init; } = TestProjects.BuildSolutionAsync;

    /// <summary>The assembly of a project that is built, or null.</summary>
    public Func<string, IReadOnlyDictionary<string, string>, CancellationToken, Task<string?>> BuiltTargetPath { get; init; } = TestProjects.BuiltTargetPathAsync;

    /// <summary>Reads which .runsettings files a test project names.</summary>
    public Func<string, IReadOnlyDictionary<string, string>, CancellationToken, Task<ProjectRunSettings>> ProjectRunSettings { get; init; } = TestProjects.RunSettingsAsync;

    /// <summary>Makes the C# module.</summary>
    public Func<DotnetModuleOptions, ILanguageModule> CSharp { get; init; } = o =>
        new CSharpLanguageModule { MSBuildProperties = o.Properties, UseInputsCache = o.UseInputsCache, IlMutation = o.IlMutation, Session = o.Session };

    /// <summary>Makes the F# module.</summary>
    public Func<DotnetModuleOptions, ILanguageModule> FSharp { get; init; } = o => new FSharpLanguageModule { MSBuildProperties = o.Properties };

    /// <summary>Finds Node.js and the JavaScript engine of the given name (null: the best there is).</summary>
    public Func<string?, NodeEngine> Node { get; init; } = NodeEngine.Locate;

    /// <summary>Finds cargo and the Rust engine.</summary>
    public Func<RustEngine> Rust { get; init; } = RustEngine.Locate;

    /// <summary>Finds go and the Go engine.</summary>
    public Func<GoEngine> Go { get; init; } = GoEngine.Locate;

    /// <summary>Finds a JDK and the engine for Java.</summary>
    public Func<JavaEngine> Java { get; init; } = JavaEngine.Locate;

    /// <summary>Finds CMake and the engine for C and C++.</summary>
    public Func<CppEngine> Cpp { get; init; } = CppEngine.Locate;

    /// <summary>Finds PHP and its engine.</summary>
    public Func<PhpEngine> Php { get; init; } = PhpEngine.Locate;

    /// <summary>Finds the Python engine and the interpreter for a project's folder.</summary>
    public Func<string, PythonEngine> Python { get; init; } = PythonEngine.Locate;

    /// <summary>Finds the engine for a kind of compiled code.</summary>
    public Func<CompiledKind, CompiledEngine> Compiled { get; init; } = CompiledEngine.Locate;

    /// <summary>Makes the runner of a C# or F# test project.</summary>
    public Func<MtpTestRunnerOptions, ITestRunner> DotnetRunner { get; init; } = o =>
        WasmTestApplication.Is(o.TestApplicationPath) ? new WasmTestRunner(o, WasmTestApplication.Node(Environment.GetEnvironmentVariable)) : new MtpTestRunner(o);

    /// <summary>Starts to compile built test applications ahead of time; the names are those of the mutated assemblies. Never fails.</summary>
    public Func<Precompiler, IReadOnlyList<string>, IReadOnlyCollection<string>, Task> Precompile { get; init; } = (precompiler, applications, mutated) => precompiler.PrepareAsync(applications, mutated);

    /// <summary>Measures the code coverage of C# and F# projects.</summary>
    public Func<DotnetCoverageRequest, CancellationToken, Task<IReadOnlyDictionary<string, CodeCoverage>>> CodeCoverage { get; init; } = DotnetCodeCoverage.MeasureAsync;

    /// <summary>Measures the code coverage of a project in another language.</summary>
    public Func<LanguageCoverageRequest, CancellationToken, Task<CodeCoverage>> LanguageCoverage { get; init; } = LanguageCodeCoverage.MeasureAsync;

    /// <summary>Makes the runner of a test project's architecture tests.</summary>
    public Func<ArchitectureTestRunnerOptions, ITestRunner> ArchitectureRunner { get; init; } = o => new ArchitectureTestRunner(o);

    /// <summary>Makes the runner of a JavaScript or TypeScript project's tests.</summary>
    public Func<JavaScriptTestRunnerOptions, ITestRunner> JavaScriptRunner { get; init; } = o => new JavaScriptTestRunner(o);

    /// <summary>Makes the runner of a Rust package's tests.</summary>
    public Func<RustTestRunnerOptions, ITestRunner> RustRunner { get; init; } = o => new RustTestRunner(o);

    /// <summary>Makes the runner of a Go module's tests.</summary>
    public Func<GoTestRunnerOptions, ITestRunner> GoRunner { get; init; } = o => new GoTestRunner(o);

    /// <summary>Makes the runner of a Java project's tests.</summary>
    public Func<JavaTestRunnerOptions, ITestRunner> JavaRunner { get; init; } = o => new JavaTestRunner(o);

    /// <summary>Makes the runner of a C or C++ project's tests.</summary>
    public Func<CppTestRunnerOptions, ITestRunner> CppRunner { get; init; } = o => new CppTestRunner(o);

    /// <summary>Makes the runner of a PHP project's tests.</summary>
    public Func<PhpTestRunnerOptions, ITestRunner> PhpRunner { get; init; } = o => new PhpTestRunner(o);

    /// <summary>Makes the runner of a Python project's tests.</summary>
    public Func<PythonTestRunnerOptions, ITestRunner> PythonRunner { get; init; } = o => new PythonTestRunner(o);

    /// <summary>Makes the runner of WebAssembly modules.</summary>
    public Func<CompiledTestRunnerOptions, ITestRunner> CompiledRunner { get; init; } = o => new CompiledTestRunner(o);

    /// <summary>Makes the client that uploads reports.</summary>
    public Func<HttpClient> Http { get; init; } = () => new HttpClient { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>Makes the connection that shows a run live on a dashboard.</summary>
    public Func<string, string, LiveTransport, ILiveConnection> LiveConnection { get; init; } = (dashboard, apiKey, transport) => new SignalRLiveConnection(dashboard, apiKey, transport);

    /// <summary>Makes the client that asks the given model for tests.</summary>
    public Func<string, ITestSuggester> Suggester { get; init; } = model => new ClaudeTestSuggester(model);

    /// <summary>A path from the command line as a full path.</summary>
    public string FullPath(string path) => Path.GetFullPath(path, CurrentDirectory);

    /// <summary>A path the way people read it: relative when it is under the current folder.</summary>
    public string RelativeToCurrent(string path)
    {
        string relative = Path.GetRelativePath(CurrentDirectory, path);
        return relative.StartsWith("..", StringComparison.Ordinal) ? path : relative;
    }
}
