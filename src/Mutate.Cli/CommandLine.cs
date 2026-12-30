namespace MutateNet.Cli;

/// <summary>
/// A small, allocation-light argument parser. The command set is tiny, and a hand-written parser keeps
/// start-up fast and trimming/AOT-friendly.
/// </summary>
internal sealed class CommandLine
{
    private readonly Dictionary<string, List<string>> _options = new(StringComparer.Ordinal);
    private readonly HashSet<string> _flags = new(StringComparer.Ordinal);

    public string Command { get; private set; } = "run";

    public List<string> Positionals { get; } = [];

    public List<string> Errors { get; } = [];

    /// <summary>Options that take a value, with their short aliases.</summary>
    private static readonly Dictionary<string, string> s_valueOptions = new(StringComparer.Ordinal)
    {
        ["--project"] = "--project", ["-p"] = "--project",
        ["--wasm"] = "--wasm",
        ["--native"] = "--native",
        ["--llvm"] = "--llvm",
        ["--llvm-program"] = "--llvm-program",
        ["--solution"] = "--solution",
        ["--project-filter"] = "--project-filter",
        ["--output"] = "--output", ["-o"] = "--output",
        ["--mutate"] = "--mutate", ["-m"] = "--mutate",
        ["--exclude-mutator"] = "--exclude-mutator",
        ["--ignore-method"] = "--ignore-method",
        ["--include-mutator"] = "--include-mutator",
        ["--disable-equivalent-filter"] = "--disable-equivalent-filter",
        ["--mutator-profile"] = "--mutator-profile",
        ["--mutation-level"] = "--mutation-level",
        ["--il"] = "--il",
        ["--bytecode"] = "--bytecode",
        ["--property"] = "--property",
        ["--framework"] = "--framework",
        ["--config"] = "--config", ["-c"] = "--config", ["--config-file"] = "--config", ["-f"] = "--config",
        ["--test-project"] = "--test-project", ["-t"] = "--test-project",
        ["--concurrency"] = "--concurrency",
        ["--timeout-factor"] = "--timeout-factor",
        ["--timeout-ms"] = "--timeout-ms",
        ["--loop-detection"] = "--loop-detection",
        ["--hit-limit-factor"] = "--hit-limit-factor",
        ["--max-mutants"] = "--max-mutants",
        ["--confirm-runs"] = "--confirm-runs",
        ["--audit"] = "--audit",
        ["--time-budget"] = "--time-budget",
        ["--test-stages"] = "--test-stages",
        ["--since"] = "--since",
        ["--property-seed"] = "--property-seed",
        ["--playwright-timeout-ms"] = "--playwright-timeout-ms",
        ["--test-filter"] = "--test-filter", ["--test-case-filter"] = "--test-filter",
        ["--runsettings"] = "--runsettings", ["--settings"] = "--runsettings",
        ["--architecture-tests"] = "--architecture-tests",
        ["--incremental-file"] = "--incremental-file",
        ["--reporter"] = "--reporter", ["-r"] = "--reporter",
        ["--language"] = "--language",
        ["--test-runner"] = "--test-runner",
        ["--test-runner-config"] = "--test-runner-config",
        ["--test-command"] = "--test-command",
        ["--test-files"] = "--test-files",
        ["--test-node-args"] = "--test-node-args",
        ["--js-engine"] = "--js-engine",
        ["--checker"] = "--checker",
        ["--python-coverage"] = "--python-coverage",
        ["--source"] = "--source", ["-s"] = "--source",
        ["--target"] = "--target",
        ["--base-path"] = "--base-path",
        ["--threshold-high"] = "--threshold-high",
        ["--threshold-low"] = "--threshold-low",
        ["--break-at"] = "--break-at", ["-b"] = "--break-at",
        ["--dashboard-url"] = "--dashboard-url",
        ["--dashboard-project"] = "--dashboard-project",
        ["--dashboard-version"] = "--dashboard-version",
        ["--dashboard-module"] = "--dashboard-module",
        ["--dashboard-live-transport"] = "--dashboard-live-transport",
        ["--format"] = "--format",
        ["--report"] = "--report",
        ["--file"] = "--file",
        ["--mutant"] = "--mutant",
        ["--max-suggestions"] = "--max-suggestions",
        ["--model"] = "--model",
    };

    private static readonly Dictionary<string, string> s_flagOptions = new(StringComparer.Ordinal)
    {
        ["--help"] = "--help", ["-h"] = "--help", ["-?"] = "--help",
        ["--version"] = "--version",
        ["--force"] = "--force",
        ["--no-cache"] = "--no-cache",
        ["--no-test"] = "--no-test",
        ["--no-result-cache"] = "--no-result-cache",
        ["--no-guards"] = "--no-guards",
        ["--no-precompile"] = "--no-precompile",
        ["--no-code-coverage"] = "--no-code-coverage",
        ["--ignore-static"] = "--ignore-static",
        ["--confirm-kills"] = "--confirm-kills",
        ["--keep-work"] = "--keep-work",
        ["--keep-equivalent"] = "--keep-equivalent",
        ["--incremental"] = "--incremental",
        ["--no-incremental"] = "--no-incremental",
        ["--verbose"] = "--verbose", ["-v"] = "--verbose",
        ["--timings"] = "--timings",
        ["--fail-on-survivors"] = "--fail-on-survivors",
        ["--ts-checker"] = "--ts-checker",
        ["--dry-run"] = "--dry-run",
        ["--dashboard-live"] = "--dashboard-live",
        ["--no-dashboard-live"] = "--no-dashboard-live",
    };

    /// <summary>Every option, with its aliases.</summary>
    internal static IEnumerable<string> Names => s_valueOptions.Keys.Concat(s_flagOptions.Keys);

    private static readonly HashSet<string> s_commands = new(StringComparer.Ordinal) { "run", "list-mutators", "init", "migrate", "report", "help" };

    public static CommandLine Parse(IReadOnlyList<string> args)
    {
        var result = new CommandLine();
        int start = 0;
        if (args.Count > 0 && s_commands.Contains(args[0]))
        {
            result.Command = args[0];
            start = 1;
        }

        for (int i = start; i < args.Count; i++)
        {
            string arg = args[i];
            string? inlineValue = null;
            if (arg.StartsWith("--", StringComparison.Ordinal) && arg.Split('=', 2) is [string name, string text])
            {
                arg = name;
                inlineValue = text;
            }

            if (s_flagOptions.TryGetValue(arg, out string? flag))
            {
                result._flags.Add(flag);
            }
            else if (s_valueOptions.TryGetValue(arg, out string? option))
            {
                string? value = inlineValue ?? (i + 1 < args.Count ? args[++i] : null);
                if (value is null)
                {
                    result.Errors.Add($"Option {arg} needs a value.");
                }
                else if (result._options.TryGetValue(option, out List<string>? values))
                {
                    values.Add(value);
                }
                else
                {
                    result._options[option] = [value];
                }
            }
            else if (arg.StartsWith('-'))
            {
                result.Errors.Add($"Unknown option {arg}.");
            }
            else
            {
                result.Positionals.Add(arg);
            }
        }

        return result;
    }

    /// <summary>The same command line with other values for an option; none takes the option off.</summary>
    public CommandLine With(string option, params IEnumerable<string> values)
    {
        var copy = new CommandLine { Command = Command };
        copy.Positionals.AddRange(Positionals);
        copy._flags.UnionWith(_flags);
        foreach ((string name, List<string> own) in _options.Where(o => o.Key != option))
        {
            copy._options[name] = own;
        }

        if (values.ToList() is { Count: > 0 } given)
        {
            copy._options[option] = given;
        }

        return copy;
    }

    public bool Has(string flag) => _flags.Contains(flag);

    public string? Value(string option) => _options.TryGetValue(option, out List<string>? values) ? values[^1] : null;

    public IReadOnlyList<string> Values(string option) => _options.TryGetValue(option, out List<string>? values) ? values : [];
}
