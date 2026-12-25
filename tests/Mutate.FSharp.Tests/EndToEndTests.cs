using MutateNet.Core;
using MutateNet.Mtp;

namespace MutateNet.FSharp.Tests;

/// <summary>
/// End to end on a copy of tests/fixtures/fsharp-calculator: the module compiles the mutants with the project's fsc command
/// line, and the Microsoft.Testing.Platform runner switches them in a warm xUnit v3 host through the F# MutantControl.
/// </summary>
public sealed class EndToEndTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mutate-fsharp-tests", Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A test host may still hold a file for a moment; the folder is in the temp folder anyway.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public async Task Mutates_compiles_and_tests_the_sample()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string sample = CopySample();
        string library = Path.Combine(sample, "Calculator", "Calculator.fsproj");
        string tests = Path.Combine(sample, "Calculator.Tests", "Calculator.Tests.fsproj");
        string application = await TestProjects.BuildAsync(tests, new Dictionary<string, string>(), cancellationToken);

        var module = new FSharpLanguageModule();
        MutationBuildResult result = await module.BuildAsync(new MutationBuildRequest(library, Path.Combine(_root, "out"), MutationFilter.All), cancellationToken);

        Assert.Empty(result.Errors);
        Assert.Equal("fsharp", result.Language);
        Assert.True(File.Exists(result.ArtifactPath));
        Assert.True(result.Mutants.Count > 40);
        // The types say that joinCodes (a + b on strings) cannot become a - b, so it is not tried.
        Assert.DoesNotContain(result.Mutants, m => m.Status == MutantStatus.CompileError);
        Assert.Contains(result.Mutants, m => m.RunsOncePerProcess);

        await using var runner = new MtpTestRunner(new MtpTestRunnerOptions
        {
            TestApplicationPath = application,
            MutatedAssemblyPath = result.ArtifactPath,
            MutantCount = result.Mutants.Max(m => m.Id),
            WorkingDirectory = Path.Combine(_root, "work"),
            Concurrency = 1,
        });
        CoverageResult coverage = await runner.RunCoveragePassAsync(cancellationToken);
        Assert.All(coverage.Tests, t => Assert.True(t.Passed));

        Mutant add = result.Mutants.Single(m => m.MutatorId == "arith.plus-to-minus" && m.OriginalText == "a + b" && m.FilePath == "Calculator.fs");
        TestCoverage addTest = coverage.Tests.Single(t => t.CoveredMutantIds.Contains(add.Id));
        Assert.Contains("add", addTest.DisplayName, StringComparison.Ordinal);

        MutantRunResult killed = await runner.RunMutantAsync(add.Id, [addTest.TestId], TimeSpan.FromSeconds(30), cancellationToken);
        Assert.Equal(MutantStatus.Killed, killed.Status);

        Mutant boundary = result.Mutants.Single(m => m.MutatorId == "rel.gt-to-ge" && m.FilePath == "Calculator.fs" && m.Location.StartLine == 15);
        string[] covering = [.. coverage.Tests.Where(t => t.CoveredMutantIds.Contains(boundary.Id)).Select(t => t.TestId)];
        MutantRunResult survived = await runner.RunMutantAsync(boundary.Id, covering, TimeSpan.FromSeconds(30), cancellationToken);
        Assert.Equal(MutantStatus.Survived, survived.Status);
    }

    [Fact]
    public async Task Verdicts_do_not_depend_on_what_filled_a_value_earlier_in_the_process()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string library = Write("Rates/Rates.fsproj", Project("Rates.fs", ""));
        Write("Rates/Rates.fs", """
            module Rates

            let private load () = dict [ "DK", 25; "SE", 12 ]
            let mutable private table : System.Collections.Generic.IDictionary<string, int> = null
            let mutable private names : string list option = None

            let vat (country: string) =
                if isNull table then table <- load ()
                table[country]

            let countries () =
                match names with
                | Some known -> known
                | None ->
                    let found = List.ofSeq (load ()).Keys
                    names <- Some found
                    found

            let private prices = System.Collections.Generic.Dictionary<string, int>()

            let price (item: string) =
                match prices.TryGetValue item with
                | true, known -> known
                | _ ->
                    let found = item.Length * 100
                    prices[item] <- found
                    found
            """);
        string tests = Write("Rates.Tests/Rates.Tests.fsproj", Project("Tests.fs", """
            <PackageReference Include="xunit.v3.mtp-v2" Version="4.0.4" />
            <ProjectReference Include="../Rates/Rates.fsproj" />
            """, "<OutputType>Exe</OutputType>"));
        Write("Rates.Tests/Tests.fs", """
            module Tests

            open Xunit

            [<Fact>]
            let ``Denmark`` () = Assert.Equal(25, Rates.vat "DK")

            [<Fact>]
            let ``Sweden`` () = Assert.Equal(12, Rates.vat "SE")

            [<Fact>]
            let ``Two countries`` () = Assert.Equal(2, List.length (Rates.countries ()))

            [<Fact>]
            let ``A pear costs 400`` () = Assert.Equal(400, Rates.price "pear")

            [<Fact>]
            let ``A pear costs the same again`` () = Assert.Equal(400, Rates.price "pear")
            """);
        string application = await TestProjects.BuildAsync(tests, new Dictionary<string, string>(), cancellationToken);

        string[] forward = await VerdictsAsync(1, reverse: false);
        string[] backward = await VerdictsAsync(1, reverse: true);
        string[] parallel = await VerdictsAsync(3, reverse: false);

        Assert.Equal(forward, backward);
        Assert.Equal(forward, parallel);
        Assert.All(["isNull table", "None ->"], original => Assert.Contains(forward, v => v.StartsWith(original, StringComparison.Ordinal) && v.EndsWith("Killed", StringComparison.Ordinal)));

        async Task<string[]> VerdictsAsync(int concurrency, bool reverse)
        {
            string output = Path.Combine(_root, $"out-{concurrency}-{reverse}");
            MutationBuildResult build = await new FSharpLanguageModule().BuildAsync(new MutationBuildRequest(library, output, MutationFilter.All with { Profile = MutatorProfile.All }), cancellationToken);
            Assert.Empty(build.Errors);
            Mutant[] mutants = [.. build.Mutants.Where(m => m.Status == MutantStatus.Pending)];
            await using var runner = new MtpTestRunner(new MtpTestRunnerOptions
            {
                TestApplicationPath = application,
                MutatedAssemblyPath = build.ArtifactPath!,
                MutantCount = build.Mutants.Max(m => m.Id),
                WorkingDirectory = Path.Combine(output, "work"),
                Concurrency = concurrency,
            });
            await MutantScheduler.RunAsync(reverse ? [.. mutants.Reverse()] : mutants, runner, new SchedulerOptions { Concurrency = concurrency }, null, cancellationToken);
            return [.. mutants.Select(m => $"{m.OriginalText} -> {m.ReplacementText}: {m.Status}")];
        }
    }

    private static string Project(string source, string references, string properties = "") => $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework>{properties}</PropertyGroup>
          <ItemGroup><Compile Include="{source}" />{references}</ItemGroup>
        </Project>
        """;

    private string Write(string file, string content)
    {
        string path = Path.GetFullPath(file, _root);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public async Task The_cli_finds_the_fsproj_in_a_folder_and_lists_the_fsharp_mutators()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using var output = new StringWriter();
        using var error = new StringWriter();

        int listed = await MutateNet.Cli.CliApp.RunAsync(["list-mutators", "--language", "fsharp"], "dotnet mutate", output, error, cancellationToken);

        Assert.Equal(0, listed);
        Assert.Contains("collection.list-to-empty", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("logic.remove-not", output.ToString(), StringComparison.Ordinal);

        string sample = CopySample();
        output.GetStringBuilder().Clear();
        int exit = await MutateNet.Cli.CliApp.RunAsync(
            ["run", "--project", Path.Combine(sample, "Calculator"), "--output", Path.Combine(_root, "cli"), "--no-test", "--mutate", "Calculator.fs"],
            "dotnet mutate",
            output,
            error,
            cancellationToken);

        Assert.True(exit == 0, output + Environment.NewLine + error);
        Assert.True(File.Exists(Path.Combine(_root, "cli", "fsharp", "bin", "Calculator.dll")));
        string report = await File.ReadAllTextAsync(Path.Combine(_root, "cli", "mutate-report.json"), cancellationToken);
        Assert.Contains("\"language\": \"fsharp\"", report, StringComparison.Ordinal);
        Assert.DoesNotContain("Pricing.fs", report, StringComparison.Ordinal);
    }

    private string CopySample()
    {
        string samples = Path.Combine(RepositoryRoot(), "tests", "fixtures");
        string target = Path.Combine(_root, "samples");
        if (Directory.Exists(Path.Combine(target, "fsharp-calculator")))
        {
            return Path.Combine(target, "fsharp-calculator");
        }

        string from = Path.Combine(samples, "fsharp-calculator");
        foreach (string path in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(from, path);
            if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" or ".mutate"))
            {
                continue;
            }

            string destination = Path.Combine(target, "fsharp-calculator", relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(path, destination);
        }

        File.Copy(Path.Combine(samples, "Directory.Build.props"), Path.Combine(target, "Directory.Build.props"));
        File.Copy(Path.Combine(samples, "Directory.Packages.props"), Path.Combine(target, "Directory.Packages.props"));
        return Path.Combine(target, "fsharp-calculator");
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "mutate.net.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}
