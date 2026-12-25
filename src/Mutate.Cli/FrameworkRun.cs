using MutateNet.Core;

namespace MutateNet.Cli;

/// <summary>What a run does about target frameworks.</summary>
internal static class FrameworkRun
{
    /// <summary>
    /// The MSBuild properties for loading the project to mutate: without the framework, which would be forced on every
    /// project it references too. <see cref="Selection"/> carries it instead.
    /// </summary>
    public static IReadOnlyDictionary<string, string> WithoutFramework(IReadOnlyDictionary<string, string> properties) =>
        properties.Keys.Any(TargetFrameworks.IsProperty)
            ? properties.Where(p => !TargetFrameworks.IsProperty(p.Key)).ToDictionary(StringComparer.OrdinalIgnoreCase)
            : properties;

    /// <summary>How the project to mutate chooses its framework: what the built tests use, then what the user asked for.</summary>
    public static FrameworkSelection Selection(IReadOnlyList<string> testApplications, IReadOnlyDictionary<string, string> properties) => new()
    {
        TestApplications = testApplications,
        Preferred = properties.FirstOrDefault(p => TargetFrameworks.IsProperty(p.Key)).Value,
    };

    /// <summary>Says which framework of several was mutated.</summary>
    public static void Tell(MutationBuildResult result, StepReporter steps)
    {
        if (result.TargetFramework is { } framework)
        {
            steps.Line($"  {result.ProjectName}: mutated for {framework}; code that only {string.Join(", ", result.OtherTargetFrameworks)} compiles has no mutants");
        }
    }
}
