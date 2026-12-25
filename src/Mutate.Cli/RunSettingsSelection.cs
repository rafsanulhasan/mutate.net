using System.Collections.Concurrent;
using MutateNet.Core;
using MutateNet.Mtp;

namespace MutateNet.Cli;

/// <summary>
/// Which <c>.runsettings</c> file each test project of a run uses: the one of <c>--runsettings</c> or
/// <c>"runSettings"</c>, else the one that the project names itself, as in <c>dotnet test</c>.
/// </summary>
internal sealed class RunSettingsSelection
{
    private const string Off = "none";

    private readonly RunSettings? _given;
    private readonly bool _off;
    private readonly ConcurrentDictionary<string, Task<ProjectRunSettings>> _named = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, RunSettings> _found = new(StringComparer.Ordinal);

    public RunSettingsSelection()
    {
    }

    private RunSettingsSelection(RunSettings? given, bool off)
    {
        _given = given;
        _off = off;
    }

    /// <summary>True when the command line or the settings name a file for every test project.</summary>
    public bool IsGiven => _given is not null;

    /// <summary>Reads the option; null, with the reason, when its file cannot be used.</summary>
    public static RunSettingsSelection? Parse(CommandLine commandLine, MutateConfig config, string baseDirectory, CliHost host, out string? error)
    {
        error = null;
        string? option = commandLine.Value("--runsettings");
        if ((option ?? config.RunSettings) is not { } value)
        {
            return new RunSettingsSelection();
        }

        if (string.Equals(value, Off, StringComparison.OrdinalIgnoreCase))
        {
            return new RunSettingsSelection(null, off: true);
        }

        try
        {
            return new RunSettingsSelection(RunSettings.Load(option is null ? Path.Combine(baseDirectory, value) : host.FullPath(option)), off: false);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
        {
            error = $"{ex.Message} (--runsettings, or \"runSettings\" in {MutateConfig.FileName})";
            return null;
        }
    }

    /// <summary>Starts to read which files the test projects name, so that it goes on while they build.</summary>
    public void Prepare(IEnumerable<string> testProjects, IReadOnlyDictionary<string, string> properties, CliHost host, CancellationToken cancellationToken)
    {
        if (_given is not null || _off)
        {
            return;
        }

        foreach (string project in testProjects)
        {
            _named.GetOrAdd(project, p => host.ProjectRunSettings(p, properties, cancellationToken));
        }
    }

    /// <summary>Finds the file of a test project that was built, and says which it is. Returns the reason when it cannot be used.</summary>
    public async Task<string?> FindAsync(string testProject, string testApplication, StepReporter steps)
    {
        RunSettings? settings = _given;
        if (settings is null && _named.TryGetValue(testProject, out Task<ProjectRunSettings>? named)
            && (await named.ConfigureAwait(false)).For(testApplication) is { } file)
        {
            try
            {
                settings = RunSettings.Load(file);
            }
            catch (InvalidDataException ex)
            {
                return $"{Path.GetFileName(testProject)} names a .runsettings file that cannot be used. {ex.Message} Pass another with --runsettings, or --runsettings none to run without it.";
            }
        }

        if (settings is null)
        {
            return null;
        }

        _found[testApplication] = settings;
        string name = Path.GetFileNameWithoutExtension(testApplication);
        steps.Line($"  {name}: settings from {Path.GetFileName(settings.Path)}{(_given is null ? ", which the project names" : "")}");
        if (settings.LeftOut.Count > 0)
        {
            steps.Detail($"{name}: not used from {Path.GetFileName(settings.Path)}: {string.Join(", ", settings.LeftOut)}");
        }

        if (!RunSettings.IsReadByFramework(testApplication))
        {
            steps.Line($"note: the test framework of {name} does not read .runsettings files. Only the environment variables and the TestCaseFilter in it have an effect.");
        }

        return null;
    }

    /// <summary>The file of a test application; null for none.</summary>
    public RunSettings? For(string testApplication) => _found.GetValueOrDefault(testApplication);

    /// <summary>What <c>--test-filter</c> and the application's file select together; null for every test.</summary>
    public TestFilter? Filter(TestFilter? commandLineFilter, string testApplication) =>
        For(testApplication) is { } settings ? settings.Combine(commandLineFilter) : commandLineFilter;

    /// <summary>Names the filters that a message is about.</summary>
    public static string DescribeFilter(TestFilter? commandLineFilter, RunSettings? settings, bool withExpression) =>
        string.Join(" with ", new[]
        {
            commandLineFilter is null ? null : withExpression ? $"--test-filter \"{commandLineFilter.Expression}\"" : "--test-filter",
            settings?.Filter is not { } filter ? null
                : $"{(withExpression ? $"TestCaseFilter \"{filter.Expression}\"" : "TestCaseFilter")} of {Path.GetFileName(settings.Path)}",
        }.OfType<string>());

    /// <summary>Names the filters of a run in which no test was left.</summary>
    public string DescribeFilter(TestFilter? commandLineFilter, IEnumerable<string> testApplications) =>
        DescribeFilter(commandLineFilter, testApplications.Select(For).FirstOrDefault(s => s?.Filter is not null), withExpression: true);
}
