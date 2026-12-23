using MutateNet.Core;
using MutateNet.Mtp;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary>Which tests a run treats as architecture tests, and what it says about them.</summary>
public sealed class ArchitectureTestSelectionTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("mutate-selection-").FullName;
    private readonly string _rules;
    private readonly string _plain;

    public ArchitectureTestSelectionTests()
    {
        _rules = TestAssembly.Write(_directory, "Rules.Tests", ["NetArchTest.Rules"]);
        _plain = TestAssembly.Write(_directory, "Plain.Tests", []);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static DiscoveredTest Test(string method) => new(method, method, ClassName: "Tests", MethodName: method);

    [Fact]
    public void Tests_that_use_a_library_are_found()
    {
        var selection = ArchitectureTestSelection.Find([_plain, _rules, _rules], null);

        Assert.Equal([_rules], selection.Applications);
        Assert.Null(selection.For(_plain));
        Assert.Null(selection.For("unknown.dll"));
        Func<DiscoveredTest, bool> isRule = selection.For(_rules)!;
        Assert.True(isRule(Test("Rule")));
        Assert.False(isRule(Test("Plain")));
    }

    [Fact]
    public void A_filter_names_more_of_them_in_every_project()
    {
        Assert.True(TestFilter.TryParse("Name=Plain", out TestFilter? named, out _));
        var selection = ArchitectureTestSelection.Find([_plain, _rules], named);

        Assert.Equal([_plain, _rules], selection.Applications);
        Assert.True(selection.For(_plain)!(Test("Plain")));
        Assert.False(selection.For(_plain)!(Test("Rule")));
        Assert.True(selection.For(_rules)!(Test("Plain")));
        Assert.True(selection.For(_rules)!(Test("Rule")));
    }

    [Fact]
    public void The_run_says_where_they_are_and_how_many_mutants_are_for_them()
    {
        Assert.True(TestFilter.TryParse("Name=Plain", out TestFilter? named, out _));

        Assert.Null(ArchitectureTestSelection.Line(ArchitectureTestSelection.Find([_plain], null), [Mutant(1, origin: "architecture")]));
        Assert.Equal(
            "Architecture tests in Rules.Tests: left out, since there are no arch.* mutants for them",
            ArchitectureTestSelection.Line(ArchitectureTestSelection.Find([_rules, _plain], null), [Mutant(1)]));
        Assert.Equal(
            "Architecture tests in Rules.Tests, Plain.Tests: run on their own against 2 arch.* mutants",
            ArchitectureTestSelection.Line(ArchitectureTestSelection.Find([_rules, _plain], named), [Mutant(1), Mutant(2, origin: "architecture"), Mutant(3, origin: "architecture")]));
    }
}
