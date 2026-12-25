using MutateNet.Core;
using MutateNet.CSharp;

namespace MutateNet.Mtp.Tests;

/// <summary>Mutates the view model of tests/fixtures/Reactive with ReactiveUI 28 and with 23, and runs its tests against it.</summary>
public sealed class ReactiveSampleTests
{
    /// <summary>ReactiveUI 28 has operators of its own and intercepts WhenAnyValue and Bind; 23 is built on System.Reactive.</summary>
    [Theory]
    [InlineData("28.1.0", "global::ReactiveUI.Primitives.LinqExtensions.Skip")]
    [InlineData("23.2.28", "global::System.Reactive.Linq.Observable.Skip")]
    public async Task What_the_tests_check_is_killed(string version, string skip)
    {
        string root = Directory.CreateTempSubdirectory("mutate-mtp-reactive-").FullName;
        try
        {
            string fixture = Path.Combine(SampleFixture.FindRepositoryRoot(), "tests", "fixtures", "Reactive");
            foreach (string file in Directory.EnumerateFiles(fixture, "*.cs*", SearchOption.AllDirectories)
                .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")))
            {
                string copy = Path.Combine(root, Path.GetRelativePath(fixture, file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy);
            }

            File.WriteAllText(Path.Combine(root, "Directory.Build.props"),
                $"<Project><PropertyGroup><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><ReactiveUIVersion>{version}</ReactiveUIVersion></PropertyGroup></Project>");
            string output = Path.Combine(root, "tests-bin");
            await SampleFixture.RunAsync("dotnet", $"build \"{Path.Combine(root, "Thermostat.Tests", "Thermostat.Tests.csproj")}\" -c Release -o \"{output}\" -nologo -v q");

            MutationBuildResult build = await new CSharpLanguageModule().BuildAsync(
                new MutationBuildRequest(Path.Combine(root, "Thermostat", "Thermostat.csproj"), Path.Combine(root, "mutated"), new MutationFilter { IncludeFiles = ["*.cs"] }),
                TestContext.Current.CancellationToken);
            Assert.Empty(build.Errors);
            await using var runner = new MtpTestRunner(new MtpTestRunnerOptions
            {
                TestApplicationPath = Path.Combine(output, "Thermostat.Tests.dll"),
                MutatedAssemblyPath = build.ArtifactPath!,
                MutantCount = build.Mutants.Count,
                WorkingDirectory = Path.Combine(root, "work"),
                Concurrency = 2,
            });
            await MutantScheduler.RunAsync(build.Mutants, runner, new SchedulerOptions { Concurrency = 2 }, null, TestContext.Current.CancellationToken);

            // The command's canExecute starts as true without its first value, and nothing listens to the view's own ViewModel.
            string[] survivors = ["ThermostatView.cs 26 reactiveui.skip-notification", "ThermostatViewModel.cs 18 reactiveui.no-initial-value"];
            Mutant[] reactive = [.. build.Mutants.Where(m => m.MutatorId.Split('.')[0] is "rx" or "reactiveui")];
            Assert.Equal(survivors, reactive.Where(m => m.Status != MutantStatus.Killed).Select(m => $"{m.FilePath} {m.Location.StartLine} {m.MutatorId}").Order(StringComparer.Ordinal));
            Assert.Equal(
                [
                    "reactiveui.bind-to-one-way", "reactiveui.drop-can-execute", "reactiveui.negate-can-execute", "reactiveui.no-initial-value", "reactiveui.only-initial-value",
                    "reactiveui.remove-suppress", "reactiveui.skip-notification", "rx.combine-latest-to-zip", "rx.drop-error-handler", "rx.remove-distinct", "rx.remove-filter",
                    "rx.remove-start-with", "rx.remove-take", "rx.take-to-skip",
                ],
                reactive.Select(m => m.MutatorId).Distinct().Order(StringComparer.Ordinal));
            Assert.All(reactive.Where(m => m.MutatorId == "reactiveui.no-initial-value"), m => Assert.StartsWith(skip, m.ReplacementText, StringComparison.Ordinal));
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
