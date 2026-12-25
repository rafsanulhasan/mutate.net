using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.FSharp.Tests;

/// <summary>A whole build of the module on real F# source, with a fake MSBuild and a fake fsc.</summary>
public sealed class LanguageModuleTests : IDisposable
{
    private const string Is = FSharpSchemata.IsFunction;
    private const string Add = "module A\nlet add (a: int) b = a + b\n";

    private readonly FakeProject _project = new();

    public void Dispose() => _project.Dispose();

    private string Output => _project.PathOf("out");

    private string Artifact => Path.Combine(Output, "fsharp", "bin", "Calc.dll");

    private string MutatedPath(string name) => Path.Combine(Output, "fsharp", "src", name);

    /// <summary>Writes the sources, makes MSBuild list them and fsc succeed, unless the test answers for it.</summary>
    private void Project(params (string Name, string Text)[] sources)
    {
        foreach ((string name, string text) in sources)
        {
            _project.Write(name, text);
        }

        _project.Answer([.. FSharpCode.Options, .. sources.Select(s => s.Name)]);
        _project.Write("out/fsharp/bin/Calc.dll", "mutated");
    }

    private Task<MutationBuildResult> BuildAsync(string mutators = "arith.*", MutationFilter? filter = null, int firstId = 1) =>
        new CallersContext().CheckAsync(() => new FSharpLanguageModule { DotnetCommand = _project.Dotnet.FilePath }.BuildAsync(
            new MutationBuildRequest(
                _project.FilePath,
                Output,
                (filter ?? MutationFilter.All) with { ExcludeMutators = [.. FSharpMutators.All.Select(m => m.Id).Where(id => !MutatorProfiles.Matches(mutators, id))] })
            {
                FirstMutantId = firstId,
            },
            TestContext.Current.CancellationToken));

    private static FakeAnswer Errors(params string[] lines) => new() { Times = 1, Output = string.Join('\n', lines), ExitCode = 1 };

    [Fact]
    public void Describes_itself()
    {
        var module = new FSharpLanguageModule();

        Assert.Equal("fsharp", module.Language);
        Assert.Same(FSharpMutators.All, module.Mutators);
        Assert.Equal("dotnet", module.DotnetCommand);
        Assert.Null(module.MSBuildProperties);
    }

    [Theory]
    [InlineData("a/Calc.fsproj", true)]
    [InlineData("a/Calc.FSPROJ", true)]
    [InlineData("a/Calc.csproj", false)]
    [InlineData("a/Calc.fsproj.user", false)]
    public void Knows_its_projects_by_extension(string path, bool expected) => Assert.Equal(expected, FSharpLanguageModule.IsProject(path));

    [Fact]
    public async Task Numbers_the_mutants_of_all_files_and_compiles_their_copies()
    {
        Project(
            ("A.fs", Add),
            ("Sig.fsi", "module Sig\nval x: int\n"),
            ("Sig.fs", "module Sig\nlet x = 1\n"),
            ("sub/B.fs", "module B\nlet b (x: int) =\n    x\n    * 2 + x\n    + 2 + x\n    + 2 + x\n"));

        MutationBuildResult result = await BuildAsync(firstId: 7);

        Assert.Empty(result.Errors);
        Assert.Empty(result.Warnings);
        Assert.Equal(("Calc", _project.FilePath, "fsharp", Artifact), (result.ProjectName, result.ProjectPath, result.Language, result.ArtifactPath));
        Assert.Equal(["load", "analyze", "build"], result.Timings!.Phases.Select(p => p.Key));
        Assert.Equal(Enumerable.Range(7, 7), result.Mutants.Select(m => m.Id));
        Assert.Equal(["A.fs", .. Enumerable.Repeat("sub/B.fs", 6)], result.Mutants.Select(m => m.FilePath));
        Mutant first = result.Mutants[0];
        Assert.Equal(("arith.plus-to-minus", "+ → -", "a + b", "a - b"), (first.MutatorId, first.Description, first.OriginalText, first.ReplacementText));
        Assert.Equal(new SourceLocation(2, 22, 2, 27, 30, 5), first.Location);
        Assert.Equal((MutantStatus.Pending, null, false), (first.Status, first.StatusReason, first.RunsOncePerProcess));

        Assert.Equal($"module A\nlet add (a: int) b = (if {Is} 7 then (a) - (b) else a + b)\n", await File.ReadAllTextAsync(MutatedPath("A.fs"), TestContext.Current.CancellationToken));
        Assert.Contains($"{Is} 13 then", await File.ReadAllTextAsync(MutatedPath(Path.Combine("sub", "B.fs")), TestContext.Current.CancellationToken), StringComparison.Ordinal);
        string control = MutatedPath("MutateNet.MutantControl.g.fs");
        Assert.Equal(FSharpLanguageModule.ControlSource(13), await File.ReadAllTextAsync(control, TestContext.Current.CancellationToken));

        string response = Path.Combine(Output, "fsharp", "fsc.rsp");
        Assert.Equal([_project.Compiler, "@" + response], Assert.Single(_project.Fsc.Calls).Arguments);
        Assert.Equal(
            ["--out:" + Artifact, "--pdb:" + Path.ChangeExtension(Artifact, ".pdb"), control, MutatedPath("A.fs"), _project.PathOf("Sig.fsi"), _project.PathOf("Sig.fs"), MutatedPath(Path.Combine("sub", "B.fs"))],
            (await File.ReadAllLinesAsync(response, TestContext.Current.CancellationToken))[^7..]);
    }

    [Fact]
    public async Task MSBuild_properties_are_passed_on()
    {
        Project(("A.fs", Add));

        await new FSharpLanguageModule { DotnetCommand = _project.Dotnet.FilePath, MSBuildProperties = new Dictionary<string, string> { ["Configuration"] = "Release" } }
            .BuildAsync(new MutationBuildRequest(_project.FilePath, Output, MutationFilter.All), TestContext.Current.CancellationToken);

        Assert.Equal("-p:Configuration=Release", Assert.Single(_project.Dotnet.Calls).Arguments[^1]);
    }

    /// <summary>The first call of MSBuild asks for the frameworks, the second for the compiler's command line.</summary>
    private void Frameworks(string list)
    {
        Project(("A.fs", Add));
        _project.Write("Calc.fsproj", "<Project><PropertyGroup><TargetFrameworks>any</TargetFrameworks></PropertyGroup></Project>");
        _project.Dotnet.Answer(
            new FakeAnswer { WhenArgument = "-getProperty:AssemblyName", Output = $$$"""{"Properties": {"TargetFrameworks": "{{{list}}}", "TargetFramework": "net11.0", "AssemblyName": "Calc"}}""" },
            new FakeAnswer { Output = _project.Json([.. FSharpCode.Options, "A.fs"]) });
    }

    private Task<MutationBuildResult> BuildForAsync(FrameworkSelection frameworks, Dictionary<string, string>? properties = null) =>
        new CallersContext().CheckAsync(() => new FSharpLanguageModule { DotnetCommand = _project.Dotnet.FilePath, MSBuildProperties = properties }.BuildAsync(
            new MutationBuildRequest(_project.FilePath, Output, MutationFilter.All) { Frameworks = frameworks }, TestContext.Current.CancellationToken));

    [Theory]
    [InlineData(null, "net10.0", "net8.0")]
    [InlineData("net8.0", "net8.0", "net10.0")]
    public async Task One_of_several_frameworks_is_mutated(string? preferred, string framework, string other)
    {
        Frameworks("net8.0;net10.0");

        MutationBuildResult result = await BuildForAsync(FrameworkSelection.Default with { Preferred = preferred }, new() { ["Configuration"] = "Release" });

        Assert.Multiple(
            () => result.Errors.ShouldBeEmpty(),
            () => result.TargetFramework.ShouldBe(framework),
            () => result.OtherTargetFrameworks.ShouldBe([other]),
            () => _project.Dotnet.Calls.Count.ShouldBe(2),
            () => _project.Dotnet.Calls[0].Arguments[^1].ShouldBe("-p:Configuration=Release"),
            () => _project.Dotnet.Calls[1].Arguments[^2..].ShouldBe(["-p:Configuration=Release", "-p:TargetFramework=" + framework]));
    }

    [Fact]
    public async Task A_list_of_one_framework_leaves_the_choice_to_MSBuild()
    {
        Frameworks("net10.0");

        MutationBuildResult result = await BuildForAsync(FrameworkSelection.Default);

        Assert.Multiple(
            () => result.Errors.ShouldBeEmpty(),
            () => result.TargetFramework.ShouldBeNull(),
            () => result.OtherTargetFrameworks.ShouldBeEmpty(),
            () => _project.Dotnet.Calls[^1].Arguments.ShouldNotContain(a => a.StartsWith("-p:TargetFramework=", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_framework_given_as_a_property_is_not_chosen_again()
    {
        Frameworks("net8.0;net10.0");

        MutationBuildResult result = await BuildForAsync(FrameworkSelection.Default, new() { ["Configuration"] = "Release", ["targetframework"] = "net8.0" });

        Assert.Multiple(
            () => result.Errors.ShouldBeEmpty(),
            () => result.TargetFramework.ShouldBeNull(),
            () => _project.Dotnet.Calls.ShouldHaveSingleItem().Arguments[^1].ShouldBe("-p:targetframework=net8.0"));
    }

    [Fact]
    public async Task A_cancelled_build_stops()
    {
        Project(("A.fs", Add));
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => new FSharpLanguageModule { DotnetCommand = _project.Dotnet.FilePath }.BuildAsync(
            new MutationBuildRequest(_project.FilePath, Output, MutationFilter.All), stop.Token));
    }

    [Fact]
    public async Task Files_that_are_left_out_missing_or_broken_are_not_mutated()
    {
        Project(
            ("Broken.fs", "module Broken\nlet a = 1 + 2\nlet =\n"), ("Broken.fsi", "module Broken\nval =\n"), ("Out.fs", Add), ("obj/Generated.fs", Add), ("Gone.fs", Add), ("A.fs", Add));
        File.Delete(_project.PathOf("Gone.fs"));

        MutationBuildResult result = await BuildAsync(filter: MutationFilter.All with { ExcludeFiles = ["Out.fs"] });

        Assert.Equal("A.fs", Assert.Single(result.Mutants).FilePath);
        Assert.Equal(["Broken.fs has syntax errors; it is not mutated."], result.Warnings);
        Assert.False(File.Exists(MutatedPath("Out.fs")));
    }

    [Fact]
    public async Task A_request_is_needed() =>
        await Assert.ThrowsAsync<ArgumentNullException>("request", () => new FSharpLanguageModule().BuildAsync(null!, TestContext.Current.CancellationToken));

    [Fact]
    public async Task Code_is_read_with_the_symbols_of_the_project()
    {
        Project(("A.fs", "module A\n#if EXTRA\nlet f (a: int) b = a + b\n#else\nlet f (a: int) b = a * b\n#endif\n"));
        _project.Answer([.. FSharpCode.Options, "--define:EXTRA", "A.fs"]);

        Assert.Equal("a + b", Assert.Single((await BuildAsync()).Mutants).OriginalText);
    }

    [Fact]
    public async Task Changes_the_layout_does_not_allow_are_left_out()
    {
        // The switch would move the first call to the right, away from the second.
        const string source = "module B\nlet f (x: int) = if x > 0 then printfn \"a\"\n                               printfn \"b\"\nlet g (x: int) =\n    x > 1\n";
        Project(("B.fs", source));

        MutationBuildResult result = await BuildAsync("rel.gt-to-ge");

        Assert.Empty(result.Warnings);
        Assert.Equal("x > 1", Assert.Single(result.Mutants).OriginalText);
    }

    [Fact]
    public async Task The_folder_of_the_assembly_is_made()
    {
        Project(("A.fs", Add));
        Directory.Delete(_project.PathOf("out"), recursive: true);

        MutationBuildResult result = await BuildAsync();

        Assert.NotEmpty(result.Errors); // the fake fsc writes no assembly
        Assert.True(Directory.Exists(Path.GetDirectoryName(Artifact)));
    }

    [Fact]
    public async Task A_project_without_mutants_still_builds()
    {
        Project(("A.fs", "module A\nlet x = 1\n"));

        MutationBuildResult result = await BuildAsync();

        Assert.Empty(result.Mutants);
        Assert.Empty(result.Errors);
        Assert.Equal(Artifact, result.ArtifactPath);
        Assert.Equal(FSharpLanguageModule.ControlSource(0), await File.ReadAllTextAsync(MutatedPath("MutateNet.MutantControl.g.fs"), TestContext.Current.CancellationToken));
        Assert.False(File.Exists(MutatedPath("A.fs")));
    }

    [Theory]
    [InlineData("--optimize+", true)]
    [InlineData("--optimize", true)]
    [InlineData("-O", true)]
    [InlineData("--optimize-", false)]
    public async Task An_optimized_build_gets_a_warning(string option, bool warns)
    {
        Project(("A.fs", "module A\n"));
        _project.Answer([.. FSharpCode.Options, option, "A.fs"]);

        MutationBuildResult result = await BuildAsync();

        Assert.Equal(
            warns
                ? ["The project compiles F# with optimizations on (a Release build): the test assembly may have inlined small functions from it, and mutants there cannot be seen by the tests. Mutate a Debug build (the default) for exact results."]
                : [],
            result.Warnings);
    }

    [Fact]
    public async Task Without_types_only_the_mutants_that_need_none_are_made()
    {
        Project(("A.fs", "module A\nlet f (xs: int list) = List.head xs + 1\n"));
        // Not even FSharp.Core. Without a profile F# finds the .NET Framework on Windows, and with this one .NET elsewhere.
        string[] profile = OperatingSystem.IsWindows() ? ["--targetprofile:netcore"] : [];
        _project.Answer(["--noframework", "--simpleresolution", .. profile, "--target:library", "A.fs"]);

        MutationBuildResult result = await BuildAsync("*");

        string warning = Assert.Single(result.Warnings);
        Assert.StartsWith(
            "Calc.fsproj could not be type-checked, so mutators that need types (collection functions, string, date and regex methods, return values) find nothing: The type ",
            warning,
            StringComparison.Ordinal);
        Assert.Equal(["arith.plus-to-minus", "number.to-zero"], result.Mutants.Select(m => m.MutatorId));
    }

    [Fact]
    public async Task Code_that_does_not_type_check_keeps_the_mutants_of_what_does()
    {
        Project(("A.fs", "module A\nlet f (xs: int list) = List.head xs\nlet g = missing\n"));

        MutationBuildResult result = await BuildAsync("linq.*");

        Assert.Empty(result.Warnings);
        Assert.Equal(["linq.first-to-last", "linq.first-to-firstordefault"], result.Mutants.Select(m => m.MutatorId));
    }

    [Fact]
    public async Task A_command_line_that_cannot_be_read_fails_the_build()
    {
        _project.Dotnet.Answer(new FakeAnswer { Output = "nothing" });

        MutationBuildResult result = await BuildAsync();

        Assert.Equal(["MSBuild could not read the compiler command line of Calc.fsproj."], result.Errors);
        Assert.Equal(("Calc", _project.FilePath, "fsharp", null), (result.ProjectName, result.ProjectPath, result.Language, result.ArtifactPath));
        Assert.Empty(result.Mutants);
        Assert.Equal(["load"], result.Timings!.Phases.Select(p => p.Key));
    }

    [Fact]
    public async Task A_mutant_that_does_not_compile_is_left_out_of_the_next_build()
    {
        Project(("A.fs", "module A\nlet f (a: int) b = a + b\nlet g (a: int) b = a * b\n"));
        string mutated = MutatedPath("A.fs");
        _project.Fsc.Answer(Errors($"{mutated}(2,70): error FS0001: first", $"{mutated}(2,70): error FS0002: second"), new FakeAnswer());

        MutationBuildResult result = await BuildAsync();

        Assert.Empty(result.Errors);
        Assert.Equal([MutantStatus.CompileError, MutantStatus.Pending], result.Mutants.Select(m => m.Status));
        Assert.Equal(["A.fs(2,70): error FS0001: first", null], result.Mutants.Select(m => m.StatusReason));
        Assert.Equal(["load", "analyze", "build", "build 2"], result.Timings!.Phases.Select(p => p.Key));
        Assert.Equal(
            $"module A\nlet f (a: int) b = a + b\nlet g (a: int) b = (if {Is} 2 then (a) / (b) else a * b)\n",
            await File.ReadAllTextAsync(mutated, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Errors_outside_of_the_mutants_fail_the_build()
    {
        Project(("A.fs", Add));
        _project.Fsc.Answer(new FakeAnswer { Output = string.Join('\n', Enumerable.Range(1, 12).Select(i => $"/other/X.fs({i},1): error FS0001: no {i}")), ExitCode = 1 });

        MutationBuildResult result = await BuildAsync();

        Assert.Equal(
            ["The mutated F# project does not compile, and the errors are not in a mutant:", .. Enumerable.Range(1, 10).Select(i => $"X.fs({i},1): error FS0001: no {i}")],
            result.Errors);
        Assert.Empty(result.Mutants);
        Assert.Single(_project.Fsc.Calls);
    }

    [Fact]
    public async Task Output_without_errors_is_shown_from_its_end()
    {
        Project(("A.fs", Add));
        _project.Fsc.Answer(new FakeAnswer { Output = string.Join('\n', Enumerable.Range(1, 25)), Error = "crashed\n", ExitCode = 1 });

        MutationBuildResult result = await BuildAsync();

        Assert.Equal(
            ["The mutated F# project does not compile, and the errors are not in a mutant:", .. Enumerable.Range(7, 19).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)), "crashed"],
            result.Errors.Select(e => e.TrimEnd('\r')));
    }

    [Fact]
    public async Task A_compile_without_an_assembly_fails()
    {
        Project(("A.fs", Add));
        File.Delete(Artifact);

        MutationBuildResult result = await BuildAsync();

        Assert.Equal(["The mutated F# project does not compile, and the errors are not in a mutant:", ""], result.Errors);
    }

    [Fact]
    public async Task After_seven_builds_whole_files_are_given_up()
    {
        string source = "module A\n" + string.Concat(Enumerable.Range(1, 10).Select(i => $"let f{i} (a: int) b = a + b\n"));
        Project(("A.fs", source), ("B.fs", Add));
        _project.Fsc.Answer([.. Enumerable.Range(1, 8).Select(i => Errors($"{MutatedPath("A.fs")}({i + 1},1): error FS0001: no {i}")), new FakeAnswer()]);

        MutationBuildResult result = await BuildAsync();

        Assert.Empty(result.Errors);
        Assert.Equal(
            [.. Enumerable.Range(1, 7).Select(i => $"A.fs({i + 1},1): error FS0001: no {i}"), .. Enumerable.Repeat("A.fs(9,1): error FS0001: no 8", 3), null],
            result.Mutants.Select(m => m.StatusReason));
        Assert.Equal(9, _project.Fsc.Calls.Count);
    }

    [Fact]
    public async Task The_twelfth_build_is_the_last()
    {
        Project([.. Enumerable.Range(1, 13).Select(i => ($"F{i}.fs", $"module F{i}\nlet f (a: int) b = a + b\n"))]);
        _project.Fsc.Answer([.. Enumerable.Range(1, 13).Select(i => Errors($"{MutatedPath($"F{i}.fs")}(2,1): error FS0001: no {i}"))]);

        MutationBuildResult result = await BuildAsync();

        Assert.Equal(["The mutated F# project does not compile, and the errors are not in a mutant:", "F12.fs(2,1): error FS0001: no 12"], result.Errors);
        Assert.Equal(12, _project.Fsc.Calls.Count);
    }

    [Theory]
    [InlineData("A.fs", true)]
    [InlineData("sub/B.fs", true)]
    [InlineData("object/B.fs", true)]
    [InlineData("sub/Skipped.fs", false)]
    [InlineData("Other.txt", false)]
    [InlineData("obj/A.fs", false)]
    [InlineData("../A.fs", false)]
    [InlineData("/drive/A.fs", false)]
    public void Files_are_selected_by_globs_inside_of_the_project(string path, bool included)
    {
        var filter = MutationFilter.All with { IncludeFiles = ["*.fs", "**/*.fs"], ExcludeFiles = ["**/Skipped.fs", "x"] };

        Assert.Equal(included, new FileSelector(filter).Includes(path));
    }

    [Fact]
    public void All_files_of_the_project_are_selected_without_globs()
    {
        var selector = new FileSelector(MutationFilter.All);

        Assert.True(selector.Includes("A.fs"));
        Assert.False(selector.Includes("obj/A.fs"));
    }

    [Fact]
    public void Keys_tell_repeats_apart_and_lines_and_columns_count_from_one()
    {
        const string source = "module M\nlet f a b = a + b, a + b\nlet g a b = a + b";
        List<Mutant> mutants = FSharpLanguageModule.CreateMutants("M.fs", source, FSharpCode.Find(source), 3);

        Assert.Equal([3, 4, 5], mutants.Select(m => m.Id));
        Assert.Equal([new SourceLocation(2, 13, 2, 18, 21, 5), new SourceLocation(2, 20, 2, 25, 28, 5), new SourceLocation(3, 13, 3, 18, 46, 5)], mutants.Select(m => m.Location));
        MutantKey Key(string line, int occurrence) =>
            MutantKeyBuilder.Create().Append("fsharp").Append("M.fs").Append(line).Append("a + b").Append("arith.plus-to-minus").Append(occurrence).Build();
        Assert.Equal([Key("let f a b = a + b, a + b", 0), Key("let f a b = a + b, a + b", 1), Key("let g a b = a + b", 0)], mutants.Select(m => m.Key));
    }

    [Fact]
    public void A_mutant_over_several_lines_ends_where_its_text_does()
    {
        const string source = "module M\nlet f a b =\n    a\n    + b\n";

        Mutant mutant = Assert.Single(FSharpLanguageModule.CreateMutants("M.fs", source, FSharpCode.Find(source), 1));

        Assert.Equal(new SourceLocation(3, 5, 4, 8, 25, 9), mutant.Location);
    }

    [Fact]
    public void A_mutant_that_leaves_tasks_running_or_keeps_a_value_from_being_filled_needs_a_host_of_its_own()
    {
        const string source = """
            module M
            open System.Threading.Tasks
            let mutable table : string = null
            let all (a: Task) (b: Task) = Task.WhenAll(a, b)
            let fill (a: int) = if isNull table || a > 3 then table <- "x"
            let plain (a: int) = a > 4
            """;

        List<Mutant> mutants = FSharpLanguageModule.CreateMutants("M.fs", source, FSharpCode.Find(source, id => id is "async.whenall-to-whenany" or "rel.gt-to-ge", typed: true), 1);

        mutants.Select(m => (m.OriginalText, m.NeedsFreshHost)).ShouldBe([("Task.WhenAll(a, b)", true), ("a > 3", true), ("a > 4", false)]);
    }

    [Fact]
    public void A_removed_match_arm_is_shown_whole()
    {
        const string source = "let f x =\n    match x with\n    | 1 -> 2\n    | _ -> 3";
        FSharpCandidate candidate = Assert.Single(FSharpCode.Find(source, id => id == "switch.remove-arm"));

        Mutant mutant = Assert.Single(FSharpLanguageModule.CreateMutants("M.fs", source, [candidate], 1));

        Assert.Equal(("1 -> 2", ""), (mutant.OriginalText, mutant.ReplacementText));
        Assert.Equal(new SourceLocation(3, 7, 3, 13, 33, 6), mutant.Location);
        Assert.Equal(MutantKeyBuilder.Create().Append("fsharp").Append("M.fs").Append("| 1 -> 2").Append("1 -> 2").Append("switch.remove-arm").Append(0).Build(), mutant.Key);
    }

    [Fact]
    public void The_first_character_of_a_file_is_at_line_and_column_one()
    {
        const string source = "g 1\ng 2";

        Assert.Equal(
            [new SourceLocation(1, 1, 1, 4, 0, 3), new SourceLocation(2, 1, 2, 4, 4, 3)],
            FSharpLanguageModule.CreateMutants("M.fs", source, FSharpCode.Find(source, id => id == "statement.remove-void-call"), 1).Select(m => m.Location));
    }
}
