using System.Diagnostics;
using System.Text.RegularExpressions;
using MutateNet.Core;
using MutateNet.Go;
using MutateNet.JavaScript;
using MutateNet.Python;
using MutateNet.Rust;
using MutateNet.Testing;

namespace MutateNet.Cli.Tests;

/// <summary>
/// A run's verdicts are those of the same edits made by hand, for C#, JavaScript, Rust, Go and Python: each edit goes into a copy
/// of the plain project, whose own tools then build and test it. By default a few edits per language are checked. With
/// <c>MUTATE_HAND_EDITS=mutators</c> it is a killed and a surviving mutant of every mutator, in every project here
/// including the samples (about half an hour), and with <c>all</c> it is every mutant. <c>MUTATE_HAND_EDITS_PROJECT</c> then
/// picks the projects whose test project, or folder for the other languages, ends with its text.
/// </summary>
public sealed class HandEditTests(ITestOutputHelper log) : IDisposable
{
    private static readonly string? s_scope = Environment.GetEnvironmentVariable(HandEdits.Variable);

    private static readonly string s_project = Environment.GetEnvironmentVariable(HandEdits.Variable + "_PROJECT") ?? "";

    private readonly string _root = Directory.CreateTempSubdirectory("mutate-hand-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A build server may still hold a file for a moment.
        }
    }

    // Folder, project, test project.
    public static TheoryData<string, string, string> Projects => new()
    {
        { "tests/fixtures", "Calculator", "Calculator.Tests" },
        { "tests/fixtures", "Stateful", "Stateful.Tests" },
        { "tests/fixtures", "Generated", "Generated.Tests" },
        { "tests/fixtures", "TUnit/Orders", "TUnit/Orders.Tests" },
        { "tests/fixtures", "Reactive/Thermostat", "Reactive/Thermostat.Tests" },
        { "tests/fixtures", "PropertyBased/Ledger", "PropertyBased/Ledger.CsCheck.Tests" },
        { "tests/fixtures", "PropertyBased/Ledger", "PropertyBased/Ledger.FsCheck.Tests" },
        { "tests/fixtures", "Blazor/Shop.Components", "Blazor/Shop.Components.Tests" },
        { "tests/fixtures", "RazorPages/Shop.Pages", "RazorPages/Shop.Pages.Tests" },
        { "tests/fixtures", "VsTest/Pricing", "VsTest/Pricing.NUnit.Tests" },
        { "samples/Calculator/csharp", "Calculator", "Calculator.UnitTests" },
        { "samples/Calculator/csharp", "Calculator.Store", "Calculator.Store.Tests" },
        { "samples/Calculator/csharp", "Calculator.Web", "Calculator.PlaywrightTests" },
        { "samples/Bank/csharp", "src/Bank.Domain", "tests/Bank.Domain.XunitV3.Tests" },
        { "samples/Bank/csharp", "src/Bank.Application", "tests/Bank.Application.IntegrationTests" },
        { "samples/Bank/csharp", "src/Bank.Infrastructure", "tests/Bank.Application.IntegrationTests" },
        { "samples/Bank/csharp", "src/Bank.Operations", "tests/Bank.Operations.Tests" },
        { "samples/Bank/csharp", "src/Bank.BackOffice", "tests/Bank.BackOffice.Tests" },
        { "samples/Bank/csharp", "src/Bank.Api", "tests/Bank.Api.Tests" },
    };

    [Theory]
    [MemberData(nameof(Projects))]
    public async Task CSharp_verdicts_are_those_of_edits_made_by_hand(string folder, string project, string tests)
    {
        Assert.SkipUnless(tests.EndsWith(s_project, StringComparison.Ordinal), "Not asked for.");
        Assert.SkipUnless(s_scope is not null || (folder, project) == ("tests/fixtures", "Calculator"), $"Set {HandEdits.Variable} to mutators or all to check this project.");
        string repository = Path.Combine(_root, "repository");
        CopyCode(Path.Combine(Repository(), folder), repository);
        if (!File.Exists(Path.Combine(repository, "Directory.Build.props")))
        {
            // The Calculator's settings are those of all samples, two folders up.
            foreach (string settings in Directory.GetFiles(Path.Combine(Repository(), "samples"), "Directory.*.props"))
            {
                File.Copy(settings, Path.Combine(repository, Path.GetFileName(settings)));
            }
        }

        string testProject = Path.Combine(tests, Path.GetFileName(tests) + ".csproj");
        IReadOnlyList<Mutant> mutants = await RunAsync(
            "--project", Path.Combine(repository, project, Path.GetFileName(project) + ".csproj"), "--test-project", Path.Combine(repository, testProject));

        // Mutants that use a helper of mutate.net get it as source, as the mutated assembly does.
        string helpers = string.Concat(new[] { "MutantControl.cs", "PropertyMutants.cs" }
            .Where(f => f[0] == 'M' || mutants.Any(m => m.ReplacementText.Contains("Runtime.PropertyMutants", StringComparison.Ordinal)))
            .Select(f => File.ReadAllText(Path.Combine(Repository(), "src", "Mutate.Runtime", f)).Replace("MutateNet.Runtime.Source", "MutateNet.Runtime", StringComparison.Ordinal)))
            + "namespace MutateNet.Runtime { internal static partial class MutantControl { public static int MutantCount { get { return 0; } } } }";
        await CheckAsync(repository, project, mutants, async copy =>
        {
await File.WriteAllTextAsync(Path.Combine(copy, project, "MutantHelpers.g.cs"), "// <auto-generated/>\n" + helpers);
            (int exit, string output) = await StartAsync(copy, "dotnet", "restore", testProject);
            exit.ShouldBe(0, output);
        }, async copy =>
        {
            string bin = Path.Combine(copy, ".hand-bin");
            (int built, string output) = await StartAsync(copy, "dotnet", "build", testProject, "--no-restore", "-m:1", "-nodeReuse:false", "-v:q", "-nologo",
                "-p:TreatWarningsAsErrors=false", "-p:RunAnalyzers=false", "-p:AllowUnsafeBlocks=true", "-p:UseSharedCompilation=true", "-p:NoWarn=all", "-o", bin);
            if (built != 0)
            {
                throw new NotCompiledException(string.Join(" ", output.Split('\n').Where(l => l.Contains("error", StringComparison.Ordinal)).Take(2)));
            }

            string assembly = Path.Combine(bin, Path.GetFileName(tests) + ".dll");
            return folder.Contains("VsTest", StringComparison.Ordinal) || tests.StartsWith("VsTest", StringComparison.Ordinal)
                ? await PassesAsync(copy, "dotnet", "vstest", assembly)
                : await PassesAsync(copy, "dotnet", assembly);
        });
    }

    public static TheoryData<string, string> Others => new()
    {
        { "javascript", "tests/fixtures/js-calculator" },
        { "javascript", "samples/Calculator/typescript" },
        { "rust", "tests/fixtures/rust-calculator" },
        { "rust", "samples/Calculator/rust" },
        { "go", "tests/fixtures/go-calculator" },
        { "go", "samples/Calculator/go" },
        { "python", "tests/fixtures/python-calculator" },
        { "python", "samples/Calculator/python" },
    };

    [Theory]
    [MemberData(nameof(Others))]
    public async Task Verdicts_of_other_languages_are_those_of_edits_made_by_hand(string language, string folder)
    {
        Assert.SkipUnless(folder.EndsWith(s_project, StringComparison.Ordinal), "Not asked for.");
        Assert.SkipUnless(s_scope is not null || folder.StartsWith("tests/", StringComparison.Ordinal), $"Set {HandEdits.Variable} to mutators or all to check this project.");
        string source = Path.Combine(Repository(), folder), repository = Path.Combine(_root, "repository");
        (string manifest, string program, string[] arguments) = Tools(language, source);
        CopyCode(source, repository);
        IReadOnlyList<Mutant> mutants = await RunAsync("--project", Path.Combine(repository, manifest));

        await CheckAsync(repository, "", mutants, _ => Task.CompletedTask, copy => PassesAsync(copy, program, arguments));
    }

    private static (string Manifest, string Program, string[] Arguments) Tools(string language, string source)
    {
        try
        {
            switch (language)
            {
                case "rust":
                    return ("Cargo.toml", RustEngine.Locate().CargoPath, ["test", "--quiet"]);
                case "go":
                    return ("go.mod", GoEngine.Locate().GoPath, ["test", "./..."]);
                case "python":
                    return ("pyproject.toml", PythonEngine.Locate(source).PythonPath, ["-B", "-m", "pytest", "-q", "-p", "no:cacheprovider"]);
                default:
                    Assert.SkipUnless(Directory.Exists(Path.Combine(source, "node_modules")), $"Run 'npm ci' in {source}.");
                    return ("package.json", NodeEngine.Locate(null).NodePath, [Path.Combine("node_modules", "vitest", "vitest.mjs"), "run"]);
            }
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }
    }

    private async Task<IReadOnlyList<Mutant>> RunAsync(params string[] arguments)
    {
        string output = Path.Combine(_root, "report");
        using var text = new StringWriter();
        using var error = new StringWriter();
        int exit = await CliApp.RunAsync(["run", .. arguments, "--output", output, "--force", "--reporter", "json"], "mutate", text, error, TestContext.Current.CancellationToken);
        exit.ShouldBe(CliApp.Success, text.ToString() + error);
        await using FileStream file = File.OpenRead(Path.Combine(output, "mutate-report.json"));
        MutationReport report = (await MutationReport.ReadAsync(file, TestContext.Current.CancellationToken))!;
        return [.. report.Projects.SelectMany(p => p.Files).SelectMany(f => f.Mutants)];
    }

    private async Task CheckAsync(string repository, string project, IReadOnlyList<Mutant> mutants, Func<string, Task> prepare, Func<string, Task<bool>> passes)
    {
        // Machine code and assembly dependencies have no text to edit.
        Mutant[] editable = [.. mutants.Where(m => m.Location.SpanLength > 0 && !m.MutatorId.StartsWith("arch.", StringComparison.Ordinal) && !m.MutatorId.StartsWith("il.", StringComparison.Ordinal))];
        Mutant[] chosen = s_scope == "all" ? editable :
        [
            .. editable.Where(m => m.Status is MutantStatus.Killed or MutantStatus.Survived or MutantStatus.NoCoverage)
                .GroupBy(m => (m.MutatorId, m.Status == MutantStatus.Killed)).Select(g => g.First()),
        ];
        log.WriteLine($"{chosen.Length} of {mutants.Count} mutants; mutators: {string.Join(' ', chosen.Select(m => m.MutatorId).Distinct().Order(StringComparer.Ordinal))}");
        IReadOnlyList<string> wrong = await HandEdits.CheckAsync(repository, _root, chosen, every: s_scope is null ? 8 : 1, copies: s_scope is null ? 2 : 3, prepare, passes, project, Edit);
        wrong.ShouldBeEmpty();
    }

    // Some mutants are shown shorter than what one has to write for them.
    private static string? Edit(Mutant mutant, string source)
    {
        int start = mutant.Location.SpanStart, end = start + mutant.Location.SpanLength;
        string original = mutant.OriginalText, replacement = mutant.ReplacementText;
        string With(string text) => source[..start] + text + source[end..];
        return mutant.MutatorId switch
        {
            // A condition with an out variable still runs, for the variable has to have its value.
            "conditional.to-true" when original.Contains("out ", StringComparison.Ordinal) => With($"(({original}) || true)"),
            "conditional.to-false" when original.Contains("out ", StringComparison.Ordinal) => With($"(({original}) && false)"),
            // As a statement of its own, an assignment has no parentheses.
            "reactiveui.skip-notification" => With(replacement.Trim('(', ')')),
            "property.performance.slow-down" => With(replacement.Replace("Slow()", "Slow(true)", StringComparison.Ordinal)),
            // @bind:after takes a method.
            "blazor.skip-bind-after" => With("() => " + replacement),
            "blazor.remove-child-content" when EndOfTag(source, end) is var open and > 0 =>
                source[..(open + 1)] + source[source.IndexOf("</" + original[1..], open, StringComparison.Ordinal)..],
            "razorpages.remove-section" when source.IndexOf("\n}", end, StringComparison.Ordinal) is var close and > 0 => source[..start] + source[(close + 2)..],
            // Razor's own way to write a plain element: <!form ...>...</!form>.
            "razorpages.skip-tag-helper" => WithTag(source, start, end, "!" + original[1..]),
            "playwright.page.lose-role" => WithTag(source, start, end, replacement[1..]),
            "playwright.page.hide-element" => With(original.TrimEnd('/', '>') + " style=\"visibility: hidden\"" + original[original.TrimEnd('/', '>').Length..]),
            "blazor.bind-one-way" => Bind(source, start, end, shown: true),
            "blazor.remove-attribute" when original.StartsWith("@bind", StringComparison.Ordinal) => Bind(source, start, end, shown: false),
            // Inside a tag there is no room for a comment.
            _ when replacement == "@* removed *@" && !original.StartsWith('<') && original.Contains('=', StringComparison.Ordinal) => With(""),
            _ => null,
        };
    }

    /// <summary>Changes the name of an element, in its closing tag too.</summary>
    private static string WithTag(string source, int start, int end, string name)
    {
        int open = EndOfTag(source, end), close = source[open - 1] == '/' ? -1 : source.IndexOf($"</{source[(start + 1)..end]}>", open, StringComparison.Ordinal);
        return source[..start] + "<" + name + (close < 0 ? source[end..] : source[end..close] + "</" + name + ">" + source[(close + end - start + 2)..]);
    }

    /// <summary>Splits <c>@bind</c> into its two halves and leaves one out: writing back what is typed (when <paramref name="shown"/>), or showing the value.</summary>
    private static string Bind(string source, int start, int end, bool shown)
    {
        int close = EndOfTag(source, end);
        string rest = source[end..close];
        Match bind = Regex.Match(source[start..end], "(@bind(?:-\\w+)?)=\"@?(.*)\"");
        string name = bind.Groups[1].Value, target = bind.Groups[2].Value, assign = $"{target} = {(shown ? target : "__v")}";
        Match after = Regex.Match(rest, "\\s*@bind(?:-\\w+)?:after=\"(\\w+)\""), on = Regex.Match(rest, "\\s*@bind(?:-\\w+)?:event=\"(\\w+)\"");
        string set = after.Success ? $"__v => {{ {assign}; return {after.Groups[1].Value}(); }}" : $"__v => {assign}";
        rest = after.Success ? rest.Replace(after.Value, "", StringComparison.Ordinal) : rest;
        if (shown)
        {
            return $"{source[..start]}{name}:get=\"{target}\" {name}:set=\"@({set})\"{rest}{source[close..]}";
        }

        rest = on.Success ? rest.Replace(on.Value, "", StringComparison.Ordinal) : rest;
        return $"{source[..start]}@{(on.Success ? on.Groups[1].Value : "onchange")}=\"@(Microsoft.AspNetCore.Components.EventCallback.Factory.CreateBinder(this, {set}, {target}))\"{rest}{source[close..]}";
    }

    /// <summary>The first <c>&gt;</c> that is not between quotes.</summary>
    private static int EndOfTag(string source, int from)
    {
        bool quoted = false;
        for (int i = from; i < source.Length; i++)
        {
            quoted ^= source[i] == '"';
            if (source[i] == '>' && !quoted)
            {
                return i;
            }
        }

        return -1;
    }

    private static async Task<bool> PassesAsync(string folder, string program, params string[] arguments) => (await StartAsync(folder, program, arguments)).ExitCode == 0;

    private static async Task<(int ExitCode, string Output)> StartAsync(string folder, string program, params string[] arguments)
    {
        ProcessResult result = await ProcessRunner.RunAsync(program, arguments, folder, null, TimeSpan.FromMinutes(3), TestContext.Current.CancellationToken);
        return (result.ExitCode, result.Output + result.Error);
    }

    private static void CopyCode(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }

        foreach (string folder in Directory.GetDirectories(from).Where(d => Path.GetFileName(d) is not ("bin" or "obj" or "target" or ".mutate" or "web")))
        {
            CopyCode(folder, Path.Combine(to, Path.GetFileName(folder)));
        }
    }

    private static string Repository() => Path.GetFullPath(Path.Combine(HandEdits.Fixture(""), "..", ".."));
}
