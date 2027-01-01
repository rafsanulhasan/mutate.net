using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using MutateNet.Core;
using MutateNet.Cpp;
using MutateNet.CSharp;
using MutateNet.CSharp.Il;
using MutateNet.FSharp;
using MutateNet.Go;
using MutateNet.Java;
using MutateNet.JavaScript;
using MutateNet.Php;
using MutateNet.Python;
using MutateNet.Rust;
using MutateNet.Tree;
using MutateNet.Compiled;
using MutateNet.Mtp;
using MutateNet.Mtp.Dependencies;

namespace MutateNet.Cli;

/// <summary>The command set shared by <c>dotnet mutate</c> and the standalone <c>mutate</c> binary.</summary>
public static class CliApp
{
    /// <summary>Exit code for success.</summary>
    public const int Success = 0;

    /// <summary>Exit code when the run failed (project did not load, mutated code did not compile).</summary>
    public const int Failure = 1;

    /// <summary>Exit code for bad arguments.</summary>
    public const int UsageError = 2;

    /// <summary>Exit code when the run finished but the mutation score is below the break threshold.</summary>
    public const int ScoreBelowBreak = 3;

    /// <summary>
    /// Exit code when the run stopped before testing every mutant it set out to test (cancelled, or a budget ran
    /// out): the score is partial and is not judged. Code that stops a run early marks it with <see cref="RunCompletion"/>.
    /// </summary>
    public const int Incomplete = 4;

    /// <summary>Exit code when <c>--fail-on-survivors</c> is set and at least one mutant survived.</summary>
    public const int SurvivorsFound = 5;

    /// <summary>The tool's version, written the way NuGet shows the package's version.</summary>
    public static string Version { get; } =
        NormalizeVersion(typeof(CliApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);

    /// <summary>
    /// Applies NuGet's normalization: drops build metadata and a fourth version part that is zero,
    /// so 1.0.0.0-preview2+abc becomes 1.0.0-preview2.
    /// </summary>
    internal static string NormalizeVersion(string version)
    {
        string withoutMetadata = version.Split('+')[0];
        string numbers = withoutMetadata.Split('-')[0];
        string suffix = withoutMetadata[numbers.Length..];
        string[] parts = numbers.Split('.');
        return parts.Length == 4 && parts[3] == "0" ? string.Join('.', parts[..3]) + suffix : withoutMetadata;
    }

    /// <summary>Runs a command line and returns the exit code.</summary>
    public static Task<int> RunAsync(string[] args, string commandName, TextWriter output, TextWriter error, CancellationToken cancellationToken) =>
        RunAsync(args, commandName, output, error, new CliHost(), cancellationToken);

    internal static async Task<int> RunAsync(string[] args, string commandName, TextWriter output, TextWriter error, CliHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        CommandLine commandLine = CommandLine.Parse(args);
        if (commandLine.Has("--version"))
        {
            output.WriteLine(Version);
            return Success;
        }

        if (commandLine.Has("--help") || commandLine.Command == "help")
        {
            output.Write(Help(commandName));
            return Success;
        }

        if (commandLine.Errors.Count > 0)
        {
            foreach (string message in commandLine.Errors)
            {
                error.WriteLine(message);
            }

            error.WriteLine($"Run '{commandName} --help' for usage.");
            return UsageError;
        }

        try
        {
            return commandLine.Command switch
            {
                "list-mutators" => ListMutators(commandLine, output, error, host),
                "init" => await InitAsync(commandLine, output, error, host, cancellationToken),
                "migrate" => await MigrateAsync(commandLine, commandName, output, error, host, cancellationToken),
                "report" => await ReportQuery.RunAsync(commandLine, commandName, output, error, host, cancellationToken),
                _ => await RunWithSummaryAsync(commandLine, commandName, output, error, host, cancellationToken),
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            error.WriteLine("Cancelled.");
            return Failure;
        }
        catch (Exception ex) when (DiskSpace.IsDiskFull(ex))
        {
            error.WriteLine($"Out of disk space: {ex.Message}");
            error.WriteLine("Free some space on that drive, or point --output (\"output\" in mutate.json) at a drive with more room.");
            return Failure;
        }
    }

    private static string Help(string commandName) => $"""
        mutate.net {Version}: mutation testing for .NET (C#, F#), JavaScript/TypeScript, Rust, Go, Python,
        and (experimental) Java, C, C++, assembly and PHP

        Usage: {commandName} [command] [options]

        Commands:
          run              Mutate a project (or every project of a solution) and run its tests against
                           every mutant (default).
          list-mutators    List every mutator id, with the profile and the mutation level that turn it on.
          init             Write a starter {MutateConfig.FileName}.
          migrate          Convert Stryker.NET configs to {MutateConfig.FileName} files.
          report survivors List the surviving mutants of an existing report.
          report mutant <id>
                           Show one mutant of an existing report: status, location, change, tests.
          report suggest-tests
                           Ask Claude for a test that would kill each surviving or uncovered mutant of an
                           existing report, and write them to a Markdown file. Opt-in: sends the mutant's
                           source and an example test file to the Claude API.

        Options for report:
              --report <path>           The report to read (default: .mutate/mutate-report.json).
              --file <glob>             report survivors: only files matching the glob (relative to the project,
                                        or project/file). Repeatable.
              --format <text|json>      Text (default) or JSON.
              --mutant <id>             report suggest-tests: only this mutant (run id or key). Repeatable.
              --max-suggestions <n>     report suggest-tests: at most n mutants, survivors first (default: {TestSuggestions.DefaultMax}).
              --model <id>              report suggest-tests: the Claude model (default: {ClaudeTestSuggester.DefaultModel}).
              --output <file>           report suggest-tests: where to write (default: .mutate/suggested-tests.md).
              --dry-run                 report suggest-tests: write the prompts instead; nothing is sent.
                                        Credentials: ANTHROPIC_API_KEY, or 'ant auth login'.

        Options for init:
          -p, --project <path>          The project to name in the file (default: the one in the file's folder). Repeatable.
          -c, --config <file>           Where to write (default: {MutateConfig.FileName} here). A name that ends in .toon
                                        writes TOON, a shorter form of JSON for AI agents.
              --language <name>         Write mutate.<name>.json, with settings for that language only.
              --force                   Overwrite an existing file.

        Options for migrate:
          -s, --source <file>           A Stryker.NET config (default: {StrykerConfig.FileName} here). A folder means its
                                        {StrykerConfig.FileName}; * and ? match several files. Repeatable.
              --target <file|dir>       Where to write: a .json file for one source, or a folder. Default: beside each
                                        source, named {MutateConfig.FileName}, or mutate.<name>.json for a focused
                                        stryker-config.<name>.json. Paths inside are rewritten for the target's folder.
              --base-path <dir>         The folder dotnet stryker ran in, which Stryker reads the config's paths from
                                        (project, test-projects, solution). Default: each source's own folder.
              --force                   Overwrite existing files.

        Options for run:
          -p, --project <path>          The project file to mutate, or a folder with one: .csproj, .fsproj, pom.xml,
                                        build.gradle, build.gradle.kts, composer.json, package.json, Cargo.toml, go.mod,
                                        pyproject.toml or CMakeLists.txt (default: the current folder's, in that order;
                                        a .sln or .slnx runs the whole solution). Repeatable, and takes globs:
                                        --project "src/**/*.csproj" --project web/package.json; prefix with ! to
                                        exclude. Several projects, of any languages, run together and get one
                                        report. A test project stands for the projects it references.
              --wasm <file>             Mutate this compiled WebAssembly module (.wasm, built with debug information)
                                        instead of sources, and run the tests in it: a WASI program of Rust tests, or
                                        any that exits with 0 when it passes. --project names the folder with the
                                        sources (default: the current one). A glob takes the newest build of
                                        each module: "target/wasm32-wasip1/**/*.wasm". Repeatable. See docs/wasm.md.
              --native <file>           Mutate this program's machine code (built with debug information; Linux or macOS on
                                        x64 or Arm64, Windows on x64) instead of sources: a test program from Rust, C, C++ or Go, or any program
                                        that exits with 0 when it passes. Otherwise as --wasm:
                                        "target/debug/**/shop-*". Repeatable. See docs/native.md.
              --llvm <command>          Run this build of a C, C++ or Rust project's tests once, in the project's folder,
                                        and mutate the LLVM IR its compilers make (clang or cargo, Linux and macOS):
                                        "cargo test --no-run". See docs/llvm.md.
              --llvm-program <glob>     With --llvm: the built programs that run the tests, relative to the project
                                        (default: the Rust and GoogleTest ones, or the only program). Repeatable.
              --solution <path>         A .sln or .slnx: mutate every C# and F# project in it that is not a test project,
                                        run each one's test projects and write one report (default: the current
                                        folder's only solution when it has no single project). With --project,
                                        only those C# and F# projects of it.
              --project-filter <glob>   With --solution or several projects: which to mutate, by path relative to
                                        the solution or by name; prefix with ! to exclude. Repeatable.
          -o, --output <dir>            Where the mutated assembly and mutate-report.json go (default: .mutate).
          -m, --mutate <glob>           Files to mutate, relative to the project; prefix with ! to exclude. Repeatable.
                                        Lines at the end limit it to these: Domain/Money.cs:10-40 or Money.cs:12.
              --exclude-mutator <id>    Skip a mutator id or group (arith.*). Repeatable.
              --ignore-method <name>    C#, F#: no mutants in calls of these methods, nor in their arguments: *Log*,
                                        Console.Write*, ArgumentException.ctor ("ignoreMethods"). Repeatable.
              --mutator-profile <name>  C#, F#: default, strong (adds opt-in mutators: full relational matrix, switch arm,
                                        with, date/time, string comparison, culture, optional argument, return value,
                                        exception and 0/1 constant mutants) or all (also n+1 and -n constants).
                                        See list-mutators for each id's profile.
              --mutation-level <level>  C#, F#: Stryker.NET's levels instead of a profile: Basic, Standard, Advanced
                                        (adds math, regex, string-method mutators and the strong profile) or
                                        Complete (every mutator). See list-mutators for each id's level.
              --include-mutator <id>    Turn on an opt-in mutator id or group (return.*) without its whole profile.
                                        Repeatable; --exclude-mutator still wins. The property.* ids turn on by
                                        themselves when the test projects use FsCheck or CsCheck.
              --keep-equivalent         C#: keep mutants that cannot change behaviour (x * 1 -> x / 1, b < 300 ->
                                        b <= 300 on a byte, ...). By default they are not placed or tested, only
                                        counted in the summary and the report (listed with --verbose).
              --disable-equivalent-filter <id>
                                        C#: turn off one equivalent-mutant filter (or equivalent.*). Repeatable.
                                        'list-mutators' lists the filters.
              --il <mode>               C#: off (default), generated (also mutate source-generated and other
                                        generated code in IL, after the build) or all (mutate every method in IL
                                        instead of in source). IL mutators are the il.* ids.
              --bytecode <mode>         Java, experimental: off (default), generated (also mutate what the source mutants
                                        do not reach, in the compiled classes: code that Lombok and other annotation
                                        processors generate, and Kotlin, Scala and Groovy) or all (mutate everything in
                                        the compiled classes instead of in source). The bytecode.* ids.
              --framework <name>        C#, F#: the target framework to run the tests on, and so to mutate, such as net10.0,
                                        for projects with several; all: every one that this machine can run. Repeatable:
                                        one report, where a mutant is killed when any framework's tests kill it.
                                        See docs/platforms.md.
              --property <name=value>   MSBuild property used to load the project; for C and C++, a CMake variable. Repeatable.
          -c, --config <file>           Config file for this run: a mutate.json, a mutate.toon or a Stryker.NET config
                                        (alias -f, --config-file). Default: {MutateConfig.FileName} or mutate.toon, and
                                        mutate.<language>.json or .toon beside it, if present, else
                                        {StrykerConfig.FileName}, converted on the fly. A Stryker config's paths are
                                        read from the current folder, as Stryker.NET reads them.
              --language <name>         The language to mutate when the settings or the folder have several: {ConfigFiles.LanguageNames}.
              --no-cache                Load the project through MSBuild even when cached compiler inputs are valid.
          -t, --test-project <path>     A test project to run (default: test projects that reference the project).
                                        Repeatable, and takes globs: --test-project "tests/**/*.csproj". Each runs
                                        once, for every project to mutate that it references.
                                        Projects in other languages than C# and F# run their own tests instead.
              --test-filter <expr>      C#, F#, Java, C, C++, PHP: run only the tests this selects,
                                        with the syntax of dotnet test --filter (alias of this
                                        option: --test-case-filter): FullyQualifiedName~Orders,
                                        Name=Adds, Category=Fast (a tag, label or group too),
                                        ClassName!=Slow, a trait name; combine with & | ( ). Or a comma-separated
                                        list of names with * wildcards: "MyApp.Tests.Orders.*,MyApp.Tests.Billing.*".
              --runsettings <file>      C#, F#: a .runsettings file for the tests, as dotnet test --settings (an alias
                                        here too). Default: the one a test project names (RunSettingsFilePath); none
                                        ignores that. Loggers and data collectors in it do not run.
              --architecture-tests <expr>
                                        C#: tests that check the design by reading assemblies, besides those that use
                                        NetArchTest or ArchUnitNET (found on their own). Same syntax as --test-filter.
                                        They run against the original assembly, and the arch.* mutants are for them.
              --test-runner <name>      For JavaScript: vitest, jest, mocha, jasmine, karma, cucumber, tap (each test
                                        file run with node: node-tap, node:test, tape) or command (default: from
                                        package.json).
              --test-runner-config <f>  For mocha, jasmine, karma and cucumber: the runner's config file, relative to
                                        the project (default: the one the runner finds).
              --test-command <command>  For the command runner: the shell command that runs the tests (default:
                                        npm test). Selects that runner. Every mutant runs the whole command.
              --test-files <glob>       For tap: the test files. Repeatable. Default: test folders and *.test.* files.
              --test-node-args <args>   For mocha, jasmine, karma, cucumber and tap: Node.js options for the test
                                        processes, such as "--import tsx". Repeatable.
              --js-engine <name>        For JavaScript: rust or babel, the engine that finds and places mutants
                                        (default: rust when it is built for this platform, else babel).
              --checker <name>          For TypeScript: typescript type-checks every mutant with the project's own
              --ts-checker              typescript package and tsconfig.json first; mutants that do not compile
                                        are compile errors, not tested and left out of the score (default: none).
              --python-coverage <mode>  For Python: monitoring or switch, how coverage is collected (default:
                                        monitoring, which runs the plain code under sys.monitoring, Python 3.12+,
                                        and counts a mutant reached when its statement ran; switch records each
                                        mutant's own switch, exact but slower; older Pythons always use switch).
              --concurrency <n>         Test hosts running mutants at once (default: C# and F#: one per logical core, at
                                        most 16; other languages: half the cores. Raised when cores stay idle, up to
                                        twice the cores (three times for C# and F#), at most 24, or one per core for
                                        JavaScript/TypeScript).
              --test-stages <n>         Split a mutant's covering tests, fastest first, into up to n run requests;
                                        the slower ones run only when the faster ones killed nothing (default: 3;
                                        1: one request). See docs/performance.md.
              --loop-detection <mode>   What stops a mutant that does not end (default: both).
                                        both: the hit limit and the time limit, whichever comes first.
                                        hit-limit: the hit limit; the time limit is 2 minutes, only so that a
                                        deadlock cannot hang the run. Where hits cannot be counted, the normal
                                        time limit applies. timeout: the time limit alone.
              --timeout-factor <x>      A mutant's time limit is its tests' baseline time times this (default: 1.5),
              --timeout-ms <ms>         plus this many milliseconds (default: 5000). C#: a run whose tests keep
                                        finishing is slow, not stuck, and gets up to three times the limit.
                                        With FsCheck or CsCheck tests that use threads or time code: 30000.
                                        With Playwright tests: 45000.
              --hit-limit-factor <x>    A mutant whose code runs more than this many times as
                                        often as in the coverage pass (at least 1000 times) is stopped at
                                        once, without waiting for the time limit (default: 100; 0: off).
              --max-mutants <n>         Test at most n mutants, picked spread over files and mutator groups (the same
                                        ones every run over the same code); the rest are Ignored as untested, out
                                        of the score, and the run is incomplete (exit code 4). Reused verdicts,
                                        uncovered and --since-skipped mutants do not count.
              --time-budget <time>      Start no new mutant once the mutant phase (after the coverage pass) has run
                                        this long: 90s, 5m, 1h30m or seconds. Running ones finish; the rest are
                                        Ignored as untested and the run is incomplete (exit code 4).
              --confirm-kills           After the mutant phase, run each killing test again on the original code
                                        (no mutant, a fresh process). A test that fails there is flaky: each mutant
                                        it killed is tested again without it, and survives if nothing else kills it.
              --confirm-runs <n>        How many times --confirm-kills runs the killing tests (default: 2).
              --audit <percent>         After the run, test this share of the mutants again with every test in a fresh
                                        process, and report any difference: a check of the verdicts, reused ones
                                        included. It takes some of every outcome and changes no verdict.
              --property-seed <n>       C#, F#: the seed FsCheck and CsCheck tests generate their inputs from, the same
                                        in every run (default: 0), so that verdicts repeat. random leaves them
                                        random. A test that sets its own seed keeps it.
              --playwright-timeout-ms <ms>
                                        C#, F#: how long Playwright waits by default for an element or a page
                                        (default: 5000; 0: its own 30000), so that a killed mutant does not take
                                        half a minute. A time the tests set themselves still applies.
              --no-guards               C#, F#: don't add guards to the mutated assembly. They find endless loops and
                                        endless recursion that no mutant is in; without them such a mutant takes its
                                        whole time limit or ends the test process.
              --no-precompile           C#, F#: don't compile the tests ahead of time. By default their copy is compiled
                                        to machine code once, so that each new test process starts faster; the first
                                        run fetches the compiler, a NuGet package of 26 MB, and goes on without it
                                        when that fails.
              --no-code-coverage        Don't measure line, branch and method coverage. By default the tests run once more over
                                        the original code, next to the rest of the run, and the reports show the three
                                        figures next to the mutation score, or say why the language has none.
              --ignore-static           Don't test static mutants (code that runs once per process: static
                                        constructors and initializers, module top-level code, Python import-time
                                        code, Go package variables and init). They are Ignored and leave the score;
                                        without it they run in a fresh process, with every test, or for a
                                        C# or F# static field or property the tests that read it.
              --no-test                 Only build the mutated assembly and the report; run no tests.
              --since <git-ref>         Only test mutants in files (or covered by tests) changed since the branch
                                        left the ref; others keep earlier results or are ignored.
              --no-result-cache         Run every mutant, ignoring results saved by earlier runs, and save none.
              --incremental             Reuse verdicts from the portable incremental file and update it, so another
                                        machine or a fresh clone (CI) reuses them: commit it or keep it in a CI cache.
                                        A verdict is reused while the mutant's code and the tests that cover it are
                                        unchanged. --no-incremental turns it off when mutate.json turns it on.
              --incremental-file <path> The incremental file (default: {IncrementalFileName} beside {MutateConfig.FileName},
                                        else in the current folder). Turns --incremental on.
              --force                   Test every mutant, reusing nothing, and still write a fresh result cache
                                        and incremental file.
              --keep-work               Keep the copies of the test output after the run; <output>/work says where
                                        they are (by default they are deleted when the run ends, and a crashed run's
                                        by the next).
          -v, --verbose                 Stamp each line with the time since start and show each step's details:
                                        tool start-up, config, projects, the dotnet build command and its output,
                                        and load phases. Without it, steps over 2 s still print their time.
              --timings                 Print where the run spent its time at the end: build, load, emit, sandbox
                                        copy, host start-ups, discovery, coverage and mutant requests, reports
                                        ("timings": true). The JSON report's "phases" always carry them.
          -r, --reporter <names>        json, html, markdown, stryker (mutation-report.json in Stryker's schema),
                                        toon ({ToonReport.FileName}, a compact form for language models),
                                        pdf ({PdfReport.FileName}: the score, a table of files and every
                                        undetected mutant, to print or attach),
                                        github (a Markdown job summary appended to $GITHUB_STEP_SUMMARY, else
                                        <output>/{GitHubReporter.FileName}, and ::warning annotations for up to
                                        {GitHubReporter.MaxAnnotations} survivors when GITHUB_ACTIONS=true),
                                        dashboard (uploads the report to a mutate.net dashboard); comma-separated
                                        or repeated (default: json,html).
              --format <text|json>      json: progress goes to stderr, and stdout carries one JSON summary of the
                                        run at the end (score, thresholds, counts, reports, survivors, exit code),
                                        for agents and CI (default: text; "format" in {MutateConfig.FileName}).
              --fail-on-survivors       Exit with code 5 when any mutant survived ("failOnSurvivors": true), except those
                                        that .editorconfig makes a suggestion or silent. Survivors that it makes an error
                                        always give code 5.
              --threshold-high <score>  Mutation scores (0-100) at or above this are good (default: 80).
              --threshold-low <score>   Scores at or above this are a warning, below it bad (default: 60).
          -b, --break-at <score>        Exit with code 3 when the mutation score is below this (default: 0, never).
                                        The thresholds, and whether the score passed, are shown in the summary and
                                        in every report. In mutate.json: "thresholds" with high, low and break.
              --dashboard-url <url>     The dashboard's address (or dashboard.baseUrl, or {DashboardReporter.UrlVariable}).
              --dashboard-project <p>   The project, such as github.com/owner/repo (default: from CI variables or
                                        the git remote).
              --dashboard-version <v>   The branch, tag or commit (default: from CI variables or the git branch).
              --dashboard-module <m>    A module name, for one report per project in a repository.
                                        The upload key is read from {DashboardReporter.ApiKeyVariable}.
              --dashboard-live          Show the run on the dashboard while it goes on, over SignalR, and upload the
                                        report at the end (dashboard.live in mutate.json, or {DashboardReporter.LiveVariable}=1).
                                        Off by default; --no-dashboard-live turns it off when the config turns it on.
              --dashboard-live-transport <name>
                                        auto (default: WebSocket, else HTTP), websocket or http.

        Options for list-mutators:
              --language <name>         csharp (default), fsharp, javascript, java, cpp (also c), assembly, php, rust, go,
                                        python, wasm, native or llvm.
              --mutator-profile <name>  Only the mutators a profile runs: default, strong or all.
              --mutation-level <level>  Only the mutators a Stryker.NET level runs: Basic, Standard, Advanced or Complete.

        Other options:
          -h, -?, --help                Show this help.
              --version                 Show the version.

        Exit codes:
          0  success
          1  the run failed (project did not load or build, tests fail without mutants, a project failed)
          2  bad arguments or config
          3  the mutation score is below --break-at
          4  the run is incomplete (cancelled, or a budget such as --max-mutants or --time-budget left mutants
             untested); the score is not judged
          5  a mutant survived that .editorconfig makes an error, or any with --fail-on-survivors

        C# test projects run on Microsoft.Testing.Platform (xUnit v3, MSTest, NUnit, TUnit) or on VSTest (xUnit v2,
        NUnit, MSTest; Microsoft.NET.Test.Sdk 17 or later), whichever the project uses.
        F# projects (.fsproj) are compiled with the project's own fsc; their tests run as C# tests do. Mutate a Debug build: Release inlines small F# functions into the test assembly.
        JavaScript and TypeScript projects need Node.js 22.12 or later, and Vitest 5+, Jest 30+, Mocha 8.2+, Jasmine 4+,
        Karma, Cucumber 9+, Tap or any test command.
        Rust projects need cargo; mutate.net builds the tests once and runs each test binary per mutant.
        Go modules need Go 1.24 or later; each package's test binary is built once with go test -c.
        Python projects need pytest (in the project's .venv, or the python on the PATH; MUTATE_PYTHON overrides).
        Java projects need a JDK 11 or later and Maven or Gradle; JUnit 5 and 6, JUnit 4 and TestNG tests run.
        C and C++ projects need CMake 3.15 or later and a compiler; the tests CTest lists run. --property Name=Value
        sets a CMake variable. Their assembly sources (.s, .S, .asm; GNU assembler and NASM) are mutated too.
        PHP projects need PHP 8.1 or later, Composer's vendor folder and PHPUnit 9 or later.

        """;

    private static int ListMutators(CommandLine commandLine, TextWriter output, TextWriter error, CliHost host)
    {
        string? language = commandLine.Value("--language");
        if (InstalledComponents.ForLanguage(language) is not { } component)
        {
            error.WriteLine($"Unknown language '{language}'. Use csharp, fsharp, javascript, java, cpp, assembly, php, rust, go, python, wasm, native or llvm.");
            return UsageError;
        }

        if (host.Components.MissingMessage(component) is { } missing)
        {
            error.WriteLine(missing);
            return Failure;
        }

        IReadOnlyList<MutatorDescriptor> mutators;
        try
        {
            string? jsEngine = commandLine.Value("--js-engine")?.ToLowerInvariant();
            mutators = CreateModule(component, host, new DotnetModuleOptions(new Dictionary<string, string>()), jsEngine, checker: null, host.CurrentDirectory, Array.Empty<string>(), Array.Empty<string>()).Mutators;
        }
        catch (InvalidOperationException ex)
        {
            error.WriteLine(ex.Message);
            return Failure;
        }

        // One module mutates C, C++ and assembly, and each language has its own list.
        bool assembly = language?.ToLowerInvariant() is "assembly" or "asm" or "nasm";
        mutators = [.. mutators.Where(m => m.Id.StartsWith("asm.", StringComparison.Ordinal) == assembly)];

        if (commandLine.Value("--mutator-profile") is { } profileText)
        {
            if (MutatorProfiles.Parse(profileText) is not { } profile)
            {
                error.WriteLine($"Unknown mutator profile '{profileText}'. Use {string.Join(", ", MutatorProfiles.Names)}.");
                return UsageError;
            }

            mutators = [.. mutators.Where(m => m.Profile <= profile && !m.NeedsTestLibrary)];
        }

        if (commandLine.Value("--mutation-level") is { } levelText)
        {
            if (MutationLevels.Parse(levelText) is not { } level)
            {
                error.WriteLine($"Unknown mutation level '{levelText}'. Use {string.Join(", ", MutationLevels.Names)}.");
                return UsageError;
            }

            mutators = [.. mutators.Where(m => MutationLevels.Of(m) <= level && !m.NeedsTestLibrary)];
        }

        int width = mutators.Max(m => m.Id.Length);
        int profileWidth = MutatorProfiles.Names.Max(n => n.Length);
        const string byTests = "tests"; // on when the test projects hold the kind of test the mutator is for
        int levelWidth = MutationLevels.Names.Max(n => n.Length);
        foreach (MutatorDescriptor descriptor in mutators)
        {
            output.WriteLine($"{descriptor.Id.PadRight(width)}  {(descriptor.NeedsTestLibrary ? byTests : MutatorProfiles.Name(descriptor.Profile)).PadRight(profileWidth)}  {(descriptor.NeedsTestLibrary ? byTests : MutationLevels.Of(descriptor).ToString()).PadRight(levelWidth)}  {descriptor.Description}");
        }

        if (component == "csharp")
        {
            output.WriteLine();
            output.WriteLine("Equivalent-mutant filters (mutants they match are not placed; --keep-equivalent or --disable-equivalent-filter <id> keeps them):");
            int filterWidth = MutationEngine.EquivalentFilters.Max(f => f.Id.Length);
            foreach (MutatorDescriptor filter in MutationEngine.EquivalentFilters)
            {
                output.WriteLine($"{filter.Id.PadRight(filterWidth)}  {filter.Description}");
            }
        }

        return Success;
    }

    /// <summary>The language module of a component; throws <see cref="InvalidOperationException"/> when its tools are missing.</summary>
    private static ILanguageModule CreateModule(string component, CliHost host, DotnetModuleOptions dotnet, string? jsEngine, string? checker, string projectDirectory, IReadOnlyList<string> compiledFiles, IReadOnlyList<string> llvmPrograms, BytecodeMutationMode bytecode = BytecodeMutationMode.Off) => component switch
    {
        "js" => new JavaScriptLanguageModule(host.Node(jsEngine)) { Checker = checker },
        "rust" => new RustLanguageModule(host.Rust()),
        "go" => new GoLanguageModule(host.Go()),
        "java" => new JavaLanguageModule(host.Java()) { Bytecode = bytecode },
        "cpp" => new CppLanguageModule(host.Cpp()) { Variables = dotnet.Properties },
        "php" => new PhpLanguageModule(host.Php()),
        "python" => new PythonLanguageModule(host.Python(projectDirectory)),
        "wasm" => new CompiledLanguageModule(host.Compiled(CompiledKind.Wasm), compiledFiles),
        "native" => new CompiledLanguageModule(host.Compiled(CompiledKind.Native), compiledFiles),
        "llvm" => new CompiledLanguageModule(host.Compiled(CompiledKind.Llvm), compiledFiles, llvmPrograms),
        "fsharp" => host.FSharp(dotnet),
        _ => host.CSharp(dotnet),
    };

    private static async Task<int> InitAsync(CommandLine commandLine, TextWriter output, TextWriter error, CliHost host, CancellationToken cancellationToken)
    {
        // With --language, the file of that language: its settings go over those of mutate.json.
        string? language = null;
        if (commandLine.Value("--language") is { } name)
        {
            language = InstalledComponents.ForLanguage(name);
            if (!ConfigFiles.Languages.Any(l => l.Component == language))
            {
                error.WriteLine($"Unknown language '{name}'. Use {ConfigFiles.LanguageNames}.");
                return UsageError;
            }
        }

        string path = host.FullPath(commandLine.Value("--config") ?? (language is null ? MutateConfig.FileName : $"mutate.{ConfigFiles.NameOf(language)}.json"));
        if (File.Exists(path) && !commandLine.Has("--force"))
        {
            error.WriteLine($"{path} already exists. Use --force to overwrite it.");
            return Failure;
        }

        // A folder can have a settings file in JSON or in TOON, not both.
        bool toon = ConfigFiles.IsToon(path);
        string twin = Path.ChangeExtension(path, toon ? ".json" : ".toon");
        if (File.Exists(twin))
        {
            error.WriteLine($"{twin} already exists. Delete it first: mutate.net reads the JSON or the TOON file, not both.");
            return Failure;
        }

        string directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        IReadOnlyList<string> projects = commandLine.Values("--project");
        bool several = projects.Count > 1 || projects.Any(ProjectSelection.IsPattern);
        string? project = several ? null : projects.Count == 1 ? host.FullPath(projects[0]) : FindProject(directory, language);
        var config = new MutateConfig
        {
            // For the editors that complete JSON files; none reads one in TOON.
            Schema = toon ? null : language is null ? MutateConfig.SchemaAddress : MutateConfig.SchemaAddressOf(ConfigFiles.NameOf(language)),
            Projects = !several ? [] : [.. projects.Select(p => p.StartsWith('!') ? "!" + Relative(p[1..]) : Relative(p))],
            Project = project is null ? null : Path.GetRelativePath(directory, project),
            Output = language is null ? ".mutate" : null,
            Mutate = language is not (null or "csharp" or "fsharp") || (several && language is null) ? []
                : project is not null && InstalledComponents.ForProject(project) is not ("csharp" or "fsharp") ? []
                : language == "fsharp" || (project is not null && FSharpLanguageModule.IsProject(project)) ? ["**/*.fs"]
                : ["**/*.cs", .. project is null ? [] : RazorExtensions(project).Select(e => "**/*" + e)],
            Thresholds = language is not null ? null : new ThresholdsConfig { High = MutationThresholds.Default.High, Low = MutationThresholds.Default.Low, Break = MutationThresholds.Default.Break },
        };
        await config.WriteAsync(path, cancellationToken);
        output.WriteLine($"Wrote {path}");
        return Success;

        string Relative(string given) => Path.GetRelativePath(directory, host.FullPath(given));
    }

    private static async Task<int> MigrateAsync(CommandLine commandLine, string commandName, TextWriter output, TextWriter error, CliHost host, CancellationToken cancellationToken)
    {
        // Sources: --source (repeatable) or positionals; a folder means its stryker-config.json, and a file name may
        // hold * or ? so that a set of focused configs converts in one go (Windows shells do not expand globs).
        List<string> requested = [.. commandLine.Values("--source"), .. commandLine.Positionals];
        if (requested.Count == 0)
        {
            requested.Add(StrykerConfig.FileName);
        }

        var sources = new List<string>();
        foreach (string item in requested)
        {
            string full = host.FullPath(item);
            string name = Path.GetFileName(full);
            if (Directory.Exists(full))
            {
                sources.Add(Path.Combine(full, StrykerConfig.FileName));
            }
            else if (name.Contains('*') || name.Contains('?'))
            {
                string directory = Path.GetDirectoryName(full)!;
                string[] matches = Directory.Exists(directory) ? Directory.GetFiles(directory, name) : [];
                if (matches.Length == 0)
                {
                    error.WriteLine($"No file matches {item}.");
                    return UsageError;
                }

                Array.Sort(matches, StringComparer.Ordinal);
                sources.AddRange(matches);
            }
            else
            {
                sources.Add(full);
            }
        }

        if (sources.FirstOrDefault(s => !File.Exists(s)) is { } missing)
        {
            error.WriteLine($"{missing} not found. Pass the Stryker config with --source <file>.");
            return UsageError;
        }

        // Target: a .json file for one source; otherwise a folder (made if needed) that gets one file per source.
        string? target = commandLine.Value("--target") is { } t ? host.FullPath(t) : null;
        bool targetIsFile = target is not null && !Directory.Exists(target) && target.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
        if (targetIsFile && sources.Count > 1)
        {
            error.WriteLine($"--target {commandLine.Value("--target")} is a file, but there are {sources.Count} sources. Give a folder instead.");
            return UsageError;
        }

        // Stryker.NET reads a config's paths from the folder it runs in (its base path), not from the config's folder.
        // That folder is not in the file: take the config's own folder, where Stryker usually runs, unless --base-path says.
        string? basePath = commandLine.Value("--base-path") is { } b ? host.FullPath(b) : null;
        if (basePath is not null && !Directory.Exists(basePath))
        {
            error.WriteLine($"--base-path {commandLine.Value("--base-path")}: no such folder.");
            return UsageError;
        }

        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? first = null;
        foreach (string source in sources)
        {
            string destination = target is null ? Path.Combine(Path.GetDirectoryName(source)!, StrykerConfig.TargetFileName(source))
                : targetIsFile ? target
                : Path.Combine(target, StrykerConfig.TargetFileName(source));
            first ??= destination;
            if (!written.Add(destination))
            {
                error.WriteLine($"{Path.GetFileName(source)} would also be written to {destination}; rename it or migrate it on its own with --target.");
                return UsageError;
            }

            if (File.Exists(destination) && !commandLine.Has("--force"))
            {
                error.WriteLine($"{destination} already exists. Use --force to overwrite it.");
                return Failure;
            }

            StrykerConfig.ImportResult imported;
            try
            {
                imported = await StrykerConfig.ImportAsync(source, cancellationToken, Path.GetDirectoryName(destination), basePath);
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
            {
                error.WriteLine($"{Path.GetFileName(source)}: {ex.Message}");
                return Failure;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await imported.Config.WriteAsync(destination, cancellationToken);
            output.WriteLine($"{Path.GetFileName(source)} -> {destination}");
            foreach (string note in imported.Notes)
            {
                output.WriteLine($"  note: {note}");
            }

            if (basePath is null && imported.Notes.Any(n => n.Contains(" was not found", StringComparison.Ordinal)))
            {
                output.WriteLine($"  Stryker.NET reads these paths from the folder it runs in. If that was not {Path.GetDirectoryName(source)}, pass it with --base-path <dir>.");
            }
        }

        string example = Path.GetFileName(first)!;
        output.WriteLine(example == MutateConfig.FileName
            ? $"Run '{commandName}' from {Path.GetDirectoryName(first)}. The Stryker files were left as they were."
            : $"Run '{commandName} --config {example}' from {Path.GetDirectoryName(first)}. The Stryker files were left as they were.");
        return Success;
    }

    /// <summary>
    /// Runs a mutation run and, with <c>--format json</c>, prints its one-line JSON summary on stdout at the end,
    /// whatever the outcome (progress goes to stderr then). A cancelled run exits with <see cref="Incomplete"/>.
    /// </summary>
    private static async Task<int> RunWithSummaryAsync(CommandLine commandLine, string commandName, TextWriter output, TextWriter error, CliHost host, CancellationToken cancellationToken)
    {
        using var run = new RunRecord(output, host.Time);
        if (RunRecord.ParseFormat(commandLine.Value("--format")) is not { } format)
        {
            error.WriteLine($"Unknown format '{commandLine.Value("--format")}'. Use text or json.");
            return UsageError;
        }

        run.UseFormat(format, error);
        run.FailOnSurvivors = commandLine.Has("--fail-on-survivors");
        int code;
        try
        {
            code = await RunMutationAsync(commandLine, commandName, run.Human, error, run, host, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            error.WriteLine($"Cancelled. Exiting with code {Incomplete}.");
            run.Completion.MarkIncomplete("cancelled");
            code = Incomplete;
        }
        catch when (run.Live is not null)
        {
            await run.Live.DisposeAsync();
            throw;
        }

        if (run.Live is not null)
        {
            await run.Live.EndAsync(code);
        }

        if (run.Format == OutputFormat.Json)
        {
            output.WriteLine(run.ToJson(code));
        }

        return code;
    }

    private static async Task<int> RunMutationAsync(CommandLine commandLine, string commandName, TextWriter output, TextWriter error, RunRecord run, CliHost host, CancellationToken cancellationToken)
    {
        DateTimeOffset startedAt = host.Time.GetUtcNow();
        long start = host.Time.GetTimestamp();
        var steps = new StepReporter(output, commandLine.Has("--verbose"), host.Time);
        steps.Detail(string.Create(CultureInfo.InvariantCulture, $"mutate.net {Version} on .NET {Environment.Version}, {Environment.ProcessorCount} logical cores; tool start-up took {StepReporter.SinceProcessStart().TotalSeconds:F1} s"));

        if (HostMemory.Warning() is { } littleMemory)
        {
            steps.Line(littleMemory);
        }

        // Config files first, command line on top. A Stryker.NET config is converted when there is no file of our own.
        string here = host.CurrentDirectory;
        string? configPath = commandLine.Value("--config")
            ?? (!ConfigFiles.AnyIn(here) && File.Exists(host.FullPath(StrykerConfig.FileName)) ? StrykerConfig.FileName : null);
        string? configFile = configPath is null ? null : host.FullPath(configPath);
        ConfigFiles files;
        try
        {
            if (configFile is not null && await StrykerConfig.IsStrykerConfigAsync(configFile, cancellationToken))
            {
                // Stryker.NET reads the config's paths from the folder it runs in, wherever the config is: so here.
                StrykerConfig.ImportResult imported = await StrykerConfig.ImportAsync(configFile, cancellationToken, here, here);
                files = ConfigFiles.Of(imported.Config, here, configFile);
                string fromElsewhere = string.Equals(Path.GetDirectoryName(configFile), here, StringComparison.OrdinalIgnoreCase) ? "" : " --base-path .";
                steps.Line($"mutate.net {Version}: using {Path.GetFileName(configPath)}, converted with its paths from {here}, as Stryker.NET reads them ('{commandName} migrate --source {configPath}{fromElsewhere}' writes it as {StrykerConfig.TargetFileName(configFile)})");
                foreach (string note in imported.Notes)
                {
                    steps.Line($"  note: {note}");
                }
            }
            else
            {
                files = await ConfigFiles.ReadAsync(here, configFile, cancellationToken);
            }
        }
        catch (InvalidDataException ex)
        {
            error.WriteLine(ex.Message);
            return UsageError;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            error.WriteLine(configPath is null ? ex.Message : $"{Path.GetFileName(configPath)}: {ex.Message}");
            return UsageError;
        }

        if (!TrySelectLanguage(commandLine, files, here, out string? language, out string? languageError))
        {
            error.WriteLine(languageError);
            return UsageError;
        }

        if (!TrySelectProjects(commandLine, files, here, ref language, out ProjectSelection? selection, out string? selectionError))
        {
            error.WriteLine(selectionError);
            return UsageError;
        }

        MutateConfig config = files.ConfigFor(language);

        // The output format and --fail-on-survivors may come from the config too; the command line wins.
        if (commandLine.Value("--format") is null && config.Format is not null)
        {
            if (RunRecord.ParseFormat(config.Format) is not { } configFormat)
            {
                error.WriteLine($"Unknown format '{config.Format}' in {files.Names}. Use text or json.");
                return UsageError;
            }

            run.UseFormat(configFormat, error);
        }

        run.FailOnSurvivors |= config.FailOnSurvivors == true;

        if (CheckMutatorNames(commandLine, files, language, selection) is { } unknownName)
        {
            error.WriteLine(unknownName);
            return UsageError;
        }

        // A mutate.json's paths are relative to its own folder; a Stryker config's to the folder Stryker runs in.
        string baseDirectory = files.BaseDirectory;
        string configNames = files.Paths.Count == 0 ? "none" : string.Join(", ", files.Paths);
        foreach (string note in files.Notes)
        {
            steps.Line($"note: {note}");
        }

        var request = new RunRequest(commandLine, config, files.ConfigFor, language, configNames, baseDirectory, selection, output, error, run, host, startedAt, start);
        return selection is { IsSingle: false, Others.Count: > 0 }
            ? await ProjectsRun.RunAsync(request, selection, cancellationToken)
            : await RunSelectionAsync(request, steps, cancellationToken);
    }

    /// <summary>Tells which <c>--mutate</c> patterns match no file; false when that is all of them, and the run has to stop.</summary>
    internal static bool CheckPatterns(RunRecord run, TextWriter error)
    {
        if (run.Patterns.MatchNothing)
        {
            error.WriteLine(run.Patterns.Error());
            return false;
        }

        if (run.Patterns.Warning() is { } warning)
        {
            error.WriteLine(warning);
        }

        return true;
    }

    /// <summary>What is wrong with a mutator's name on the command line or in the settings of the run; null when nothing is.</summary>
    private static string? CheckMutatorNames(CommandLine commandLine, ConfigFiles files, string? language, ProjectSelection? selection)
    {
        string?[] languages = selection is null ? [language] : [.. ProjectsRun.Languages(selection)];
        MutateConfig[] configs = [.. languages.Select(files.ConfigFor)];
        return MutatorNames.Check(
            [
                ("--exclude-mutator", commandLine.Values("--exclude-mutator")),
                ("--include-mutator", commandLine.Values("--include-mutator")),
                ("\"excludeMutators\"", configs.SelectMany(c => c.ExcludeMutators)),
                ("\"includeMutators\"", configs.SelectMany(c => c.IncludeMutators)),
            ],
            [.. commandLine.Values("--disable-equivalent-filter"), .. configs.SelectMany(c => c.DisableEquivalentFilters)]);
    }

    /// <summary>Tells about names on the command line that are for another language than the run's. Settings files can serve many.</summary>
    private static void TellNamesOfOtherLanguages(CommandLine commandLine, IReadOnlyList<string> components, RunRecord run, StepReporter steps)
    {
        if (!run.IsPart && MutatorNames.OfOtherLanguages([.. commandLine.Values("--exclude-mutator"), .. commandLine.Values("--include-mutator")], components) is { Count: > 0 } others)
        {
            steps.Line($"note: {string.Join(", ", others)}: a mutator of another language; it changes nothing here.");
        }
    }

    /// <summary>What a run is asked to do, once its config is read.</summary>
    /// <param name="CommandLine">The command line, which wins over the config.</param>
    /// <param name="Config">The settings of the run.</param>
    /// <param name="ConfigFor">The settings of the projects of one component, such as csharp or js.</param>
    /// <param name="Language">The component whose settings <paramref name="Config"/> has; null for those of every language.</param>
    /// <param name="ConfigNames">The config files, for messages.</param>
    /// <param name="BaseDirectory">The folder the config's paths start from.</param>
    /// <param name="Selection">The projects; null for the one project or solution the options name, or that is here.</param>
    /// <param name="Output">Where progress and the summary go.</param>
    /// <param name="Error">Where errors go.</param>
    /// <param name="Run">What the run records.</param>
    /// <param name="Host">What the run reaches outside the tool.</param>
    /// <param name="StartedAt">When it started.</param>
    /// <param name="Start">The same, as a timestamp of the host's clock.</param>
    internal sealed record RunRequest(
        CommandLine CommandLine,
        MutateConfig Config,
        Func<string, MutateConfig> ConfigFor,
        string? Language,
        string ConfigNames,
        string BaseDirectory,
        ProjectSelection? Selection,
        TextWriter Output,
        TextWriter Error,
        RunRecord Run,
        CliHost Host,
        DateTimeOffset StartedAt,
        long Start);

    private static readonly string[] s_dotnetLanguages = ["csharp", "fsharp"];

    /// <summary>Runs C# and F# projects together: a solution, a list, or one project for several target frameworks.</summary>
    private static async Task<int> RunSeveralAsync(RunRequest request, ProjectSelection several, StepReporter steps, CancellationToken cancellationToken)
    {
        (CommandLine commandLine, MutateConfig config, _, _, string configNames, string baseDirectory, _, TextWriter output, TextWriter error, RunRecord run, CliHost host, DateTimeOffset startedAt, long start) = request;
        if (several.Solution is { } solution && !File.Exists(solution))
        {
            error.WriteLine($"Solution not found: {solution}");
            return UsageError;
        }

        (CommandLine csharpLine, MutateConfig csharpConfig) = LanguageGlobs.For("csharp", s_dotnetLanguages, commandLine, request.ConfigFor("csharp"));
        (CommandLine fsharpLine, MutateConfig fsharpConfig) = LanguageGlobs.For("fsharp", s_dotnetLanguages, commandLine, request.ConfigFor("fsharp"));
        if (several.Dotnet.Count > 0 && several.Dotnet.All(FSharpLanguageModule.IsProject))
        {
            // Only the filter differs per language; the rest is the run's, and this run has no C#.
            (config, csharpLine, csharpConfig) = (fsharpConfig, fsharpLine, fsharpConfig);
        }
        else
        {
            config = csharpConfig;
        }

        if (ParseRunOptions(csharpLine, csharpConfig, baseDirectory, out string? solutionOptionsError, DefaultConcurrency(csharp: true, host.Processors), AutoMaxConcurrency(csharp: true, host.Processors), host) is not { } solutionOptions
            || ParseRunOptions(fsharpLine, fsharpConfig, baseDirectory, out solutionOptionsError, host: host) is not { } fsharpOptions)
        {
            error.WriteLine(solutionOptionsError);
            return UsageError;
        }

        string solutionIl = (commandLine.Value("--il") ?? config.IlMutation ?? "off").ToLowerInvariant();
        if (ParseIlMode(solutionIl) is not { } solutionIlMode)
        {
            error.WriteLine($"Unknown IL mutation mode '{solutionIl}'. Use off, generated or all.");
            return UsageError;
        }

        run.Kind = several.Solution is null ? "projects" : "solution";
        run.Target = several.Solution;
        run.Targets = several.Dotnet;
        run.Thresholds = solutionOptions.Thresholds;
        foreach (string needed in several.Dotnet.Count == 0 ? ["csharp"] : several.Dotnet.Select(InstalledComponents.ForProject))
        {
            if (host.Components.MissingMessage(needed) is { } missingLanguage)
            {
                error.WriteLine(missingLanguage);
                return Failure;
            }
        }

        if (!run.TryLock(solutionOptions.OutputDirectory, error))
        {
            return Failure;
        }

        TellNamesOfOtherLanguages(commandLine, s_dotnetLanguages, run, steps);
        steps.Live = run.Live ??= await StartLiveAsync(solutionOptions.Live, commandLine, config, several.Folder, startedAt, error, host, cancellationToken);
        return await SolutionRun.RunAsync(new SolutionRun.Context(commandLine, config, configNames, baseDirectory, several, solutionOptions, steps, output, error, startedAt, start, solutionIlMode) { Run = run, Host = host, FSharpFilter = fsharpOptions.Filter, FSharpConfig = fsharpConfig }, cancellationToken);
    }

    /// <summary>Runs one project of any language, or several of C# and F#.</summary>
    internal static async Task<int> RunSelectionAsync(RunRequest request, StepReporter steps, CancellationToken cancellationToken)
    {
        (CommandLine commandLine, MutateConfig config, _, string? language, string configNames, string baseDirectory, ProjectSelection? selection, TextWriter output, TextWriter error, RunRecord run, CliHost host, DateTimeOffset startedAt, long start) = request;
        string here = host.CurrentDirectory;

        // Files the command line names replace every one the config names.
        CompiledKind? compiled = null;
        string[] compiledFiles = Array.Empty<string>();
        bool compiledGiven = CompiledKind.All.Any(k => commandLine.Values(k.Option).Count > 0);
        foreach (CompiledKind kind in CompiledKind.All)
        {
            // What makes LLVM IR is a command, not a file.
            bool isCommand = kind == CompiledKind.Llvm;
            List<string> configured = kind == CompiledKind.Wasm ? config.Wasm
                : kind == CompiledKind.Native ? config.Native
                : config.Llvm is { } build ? [build]
                : [];
            string[] paths = compiledGiven ? [.. commandLine.Values(kind.Option).Select(value => isCommand ? value : host.FullPath(value))]
                : commandLine.Value("--solution") is null ? [.. configured.Select(f => isCommand ? f : Path.GetFullPath(Path.Combine(baseDirectory, f)))]
                : [];
            if (paths.Length == 0)
            {
                continue;
            }

            if (compiled is not null || commandLine.Value("--solution") is not null)
            {
                error.WriteLine($"Give {(compiled ?? kind).Option} or {(compiled is null ? "--solution" : kind.Option)}, not both.");
                return UsageError;
            }

            compiled = kind;
            if (isCommand)
            {
                compiledFiles = [paths[^1]];
            }
            else if (paths.FirstOrDefault(p => CompiledFiles.Find(kind, p).Count == 0) is { } missingFile)
            {
                error.WriteLine($"{kind.File} not found: {missingFile}");
                return UsageError;
            }
            else
            {
                compiledFiles = [.. paths.SelectMany(p => CompiledFiles.Find(kind, p)).Distinct(StringComparer.Ordinal)];
            }
        }

        // A solution run: --solution, "solution" in the config, --project naming a solution, or nothing given and the
        // current folder holding one solution and no single project.
        if (compiled is null && (selection is null ? FindSolution(commandLine, config, baseDirectory, here, language) is { } only ? ProjectSelection.Whole(only) : null : selection.Solution is not null || selection.Projects.Count > 1 ? selection : null) is { } several)
        {
            return await RunSeveralAsync(request, several, steps, cancellationToken);
        }

        string? project = selection is not null ? selection.Projects[0]
            : commandLine.Value("--project") is { } p ? host.FullPath(p)
            : config.Project is { } cp ? Path.GetFullPath(Path.Combine(baseDirectory, cp))
            : here;
        if (Directory.Exists(project))
        {
            // Compiled files need no project file, only the folder of their sources.
            project = FindProject(project, language) ?? (compiled is not null ? Path.Combine(project, compiled == CompiledKind.Llvm ? "build" : Path.GetFileName(compiledFiles[0])) : null);
        }
        else if (!File.Exists(project))
        {
            error.WriteLine($"Project not found: {project}");
            return UsageError;
        }

        if (project is null)
        {
            error.WriteLine("No project given and none found. Use --project <path> or --solution <path>.");
            return UsageError;
        }

        // Started from a test project's folder, as Stryker.NET expects: mutate the project it references and run it.
        IReadOnlyList<string> impliedTestProjects = selection?.TestProjects ?? [];
        if (compiled is null && IsDotnet(project) && TestProjects.IsTestProject(project))
        {
            string[] referenced = [.. TestProjects.References(project).Where(r => !TestProjects.LooksLikeTestProject(r))];
            if (referenced.Length != 1)
            {
                error.WriteLine($"{Path.GetFileName(project)} is a test project that references {referenced.Length} projects. Pick the one to mutate with --project, or set \"project\" in {MutateConfig.FileName}.");
                return UsageError;
            }

            steps.Line($"{Path.GetFileName(project)} is a test project: mutating {Path.GetFileName(referenced[0])}, which it references.");
            impliedTestProjects = [project];
            project = referenced[0];
        }

        if (ParseRunOptions(commandLine, config, baseDirectory, out string? optionsError, DefaultConcurrency(IsDotnet(project) || compiled is not null, host.Processors), AutoMaxConcurrency(IsDotnet(project), host.Processors), host) is not { } runOptions)
        {
            error.WriteLine(optionsError);
            return UsageError;
        }

        string component = compiled?.Component ?? InstalledComponents.ForProject(project);
        if (host.Components.MissingMessage(component) is { } missingComponent)
        {
            error.WriteLine(missingComponent);
            return Failure;
        }

        run.Target = project;
        run.Thresholds = runOptions.Thresholds;
        string outputDirectory = runOptions.OutputDirectory;
        MutationFilter filter = runOptions.Filter;
        bool browserTests = false;
        IReadOnlyDictionary<string, string> properties = runOptions.Properties;
        string[] reporters = runOptions.Reporters;
        MutationThresholds thresholds = runOptions.Thresholds;
        SchedulerOptions schedulerOptions = runOptions.Scheduler;
        RunTimings timings = schedulerOptions.Timings!;
        bool showTimings = commandLine.Has("--timings") || config.Timings == true;
        bool runTests = !commandLine.Has("--no-test");
        bool javascript = component == "js";
        bool dotnet = component is "csharp" or "fsharp";
        string? testRunner = commandLine.Value("--test-runner") ?? config.TestRunner;
        string? testCommand = commandLine.Value("--test-command") ?? config.TestCommand;
        testRunner = testRunner?.ToLowerInvariant() ?? (testCommand is null ? null : JavaScriptTestRunnerOptions.CommandRunner);
        if (testRunner is not null && !JavaScriptTestRunnerOptions.Runners.Contains(testRunner))
        {
            error.WriteLine($"Unknown test runner '{testRunner}'. Use {string.Join(", ", JavaScriptTestRunnerOptions.Runners.SkipLast(1))} or {JavaScriptTestRunnerOptions.Runners[^1]}.");
            return UsageError;
        }

        if (javascript && testRunner is not null && host.Components.MissingMessage(InstalledComponents.ForJavaScriptRunner(testRunner)) is { } missingRunner)
        {
            error.WriteLine(missingRunner);
            return Failure;
        }

        string? jsEngine = (commandLine.Value("--js-engine") ?? config.JsEngine)?.ToLowerInvariant();
        if (jsEngine is not null and not (NodeEngine.Rust or NodeEngine.Babel))
        {
            error.WriteLine($"Unknown JavaScript engine '{jsEngine}'. Use rust or babel.");
            return UsageError;
        }

        string? checker = commandLine.Has("--ts-checker") ? JavaScriptLanguageModule.TypeScriptChecker : (commandLine.Value("--checker") ?? config.Checker)?.ToLowerInvariant();
        if (checker is not null and not (JavaScriptLanguageModule.TypeScriptChecker or "none"))
        {
            error.WriteLine($"Unknown checker '{checker}'. Use typescript or none.");
            return UsageError;
        }

        if (checker == JavaScriptLanguageModule.TypeScriptChecker && !javascript)
        {
            steps.Line("note: the TypeScript checker applies to JavaScript/TypeScript projects only.");
        }
        else if (checker == JavaScriptLanguageModule.TypeScriptChecker && host.Components.MissingMessage(InstalledComponents.TypeScriptChecker) is { } missingChecker)
        {
            error.WriteLine(missingChecker);
            return Failure;
        }

        string ilValue = (commandLine.Value("--il") ?? config.IlMutation ?? "off").ToLowerInvariant();
        if (ParseIlMode(ilValue) is not { } ilMode)
        {
            error.WriteLine($"Unknown IL mutation mode '{ilValue}'. Use off, generated or all.");
            return UsageError;
        }

        string bytecodeValue = (commandLine.Value("--bytecode") ?? config.BytecodeMutation ?? "off").ToLowerInvariant();
        if (ParseBytecodeMode(bytecodeValue) is not { } bytecodeMode)
        {
            error.WriteLine($"Unknown bytecode mutation mode '{bytecodeValue}'. Use off, generated or all.");
            return UsageError;
        }

        string? pythonCoverage = (commandLine.Value("--python-coverage") ?? config.PythonCoverage)?.ToLowerInvariant();
        if (pythonCoverage is not null and not ("switch" or "monitoring"))
        {
            error.WriteLine($"Unknown Python coverage mode '{pythonCoverage}'. Use switch or monitoring.");
            return UsageError;
        }

        TestFilter? testFilter = runOptions.TestFilter;
        if (testFilter is not null && !dotnet && component is not ("java" or "cpp" or "php"))
        {
            steps.Line("note: --test-filter applies to C#, F#, Java, C, C++ and PHP projects only; this project runs all its tests.");
        }

        if (runOptions.RunSettings.IsGiven && !dotnet)
        {
            steps.Line("note: --runsettings applies to C# and F# projects only.");
        }

        if (!run.TryLock(outputDirectory, error))
        {
            return Failure;
        }

        TellNamesOfOtherLanguages(commandLine, [component], run, steps);
        steps.Live = run.Live ??= await StartLiveAsync(runOptions.Live, commandLine, config, Path.GetDirectoryName(project)!, startedAt, error, host, cancellationToken);

        // Build the tests first: that also builds the project, so the mutation load below finds its outputs.
        var testApplications = new List<string>();
        if (runTests && dotnet)
        {
            IReadOnlyList<string> testProjects = ProjectSelection.Tests(commandLine, config, baseDirectory, here, out string? testsError);
            if (testsError is not null)
            {
                error.WriteLine(testsError);
                return UsageError;
            }

            if (testProjects.Count == 0)
            {
                testProjects = impliedTestProjects.Count > 0 ? impliedTestProjects : FindTestProjects(project, steps, host.Time);
            }

            if (testProjects.Count == 0)
            {
                error.WriteLine($"No test project references {Path.GetFileName(project)}. Pass one with --test-project, or --no-test to only build mutants.");
                return UsageError;
            }

            (IReadOnlyList<TestBuild>? planned, string? frameworkError) = await FrameworkRun.PlanAsync(testProjects, FrameworkRun.Asked(commandLine, config), properties, host, steps, cancellationToken);
            if (planned is null)
            {
                error.WriteLine(frameworkError);
                return UsageError;
            }

            if (planned.Count > testProjects.Count)
            {
                // Some tests run for several frameworks.
                return await RunSeveralAsync(request, new ProjectSelection(null, [project], testProjects), steps, cancellationToken);
            }

            steps.Detail($"config: {configNames}");
            steps.Detail($"project: {project}");
            foreach (string testProject in testProjects)
            {
                steps.Detail($"test project: {testProject}");
            }

            if (component == "csharp")
            {
                (filter, browserTests) = IncludeTestLibraryMutators(filter, testProjects, steps);
            }
            else
            {
                browserTests = TestLibraryMutators.HasBrowserTests(TestLibraryMutators.Detect(testProjects)); // F# has no mutators for them
            }

            runOptions.RunSettings.Prepare(planned, properties, host, cancellationToken);
            foreach (TestBuild test in planned)
            {
                string testProject = test.Project;
                try
                {
                    using RunTimings.Scope buildScope = timings.Measure("build tests");
                    testApplications.Add(await steps.StepAsync(
                        $"mutate.net {Version}: building {Path.GetFileName(testProject)}",
                        () => host.BuildTests(testProject, test.Properties(properties), cancellationToken, steps.Verbose ? steps.Detail : null),
                        cancellationToken));
                }
                catch (InvalidOperationException ex)
                {
                    error.WriteLine(ex.Message);
                    return Failure;
                }

                if (host.Components.MissingForTests(testApplications[^1]) is { } missingForTests)
                {
                    error.WriteLine(missingForTests);
                    return Failure;
                }

                if (await runOptions.RunSettings.FindAsync(test, testApplications[^1], steps) is { } settingsError)
                {
                    error.WriteLine(settingsError);
                    return Failure;
                }
            }
        }

        if (!runTests && dotnet && TestProjects.References(project).Count > 0)
        {
            await SolutionRun.BuildReferencesAsync(project, Path.GetFileName(project), properties, steps, host, cancellationToken);
        }

        if (FrameworkRun.ByFramework(testApplications, t => t, project).Count > 1)
        {
            // The test projects load builds of the project for different frameworks, and each needs mutants of its own.
            return await RunSeveralAsync(request, new ProjectSelection(null, [project], impliedTestProjects), steps, cancellationToken);
        }

        if (dotnet && runOptions.Precompiler is { } precompiler)
        {
            // Goes on while the mutants are placed; the runner waits for whatever it needs of it.
            _ = host.Precompile(precompiler, testApplications, [Path.GetFileNameWithoutExtension(project)]);
        }

        ILanguageModule module;
        try
        {
            module = CreateModule(
                component,
                host,
                new DotnetModuleOptions(FrameworkRun.WithoutFramework(properties), UseInputsCache: !commandLine.Has("--no-cache"), ilMode),
                jsEngine,
                checker == "none" ? null : checker,
                Path.GetDirectoryName(project)!,
                compiledFiles,
                commandLine.Values("--llvm-program") is { Count: > 0 } programs ? programs : config.LlvmProgram,
                bytecodeMode);
        }
        catch (InvalidOperationException ex)
        {
            error.WriteLine(ex.Message);
            return Failure;
        }

        if (module is JavaScriptLanguageModule { Engine: { } engine })
        {
            output.WriteLine($"JavaScript engine: {engine.EngineName}");
        }

        var architecture = ArchitectureTestSelection.Find(testApplications, runOptions.ArchitectureTests);
        var built = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using LeanMemory? lean = module is PhpLanguageModule ? new LeanMemory(TimeSpan.FromMilliseconds(200)) : null;
        await using CodeCoverageRun? codeCoverage = CodeCoverageRun.Start(
            testApplications.Select(t => (t, (IReadOnlyList<string>)[project])),
            new CodeCoverageRun.Settings(runOptions, architecture, commandLine.Has("--keep-work")),
            host,
            cancellationToken)
            ?? (runOptions.CodeCoverage && runTests && !dotnet
                ? CodeCoverageRun.Start(
                    new LanguageCoverageRequest(
                        module, project, filter, testFilter, outputDirectory, built.Task,
                        module is JavaScriptLanguageModule js ? JavaScriptOptions(js, Path.GetDirectoryName(project)!, null, filter, testRunner, testCommand, commandLine, config, runOptions.Scheduler, host) : null),
                    runOptions, commandLine.Has("--keep-work"), host, cancellationToken)
                : null);
        MutationBuildResult result = await steps.StepAsync(
            compiled == CompiledKind.Llvm ? $"mutate.net {Version}: running {compiledFiles[0]} and placing mutants" : $"mutate.net {Version}: loading {Path.GetFileName(project)} and placing mutants",
            () => module.BuildAsync(new MutationBuildRequest(project, outputDirectory, filter) { ArchitectureTestApplications = architecture.Applications, Frameworks = FrameworkRun.Selection(testApplications, properties, FrameworkRun.Asked(commandLine, config)) }, cancellationToken),
            cancellationToken);
        if (result.Errors.Count == 0)
        {
            built.SetResult();
        }

        var leftOut = new LeftOutMutants(host.CurrentDirectory);
        result = leftOut.Apply(result, filter);

        FrameworkRun.Tell(result, steps);
        foreach (PhaseSample phase in result.Timings.Samples)
        {
            steps.Detail(TimingLine(phase.Name, phase.Duration, phase.Use).Trim());
        }

        foreach (string warning in result.Warnings)
        {
            error.WriteLine($"warning: {warning}");
        }

        if (result.Errors.Count == 0)
        {
            run.Patterns.Look(filter.IncludeFiles, Path.GetDirectoryName(project)!, component, result.Mutants.Select(m => m.FilePath));
            if (!run.IsPart && !CheckPatterns(run, error))
            {
                return UsageError;
            }
        }

        if (!leftOut.Check(error))
        {
            return UsageError;
        }

        foreach (string line in EquivalentDetails(result.EquivalentMutants))
        {
            steps.Detail(line);
        }

        if (module is JavaScriptLanguageModule { LastCheck: { } check })
        {
            output.WriteLine(check.Summary);
        }

        if (ilMode != IlMutationMode.Off)
        {
            Mutant[] ilMutants = [.. result.Mutants.Where(m => m.Origin == "il")];
            output.WriteLine($"IL mutation ({ilValue}): {ilMutants.Length} mutants in {ilMutants.Select(m => m.FilePath).Distinct().Count()} files");
        }

        if (component == "java" && bytecodeMode != BytecodeMutationMode.Off)
        {
            Mutant[] inClasses = [.. result.Mutants.Where(m => m.Origin == "bytecode")];
            output.WriteLine($"Bytecode mutation ({bytecodeValue}): {inClasses.Length} mutants in {inClasses.Select(m => m.FilePath).Distinct().Count()} files");
        }

        if (ArchitectureTestSelection.Line(architecture, result.Mutants) is { } architectureLine)
        {
            steps.Line(architectureLine);
        }

        steps.Live?.Mutants(result.Mutants);
        SchedulerResult? testing = null;
        string cachePath = Path.Combine(outputDirectory, "mutate-cache.json");
        string? incrementalPath = ResolveIncrementalFile(commandLine, config, baseDirectory, host);
        bool force = commandLine.Has("--force");
        if (commandLine.Has("--no-result-cache") && incrementalPath is not null)
        {
            error.WriteLine("--no-result-cache and --incremental cannot be used together. Use --force to retest everything and write a fresh incremental file.");
            return UsageError;
        }

        if (runTests && result.Errors.Count == 0 && result.ArtifactPath is not null && result.Mutants.Any(m => m.Status == MutantStatus.Pending))
        {
            string projectDirectory = Path.GetDirectoryName(project)!;
            string? since = commandLine.Value("--since") ?? config.Since;
            Func<Mutant, IReadOnlyList<TestCoverage>, bool>? inScope = null;
            if (since is not null)
            {
                HashSet<string> changed;
                try
                {
                    changed = await GitChanges.SinceAsync(Path.GetDirectoryName(project)!, since, cancellationToken, steps.Line);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    error.WriteLine($"--since {since}: {ex.Message}");
                    return UsageError;
                }

                inScope = (mutant, tests) =>
                    changed.Contains(Path.GetFullPath(Path.Combine(projectDirectory, mutant.FilePath)))
                    || tests.Any(t => t.SourceFile is { } file && changed.Contains(Path.GetFullPath(file)));
            }

            ResultCache? cache = await LoadResultCacheAsync(commandLine, cachePath, incrementalPath, force, result.Mutants, projectDirectory, steps, host, cancellationToken);
            Func<ResultCache, CancellationToken, Task> Save(IReadOnlyCollection<Mutant> judged) => async (verdicts, token) =>
            {
                await verdicts.SaveAsync(cachePath, judged, token, projectDirectory);
                if (incrementalPath is not null)
                {
                    await verdicts.SaveAsync(incrementalPath, judged, token, projectDirectory);
                }
            };

            var inputs = new VerdictInputs(projectDirectory, VerdictInputs.OwnFiles(outputDirectory, incrementalPath, baseDirectory, [commandLine.Value("--config")]));
            SharedInputs? shared = null;
            if (cache is not null && !dotnet)
            {
                using RunTimings.Scope inputScope = timings.Measure("test dependencies");
                string[] testOptions =
                [
                    .. properties.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"),
                    testRunner ?? "", testCommand ?? "", commandLine.Value("--test-runner-config") ?? config.TestRunnerConfig ?? "",
                    .. commandLine.Values("--test-node-args") is { Count: > 0 } nodeArguments ? nodeArguments : config.TestNodeArgs,
                ];
                shared = new SharedInputs(await inputs.OfProjectAsync(module, testOptions, cancellationToken));
            }

            if (module is PhpLanguageModule && codeCoverage is not null)
            {
                // Measuring and testing mutants at the same time saves little time, and is when a run would take the most memory.
                await codeCoverage.WaitAsync(cancellationToken);
            }

            schedulerOptions = runOptions.ForRun(TestLibraryMutators.HasThreadedTests(filter), cache, inScope, since, run.Completion, component, browserTests, Checkpoint(result.Mutants, Save), shared);

            try
            {
                IReadOnlyList<ITestRunner> runners = module switch
                {
                    JavaScriptLanguageModule node => [host.JavaScriptRunner(JavaScriptOptions(node, result.ArtifactPath!, result.LastMutantId, filter, testRunner, testCommand, commandLine, config, schedulerOptions, host))],
                    RustLanguageModule rs => [host.RustRunner(new RustTestRunnerOptions
                    {
                        Binaries = rs.TestBinaries,
                        PackageDirectory = rs.PackageDirectory!,
                        CoverageDirectory = Path.Combine(outputDirectory, "rust", "coverage"),
                    })],
                    GoLanguageModule gm => [host.GoRunner(new GoTestRunnerOptions
                    {
                        Engine = gm.Engine,
                        Binaries = gm.TestBinaries,
                        CoverageDirectory = Path.Combine(outputDirectory, "go", "coverage"),
                        Concurrency = schedulerOptions.Concurrency,
                    })],
                    JavaLanguageModule jm => [host.JavaRunner(new JavaTestRunnerOptions
                    {
                        Engine = jm.Engine,
                        Setup = jm.Tests!,
                        TestFilter = testFilter,
                        WorkDirectory = Path.Combine(outputDirectory, "java", "run"),
                    })],
                    CppLanguageModule cm => [host.CppRunner(new CppTestRunnerOptions
                    {
                        Setup = cm.Tests!,
                        TestFilter = testFilter,
                        CoverageDirectory = Path.Combine(outputDirectory, "cpp", "coverage"),
                        Concurrency = schedulerOptions.Concurrency,
                    })],
                    PhpLanguageModule ph => [host.PhpRunner(new PhpTestRunnerOptions
                    {
                        Engine = ph.Engine,
                        SandboxDirectory = ph.SandboxDirectory!,
                        RuntimeDirectory = ph.RuntimeDirectory!,
                        AutoloadFile = ph.AutoloadFile,
                        TestFilter = testFilter,
                    })],
                    PythonLanguageModule pm => [host.PythonRunner(new PythonTestRunnerOptions
                    {
                        Engine = pm.Engine,
                        SandboxDirectory = pm.SandboxDirectory!,
                        RuntimeDirectory = pm.RuntimeDirectory!,
                        CoverageFile = Path.Combine(outputDirectory, "python", "coverage.json"),
                        Concurrency = schedulerOptions.Concurrency,
                        CoverageMode = pythonCoverage == "switch" ? PythonCoverageMode.Switch : PythonCoverageMode.Monitoring,
                        ProjectRoot = pm.ProjectRoot,
                        TimeoutFactor = schedulerOptions.TimeoutFactor,
                        MutantMapFile = pm.MutantMapFile,
                    })],
                    CompiledLanguageModule wm => [host.CompiledRunner(new CompiledTestRunnerOptions
                    {
                        Engine = wm.Engine,
                        Modules = wm.Modules,
                        MutatedModules = wm.MutatedModules,
                        ProjectDirectory = projectDirectory,
                        Concurrency = schedulerOptions.MaxConcurrency ?? schedulerOptions.Concurrency,
                    })],
                    _ => MtpRunners(result, testApplications, outputDirectory, schedulerOptions, commandLine.Has("--keep-work"), testFilter, runOptions.RunSettings, runOptions.PropertySeed, runOptions.PlaywrightTimeout, runOptions.Precompiler, runOptions.Guards, runOptions.Memory, TestLibraryMutators.HasThreadedTests(filter) || browserTests, architecture, cache is null ? null : inputs, steps, host),
                };
                testing = await TestMutantsAsync(result, runners, schedulerOptions, steps, host.Time, cancellationToken);
                if (runners is [PythonTestRunner pythonRunner])
                {
                    output.WriteLine(PythonCoverageLine(pythonRunner.CoverageModeUsed, pythonRunner.SwitchOverhead));
                }

                if (cache is not null)
                {
                    // Also when the run is asked to stop only now: the verdicts are there.
                    await Save(result.Mutants)(cache, CancellationToken.None);
                    if (incrementalPath is not null)
                    {
                        output.WriteLine($"Incremental file: wrote {host.RelativeToCurrent(incrementalPath)}: {testing.Reused} verdicts reused, {testing.Tested} tested");
                    }
                }
            }
            catch (NoTestsSelectedException ex)
            {
                error.WriteLine($"{runOptions.RunSettings.DescribeFilter(testFilter, testApplications)} matches none of the {ex.Discovered} tests found. Check the names with 'dotnet test --list-tests', or loosen the filter.");
                return UsageError;
            }
            catch (BaselineFailedException ex)
            {
                error.WriteLine(ex.Message);
                if (ex.Details is { } details)
                {
                    error.WriteLine(details);
                }

                error.WriteLine("Fix the failing tests first: a mutant can only be judged against a passing test suite.");
                return Failure;
            }
            catch (Exception ex) when (ex is HostFailedException or TestServerFailedException or RustRunFailedException or GoRunFailedException or PythonRunFailedException or TreeRunFailedException or CompiledRunFailedException or NotEnoughMemoryException)
            {
                error.WriteLine(ex.Message);
                return Failure;
            }
            finally
            {
                DeleteEmptyWork(outputDirectory);
            }
        }

        Dictionary<string, CodeCoverage>? coverage = codeCoverage is null || result.Errors.Count > 0 ? null : await CoverageOfAsync(codeCoverage, testing, steps, cancellationToken);
        if (!dotnet && coverage?.Remove(project, out CodeCoverage? measured) == true)
        {
            // The module names the project file its own way.
            coverage[result.ProjectPath] = measured;
        }

        MutationReport report = MutationReport.Create(Version, startedAt, host.Time.GetUtcNow(), [result], thresholds, testing, timings, coverage);
        List<string> reportPaths;
        using (timings.Measure("reports"))
        {
            reportPaths = await WriteReportsAsync(report, reporters, outputDirectory, thresholds, ReadSourceOf(result), host.Variable, testing is null ? cancellationToken : CancellationToken.None);
        }

        run.Report = report;
        run.ReportPaths = reportPaths;
        run.Testing = testing;
        run.ReadSource = ReadSourceOf(result);

        WriteSummary(output, result, report, thresholds, reportPaths, testing, host.Time.GetElapsedTime(start));
        if (showTimings)
        {
            output.Write(TimingsReport.Format([result], testing, timings, schedulerOptions.Concurrency, host.Time.GetElapsedTime(start)));
        }
        if (testing is not { Stopped: true })
        {
            await PublishAsync(report, reporters, commandLine, config, Path.GetDirectoryName(project)!, ReadSourceOf(result), output, error, host, cancellationToken);
        }

        if (result.Errors.Count > 0)
        {
            foreach (string message in result.Errors.Take(20))
            {
                error.WriteLine(message);
            }

            return Failure;
        }

        if (testing?.IncompleteReason is { } reason)
        {
            run.Completion.MarkIncomplete(reason);
        }

        return run.ScoreExitCode(report, thresholds, error);
    }

    /// <summary>The runners delete their own sandboxes; this drops the folder that held them once it is empty.</summary>
    internal static void DeleteEmptyWork(string outputDirectory)
    {
        string work = Path.Combine(outputDirectory, "work");
        if (Directory.Exists(work) && !Directory.EnumerateFileSystemEntries(work).Any())
        {
            Directory.Delete(work);
        }
    }

    /// <summary>Saves what is judged so far: every mutant but those whose verdict is still to be checked.</summary>
    internal static Func<ResultCache, IReadOnlySet<int>, CancellationToken, Task> Checkpoint(IReadOnlyList<Mutant> mutants, Func<IReadOnlyCollection<Mutant>, Func<ResultCache, CancellationToken, Task>> save) =>
        (verdicts, toCheck, token) => save([.. mutants.Where(m => !toCheck.Contains(m.Id))])(verdicts, token);

    /// <summary>The code coverage of a run that tested its mutants; null when it was asked to stop, which must not wait for it.</summary>
    internal static async Task<Dictionary<string, CodeCoverage>?> CoverageOfAsync(CodeCoverageRun run, SchedulerResult? testing, StepReporter steps, CancellationToken cancellationToken)
    {
        if (testing is { Stopped: true })
        {
            return null;
        }

        try
        {
            return await run.ResultAsync(steps, $"mutate.net {Version}", cancellationToken);
        }
        catch (OperationCanceledException) when (testing is not null && cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>What a run does with its report besides writing files: GitHub annotations, and the upload to a dashboard.</summary>
    internal static async Task PublishAsync(MutationReport report, IReadOnlyList<string> reporters, CommandLine commandLine, MutateConfig config, string directory, Func<ReportProject, string, string?> readSource, TextWriter output, TextWriter error, CliHost host, CancellationToken cancellationToken)
    {
        if (reporters.Contains(GitHubReporter.Name))
        {
            GitHubReporter.WriteAnnotations(report, output, host.Variable, host.CurrentDirectory);
        }

        if (reporters.Contains("dashboard"))
        {
            (string? url, string? project, string? version, string? module) = DashboardOptions(commandLine, config);
            await UploadToDashboardAsync(
                url,
                project,
                version,
                module,
                directory,
                report,
                output,
                error,
                readSource,
                host,
                cancellationToken);
        }
    }

    /// <summary>The dashboard that the options or the config name.</summary>
    private static (string? Url, string? Project, string? Version, string? Module) DashboardOptions(CommandLine commandLine, MutateConfig config)
    {
        DashboardConfig dashboard = config.Dashboard ?? new DashboardConfig();
        return (
            commandLine.Value("--dashboard-url") ?? dashboard.BaseUrl,
            commandLine.Value("--dashboard-project") ?? dashboard.Project,
            commandLine.Value("--dashboard-version") ?? dashboard.Version,
            commandLine.Value("--dashboard-module") ?? dashboard.Module);
    }

    private static readonly string[] s_razorExtensions = [".razor", ".cshtml"];

    /// <summary>
    /// <c>.razor</c> and <c>.cshtml</c>, those the project's folder has files of: Blazor components, Razor Pages and MVC views,
    /// which a <c>**/*.cs</c> glob would leave out.
    /// </summary>
    internal static string[] RazorExtensions(string project) =>
        [.. s_razorExtensions.Where(extension =>
            Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetFullPath(project))!, "*" + extension, new EnumerationOptions { RecurseSubdirectories = true }).Any())];

    /// <summary>How many times <c>--confirm-kills</c> runs the killing tests on the original code unless told otherwise.</summary>
    internal const int DefaultConfirmRuns = 2;

    /// <summary>The summary line of <c>--confirm-kills</c>, or null when it did not run.</summary>
    internal static string? ConfirmLine(SchedulerResult testing)
    {
        if (testing.ConfirmedKills == 0 && testing.FlakyTests.Count == 0 && testing.UncheckedKills == 0)
        {
            return null;
        }

        string line = string.Create(CultureInfo.InvariantCulture, $"{testing.ConfirmedKills} kills confirmed on the original code in {testing.ConfirmTime.TotalSeconds:0.0} s");
        if (testing.UncheckedKills > 0)
        {
            line += $"; {testing.UncheckedKills} could not be checked, their tests timed out or crashed without a mutant";
        }

        if (testing.FlakyTests.Count == 0)
        {
            return line + "; no killing test failed without its mutant.";
        }

        return line + $"; {testing.FlakyTests.Count} flaky test(s) also fail without a mutant ({string.Join(", ", testing.FlakyTests.Take(5))}{(testing.FlakyTests.Count > 5 ? ", ..." : "")}): "
            + $"{testing.RetestedKills} mutant(s) tested again without them, {testing.UnconfirmedKills} now survive.";
    }

    /// <summary>The summary lines of <c>--audit</c>; empty when it did not run.</summary>
    internal static string AuditLines(SchedulerResult testing)
    {
        if (testing.Audit is not { } audit)
        {
            return "";
        }

        AuditedMutant[] findings = [.. audit.Findings];
        string[] more = findings.Length > 20 ? [$"  and {findings.Length - 20} more, in the report"] : [];
        return string.Concat(((string[])[$"Audit     {audit.Summary}", .. findings.Take(20).Select(m => "  " + ReportFormats.AuditLine(m)), .. more]).Select(l => l + Environment.NewLine));
    }

    /// <summary>How a Python run collected coverage.</summary>
    internal static string PythonCoverageLine(PythonCoverageMode used, double switchOverhead) => used == PythonCoverageMode.Monitoring
        ? string.Create(CultureInfo.InvariantCulture, $"Python coverage: monitoring; instrumented code ran {switchOverhead:0.00}x the plain time in calibration")
        : "Python coverage: switch";

    /// <summary>The summary line for a run a budget cut short, or null.</summary>
    internal static string? IncompleteLine(SchedulerResult? testing) =>
        testing is { Incomplete: true } ? $"INCOMPLETE {testing.IncompleteReason} The score covers only the mutants that were tested." : null;

    /// <summary>The options a project run and a solution run share, resolved from the command line over the config.</summary>
    internal sealed record RunOptions(
        string OutputDirectory,
        MutationFilter Filter,
        Dictionary<string, string> Properties,
        string[] Reporters,
        MutationThresholds Thresholds,
        SchedulerOptions Scheduler,
        TestFilter? TestFilter,
        long? PropertySeed = PropertyTestInputs.DefaultSeed,
        TestFilter? ArchitectureTests = null)
    {
        /// <summary>How the run is shown live on the dashboard; null when it is not.</summary>
        internal LiveTransport? Live { get; init; }

        /// <summary>
        /// <see cref="SchedulerOptions.TimeoutBase"/>, or 10 seconds when the tests start threads of their own
        /// (CsCheck's SampleParallel) or measure time (Faster) and the user set no limit: with a test host on every
        /// core, such a test takes several times as long as in the coverage pass. It needs no more than that: whatever a limit stops has a
        /// second look, which measures how busy the machine is. A test that drives a browser fails
        /// only once Playwright has waited, so it gets longer than that.
        /// </summary>
        internal TimeSpan TimeoutBase(bool threadedTests, bool browserTests = false)
        {
            if (TimeoutGiven || (!threadedTests && !browserTests))
            {
                return Scheduler.TimeoutBase;
            }

            // At least 45 s, because a version of Playwright that is not known keeps its own 30.
            return !browserTests ? s_threadedTimeoutBase
                : TimeSpan.FromSeconds(Math.Max(45, (PlaywrightTimeout?.TotalSeconds ?? 30) + 15));
        }

        /// <summary>The scheduler's options, with what a run learned since they were read.</summary>
        /// <param name="threadedTests">See <see cref="TimeoutBase"/>.</param>
        /// <param name="cache">The verdicts to start from.</param>
        /// <param name="inScope">Which mutants <c>--since</c> keeps; null for all.</param>
        /// <param name="since">The git ref of <c>--since</c>.</param>
        /// <param name="completion">Where a run cut short is marked.</param>
        /// <param name="component">The project's language, as <see cref="InstalledComponents.ForProject"/> gives it; null for C# and F# projects together.</param>
        /// <param name="browserTests">See <see cref="TimeoutBase"/>.</param>
        /// <param name="checkpoint">See <see cref="SchedulerOptions.Checkpoint"/>.</param>
        /// <param name="inputs">What every verdict depends on, for a language that cannot tell it for each test.</param>
        internal SchedulerOptions ForRun(bool threadedTests, ResultCache? cache, Func<Mutant, IReadOnlyList<TestCoverage>, bool>? inScope, string? since, RunCompletion completion, string? component = null, bool browserTests = false, Func<ResultCache, IReadOnlySet<int>, CancellationToken, Task>? checkpoint = null, SharedInputs? inputs = null) => new()
        {
            Clock = Scheduler.Clock,
            Concurrency = Scheduler.Concurrency,
            TimeoutFactor = Scheduler.TimeoutFactor,
            TimeoutBase = TimeoutBase(threadedTests, browserTests),
            // The long limit is for a busy machine, and the second look measures how busy it is.
            SecondLookBase = browserTests ? null : Scheduler.TimeoutBase,
            HitLimitFactor = Scheduler.HitLimitFactor,
            LoopDetection = Scheduler.LoopDetection,
            MaxMutants = Scheduler.MaxMutants,
            TimeBudget = Scheduler.TimeBudget,
            IgnoreStatic = Scheduler.IgnoreStatic,
            ConfirmKills = Scheduler.ConfirmKills,
            AuditPercent = Scheduler.AuditPercent,
            // The runner for compiled code runs one test at a time and stops at the first that fails.
            MaxTestStages = component is "wasm" or "native" or "llvm" ? 1 : Scheduler.MaxTestStages,
            Timings = Scheduler.Timings,
            MaxConcurrency = component is "js" or "wasm" or "native" or "llvm" && Scheduler.MaxConcurrency is { } most
                // A warm Node.js process or browser takes a core and up to a gigabyte, and tests of compiled code hardly
                // ever wait: no more than one per core.
                ? Math.Min(most, Processors)
                : Scheduler.MaxConcurrency,
            // .NET's coverage pass tells how busy its hosts are, but they were still compiling then: the mutants that follow
            // can leave more cores idle.
            AddWhenIdle = true,
            Cache = cache,
            Inputs = inputs,
            Checkpoint = checkpoint,
            InScope = inScope,
            OutOfScopeReason = $"Not changed since {since}, and no earlier result applies.",
            Completion = completion,
        };

        /// <summary>Shares the memory of the machine among the .NET test hosts of the run.</summary>
        internal HostMemory Memory { get; init; } = new();

        /// <summary>The .runsettings files of the test projects.</summary>
        internal RunSettingsSelection RunSettings { get; init; } = new();

        /// <summary>How long Playwright waits by default in the tests; null leaves its own 30 seconds.</summary>
        internal TimeSpan? PlaywrightTimeout { get; init; } = PlaywrightTimeouts.DefaultTimeout;

        /// <summary>Whether the line, branch and method coverage of the original code is measured.</summary>
        internal required bool CodeCoverage { get; init; }

        /// <summary>The logical cores of this machine.</summary>
        internal required int Processors { get; init; }

        /// <summary>Compiles .NET tests ahead of time; null with <c>--no-precompile</c>.</summary>
        internal Precompiler? Precompiler { get; init; }

        /// <summary>Whether the mutated assemblies get guards for loops and recursion; never with <c>--no-guards</c> or without a hit limit.</summary>
        internal bool Guards { get; init; }

        /// <summary>True when <c>--timeout-ms</c> or <c>timeoutMs</c> set the limit.</summary>
        internal bool TimeoutGiven { get; init; }

        private static readonly TimeSpan s_threadedTimeoutBase = TimeSpan.FromSeconds(10);
    }

    /// <summary>Resolves the shared run options; null, with the reason, when one is invalid.</summary>
    /// <summary>
    /// The default number of test hosts. C# (MTP) hosts spend much of each request waiting (on the request round trip,
    /// on test fixtures, on I/O the tests do), so they start at one per logical core, at most 16; other languages start
    /// at half the logical cores. See docs/performance.md.
    /// </summary>
    internal static int DefaultConcurrency(bool csharp, int processors) =>
        csharp ? Math.Min(processors, 16) : Platform.HalfTheCores(processors);

    /// <summary>
    /// How far automatic concurrency may raise the test processes while cores stay idle: three times the logical cores for
    /// C# and F#, whose warm hosts wait most of the time when the tests do I/O, twice for the other languages; at most 24.
    /// </summary>
    internal static int AutoMaxConcurrency(bool csharp, int processors) => Math.Min(processors * (csharp ? 3 : 2), 24);

    // C# and F# projects run on warm MTP hosts, which get one per core and the automatic raise.
    internal static bool IsDotnet(string project) =>
        project.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || project.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase);

    /// <summary><c>--loop-detection</c> or <c>loopDetection</c>; null, with the reason, when it is not one of the three.</summary>
    private static LoopDetection? ParseLoopDetection(CommandLine commandLine, MutateConfig config, out string? error)
    {
        string? option = commandLine.Value("--loop-detection");
        string value = option ?? config.LoopDetection ?? "both";
        LoopDetection? parsed = value.ToLowerInvariant() switch
        {
            "both" => LoopDetection.Both,
            "hit-limit" => LoopDetection.HitLimit,
            "timeout" => LoopDetection.Timeout,
            _ => null,
        };
        error = parsed is null ? $"--loop-detection (\"loopDetection\") must be both, hit-limit or timeout, got '{value}'." : null;

        // Only on the command line: a config file may hold the settings of every choice.
        if (option is not null && parsed == LoopDetection.Timeout && commandLine.Value("--hit-limit-factor") is not null)
        {
            error = "--hit-limit-factor has no effect with --loop-detection timeout; leave one of them out.";
            return null;
        }

        return parsed;
    }

    internal static RunOptions? ParseRunOptions(CommandLine commandLine, MutateConfig config, string baseDirectory, out string? error, int? defaultConcurrency = null, int? autoMaxConcurrency = null, CliHost? host = null)
    {
        error = null;
        host ??= new CliHost();
        string outputDirectory = commandLine.Value("--output") is { } o ? host.FullPath(o)
            : Path.GetFullPath(Path.Combine(baseDirectory, config.Output ?? ".mutate"));

        IEnumerable<string> globs = commandLine.Values("--mutate").Count > 0 ? commandLine.Values("--mutate") : config.Mutate;
        if (MutatePattern.Parse(globs, out error) is not { } files)
        {
            return null;
        }

        MutationFilter filter = files with
        {
            IgnoreMethods = [.. config.IgnoreMethods, .. commandLine.Values("--ignore-method")],
            ExcludeMutators = [.. config.ExcludeMutators, .. commandLine.Values("--exclude-mutator")],
            IncludeMutators = [.. config.IncludeMutators, .. commandLine.Values("--include-mutator")],
            KeepEquivalent = commandLine.Has("--keep-equivalent") || config.KeepEquivalent == true,
            DisabledEquivalentFilters = [.. config.DisableEquivalentFilters, .. commandLine.Values("--disable-equivalent-filter")],
        };

        if ((commandLine.Value("--mutator-profile") ?? config.MutatorProfile) is { } profileText)
        {
            if (MutatorProfiles.Parse(profileText) is not { } profile)
            {
                error = $"--mutator-profile (\"mutatorProfile\") must be {string.Join(", ", MutatorProfiles.Names)}, got '{profileText}'.";
                return null;
            }

            filter = filter with { Profile = profile };
        }

        if ((commandLine.Value("--mutation-level") ?? config.MutationLevel) is { } levelText)
        {
            if (MutationLevels.Parse(levelText) is not { } level)
            {
                error = $"--mutation-level (\"mutationLevel\") must be {string.Join(", ", MutationLevels.Names)}, got '{levelText}'.";
                return null;
            }

            if (commandLine.Value("--mutator-profile") is not null && commandLine.Value("--mutation-level") is not null)
            {
                error = "Give --mutator-profile or --mutation-level, not both.";
                return null;
            }

            // A level on the command line wins over a profile in mutate.json, and the other way round.
            filter = commandLine.Value("--mutator-profile") is not null
                ? filter
                : filter with { Level = level };
        }

        var properties = new Dictionary<string, string>(config.MSBuildProperties, StringComparer.OrdinalIgnoreCase);
        foreach (string property in commandLine.Values("--property"))
        {
            int equals = property.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                error = $"--property needs name=value, got '{property}'.";
                return null;
            }

            properties[property[..equals]] = property[(equals + 1)..];
        }

        IEnumerable<string> reporterValues = commandLine.Values("--reporter").Count > 0 ? commandLine.Values("--reporter") : config.Reporters;
        string[] reporters = [.. reporterValues.SelectMany(v => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Select(v => v.ToLowerInvariant()).Distinct()];
        if (reporters.Length == 0)
        {
            reporters = host.Components.DefaultReporters;
        }

        if (!TryParseLive(commandLine, config, host, out LiveTransport? live, out error))
        {
            return null;
        }

        if (live is not null)
        {
            // The live view ends with a link to the finished report.
            reporters = [.. reporters.Union(["dashboard"])];
        }

        if (reporters.FirstOrDefault(r => r is not ("json" or "html" or "markdown" or "stryker" or "toon" or "pdf" or "dashboard" or GitHubReporter.Name)) is { } unknownReporter)
        {
            error = $"Unknown reporter '{unknownReporter}'. Use json, html, markdown, stryker, toon, pdf, github or dashboard.";
            return null;
        }

        if (host.Components.MissingReporterMessage(reporters) is { } missingReporter)
        {
            error = missingReporter;
            return null;
        }

        TestFilter? testFilter = null;
        if ((commandLine.Value("--test-filter") ?? config.TestFilter) is { } filterExpression
            && !TestFilter.TryParse(filterExpression, out testFilter, out string? filterError))
        {
            error = $"{filterError} (--test-filter, or \"testFilter\" in {MutateConfig.FileName})";
            return null;
        }

        if (RunSettingsSelection.Parse(commandLine, config, baseDirectory, host, out error) is not { } runSettings)
        {
            return null;
        }

        long? propertySeed = PropertyTestInputs.DefaultSeed;
        if ((commandLine.Value("--property-seed") ?? config.PropertySeed?.ToString()) is { } seedText)
        {
            if (long.TryParse(seedText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long seed))
            {
                propertySeed = seed;
            }
            else if (string.Equals(seedText, "random", StringComparison.OrdinalIgnoreCase))
            {
                propertySeed = null;
            }
            else
            {
                error = $"--property-seed (\"propertySeed\") must be a whole number or random, got '{seedText}'.";
                return null;
            }
        }

        int playwrightTimeout = ParseInt(commandLine.Value("--playwright-timeout-ms")) ?? config.PlaywrightTimeoutMs ?? (int)PlaywrightTimeouts.DefaultTimeout.TotalMilliseconds;
        if (playwrightTimeout < 0)
        {
            error = "--playwright-timeout-ms (\"playwrightTimeoutMs\") must be at least 0.";
            return null;
        }

        TestFilter? architectureTests = null;
        if ((commandLine.Value("--architecture-tests") ?? config.ArchitectureTests) is { } architectureExpression
            && !TestFilter.TryParse(architectureExpression, out architectureTests, out string? architectureError))
        {
            error = $"{architectureError} (--architecture-tests, or \"architectureTests\" in {MutateConfig.FileName})";
            return null;
        }

        if (ResolveThresholds(commandLine, config, out error) is not { } thresholds)
        {
            return null;
        }

        if (ParseLoopDetection(commandLine, config, out error) is not { } loopDetection)
        {
            return null;
        }

        TimeSpan? timeBudget = null;
        if ((commandLine.Value("--time-budget") ?? config.TimeBudget) is { } budgetText)
        {
            if (!MutantBudget.TryParseDuration(budgetText, out TimeSpan parsed))
            {
                error = $"--time-budget (\"timeBudget\") must be a duration above zero such as 90s, 5m, 1h30m or a number of seconds, got '{budgetText}'.";
                return null;
            }

            timeBudget = parsed;
        }

        var schedulerOptions = new SchedulerOptions
        {
            Clock = host.Time,
            Concurrency = ParseInt(commandLine.Value("--concurrency")) ?? config.Concurrency ?? defaultConcurrency ?? DefaultConcurrency(csharp: false, host.Processors),
            // An explicit --concurrency (or "concurrency") is kept as given.
            MaxConcurrency = commandLine.Value("--concurrency") is null && config.Concurrency is null ? autoMaxConcurrency : null,
            TimeoutFactor = ParseDouble(commandLine.Value("--timeout-factor")) ?? config.TimeoutFactor ?? 1.5,
            TimeoutBase = TimeSpan.FromMilliseconds(ParseInt(commandLine.Value("--timeout-ms")) ?? config.TimeoutMs ?? 5000),
            HitLimitFactor = ParseDouble(commandLine.Value("--hit-limit-factor")) ?? config.HitLimitFactor ?? 100,
            LoopDetection = loopDetection,
            MaxMutants = ParseInt(commandLine.Value("--max-mutants")) ?? config.MaxMutants,
            TimeBudget = timeBudget,
            IgnoreStatic = commandLine.Has("--ignore-static") || config.IgnoreStatic == true,
            ConfirmKills = commandLine.Has("--confirm-kills") || config.ConfirmKills == true || commandLine.Value("--confirm-runs") is not null
                ? ParseInt(commandLine.Value("--confirm-runs")) ?? config.ConfirmRuns ?? DefaultConfirmRuns
                : 0,
            AuditPercent = ParseDouble(commandLine.Value("--audit")) ?? config.Audit ?? 0,
            MaxTestStages = ParseInt(commandLine.Value("--test-stages")) ?? config.TestStages ?? TestStages.DefaultMaxStages,
            Timings = new RunTimings(),
        };
        if (schedulerOptions.MaxTestStages < 1)
        {
            error = "--test-stages (\"testStages\") must be at least 1.";
            return null;
        }

        if (schedulerOptions.ConfirmKills < 0 || (commandLine.Value("--confirm-runs") is not null && schedulerOptions.ConfirmKills < 1))
        {
            error = "--confirm-runs (\"confirmRuns\") must be at least 1.";
            return null;
        }

        if (schedulerOptions.AuditPercent is not (>= 0 and <= 100) || (commandLine.Value("--audit") is not null && schedulerOptions.AuditPercent == 0))
        {
            error = "--audit (\"audit\") must be a percentage above 0, up to 100.";
            return null;
        }

        if (schedulerOptions.MaxMutants is < 1)
        {
            error = "--max-mutants (\"maxMutants\") must be at least 1.";
            return null;
        }

        if (schedulerOptions.Concurrency < 1 || schedulerOptions.TimeoutFactor <= 0 || schedulerOptions.TimeoutBase < TimeSpan.Zero || schedulerOptions.HitLimitFactor < 0)
        {
            error = "--concurrency must be at least 1, --timeout-factor above 0, --timeout-ms and --hit-limit-factor at least 0.";
            return null;
        }

        if (loopDetection == LoopDetection.HitLimit && schedulerOptions.HitLimitFactor == 0)
        {
            error = "--loop-detection hit-limit needs a --hit-limit-factor (\"hitLimitFactor\") above 0.";
            return null;
        }

        return new RunOptions(outputDirectory, filter, properties, reporters, thresholds, schedulerOptions, testFilter, propertySeed, architectureTests)
        {
            RunSettings = runSettings,
            PlaywrightTimeout = playwrightTimeout == 0 ? null : TimeSpan.FromMilliseconds(playwrightTimeout),
            CodeCoverage = !commandLine.Has("--no-code-coverage") && config.CodeCoverage != false,
            Guards = !commandLine.Has("--no-guards") && config.Guards != false && loopDetection != LoopDetection.Timeout && schedulerOptions.HitLimitFactor > 0,
            Precompiler = commandLine.Has("--no-precompile") || config.Precompile == false ? null : new Precompiler(),
            TimeoutGiven = commandLine.Value("--timeout-ms") is not null || config.TimeoutMs is not null,
            Live = live,
            Processors = host.Processors,
        };
    }

    // The command line wins over mutate.json, and that over the environment variable.
    private static bool TryParseLive(CommandLine commandLine, MutateConfig config, CliHost host, out LiveTransport? live, out string? error)
    {
        live = null;
        error = null;
        string name = (commandLine.Value("--dashboard-live-transport") ?? config.Dashboard?.LiveTransport ?? "auto").ToLowerInvariant();
        LiveTransport? transport = name switch
        {
            "auto" or "signalr" => LiveTransport.Auto,
            "websocket" => LiveTransport.WebSocket,
            "http" => LiveTransport.Http,
            _ => null,
        };
        if (transport is null)
        {
            error = $"Unknown live transport '{name}'. Use auto, websocket or http.";
            return false;
        }

        bool on = !commandLine.Has("--no-dashboard-live")
            && (commandLine.Has("--dashboard-live")
                || (config.Dashboard?.Live ?? host.Variable(DashboardReporter.LiveVariable)?.Trim().ToLowerInvariant() is "1" or "true"));
        live = on ? transport : null;
        return true;
    }

    /// <summary>Starts to show the run on the dashboard, or returns null when that is off or something for it is missing.</summary>
    internal static async Task<LiveReporter?> StartLiveAsync(LiveTransport? transport, CommandLine commandLine, MutateConfig config, string directory, DateTimeOffset startedAt, TextWriter error, CliHost host, CancellationToken cancellationToken)
    {
        if (transport is not { } how)
        {
            return null;
        }

        (string? url, string? project, string? version, string? module) = DashboardOptions(commandLine, config);
        (DashboardTarget? target, _) = await DashboardReporter.ResolveAsync(
            url, project, version, module, host.Variable, DashboardReporter.GitIn(directory), cancellationToken);
        string? apiKey = host.Variable(DashboardReporter.ApiKeyVariable);
        if (target is null || string.IsNullOrWhiteSpace(apiKey))
        {
            // The upload at the end says what is missing.
            return null;
        }

        return new LiveReporter(
            new LiveRunStart(Guid.NewGuid().ToString("N"), target.Project, target.Version, target.Module, Version, startedAt),
            host.LiveConnection(target.BaseUrl, apiKey.Trim(), how),
            message => error.WriteLine($"warning: {message}"),
            LiveTimes.Default);
    }

    /// <summary>
    /// <paramref name="filter"/> with the mutators written for the FsCheck, CsCheck and Playwright tests in
    /// <paramref name="testProjects"/>, a line that says so for each group, and whether some of the tests drive a browser.
    /// </summary>
    internal static (MutationFilter Filter, bool BrowserTests) IncludeTestLibraryMutators(MutationFilter filter, IEnumerable<string> testProjects, StepReporter steps)
    {
        IReadOnlyList<TestLibraryMatch> matches = TestLibraryMutators.Detect(testProjects);
        MutationFilter extended = TestLibraryMutators.Include(filter, matches);
        if (!ReferenceEquals(extended, filter))
        {
            foreach (IGrouping<string, (string Library, string Pattern)> group in matches.SelectMany(m => m.Patterns.Select(p => (m.Library, Pattern: p))).GroupBy(m => m.Pattern.Split('.')[0]))
            {
                string[] kinds = [.. group.Select(m => m.Pattern.Split('.')[1]).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
                steps.Line($"{string.Join(" and ", group.Select(m => m.Library).Distinct())} tests found: added the {group.Key}.* mutators for {string.Join(", ", kinds)} (--exclude-mutator {group.Key}.* turns them off).");
            }
        }

        return (extended, TestLibraryMutators.HasBrowserTests(matches));
    }

    /// <summary>Says how long a test project's Playwright tests wait.</summary>
    internal static Action<PlaywrightTimeoutsResult> PlaywrightTimeoutPrinter(StepReporter steps, string testApplication, TimeSpan? timeout) => result =>
    {
        string name = Path.GetFileNameWithoutExtension(testApplication);
        if (result == PlaywrightTimeoutsResult.Shortened)
        {
            steps.Detail(string.Create(CultureInfo.InvariantCulture, $"{name}: Playwright waits {timeout!.Value.TotalSeconds} s by default (--playwright-timeout-ms)"));
        }
        else
        {
            steps.Line($"note: this version of Playwright in {name} is not known, so it waits 30 s by default and killed mutants can take that long.");
        }
    };

    /// <summary>Says what became of the random inputs of a test project's FsCheck and CsCheck tests.</summary>
    internal static Action<PropertyTestInputsResult> PropertyInputsPrinter(StepReporter steps, string testApplication, long? seed) => result =>
    {
        string name = Path.GetFileNameWithoutExtension(testApplication);
        if (result.Fixed.Count > 0)
        {
            steps.Detail(string.Create(CultureInfo.InvariantCulture, $"{name}: {string.Join(" and ", result.Fixed)} inputs come from seed {seed}, the same in every run"));
        }

        foreach (string library in result.Unsupported)
        {
            steps.Line($"note: this version of {library} in {name} is not known, so its tests use random inputs and verdicts may differ between runs.");
        }
    };

    /// <summary>
    /// The language whose settings a run uses, as a component: --language, then that of what the command line names to
    /// mutate, then that of what the settings name, then that of the current folder's project. Null when it cannot be told.
    /// </summary>
    internal static bool TrySelectLanguage(CommandLine commandLine, ConfigFiles files, string currentDirectory, out string? language, out string? error)
    {
        error = null;
        language = files.OnlyLanguage;
        if (commandLine.Value("--language") is { } name)
        {
            string? component = InstalledComponents.ForLanguage(name);
            if (!ConfigFiles.Languages.Any(l => l.Component == component))
            {
                error = $"Unknown language '{name}'. Use {ConfigFiles.LanguageNames}.";
                return false;
            }

            if (language is not null && language != component)
            {
                error = $"{files.Names} has the settings of {ConfigFiles.NameOf(language)}, not of {ConfigFiles.NameOf(component!)}.";
                return false;
            }

            language = component;
        }

        IReadOnlyList<string> projects = commandLine.Values("--project");
        string[] targets = [.. projects.Where(p => !ProjectSelection.IsPattern(p)), .. commandLine.Value("--solution") is { } solution ? [solution] : (string[])[]];
        foreach (string target in targets)
        {
            // A solution has the F# projects in it too.
            string? given = ConfigFiles.LanguageOf(Path.GetFullPath(target, currentDirectory), language);
            if (language is not null && given is not null && given != language && !(language == "fsharp" && SolutionFile.IsSolution(target)))
            {
                error = $"{target} is {ConfigFiles.NameOf(given)}, not {ConfigFiles.NameOf(language)}.";
                return false;
            }
        }

        if (targets.Length > 0 || projects.Count > 0)
        {
            language ??= targets.Length == 1 && projects.Count <= 1 ? ConfigFiles.LanguageOf(Path.GetFullPath(targets[0], currentDirectory)) : null;
            return true;
        }

        if (language is not null)
        {
            return true;
        }

        if (!CompiledKind.All.Any(k => commandLine.Values(k.Option).Count > 0))
        {
            if (files.NamesSeveralProjects)
            {
                return true;
            }

            language = files.TargetLanguages.SingleOrDefault();
        }

        language ??= ConfigFiles.LanguageOf(currentDirectory)
            ?? (Directory.EnumerateFiles(currentDirectory).Count(SolutionFile.IsSolution) == 1 ? "csharp" : null);
        return true;
    }

    /// <summary>
    /// The projects of a run, and the language whose settings it uses: null when they are in several languages, which then
    /// use their own. A run of C# and F# alone uses those of C#, and those of F# for what they say about F# files and tests.
    /// </summary>
    internal static bool TrySelectProjects(CommandLine commandLine, ConfigFiles files, string currentDirectory, ref string? language, out ProjectSelection? selection, out string? error)
    {
        selection = null;
        error = null;
        bool named = commandLine.Values("--project").Count > 0 || commandLine.Value("--solution") is not null;
        MutateConfig config = files.ConfigFor(language);

        // Compiled files are mutated instead of one project's sources.
        bool several = language is null && !named && files.NamesSeveralProjects;
        bool compiledGiven = CompiledKind.All.Any(k => commandLine.Values(k.Option).Count > 0);
        if (several && !compiledGiven && files.NamesCompiledFiles)
        {
            error = $"{files.Names} names projects in several languages, and compiled code (wasm, native, llvm), which is a run of its own. Pick one language with --language.";
            return false;
        }

        if (compiledGiven || (commandLine.Value("--solution") is null && (config.Wasm.Count > 0 || config.Native.Count > 0 || config.Llvm is not null)))
        {
            IReadOnlyList<string> given = commandLine.Values("--project");
            if (given.Count > 1 || given.Any(ProjectSelection.IsPattern) || (given.Count == 0 && config.Projects.Count > 0))
            {
                error = "Compiled code (--wasm, --native, --llvm) is mutated with one --project, the folder with its sources.";
                return false;
            }

            return true;
        }

        selection = several
            ? ProjectSelection.ReadSettings(files, out error)
            : ProjectSelection.Read(commandLine, config, files.BaseDirectory, currentDirectory, out error, language);
        if (error is not null)
        {
            return false;
        }

        if (commandLine.Value("--language") is not null || files.OnlyLanguage is not null)
        {
            // Only that language's projects, also of a solution, which can have both C# and F#.
            selection ??= FindSolution(commandLine, config, files.BaseDirectory, currentDirectory, language) is { } solution ? ProjectSelection.Whole(solution) : null;
            if (selection is null)
            {
                return true;
            }

            if (selection.Only(language!) is not { } only)
            {
                error = $"None of the projects given is {ConfigFiles.NameOf(language!)}.";
                return false;
            }

            selection = only;
        }
        else if (selection is not null)
        {
            string[] languages = [.. selection.Components];
            language = languages.Length == 1 ? languages[0] : selection.Others.Count == 0 ? "csharp" : null;
        }

        return true;
    }

    /// <summary>
    /// The solution to run, or null for a project run: --solution, then "solution" in the config, then --project or
    /// "project" naming a .sln or .slnx; with neither --project nor "project", the current folder's one solution when
    /// the folder has no single project of its own.
    /// </summary>
    internal static string? FindSolution(CommandLine commandLine, MutateConfig config, string baseDirectory, string currentDirectory, string? language = null)
    {
        if (commandLine.Value("--solution") is { } given)
        {
            return Path.GetFullPath(given, currentDirectory);
        }

        string? project = commandLine.Value("--project") is { } p ? Path.GetFullPath(p, currentDirectory)
            : config.Project is { } cp ? Path.GetFullPath(Path.Combine(baseDirectory, cp))
            : null;
        if (project is not null)
        {
            return SolutionFile.IsSolution(project) ? project : null;
        }

        if (config.Solution is { } configured)
        {
            return Path.GetFullPath(Path.Combine(baseDirectory, configured));
        }

        if (language is not (null or "csharp") || FindProject(currentDirectory, language) is not null)
        {
            return null;
        }

        string[] solutions = [.. Directory.EnumerateFiles(currentDirectory).Where(SolutionFile.IsSolution)];
        return solutions.Length == 1 ? solutions[0] : null;
    }

    /// <summary>Writes the report in every requested format and returns the paths written.</summary>
    internal static async Task<List<string>> WriteReportsAsync(MutationReport report, IReadOnlyList<string> reporters, string outputDirectory, MutationThresholds thresholds, Func<ReportProject, string, string?> readSource, Func<string, string?> environment, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(outputDirectory);
        var reportPaths = new List<string>();
        foreach (string reporter in reporters.Where(r => r != "dashboard"))
        {
            if (reporter == GitHubReporter.Name)
            {
                reportPaths.Add(await GitHubReporter.WriteSummaryAsync(report, thresholds, outputDirectory, environment, cancellationToken));
                continue;
            }

            string path = Path.Combine(outputDirectory, reporter switch
            {
                "html" => "mutate-report.html",
                "markdown" => "mutate-report.md",
                "stryker" => StrykerReport.FileName,
                "toon" => ToonReport.FileName,
                "pdf" => PdfReport.FileName,
                _ => "mutate-report.json",
            });
            switch (reporter)
            {
                case "html":
                    await File.WriteAllTextAsync(path, ReportFormats.Html(report, readSource, thresholds), cancellationToken);
                    break;
                case "stryker":
                    using (FileStream stream = File.Create(path))
                    {
                        await StrykerReport.Create(report, thresholds, readSource).WriteAsync(stream, cancellationToken);
                    }

                    break;
                case "toon":
                    await File.WriteAllTextAsync(path, ToonReport.Create(report, thresholds), cancellationToken);
                    break;
                case "pdf":
                    using (FileStream stream = File.Create(path))
                    {
                        PdfReport.Write(report, stream, readSource, thresholds);
                    }

                    break;
                case "markdown":
                    await File.WriteAllTextAsync(path, ReportFormats.Markdown(report, thresholds: thresholds), cancellationToken);
                    break;
                default:
                    using (FileStream stream = File.Create(path))
                    {
                        await report.WriteAsync(stream, cancellationToken);
                    }

                    break;
            }

            reportPaths.Add(path);
        }

        return reportPaths;
    }

    /// <summary>
    /// The thresholds for a run: the command line over mutate.json over Stryker's defaults (high 80, low 60, break 0).
    /// Null, with the reason, when they are out of range or out of order.
    /// </summary>
    internal static MutationThresholds? ResolveThresholds(CommandLine commandLine, MutateConfig config, out string? error)
    {
        var thresholds = new MutationThresholds(
            ParseDouble(commandLine.Value("--threshold-high")) ?? config.Thresholds?.High ?? MutationThresholds.Default.High,
            ParseDouble(commandLine.Value("--threshold-low")) ?? config.Thresholds?.Low ?? MutationThresholds.Default.Low,
            ParseDouble(commandLine.Value("--break-at")) ?? config.Thresholds?.Break ?? MutationThresholds.Default.Break);
        error = thresholds.Validate() is { } reason ? $"{reason} (--threshold-high, --threshold-low, --break-at, or \"thresholds\" in {MutateConfig.FileName})" : null;
        return error is null ? thresholds : null;
    }

    /// <summary>
    /// The incremental file for this run, or null when incremental mode is off. <c>--incremental-file</c> or
    /// <c>incrementalFile</c> turns it on; <c>--no-incremental</c> or <c>"incremental": false</c> turns it off.
    /// A path on the command line is relative to the current folder; one in mutate.json, to the config file.
    /// </summary>
    internal static string? ResolveIncrementalFile(CommandLine commandLine, MutateConfig config, string baseDirectory, CliHost? host = null)
    {
        if (commandLine.Has("--no-incremental"))
        {
            return null;
        }

        if (commandLine.Value("--incremental-file") is { } file)
        {
            return (host ?? new CliHost()).FullPath(file);
        }

        bool on = commandLine.Has("--incremental") || config.Incremental == true || (config.Incremental is null && config.IncrementalFile is not null);
        return on ? Path.GetFullPath(Path.Combine(baseDirectory, config.IncrementalFile ?? IncrementalFileName)) : null;
    }

    /// <summary>The default incremental file name, beside mutate.json (or in the current folder).</summary>
    public const string IncrementalFileName = "mutate-incremental.json";

    /// <summary>
    /// The verdicts this run starts from: the incremental file when it is on (else the local cache, so a first
    /// incremental run on a machine with a cache still reuses), empty with --force, none with --no-result-cache.
    /// </summary>
    private static async Task<ResultCache?> LoadResultCacheAsync(
        CommandLine commandLine,
        string cachePath,
        string? incrementalPath,
        bool force,
        IReadOnlyList<Mutant> mutants,
        string projectDirectory,
        StepReporter steps,
        CliHost host,
        CancellationToken cancellationToken)
    {
        if (commandLine.Has("--no-result-cache"))
        {
            return null;
        }

        if (force)
        {
            steps.Line(incrementalPath is null
                ? "--force: testing every mutant; earlier results are not reused"
                : $"Incremental file: --force, testing every mutant and writing a fresh {host.RelativeToCurrent(incrementalPath)}");
            return ResultCache.Empty();
        }

        if (incrementalPath is null)
        {
            return await ResultCache.LoadAsync(cachePath, cancellationToken);
        }

        ResultCache cache = await ResultCache.LoadAsync(incrementalPath, cancellationToken);
        if (cache.Count == 0 && !File.Exists(incrementalPath))
        {
            cache = await ResultCache.LoadAsync(cachePath, cancellationToken);
            steps.Line($"Incremental file: {host.RelativeToCurrent(incrementalPath)} not found; {(cache.Count > 0 ? $"starting from the local cache ({cache.Count} verdicts)" : "testing every mutant")}; it is written at the end");
            return cache;
        }

        string[] files = [.. mutants.Select(m => m.FilePath).Distinct(StringComparer.Ordinal)];
        int changed = cache.ChangedFiles(files, projectDirectory).Count;
        steps.Line($"Incremental file: {host.RelativeToCurrent(incrementalPath)} has {cache.Count} verdicts; {changed} of {files.Length} mutated files changed since it was written");
        return cache;
    }

    /// <summary>Uploads the report. A failed upload is a warning: it never changes the exit code.</summary>
    internal static async Task UploadToDashboardAsync(
        string? baseUrl,
        string? project,
        string? version,
        string? module,
        string projectDirectory,
        MutationReport report,
        TextWriter output,
        TextWriter error,
        Func<ReportProject, string, string?> readSource,
        CliHost host,
        CancellationToken cancellationToken)
    {
        (DashboardTarget? target, string? problem) = await DashboardReporter.ResolveAsync(
            baseUrl, project, version, module, host.Variable, DashboardReporter.GitIn(projectDirectory), cancellationToken);
        if (target is null)
        {
            error.WriteLine($"warning: dashboard upload skipped: {problem}");
            return;
        }

        string? apiKey = host.Variable(DashboardReporter.ApiKeyVariable);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            error.WriteLine($"warning: dashboard upload skipped: set {DashboardReporter.ApiKeyVariable} to the dashboard's API key.");
            return;
        }

        try
        {
            using HttpClient client = host.Http();
            string? href = await DashboardReporter.UploadAsync(client, target, apiKey.Trim(), report, readSource, cancellationToken);
            output.WriteLine($"Dashboard         {href ?? target.ReportUri.ToString()}");
        }
        catch (Exception ex) when (ex is HttpRequestException or DashboardUploadException or IOException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            error.WriteLine($"warning: dashboard upload to {target.BaseUrl} for {target.Project} {target.Version} failed: {ex.Message}");
        }
    }

    private static IReadOnlyList<string> FindTestProjects(string project, StepReporter steps, TimeProvider time)
    {
        long start = time.GetTimestamp();
        IReadOnlyList<string> found = TestProjects.Find(project, steps.Detail);
        TimeSpan elapsed = time.GetElapsedTime(start);
        steps.Detail(string.Create(CultureInfo.InvariantCulture, $"found {found.Count} test project(s) in {elapsed.TotalSeconds:F1} s"));
        if (elapsed > TimeSpan.FromSeconds(1))
        {
            steps.Line(string.Create(CultureInfo.InvariantCulture, $"Searching for test projects took {elapsed.TotalSeconds:F1} s; list them under \"testProjects\" in {MutateConfig.FileName} to skip it."));
        }

        return found;
    }

    private static List<ITestRunner> MtpRunners(MutationBuildResult result, List<string> testApplications, string outputDirectory, SchedulerOptions options, bool keepWork, TestFilter? commandLineFilter, RunSettingsSelection runSettings, long? propertySeed, TimeSpan? playwrightTimeout, Precompiler? precompiler, bool addGuards, HostMemory memory, bool hitCountsVary, ArchitectureTestSelection architecture, VerdictInputs? inputs, StepReporter steps, CliHost host)
    {
        memory.Limited = LittleMemoryPrinter(steps);
        // Sandboxes a crashed or killed run left behind: each is a copy of a test output.
        TestSandbox.TryDeleteDirectory(Path.Combine(outputDirectory, "work"));
        int mutantCount = result.LastMutantId;
        LoopGuards? guards = addGuards ? new LoopGuards(mutantCount) : null;
        IReadOnlyDictionary<int, string> mutantFiles = VerdictInputs.FilesOf([result]);
        var runners = new List<ITestRunner>();
        for (int i = 0; i < testApplications.Count; i++)
        {
            RunSettings? settings = runSettings.For(testApplications[i]);
            TestFilter? testFilter = runSettings.Filter(commandLineFilter, testApplications[i]);
            Task<ITestDependencies?>? dependencies = inputs?.OfApplication(testApplications[i]);
            runners.Add(host.DotnetRunner(new MtpTestRunnerOptions
            {
                TestApplicationPath = testApplications[i],
                MutatedAssemblyPath = result.ArtifactPath!,
                MutantCount = mutantCount,
                WorkingDirectory = Path.Combine(outputDirectory, "work", i.ToString(CultureInfo.InvariantCulture)),
                Concurrency = options.Concurrency,
                MaxConcurrency = options.MaxConcurrency,
                Dependencies = dependencies,
                MutantFiles = mutantFiles,
                KeepWorkingDirectory = keepWork,
                TestFilter = testFilter,
                RunSettings = settings,
                PropertySeed = propertySeed,
                HitCountsVary = hitCountsVary,
                Precompiler = precompiler,
                Guards = guards,
                Memory = memory,
                PlaywrightTimeout = playwrightTimeout,
                PlaywrightTimeoutSet = PlaywrightTimeoutPrinter(steps, testApplications[i], playwrightTimeout),
                PropertyInputsFixed = PropertyInputsPrinter(steps, testApplications[i], propertySeed),
                LeaveOut = architecture.For(testApplications[i]),
                CoverageProgress = CoverageProgressPrinter(steps, testFilter is null ? null : RunSettingsSelection.DescribeFilter(commandLineFilter, settings, withExpression: false), host.Time),
                Timings = options.Timings,
            }));
            if (architecture.RunnerFor(testApplications[i], [result], Path.Combine(outputDirectory, "work", i.ToString(CultureInfo.InvariantCulture) + "-architecture"), options, keepWork, testFilter, dependencies, settings, host) is { } architectureRunner)
            {
                runners.Add(architectureRunner);
            }
        }

        return runners;
    }

    private static JavaScriptTestRunnerOptions JavaScriptOptions(JavaScriptLanguageModule module, string directory, int? expectedMutants, MutationFilter filter, string? testRunner, string? testCommand, CommandLine commandLine, MutateConfig config, SchedulerOptions options, CliHost host) =>
        new()
        {
            Engine = module.Engine,
            ProjectDirectory = directory,
            Filter = filter,
            ExpectedMutants = expectedMutants,
            Runner = testRunner,
            RunnerProblem = runner => host.Components.MissingMessage(InstalledComponents.ForJavaScriptRunner(runner)),
            RunnerConfig = commandLine.Value("--test-runner-config") ?? config.TestRunnerConfig,
            Command = testCommand,
            TestFiles = commandLine.Values("--test-files") is { Count: > 0 } files ? files : config.TestFiles,
            // One value may hold several options, as they are written on a command line.
            NodeArguments =
            [
                .. (commandLine.Values("--test-node-args") is { Count: > 0 } arguments ? arguments : config.TestNodeArgs)
                    .SelectMany(value => value.Split(' ', StringSplitOptions.RemoveEmptyEntries)),
            ],
            Concurrency = options.Concurrency,
            MaxConcurrency = options.MaxConcurrency,
        };

    private static async Task<SchedulerResult> TestMutantsAsync(
        MutationBuildResult result,
        IReadOnlyList<ITestRunner> runners,
        SchedulerOptions options,
        StepReporter steps,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        await using var runner = new CompositeTestRunner(runners);
        await using CancellationTokenRegistration stopping = SayWhenStopping(steps, cancellationToken);
        int pending = result.Mutants.Count(m => m.Status == MutantStatus.Pending);
        Action<SchedulerProgress> print = MutantProgressPrinter(steps, options.Concurrency, time);
        var progress = new SyncProgress<SchedulerProgress>(p =>
        {
            print(p);
            steps.Live?.Report(p);
        });

        // The first heartbeat lines before any "tested" line are the baseline and coverage run.
        return await steps.StepAsync(
            $"mutate.net {Version}: testing {pending} mutants with {options.Concurrency} host(s) per test project{(options.MaxConcurrency is { } most ? $" (up to {most} when the cores stay idle)" : "")}",
            () => MutantScheduler.RunAsync(result.Mutants, runner, options, progress, cancellationToken),
            cancellationToken);
    }

    /// <summary>Says, once a run is asked to stop, that it still finishes what it is at.</summary>
    internal static CancellationTokenRegistration SayWhenStopping(StepReporter steps, CancellationToken cancellationToken) =>
        cancellationToken.Register(() => steps.Line("Stopping. The verdicts so far are kept; ask again to end at once."));

    /// <summary>Says when memory, not the cores, decides how many test hosts run.</summary>
    internal static Action<int> LittleMemoryPrinter(StepReporter steps) => hosts =>
        steps.Line(string.Create(CultureInfo.InvariantCulture, $"  memory is short: no more than {hosts} test host(s) at once for now, so the run takes longer"));

    /// <summary>Prints the mutants tested so far, and the hosts that automatic concurrency adds.</summary>
    internal static Action<SchedulerProgress> MutantProgressPrinter(StepReporter steps, int concurrency, TimeProvider time)
    {
        var throttle = new ProgressThrottle(time);
        Action<SchedulerProgress> afterwards = AfterwardsPrinter(steps, time);
        long mutantsStart = 0;
        return p =>
        {
            if (p.Auditing)
            {
                steps.Line(AuditStarts);
            }
            else if (p.Pausing is { } pausing)
            {
                if (p.Last is null)
                {
                    steps.Line(PausedLookStarts(pausing));
                }
            }
            else if (p.SecondLook is not null || p.InDoubt is not null)
            {
                afterwards(p);
            }
            else if (p.Last is null)
            {
                if (p.BusyCores is null)
                {
                    // The coverage pass is over; the time left is estimated from here.
                    mutantsStart = time.GetTimestamp();
                }

                if (AutoConcurrencyLine(p, concurrency) is { } line)
                {
                    steps.Line(line);
                }
            }
            else if (throttle.ShouldShow(p.Done, p.Total))
            {
                steps.Line($"  {MutantProgressLine(p.Done, p.Total, time.GetElapsedTime(mutantsStart))}");
            }
        };
    }

    /// <summary>
    /// Prints how far the work after the last mutant is: the second look, and the verdicts in doubt. Tests that wait for a time limit can make
    /// it as long as the rest of the run.
    /// </summary>
    internal static Action<SchedulerProgress> AfterwardsPrinter(StepReporter steps, TimeProvider time)
    {
        var throttle = new ProgressThrottle(time);
        long start = 0;
        int judged = 0;
        return p =>
        {
            if (p.InDoubt is { } inDoubt)
            {
                if (p.Last is null)
                {
                    (throttle, start, judged) = (new ProgressThrottle(time), time.GetTimestamp(), 0);
                    steps.Line(InDoubtStarts(inDoubt));
                }
                else if (throttle.ShouldShow(++judged, inDoubt))
                {
                    steps.Line($"  in doubt: {MutantProgressLine(judged, inDoubt, time.GetElapsedTime(start))}");
                }

                return;
            }

            if (p.SecondLook is not { } stopped || p.Last is not null)
            {
                return;
            }

            if (p.LookedAgain is not { } again)
            {
                (throttle, start) = (new ProgressThrottle(time), time.GetTimestamp());
                steps.Line(SecondLookStarts(stopped));
            }
            else if (throttle.ShouldShow(again, stopped))
            {
                steps.Line($"  second look: {MutantProgressLine(again, stopped, time.GetElapsedTime(start))}");
            }
        };
    }

    /// <summary>What a run says when it judges verdicts in doubt again.</summary>
    internal static string InDoubtStarts(int inDoubt) =>
        $"  in doubt: testing {inDoubt} {(inDoubt == 1 ? "mutant" : "mutants")} again, because the test process they ran in broke, was stopped later or kept what other tests had set";

    /// <summary>What a run says when its second look begins.</summary>
    internal static string SecondLookStarts(int stopped) =>
        $"  second look: testing {stopped} {(stopped == 1 ? "mutant" : "mutants")} that a limit stopped again, with higher limits";

    /// <summary>What a run says when it tests survivors once more with pauses.</summary>
    internal static string PausedLookStarts(int survivors) =>
        $"  threads: testing {survivors} {(survivors == 1 ? "survivor" : "survivors")} again, with pauses where threads can meet";

    /// <summary>The summary's line on the second look; empty when no limit stopped a mutant.</summary>
    internal static string SecondLookLine(SchedulerResult testing) =>
        testing.SecondLook is { } look ? $"Stopped   {ReportFormats.SecondLookLine(look)}{Environment.NewLine}" : "";

    /// <summary>What a run says when its audit begins.</summary>
    internal const string AuditStarts = "  auditing: testing a share of the mutants again, every test in a fresh process";

    /// <summary>The line that says automatic concurrency raised the hosts, or null when it did not.</summary>
    internal static string? AutoConcurrencyLine(SchedulerProgress start, int configured) =>
        start.BusyCores is { } busy
            ? string.Create(CultureInfo.InvariantCulture, $"  {busy * 100:F0}% of the cores were busy: running {start.Concurrency} at once from here on (--concurrency fixes the number)")
        : start.Concurrency > configured && start.HostCpuUtilization is { } used
            ? string.Create(CultureInfo.InvariantCulture, $"  the hosts kept {used * 100:F0}% of the cores busy in the coverage pass: running {start.Concurrency} at once instead of {configured} (--concurrency fixes the number)")
            : null;

    /// <summary>"1200/4000 mutants tested (30%), 2m10s elapsed, about 5m03s left".</summary>
    internal static string MutantProgressLine(int done, int total, TimeSpan elapsed)
    {
        string line = string.Create(CultureInfo.InvariantCulture, $"{done}/{total} mutants tested ({done * 100 / Math.Max(1, total)}%), {Duration(elapsed)} elapsed");
        if (done > 0 && done < total)
        {
            line += ", about " + Duration(TimeSpan.FromTicks(elapsed.Ticks / done * (total - done))) + " left";
        }

        return line;
    }

    private static string Duration(TimeSpan span) =>
        span.TotalHours >= 1 ? string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalHours}h{span.Minutes:00}m")
        : span.TotalMinutes >= 1 ? string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalMinutes}m{span.Seconds:00}s")
        : string.Create(CultureInfo.InvariantCulture, $"{span.TotalSeconds:0}s");

    /// <summary>Prints the coverage pass's progress: how many tests the filter chose, then tests run so far.</summary>
    internal static Action<CoverageProgress> CoverageProgressPrinter(StepReporter steps, string? filter, TimeProvider time)
    {
        var throttle = new ProgressThrottle(time);
        var gate = new Lock();
        long start = time.GetTimestamp();
        return p =>
        {
            lock (gate)
            {
                if (p.Done == 0)
                {
                    steps.Line(filter is null
                        ? $"  {p.Source}: {p.Total} tests; coverage pass"
                        : $"  {p.Source}: {filter} selected {p.Total} of {p.Discovered} tests; coverage pass");
                }
                else if (throttle.ShouldShow(p.Done, p.Total))
                {
                    steps.Line(string.Create(CultureInfo.InvariantCulture, $"  {p.Source}: coverage {p.Done}/{p.Total} tests ({p.Done * 100 / Math.Max(1, p.Total)}%), {Duration(time.GetElapsedTime(start))} elapsed"));
                }
            }
        };
    }

    /// <summary>Lets a progress line through every 10% or every 15 seconds, and once at the end, so a long phase never looks stuck.</summary>
    private sealed class ProgressThrottle(TimeProvider time)
    {
        private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(15);
        private int _lastPercent;
        private long _lastTime = time.GetTimestamp();

        public bool ShouldShow(int done, int total)
        {
            int percent = done * 100 / Math.Max(1, total);
            bool ends = done == total && _lastPercent < 100;
            if (!ends && percent < _lastPercent + 10 && time.GetElapsedTime(_lastTime) < s_interval)
            {
                return false;
            }

            _lastPercent = percent;
            _lastTime = time.GetTimestamp();
            return true;
        }
    }

    private static int? ParseInt(string? value) =>
        value is null ? null : int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : -1;

    private static double? ParseDouble(string? value) =>
        value is null ? null : double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : -1;

    /// <summary>Reports on the calling thread, under a lock, instead of posting to a synchronization context.</summary>
    internal sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        private readonly Lock _lock = new();

        public void Report(T value)
        {
            lock (_lock)
            {
                handler(value);
            }
        }
    }

    /// <summary>Reads a report file from disk, or from the build when it is not on disk (source-generator output).</summary>
    internal static Func<ReportProject, string, string?> ReadSourceOf(MutationBuildResult result) =>
        (project, file) => result.SourceTexts.TryGetValue(file, out string? text) ? text : ReadSource(project, file);

    internal static IlMutationMode? ParseIlMode(string value) => value switch
    {
        "off" or "none" or "false" => IlMutationMode.Off,
        "generated" or "gen" => IlMutationMode.Generated,
        "all" => IlMutationMode.All,
        _ => null,
    };

    internal static BytecodeMutationMode? ParseBytecodeMode(string value) => value switch
    {
        "off" or "none" or "false" => BytecodeMutationMode.Off,
        "generated" or "gen" => BytecodeMutationMode.Generated,
        "all" => BytecodeMutationMode.All,
        _ => null,
    };

    internal static string? ReadSource(ReportProject project, string file)
    {
        string path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(project.Path)!, file));
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    internal static string TimingLine(string phase, TimeSpan duration, ResourceUse? use) =>
        use is { } u
            ? string.Create(CultureInfo.InvariantCulture, $"  {phase,-12} {duration.TotalMilliseconds,8:F0} ms   cpu {u.CpuTime.TotalMilliseconds,8:F0} ms   alloc {u.AllocatedBytes / 1048576.0,8:F1} MB")
            : string.Create(CultureInfo.InvariantCulture, $"  {phase,-12} {duration.TotalMilliseconds,8:F0} ms");

    private static void WriteSummary(TextWriter output, MutationBuildResult result, MutationReport report, MutationThresholds thresholds, IReadOnlyList<string> reportPaths, SchedulerResult? testing, TimeSpan elapsed)
    {
        var text = new System.Text.StringBuilder();
        MutationScore score = report.Score;
        text.AppendLine(CultureInfo.InvariantCulture, $"Project   {result.ProjectName}");
        if (testing is null)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Mutants   {score.Total} placed (not counted: {score.CompileError} compile errors, {score.Ignored} ignored)");
        }
        else
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Tests     {testing.Tests}, {testing.Tested} mutants tested, {testing.Reused} reused from earlier runs{(testing.OutOfScope > 0 ? $", {testing.OutOfScope} unchanged and skipped" : "")}");
            if (CliApp.IncompleteLine(testing) is { } incomplete)
            {
                text.AppendLine(incomplete);
            }
            if (ReportFormats.StaticLine(result.Mutants) is { } statics)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"Static    {statics}");
            }

            text.Append(SecondLookLine(testing));
            if (ConfirmLine(testing) is { } confirm)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"Confirmed {confirm}");
            }

            text.Append(AuditLines(testing));

            text.AppendLine();
            IEnumerable<Mutant> survivors = result.Mutants.Where(RunRecord.IsShown).OrderByDescending(m => m.Severity == SurvivorSeverity.Error).ThenBy(m => m.FilePath, StringComparer.Ordinal).ThenBy(m => m.Location.StartLine);
            if (survivors.Any())
            {
                text.AppendLine("Survived:");
                foreach (Mutant mutant in survivors.Take(20))
                {
                    text.AppendLine(CultureInfo.InvariantCulture, $"  {mutant.FilePath}:{mutant.Location.StartLine}  {mutant.OriginalText} -> {mutant.ReplacementText}  ({mutant.MutatorId}){ReportFormats.SeverityNote(mutant)}");
                }

                if (survivors.Skip(20).Any())
                {
                    text.AppendLine(CultureInfo.InvariantCulture, $"  and {survivors.Count() - 20} more, in the report");
                }

                text.AppendLine();
            }
        }
        if (result.EquivalentMutants.Count > 0)
        {
            text.AppendLine(EquivalentLine(result.EquivalentMutants));
        }

        text.AppendLine();
        text.AppendLine("By group:");
        foreach (var group in result.Mutants.GroupBy(m => m.MutatorId.Split('.')[0]).OrderByDescending(g => g.Count()))
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  {group.Key,-12} {group.Count(),6}");
        }

        text.AppendLine();
        text.AppendLine("Timings:");
        foreach (PhaseSample phase in result.Timings.Samples)
        {
            text.AppendLine(TimingLine(phase.Name, phase.Duration, phase.Use));
        }

        if (testing is not null)
        {
            text.AppendLine(TimingLine("coverage", testing.CoverageTime, testing.CoverageUse));
            text.AppendLine(TimingLine("mutants", testing.MutantTime, testing.MutantUse));
        }

        text.AppendLine(TimingLine("total", elapsed, ResourceUse.Now()));
        using (var self = System.Diagnostics.Process.GetCurrentProcess())
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  Tool process: peak working set {self.PeakWorkingSet64 / 1048576.0:F1} MB, GC collections {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)} (gen 0/1/2). CPU and allocations are the tool's own; test hosts and Node.js are separate processes.");
        }
        text.AppendLine();
        if (result.ArtifactPath is not null)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"{(result.Language == "csharp" ? "Mutated assembly" : "Mutated project "),-16}  {result.ArtifactPath}");
        }

        foreach (string reportPath in reportPaths)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Report            {reportPath}");
        }

        if (testing is not null)
        {
            // Last, so the verdict is what a run ends on.
            text.AppendLine();
            text.Append(ScoreLines(score, thresholds));
        }

        text.Append(CoverageLine(report.Coverage));
        output.Write(text.ToString());
    }

    /// <summary>"N equivalent mutants filtered (by filter)", for the summary.</summary>
    internal static string EquivalentLine(IReadOnlyCollection<EquivalentMutant> equivalent) =>
        $"{equivalent.Count} equivalent mutant{(equivalent.Count == 1 ? "" : "s")} filtered ("
        + string.Join(", ", equivalent.GroupBy(e => e.FilterId).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => string.Create(CultureInfo.InvariantCulture, $"{g.Key["equivalent.".Length..]} {g.Count()}")))
        + "); --keep-equivalent keeps them";

    /// <summary>The verbose listing of the equivalent mutants, one per line.</summary>
    internal static IEnumerable<string> EquivalentDetails(IEnumerable<EquivalentMutant> equivalent, string prefix = "") =>
        equivalent.Select(e => $"equivalent: {prefix}{e.FilePath}:{e.Line}  {e.OriginalText} -> {e.ReplacementText}  ({e.MutatorId}, {e.FilterId})");

    /// <summary>The end-of-run score: the outcomes as shares of the mutants, what is not counted, the score and its verdict, and the thresholds.</summary>
    internal static string ScoreLines(MutationScore score, MutationThresholds thresholds)
    {
        var text = new System.Text.StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Mutants   {score.Total}: {ReportFormats.Breakdown(score)}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Not counted as mutants: {ReportFormats.NotCountedLine(score)}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Score     {Percent(score.Score)} {ReportFormats.Verdict(score.Score, thresholds)} (covered code: {Percent(score.CoveredScore)})");
        text.AppendLine(CultureInfo.InvariantCulture, $"Threshold {ReportFormats.ThresholdsText(thresholds)}: {(thresholds.Breaks(score.Score) ? "failed" : "passed")}{ReportFormats.UnconfirmedNote(score)}");
        return text.ToString();
    }

    /// <summary>The line with the code coverage; empty when nobody asked for it.</summary>
    internal static string CoverageLine(ReportCoverage? coverage) => coverage is null ? ""
        : $"Code coverage: {(coverage.Measured ? coverage.Text() : "not measured")}{(coverage.Note is { } note ? $" ({note.TrimEnd('.')})" : "")}{Environment.NewLine}";

    internal static string Percent(double? value) => value is null ? "n/a" : value.Value.ToString("0.0", CultureInfo.InvariantCulture) + "%";

    /// <summary>
    /// The project in a folder: its only .csproj, else its only .fsproj, else a pom.xml, build.gradle, build.gradle.kts,
    /// composer.json, package.json, Cargo.toml, go.mod, pyproject.toml, setup.py or CMakeLists.txt; null when there is none, or more than one .csproj or .fsproj.
    /// </summary>
    internal static string? FindProject(string directory, string? language = null)
    {
        foreach (string pattern in (string[])(language switch { null => ["*.csproj", "*.fsproj"], "csharp" => ["*.csproj"], "fsharp" => ["*.fsproj"], _ => [] }))
        {
            if (Directory.GetFiles(directory, pattern) is { Length: > 0 } projects)
            {
                return projects.Length == 1 ? projects[0] : null;
            }
        }

        string[] others =
        [
            // Java and PHP projects often have a package.json for their frontend, and many projects a CMakeLists.txt.
            .. JavaLanguageModule.ProjectFileNames, PhpLanguageModule.ProjectFileName,
            JavaScriptLanguageModule.ProjectFileName, RustLanguageModule.ProjectFileName, GoLanguageModule.ProjectFileName,
            PythonLanguageModule.ProjectFileName, PythonLanguageModule.SetupFileName, CppLanguageModule.ProjectFileName,
        ];
        return others.Where(name => language is null || InstalledComponents.ForProject(name) == language).Select(name => Path.Combine(directory, name)).FirstOrDefault(File.Exists);
    }
}
