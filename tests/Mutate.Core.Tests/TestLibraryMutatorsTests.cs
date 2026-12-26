using MutateNet.Core;

namespace MutateNet.Core.Tests;

public sealed class TestLibraryMutatorsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-libraries-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Project(string name, string package, params (string File, string Text)[] files)
    {
        string directory = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        string project = Path.Combine(directory, name + ".csproj");
        File.WriteAllText(project, $"""<Project><ItemGroup><PackageReference Include="{package}" /></ItemGroup></Project>""");
        foreach ((string file, string text) in files)
        {
            string path = Path.Combine(directory, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        return project;
    }

    private static string[] Groups(TestLibraryMatch match) => [.. match.Patterns.Select(p => p.Split('.')[1])];

    [Theory]
    [InlineData("gen.Sample(x => x > 0);", "algebra")]
    [InlineData("gen.SampleModelBased(a, b);", "algebra,specification,stateful")]
    [InlineData("gen.SampleMetamorphic(m);", "algebra,metamorphic")]
    [InlineData("gen.SampleParallel(a);", "algebra,parallel,stateful")]
    [InlineData("gen.Equality(f => f);", "algebra,equality")]
    [InlineData("Check.Hash(h => h.Add(x), 1);", "algebra,regression")]
    [InlineData("Check.Faster(a, b);", "algebra,performance")]
    [InlineData("Spec.From(x);", "algebra,specification")]
    public void Each_kind_of_CsCheck_test_turns_on_its_mutators(string test, string groups)
    {
        TestLibraryMatch match = Assert.Single(TestLibraryMutators.Detect([Project("Tests", "CsCheck", ("T.cs", test))]));

        Assert.Equal("CsCheck", match.Library);
        Assert.Equal(groups.Split(','), Groups(match));
    }

    [Theory]
    [InlineData("T.cs", "class Queue : Machine<Q, int[]> { }", "algebra,specification,stateful")]
    [InlineData("T.cs", "class Queue : ICommandGenerator<Q, int> { }", "algebra,specification,stateful")]
    [InlineData("Nested/T.fs", "Async.Parallel [ a; b ]", "algebra,parallel")]
    public void Each_kind_of_FsCheck_test_turns_on_its_mutators(string file, string test, string groups)
    {
        TestLibraryMatch match = Assert.Single(TestLibraryMutators.Detect([Project("Tests", "FsCheck.Xunit.v3", (file, test))]));

        Assert.Equal("FsCheck", match.Library);
        Assert.Equal(groups.Split(','), Groups(match));
    }

    [Fact]
    public void A_comment_between_two_words_keeps_them_apart()
    {
        TestLibraryMatch match = Assert.Single(TestLibraryMutators.Detect([Project("Tests", "CsCheck", ("T.cs", "var t = new/* started below */Thread(Work);"))]));

        Assert.Equal(["algebra", "parallel"], Groups(match));
    }

    [Fact]
    public void Other_test_projects_and_build_output_turn_on_nothing()
    {
        Assert.Empty(TestLibraryMutators.Detect([Project("Tests", "xunit.v3", ("T.cs", "Parallel.For(0, 1, f);"), ("obj/G.cs", "using CsCheck;"))]));
        Assert.Empty(TestLibraryMutators.Detect([Path.Combine(_root, "missing", "Missing.csproj")]));
    }

    [Theory]
    [InlineData("""string s = "using CsCheck;";""")]
    [InlineData("""string s = "\\"; string t = "CsCheck \" CsCheck";""")]
    [InlineData("""string s = @"C:\"; string t = $@"a "" CsCheck";""")]
    [InlineData(""""var s = """using CsCheck; "Check" """;"""")]
    [InlineData(""""" string s = """"var t = """a"""; using CsCheck; var u = """b""";""""; """"")]
    [InlineData("char c = '\"'; // CsCheck")]
    [InlineData("/* one\n * CsCheck\n */ int x;")]
    [InlineData("/// <summary>As CsCheck does.</summary>")]
    public void Names_in_strings_and_comments_turn_on_nothing(string text) =>
        Assert.Empty(TestLibraryMutators.Detect([Project("Tests", "xunit.v3", ("T.cs", text))]));

    [Theory]
    [InlineData("""string s = ""; using CsCheck; string t = "";""")]
    [InlineData("""string s = "\\"; Use(CsCheck.Gen.Int, "\\");""")]
    [InlineData("""string s = @"C:\"; Use(CsCheck.Gen.Int, @"C:\");""")]
    [InlineData(""""var s = """a"""; using CsCheck; var t = """b""";"""")]
    [InlineData("char c = '\"'; using CsCheck; char d = '\"';")]
    [InlineData("char c = '\\''; using CsCheck; char d = '\\'';")]
    [InlineData("/* one */ using CsCheck; /* two */")]
    [InlineData("// one\nusing CsCheck;")]
    [InlineData("Gen<'a> 'b\nopen CsCheck")]
    public void Code_between_strings_and_comments_counts(string text) =>
        Assert.Equal("CsCheck", Assert.Single(TestLibraryMutators.Detect([Project("Tests", "xunit.v3", ("T.cs", text))])).Library);

    [Fact]
    public void The_patterns_join_the_users_own_and_an_exclusion_or_the_Basic_level_wins()
    {
        IReadOnlyList<TestLibraryMatch> matches = [new("CsCheck", ["property.algebra.*"])];
        var descriptor = new MutatorDescriptor("property.algebra.swap-operands", "property", "") { NeedsTestLibrary = true };
        MutationFilter user = MutationFilter.All with { IncludeMutators = ["time.*"] };

        MutationFilter extended = TestLibraryMutators.Include(user, matches);

        Assert.Equal(["time.*", "property.algebra.*"], extended.IncludeMutators);
        Assert.True(MutatorProfiles.IsEnabled(descriptor, extended));
        Assert.False(MutatorProfiles.IsEnabled(descriptor, user));
        Assert.False(MutatorProfiles.IsEnabled(descriptor, extended with { ExcludeMutators = ["property.*"] }));
        Assert.Same(user, TestLibraryMutators.Include(user, []));
        MutationFilter basic = user with { Level = MutationLevel.Basic };
        Assert.Same(basic, TestLibraryMutators.Include(basic, matches));
    }

    [Theory]
    [InlineData("Microsoft.Playwright", "class T { }")]
    [InlineData("Microsoft.Playwright.NUnit", "class T : PageTest { }")]
    [InlineData("Shared.Testing", "using Microsoft.Playwright;")]
    public void Playwright_tests_turn_on_the_mutators_of_pages_and_servers(string package, string test)
    {
        IReadOnlyList<TestLibraryMatch> matches = TestLibraryMutators.Detect([Project("Tests", package, ("T.cs", test))]);

        TestLibraryMatch match = matches.ShouldHaveSingleItem();
        Assert.Multiple(
            () => match.Library.ShouldBe("Playwright"),
            () => match.Patterns.ShouldBe(["playwright.page.*", "playwright.server.*"]),
            () => TestLibraryMutators.HasBrowserTests(matches).ShouldBeTrue(),
            () => TestLibraryMutators.HasBrowserTests([new("CsCheck", ["property.algebra.*"])]).ShouldBeFalse(),
            () => TestLibraryMutators.HasBrowserTests([new("CsCheck", ["property.algebra.*"]), match]).ShouldBeTrue(),
            () => Should.Throw<ArgumentNullException>(() => TestLibraryMutators.HasBrowserTests(null!)).ParamName.ShouldBe("matches"));
    }

    [Fact]
    public void A_test_project_can_be_named_by_its_folder()
    {
        Project("Other.Tests", "CsCheck", ("T.cs", "using CsCheck;"));
        string folder = Path.GetDirectoryName(Project("Tests", "Microsoft.Playwright", ("T.cs", "class T { }")))!;
        // Not a project file, so what it names does not count.
        File.Copy(Directory.GetFiles(Path.Combine(Path.GetDirectoryName(folder)!, "Other.Tests"), "*.*proj")[0], Path.Combine(folder, "old.txt"));

        TestLibraryMutators.Detect([folder]).ShouldHaveSingleItem().Library.ShouldBe("Playwright");
    }

    [Fact]
    public void Tests_that_use_threads_or_measure_time_are_known()
    {
        Assert.True(TestLibraryMutators.HasThreadedTests(MutationFilter.All with { IncludeMutators = ["property.parallel.*"] }));
        Assert.True(TestLibraryMutators.HasThreadedTests(MutationFilter.All with { IncludeMutators = ["property.performance.*"] }));
        Assert.False(TestLibraryMutators.HasThreadedTests(MutationFilter.All with { IncludeMutators = ["property.algebra.*"] }));
    }
}
