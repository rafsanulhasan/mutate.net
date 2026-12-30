using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MutateNet.Core;

namespace MutateNet.Cli;

/// <summary>
/// The settings of a run: those of mutate.json, or of the part or file of one language. Command-line options override
/// them. <see cref="ConfigFiles"/> puts them together from the files.
/// </summary>
public sealed class MutateConfig
{
    /// <summary>The default file name, looked up in the working directory.</summary>
    public const string FileName = "mutate.json";

    /// <summary>Where the JSON schema of the file is: schema/mutate.schema.json on the main branch.</summary>
    internal const string SchemaAddress = "https://raw.githubusercontent.com/rafsanulhasan/mutate.net/main/schema/mutate.schema.json";

    /// <summary>Where the JSON schema of a language's file, <c>mutate.&lt;language&gt;.json</c>, is.</summary>
    internal static string SchemaAddressOf(string language) =>
        SchemaAddress.Replace("/mutate.schema.json", $"/mutate.{language}.schema.json", StringComparison.Ordinal);

    /// <summary>The JSON schema (schema/mutate.schema.json in the repository) that editors complete and check this file with.</summary>
    [JsonPropertyName("$schema")]
    public string? Schema { get; set; }

    /// <summary>The project to mutate, relative to the config file.</summary>
    public string? Project { get; set; }

    /// <summary>
    /// Several projects to mutate in one run with one report, relative to the config file: project files of any language,
    /// folders with one, or globs (<c>src/**/*.csproj</c>); a leading <c>!</c> excludes. A test project stands for the
    /// projects it references. With <see cref="Solution"/>, the C# and F# projects of it to mutate.
    /// </summary>
    public List<string> Projects { get; set; } = [];

    /// <summary>
    /// Compiled WebAssembly modules to mutate instead of the project's sources, relative to the config file. A glob
    /// (<c>target/wasm32-wasip1/**/*.wasm</c>) takes the newest build of each module.
    /// </summary>
    public List<string> Wasm { get; set; } = [];

    /// <summary>Programs in machine code to mutate instead of the project's sources; globs as in <see cref="Wasm"/>.</summary>
    public List<string> Native { get; set; } = [];

    /// <summary>
    /// The command that builds the project's tests with clang or cargo, to mutate the LLVM IR they make instead of the
    /// sources. It runs in the project's folder.
    /// </summary>
    public string? Llvm { get; set; }

    /// <summary>With <see cref="Llvm"/>: globs of the built programs with the tests, relative to the project's folder.</summary>
    public List<string> LlvmProgram { get; set; } = [];

    /// <summary>
    /// A .sln or .slnx, relative to the config file: mutate every C# and F# project in it that is not a test
    /// project, and write one report. Takes the place of <see cref="Project"/>.
    /// </summary>
    public string? Solution { get; set; }

    /// <summary>
    /// For a run over a solution or several projects: globs of the projects to mutate, matched against the project's path relative to the
    /// solution's folder (without one, the config's) or its name; a leading <c>!</c> excludes. Empty: every one that is not a test project.
    /// </summary>
    public List<string> ProjectFilter { get; set; } = [];

    /// <summary>Where the mutated assembly and the report go, relative to the config file.</summary>
    public string? Output { get; set; }

    /// <summary>File globs to mutate; a leading <c>!</c> excludes, and lines at the end (<c>Domain/Money.cs:10-40</c>) limit it to those.</summary>
    public List<string> Mutate { get; set; } = [];

    /// <summary>Mutator ids or <c>group.*</c> patterns to skip.</summary>
    public List<string> ExcludeMutators { get; set; } = [];

    /// <summary>
    /// For C# and F#: methods whose calls get no mutants, nor their arguments: <c>*Log*</c>, <c>Console.Write*</c>,
    /// <c>ArgumentException.ctor</c>. The same patterns as Stryker.NET's ignore-methods.
    /// </summary>
    public List<string> IgnoreMethods { get; set; } = [];

    /// <summary>Opt-in mutator ids or <c>group.*</c> patterns to run on top of <see cref="MutatorProfile"/>.</summary>
    public List<string> IncludeMutators { get; set; } = [];

    /// <summary>
    /// For C# and F#: <c>default</c>, <c>strong</c> (adds the opt-in mutators) or <c>all</c> (adds the noisiest constant
    /// mutators too). Null: default.
    /// </summary>
    public string? MutatorProfile { get; set; }

    /// <summary>
    /// For C# and F#: Stryker.NET's mutation level, <c>Basic</c>, <c>Standard</c>, <c>Advanced</c> or <c>Complete</c>, used
    /// instead of <see cref="MutatorProfile"/>. Null: the profile decides.
    /// </summary>
    public string? MutationLevel { get; set; }

    /// <summary>C#: keep mutants the equivalent-mutant filters prove cannot change behaviour (default false: they are dropped and counted).</summary>
    public bool? KeepEquivalent { get; set; }

    /// <summary>C#: equivalent-mutant filter ids (or <c>equivalent.*</c>) to turn off.</summary>
    public List<string> DisableEquivalentFilters { get; set; } = [];

    /// <summary>
    /// For C# and F#: test projects to run, relative to the config file: project files, folders with one, or globs; a leading
    /// <c>!</c> excludes. Each runs for the projects it references. Empty: the test projects that reference the project.
    /// </summary>
    public List<string> TestProjects { get; set; } = [];

    /// <summary>
    /// For JavaScript projects: <c>vitest</c>, <c>jest</c>, <c>mocha</c>, <c>jasmine</c>, <c>karma</c>, <c>cucumber</c>,
    /// <c>tap</c> or <c>command</c>. Null picks it from package.json.
    /// </summary>
    public string? TestRunner { get; set; }

    /// <summary>For Mocha, Jasmine, Karma and Cucumber: the test runner's config file, relative to the project. Null: the one the runner finds itself.</summary>
    public string? TestRunnerConfig { get; set; }

    /// <summary>For the <c>command</c> test runner: the shell command that runs the tests (null: <c>npm test</c>). Setting it selects that runner.</summary>
    public string? TestCommand { get; set; }

    /// <summary>For the <c>tap</c> test runner: globs of the test files. Empty: files in test folders and <c>*.test.*</c> or <c>*.spec.*</c> files.</summary>
    public List<string> TestFiles { get; set; } = [];

    /// <summary>For Mocha, Jasmine, Karma, Cucumber and Tap: Node.js options for the test processes, such as <c>--import tsx</c>.</summary>
    public List<string> TestNodeArgs { get; set; } = [];

    /// <summary>For JavaScript projects: <c>rust</c> or <c>babel</c>, the engine that finds and places mutants. Null takes Rust when it is built for this platform.</summary>
    public string? JsEngine { get; set; }

    /// <summary>
    /// For JavaScript/TypeScript projects: <c>typescript</c> type-checks every mutant with the project's own
    /// TypeScript and its tsconfig.json, and reports those that do not compile as compile errors without testing them.
    /// Null or <c>none</c>: no checker.
    /// </summary>
    public string? Checker { get; set; }

    /// <summary>For Python projects: <c>monitoring</c> or <c>switch</c>, how the coverage pass finds the mutants each test reaches. Null: monitoring (switch before Python 3.12).</summary>
    public string? PythonCoverage { get; set; }

    /// <summary>
    /// For C#: <c>off</c> (default), <c>generated</c> (also mutate generated code in IL) or <c>all</c> (mutate every
    /// method in IL instead of in source).
    /// </summary>
    public string? IlMutation { get; set; }

    /// <summary>
    /// For Java: <c>off</c> (default), <c>generated</c> (also mutate generated code, and Kotlin, Scala and Groovy, in the
    /// compiled classes) or <c>all</c> (mutate everything in the compiled classes instead of in source).
    /// </summary>
    public string? BytecodeMutation { get; set; }

    /// <summary>How many test hosts run mutants at once.</summary>
    public int? Concurrency { get; set; }

    /// <summary>A mutant's time limit is its covering tests' baseline time times this, plus <see cref="TimeoutMs"/>.</summary>
    public double? TimeoutFactor { get; set; }

    /// <summary>Milliseconds added to every mutant's time limit.</summary>
    public int? TimeoutMs { get; set; }

    /// <summary>Score thresholds: high and low colour the score, and a score below break fails the run.</summary>
    public ThresholdsConfig? Thresholds { get; set; }

    /// <summary>
    /// A mutant's hit limit is how often the coverage pass reached its code times this (at least 1000); past it the
    /// mutant is stopped at once as a hit limit, not as a timeout. 0 turns it off.
    /// </summary>
    public double? HitLimitFactor { get; set; }

    /// <summary>
    /// What stops a mutant that does not end: <c>both</c> (the default), <c>hit-limit</c> (with a time limit of 2 minutes,
    /// so a deadlock cannot hang the run) or <c>timeout</c>.
    /// </summary>
    public string? LoopDetection { get; set; }

    /// <summary>Test at most this many mutants, spread over files and mutator groups; the rest are left untested and the run is incomplete.</summary>
    public int? MaxMutants { get; set; }

    /// <summary>
    /// How long the mutant phase may run, such as <c>90s</c>, <c>5m</c>, <c>1h30m</c> or a number of seconds; no new
    /// mutant starts after it, and the run is incomplete.
    /// </summary>
    public string? TimeBudget { get; set; }

    /// <summary>
    /// Don't test static mutants (code that runs once per process: static initializers, module top-level code,
    /// import-time code, Go init); they are Ignored and leave the score. <c>--ignore-static</c>.
    /// </summary>
    public bool? IgnoreStatic { get; set; }

    /// <summary>
    /// Run each killing test again on the original code after the mutant phase, and test again without it every
    /// mutant a test that fails there killed (<c>--confirm-kills</c>).
    /// </summary>
    public bool? ConfirmKills { get; set; }

    /// <summary>How many times <see cref="ConfirmKills"/> runs the killing tests on the original code (default 2; <c>--confirm-runs</c>).</summary>
    public int? ConfirmRuns { get; set; }

    /// <summary>
    /// The share of the mutants, in percent, to test again after the run with every test in a fresh process, to check the verdicts
    /// (<c>--audit</c>).
    /// </summary>
    public double? Audit { get; set; }

    /// <summary>
    /// The most run requests a mutant's covering tests are split into, fastest first, each next one only when nothing
    /// failed yet (default 3; 1 runs them in one request).
    /// </summary>
    public int? TestStages { get; set; }

    /// <summary>Print where the run spent its time, phase by phase, at the end (like <c>--timings</c>).</summary>
    public bool? Timings { get; set; }

    /// <summary>Reports to write: json, html, markdown, stryker, toon, pdf, github, and dashboard (an upload). Empty: json and html.</summary>
    public List<string> Reporters { get; set; } = [];

    /// <summary>
    /// C# and F#: run only the tests this selects, in <c>dotnet test --filter</c> syntax (FullyQualifiedName~Orders,
    /// Category=Fast, ...) or as a comma-separated list of names with * wildcards.
    /// </summary>
    public string? TestFilter { get; set; }

    /// <summary>
    /// C# and F#: a <c>.runsettings</c> file for every test project, relative to the config file, or <c>none</c> to
    /// ignore the one that a project names itself. Null: the project's own (<c>--runsettings</c>).
    /// </summary>
    public string? RunSettings { get; set; }

    /// <summary>
    /// The seed FsCheck and CsCheck tests generate their inputs from, a whole number (default 0), or <c>random</c> to
    /// leave them random (<c>--property-seed</c>).
    /// </summary>
    public JsonElement? PropertySeed { get; set; }

    /// <summary>
    /// How long Playwright for .NET waits by default for an element or a page, in milliseconds (default 5000); 0 leaves
    /// its own 30 seconds (<c>--playwright-timeout-ms</c>).
    /// </summary>
    public int? PlaywrightTimeoutMs { get; set; }

    /// <summary>
    /// C# and F#: add guards to the mutated assembly, which find endless loops and endless recursion that no mutant is in (default true;
    /// false: <c>--no-guards</c>).
    /// </summary>
    public bool? Guards { get; set; }

    /// <summary>
    /// C# and F#: compile the copy of the tests ahead of time, so that new test processes start faster (default true;
    /// false: <c>--no-precompile</c>).
    /// </summary>
    public bool? Precompile { get; set; }

    /// <summary>
    /// Measure the line, branch and method coverage of the original code for the reports, with one more run of the tests, where the
    /// language's tools can (default true; false: <c>--no-code-coverage</c>).
    /// </summary>
    public bool? CodeCoverage { get; set; }

    /// <summary>
    /// C#: tests to treat as architecture tests besides those that use NetArchTest or ArchUnitNET (rules written with plain
    /// reflection, say), in the syntax of <see cref="TestFilter"/>.
    /// </summary>
    public string? ArchitectureTests { get; set; }

    /// <summary>Where the dashboard reporter uploads the report.</summary>
    public DashboardConfig? Dashboard { get; set; }

    /// <summary>Only test mutants in files changed since this git ref (others keep cached verdicts or are ignored).</summary>
    public string? Since { get; set; }

    /// <summary>
    /// Reuse verdicts from (and write) the portable incremental file, which can be committed or kept in a CI cache.
    /// Null or false: only the local result cache in the output folder.
    /// </summary>
    public bool? Incremental { get; set; }

    /// <summary>The incremental file, relative to the config file (default: mutate-incremental.json). Setting it turns <see cref="Incremental"/> on unless that is false.</summary>
    public string? IncrementalFile { get; set; }

    /// <summary>
    /// <c>text</c> (default) or <c>json</c>: with json, progress goes to stderr and one JSON summary of the run is
    /// printed on stdout at the end, for agents and CI.
    /// </summary>
    public string? Format { get; set; }

    /// <summary>Exit with code 5 when any mutant survived (after the other checks pass).</summary>
    public bool? FailOnSurvivors { get; set; }

    /// <summary>
    /// C#, F#: the target frameworks to run the tests on, such as <c>net10.0</c>, or <c>all</c> for every one that the test
    /// projects have and this machine can run (<c>--framework</c>). Empty: the best one.
    /// </summary>
    public List<string> TargetFrameworks { get; set; } = [];

    /// <summary>MSBuild global properties for loading the project (Configuration, TargetFramework, ...).</summary>
    public Dictionary<string, string> MSBuildProperties { get; set; } = [];

    /// <summary>A copy, whose lists and sections are the same objects.</summary>
    internal MutateConfig Copy() => (MutateConfig)MemberwiseClone();

    /// <summary>Reads one config file, JSON or TOON, without the parts for single languages (<see cref="ConfigFiles"/> reads those).</summary>
    public static async Task<MutateConfig> ReadAsync(string path, CancellationToken cancellationToken) =>
        (await ConfigFiles.ReadObjectAsync(path, cancellationToken)).Deserialize(CliJsonContext.Default.MutateConfig)!;

    /// <summary>Writes a config file, in TOON when its name ends in .toon. Empty lists are left out: they would replace those of a more general file.</summary>
    public async Task WriteAsync(string path, CancellationToken cancellationToken)
    {
        JsonObject settings = JsonSerializer.SerializeToNode(this, CliJsonContext.Default.MutateConfig)!.AsObject();
        foreach (string key in settings.Where(p => p.Value is JsonArray { Count: 0 } or JsonObject { Count: 0 }).Select(p => p.Key).ToArray())
        {
            settings.Remove(key);
        }

        string text = ConfigFiles.IsToon(path) ? Toon.Encode(settings) + "\n" : settings.ToJsonString(CliJsonContext.Default.Options);
        await File.WriteAllTextAsync(path, text, cancellationToken);
    }
}

/// <summary>The <c>thresholds</c> section of mutate.json. Percentages; unset values take Stryker's defaults.</summary>
public sealed class ThresholdsConfig
{
    /// <summary>The lowest good score (default 80).</summary>
    public double? High { get; set; }

    /// <summary>The lowest score that is only a warning (default 60).</summary>
    public double? Low { get; set; }

    /// <summary>A score below this fails the run with exit code 3; 0 or unset never fails.</summary>
    public double? Break { get; set; }
}

/// <summary>Source-generated JSON metadata for the CLI's own files.</summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(MutateConfig))]
internal sealed partial class CliJsonContext : JsonSerializerContext;
