using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using MutateNet.Core;
using MutateNet.CSharp;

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

    /// <summary>The tool's version.</summary>
    public static string Version { get; } =
        typeof(CliApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    /// <summary>Runs a command line and returns the exit code.</summary>
    public static async Task<int> RunAsync(string[] args, string commandName, TextWriter output, TextWriter error, CancellationToken cancellationToken)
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
                "list-mutators" => ListMutators(output),
                "init" => await InitAsync(commandLine, output, error, cancellationToken).ConfigureAwait(false),
                _ => await RunMutationAsync(commandLine, output, error, cancellationToken).ConfigureAwait(false),
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            error.WriteLine("Cancelled.");
            return Failure;
        }
    }

    private static string Help(string commandName) => $"""
        mutate.net {Version}: mutation testing for .NET

        Usage: {commandName} [command] [options]

        Commands:
          run              Generate, place and compile mutants for a project (default).
          list-mutators    List every mutator id.
          init             Write a starter {MutateConfig.FileName}.

        Options for run:
          -p, --project <path>          The .csproj to mutate (default: the only .csproj in the current folder).
          -o, --output <dir>            Where the mutated assembly and mutate-report.json go (default: .mutate).
          -m, --mutate <glob>           Files to mutate, relative to the project; prefix with ! to exclude. Repeatable.
              --exclude-mutator <id>    Skip a mutator id or group (arith.*). Repeatable.
              --property <name=value>   MSBuild property used to load the project. Repeatable.
          -c, --config <file>           Config file (default: {MutateConfig.FileName} if present).
              --no-cache                Load the project through MSBuild even when cached compiler inputs are valid.

        Other options:
          -h, --help                    Show this help.
              --version                 Show the version.

        Milestone 1 builds the mutated assembly; running tests against each mutant arrives in milestone 2.

        """;

    private static int ListMutators(TextWriter output)
    {
        int width = MutationEngine.Mutators.Max(m => m.Id.Length);
        foreach (MutatorDescriptor descriptor in MutationEngine.Mutators)
        {
            output.WriteLine($"{descriptor.Id.PadRight(width)}  {descriptor.Description}");
        }

        return Success;
    }

    private static async Task<int> InitAsync(CommandLine commandLine, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        string path = Path.GetFullPath(commandLine.Value("--config") ?? MutateConfig.FileName);
        if (File.Exists(path) && !commandLine.Has("--force"))
        {
            error.WriteLine($"{path} already exists. Use --force to overwrite it.");
            return Failure;
        }

        string? project = commandLine.Value("--project") ?? FindProject(Path.GetDirectoryName(path)!, out _);
        var config = new MutateConfig
        {
            Schema = "https://raw.githubusercontent.com/rafsanulhasan/mutate.net/main/schema/mutate.schema.json",
            Project = project is null ? null : Path.GetRelativePath(Path.GetDirectoryName(path)!, project),
            Output = ".mutate",
            Mutate = ["**/*.cs"],
        };
        await config.WriteAsync(path, cancellationToken).ConfigureAwait(false);
        output.WriteLine($"Wrote {path}");
        return Success;
    }

    private static async Task<int> RunMutationAsync(CommandLine commandLine, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        DateTimeOffset startedAt = DateTimeOffset.UtcNow;
        long start = Stopwatch.GetTimestamp();

        // Config file first, command line on top.
        string? configPath = commandLine.Value("--config") ?? (File.Exists(MutateConfig.FileName) ? MutateConfig.FileName : null);
        MutateConfig config = configPath is null ? new MutateConfig() : await MutateConfig.ReadAsync(configPath, cancellationToken).ConfigureAwait(false);
        string baseDirectory = configPath is null ? Directory.GetCurrentDirectory() : Path.GetDirectoryName(Path.GetFullPath(configPath))!;

        string? project = commandLine.Value("--project") is { } p ? Path.GetFullPath(p)
            : config.Project is { } cp ? Path.GetFullPath(Path.Combine(baseDirectory, cp))
            : FindProject(Directory.GetCurrentDirectory(), out string? findError);
        if (project is null || !File.Exists(project))
        {
            error.WriteLine(project is null ? "No project given and none found. Use --project <path>." : $"Project not found: {project}");
            return UsageError;
        }

        string outputDirectory = commandLine.Value("--output") is { } o ? Path.GetFullPath(o)
            : Path.GetFullPath(Path.Combine(baseDirectory, config.Output ?? ".mutate"));

        IEnumerable<string> globs = commandLine.Values("--mutate").Count > 0 ? commandLine.Values("--mutate") : config.Mutate;
        var filter = new MutationFilter
        {
            IncludeFiles = [.. globs.Where(g => !g.StartsWith('!'))],
            ExcludeFiles = [.. globs.Where(g => g.StartsWith('!')).Select(g => g[1..])],
            ExcludeMutators = [.. config.ExcludeMutators, .. commandLine.Values("--exclude-mutator")],
        };

        var properties = new Dictionary<string, string>(config.MSBuildProperties, StringComparer.OrdinalIgnoreCase);
        foreach (string property in commandLine.Values("--property"))
        {
            int equals = property.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                error.WriteLine($"--property needs name=value, got '{property}'.");
                return UsageError;
            }

            properties[property[..equals]] = property[(equals + 1)..];
        }

        output.WriteLine($"mutate.net {Version}: loading {Path.GetFileName(project)}");
        var module = new CSharpLanguageModule { MSBuildProperties = properties, UseInputsCache = !commandLine.Has("--no-cache") };
        MutationBuildResult result = await module.BuildAsync(new MutationBuildRequest(project, outputDirectory, filter), cancellationToken).ConfigureAwait(false);

        MutationReport report = MutationReport.Create(Version, startedAt, DateTimeOffset.UtcNow, [result]);
        Directory.CreateDirectory(outputDirectory);
        string reportPath = Path.Combine(outputDirectory, "mutate-report.json");
        await using (FileStream stream = File.Create(reportPath))
        {
            await report.WriteAsync(stream, cancellationToken).ConfigureAwait(false);
        }

        WriteSummary(output, result, report, reportPath, Stopwatch.GetElapsedTime(start));

        if (result.Errors.Count > 0)
        {
            foreach (string message in result.Errors.Take(20))
            {
                error.WriteLine(message);
            }

            return Failure;
        }

        return Success;
    }

    private static void WriteSummary(TextWriter output, MutationBuildResult result, MutationReport report, string reportPath, TimeSpan elapsed)
    {
        var text = new System.Text.StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Project   {result.ProjectName}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Mutants   {report.Score.Total} ({report.Score.Pending} placed, {report.Score.CompileError} compile errors, {report.Score.Ignored} ignored)");
        text.AppendLine();
        text.AppendLine("By group:");
        foreach (var group in result.Mutants.GroupBy(m => m.MutatorId.Split('.')[0]).OrderByDescending(g => g.Count()))
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  {group.Key,-12} {group.Count(),6}");
        }

        text.AppendLine();
        text.AppendLine("Timings:");
        foreach (var (phase, duration) in result.Timings.Phases)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  {phase,-12} {duration.TotalMilliseconds,8:F0} ms");
        }

        text.AppendLine(CultureInfo.InvariantCulture, $"  {"total",-12} {elapsed.TotalMilliseconds,8:F0} ms");
        text.AppendLine();
        if (result.ArtifactPath is not null)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Mutated assembly  {result.ArtifactPath}");
        }

        text.AppendLine(CultureInfo.InvariantCulture, $"Report            {reportPath}");
        output.Write(text.ToString());
    }

    private static string? FindProject(string directory, out string? problem)
    {
        string[] projects = Directory.GetFiles(directory, "*.csproj");
        problem = projects.Length switch
        {
            0 => "No .csproj in the current folder.",
            > 1 => "More than one .csproj in the current folder; pick one with --project.",
            _ => null,
        };
        return projects.Length == 1 ? projects[0] : null;
    }
}
