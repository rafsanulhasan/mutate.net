using System.Xml.Linq;
using MutateNet.Core;
using MutateNet.Mtp;

namespace MutateNet.Cli;

/// <summary>A test project, built for one target framework.</summary>
/// <param name="Project">The project file.</param>
/// <param name="Framework">The framework that was asked for; null for the project's only one, or the best.</param>
internal sealed record TestBuild(string Project, string? Framework = null)
{
    /// <summary>The project's name, with the framework when one was asked for.</summary>
    public string Name => Path.GetFileNameWithoutExtension(Project) + (Framework is null ? "" : $" ({Framework})");

    /// <summary>The MSBuild properties to build it with.</summary>
    public IReadOnlyDictionary<string, string> Properties(IReadOnlyDictionary<string, string> properties) => Framework is null
        ? properties
        : new Dictionary<string, string>(FrameworkRun.WithoutFramework(properties), StringComparer.OrdinalIgnoreCase) { [TargetFrameworks.Property] = Framework };
}

/// <summary>What a run does about target frameworks.</summary>
internal static class FrameworkRun
{
    /// <summary>The value of <c>--framework</c> for every framework that the test projects have and this machine can run.</summary>
    public const string All = "all";

    /// <summary>The frameworks the user asked for: those of the command line or, when it names none, of the config.</summary>
    public static IReadOnlyList<string> Asked(CommandLine commandLine, MutateConfig config) =>
        [.. (commandLine.Values("--framework") is { Count: > 0 } given ? given : config.TargetFrameworks)
            .SelectMany(TargetFrameworks.Split)
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// The builds of the test projects that run: one for each framework asked for that the project has, or only its
    /// usual one when it has none of them. Null, with the reason, when a framework can't be had.
    /// </summary>
    public static async Task<(IReadOnlyList<TestBuild>? Builds, string? Error)> PlanAsync(IReadOnlyList<string> testProjects, IReadOnlyList<string> asked, IReadOnlyDictionary<string, string> properties, CliHost host, StepReporter steps, CancellationToken cancellationToken)
    {
        if (asked.Count == 0)
        {
            return ([.. testProjects.Select(t => new TestBuild(t))], null);
        }

        TestProjectFrameworks[] frameworks = await Task.WhenAll(testProjects.Select(t => host.TestFrameworks(t, properties, cancellationToken)));
        bool all = asked.Contains(All, StringComparer.OrdinalIgnoreCase);
        foreach (string name in asked.Where(a => !string.Equals(a, All, StringComparison.OrdinalIgnoreCase)))
        {
            if (frameworks.Any(f => TargetFrameworks.Find(f.Runnable, name) is not null))
            {
                continue;
            }

            if (testProjects.Zip(frameworks).FirstOrDefault(p => p.Second.All.Count == 0).First is { } unread)
            {
                // Most often a global.json that names an SDK this machine does not have.
                return (null, $"--framework {name}: the target frameworks of {Path.GetFileNameWithoutExtension(unread)} could not be read. This says why: dotnet build \"{unread}\"");
            }

            string listed = string.Join("; ", testProjects.Zip(frameworks, (t, f) => $"{Path.GetFileNameWithoutExtension(t)} targets {string.Join(", ", f.All)}"));
            return (null, frameworks.Any(f => TargetFrameworks.Find(f.All, name) is not null)
                ? $"--framework {name}: its tests do not run as a program on this machine (docs/platforms.md)."
                : $"--framework {name}: no test project targets it ({listed}).");
        }

        var builds = new List<TestBuild>();
        foreach ((string project, TestProjectFrameworks has) in testProjects.Zip(frameworks))
        {
            string[] chosen = [.. (all ? has.Installed : asked.Select(a => TargetFrameworks.Find(has.Runnable, a)).OfType<string>()).Distinct(StringComparer.OrdinalIgnoreCase)];
            if (chosen.Length == 0)
            {
                steps.Line($"{Path.GetFileNameWithoutExtension(project)} has none of the frameworks asked for ({string.Join(", ", asked)}); it runs for its own, {string.Join(", ", has.All)}.");
            }

            builds.AddRange(chosen.Length == 0 ? [new TestBuild(project)] : chosen.Select(f => new TestBuild(project, f)));
        }

        return (builds, null);
    }

    /// <summary>
    /// The MSBuild properties for loading the project to mutate: without the framework, which would be forced on every
    /// project it references too. <see cref="Selection"/> carries it instead.
    /// </summary>
    public static IReadOnlyDictionary<string, string> WithoutFramework(IReadOnlyDictionary<string, string> properties) =>
        properties.Keys.Any(TargetFrameworks.IsProperty)
            ? properties.Where(p => !TargetFrameworks.IsProperty(p.Key)).ToDictionary(StringComparer.OrdinalIgnoreCase)
            : properties;

    /// <summary>How the project to mutate chooses its framework: what the built tests use, then what the user asked for.</summary>
    public static FrameworkSelection Selection(IReadOnlyList<string> testApplications, IReadOnlyDictionary<string, string> properties, IReadOnlyList<string> asked) => new()
    {
        TestApplications = testApplications,
        Preferred = asked.FirstOrDefault(a => !string.Equals(a, All, StringComparison.OrdinalIgnoreCase)) ?? properties.FirstOrDefault(p => TargetFrameworks.IsProperty(p.Key)).Value,
    };

    /// <summary>
    /// The test applications by the framework of the project's assembly that each of them loads, in their order. Only one group
    /// when they load the same one, or when that can't be told.
    /// </summary>
    public static IReadOnlyList<IGrouping<TargetFramework?, T>> ByFramework<T>(IEnumerable<T> tests, Func<T, string?> application, string projectPath)
    {
        T[] all = [.. tests];
        if (all.Length < 2)
        {
            return [.. all.GroupBy(_ => (TargetFramework?)null)];
        }

        string assembly = AssemblyName(projectPath) + ".dll";
        IGrouping<TargetFramework?, T>[] groups = [.. all.GroupBy(t => application(t) is { } path && Copy(path, assembly) is { } copy ? TargetFramework.OfAssembly(copy) : null)];
        return groups.Any(g => g.Key is null) ? [.. all.GroupBy(_ => (TargetFramework?)null)] : groups;

        static string? Copy(string application, string assembly) =>
            Path.Combine(Path.GetDirectoryName(Path.GetFullPath(application))!, assembly) is var path && File.Exists(path) ? path : null;
    }

    /// <summary>The name of the project's assembly as the project file writes it, which is all that is needed to look for a copy.</summary>
    internal static string AssemblyName(string projectPath)
    {
        string name = Path.GetFileNameWithoutExtension(projectPath);
        string? written = ReadableFile.Xml(projectPath)?.Descendants().LastOrDefault(e => e.Name.LocalName == "AssemblyName")?.Value.Trim();
        return string.IsNullOrEmpty(written) ? name : written.Replace("$(MSBuildProjectName)", name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Notes the framework on each mutant and says which of several was mutated.</summary>
    public static void Tell(MutationBuildResult result, StepReporter steps) => Tell([result], steps);

    /// <summary>The same for one project that was mutated for several frameworks.</summary>
    public static void Tell(IReadOnlyList<MutationBuildResult> results, StepReporter steps)
    {
        MutationBuildResult[] several = [.. results.Where(r => r.TargetFramework is not null)];
        foreach (MutationBuildResult result in several)
        {
            foreach (Mutant mutant in result.Mutants)
            {
                mutant.TargetFramework = result.TargetFramework;
            }
        }

        if (several.Length == 0)
        {
            return;
        }

        string[] mutated = [.. several.Select(r => r.TargetFramework!)];
        string[] others = [.. several[0].OtherTargetFrameworks.Except(mutated, StringComparer.OrdinalIgnoreCase)];
        steps.Line($"  {several[0].ProjectName}: mutated for {string.Join(", ", mutated)}{(others.Length > 0 ? $"; code that only {string.Join(", ", others)} compiles has no mutants" : "")}");
    }

    /// <summary>
    /// One list of the mutants that a project has in several frameworks. The same change in the same place counts once: it is
    /// killed when the tests kill it in any framework (or never end with it), and survives when they run it in one and kill it in none.
    /// </summary>
    public static IReadOnlyList<Mutant> Merge(IReadOnlyList<IReadOnlyList<Mutant>> frameworks)
    {
        var merged = new List<Mutant>();
        foreach (var same in frameworks.SelectMany(m => m).GroupBy(m => (m.FilePath, m.Location, m.MutatorId, m.OriginalText, m.ReplacementText)))
        {
            Mutant[] mutants = [.. same];
            Mutant decides = mutants.MinBy(m => Rank(m.Status))!;
            if (mutants.Any(m => m.Status != decides.Status))
            {
                decides.StatusReason = string.Join("; ", mutants.Select(m => $"{m.TargetFramework}: {m.Status}")) + (decides.StatusReason is { } reason ? $". {reason}" : "");
            }

            merged.Add(decides);
        }

        return merged;
    }

    private static int Rank(MutantStatus status) => status switch
    {
        MutantStatus.Killed => 0,
        MutantStatus.HitLimit => 1,
        MutantStatus.Timeout => 2,
        MutantStatus.Survived => 3,
        MutantStatus.Unconfirmed => 4,
        MutantStatus.NoCoverage => 5,
        MutantStatus.Pending => 6,
        _ => 7,
    };
}
