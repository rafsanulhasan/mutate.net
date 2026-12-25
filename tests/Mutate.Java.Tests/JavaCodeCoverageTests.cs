using System.IO.Compression;
using MutateNet.Core;
using MutateNet.Testing;
using MutateNet.Tree;

namespace MutateNet.Java.Tests;

/// <summary><see cref="JavaCodeCoverage"/> with a fake Java and engine, and jars that are there already.</summary>
public sealed class JavaCodeCoverageTests : IDisposable
{
    private const string Xml = """<report><package name="shop"><sourcefile name="Cart.java"><line nr="3" mi="0" ci="2" mb="0" cb="0"/></sourcefile></package></report>""";
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-java-coverage-").FullName;
    private readonly FakeCommand _core = new(new FakeAnswer { Output = """["src/shop/Cart.java"]""" });
    private readonly FakeCommand _java = new();

    private string Work => Path.Combine(_root, "work");

    private string Tools => Path.Combine(_root, "tools");

    private string Counts => Path.Combine(Work, "jacoco.exec");

    private string Classes => Path.Combine(_root, "classes");

    public JavaCodeCoverageTests()
    {
        Directory.CreateDirectory(Tools);
        Directory.CreateDirectory(Classes);
        string agent = Path.Combine(Tools, $"org.jacoco.agent-{JavaCodeCoverage.Version}.jar"), cli = Path.Combine(Tools, $"org.jacoco.cli-{JavaCodeCoverage.Version}.jar");
        using (ZipArchive archive = ZipFile.Open(agent, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(archive.CreateEntry("jacocoagent.jar").Open());
            writer.Write("the agent");
        }

        File.WriteAllText(cli, "");
        // What an earlier run resolved.
        File.WriteAllLines(Path.Combine(Tools, "jacoco.txt"), [$"org.jacoco:org.jacoco.agent:{JavaCodeCoverage.Version},org.jacoco:org.jacoco.cli:{JavaCodeCoverage.Version}", agent, cli]);
    }

    public void Dispose()
    {
        _core.Dispose();
        _java.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static FakeAnswer Lists(int exitCode = 0) => new()
    {
        WhenArgument = "list",
        FileArgument = "list",
        FileText = "id-a\tadds()\tshop.CartTest\tfast\nid-b\tsums()\tshop.CartTest\t\n",
        ExitCode = exitCode,
        Error = "no list",
    };

    private FakeAnswer Runs(bool counts = true) => new() { WhenArgument = "once", FilePath = counts ? Counts : null, FileText = "counts", ExitCode = 1, Error = "a test failed" };

    private static FakeAnswer Reports(int exitCode = 0) => new() { WhenArgument = "report", FileArgument = "--xml", FileText = Xml, ExitCode = exitCode, Error = "bad counts" };

    private Task<CodeCoverage> MeasureAsync(string? filter = null, bool preview = false) => JavaCodeCoverage.MeasureAsync(
        new JavaEngine(new TreeEngine(_core.FilePath), _java.FilePath),
        new JavaCoverageSetup(Path.Combine(_root, "pom.xml"), ["src"], [Classes, Path.Combine(_root, "gone")], ["a.jar"]),
        new JavaTestSetup(_root, ["a.jar"], [Classes, Path.Combine(_root, "gone")], [], "pattern", 1, preview),
        MutationFilter.All,
        filter is null ? null : TestFilter.Parse(filter),
        Work,
        Tools,
        TestContext.Current.CancellationToken);

    [Fact]
    public async Task The_tests_run_once_with_the_agent()
    {
        _java.Answer(Runs(), Reports());

        Assert.Equal((1, 1), (await MeasureAsync()).ToReport() is { Lines: { } lines } ? (lines.Covered, lines.Total) : default);

        Assert.Equal(2, _java.Calls.Count);
        Assert.StartsWith($"-javaagent:{Path.Combine(Work, "jacocoagent.jar")}=destfile={Counts},", _java.Calls[0].Arguments[0], StringComparison.Ordinal);
        Assert.Equal(["MutateRunner", "once", "", "pattern", Classes], _java.Calls[0].Arguments[^5..]);
        Assert.DoesNotContain("--enable-preview", _java.Calls[0].Arguments);
        Assert.Equal(["report", Counts, "--classfiles", Classes, "--xml", Path.Combine(Work, "jacoco.xml")], _java.Calls[1].Arguments[3..]);
        Assert.Equal("the agent", await File.ReadAllTextAsync(Path.Combine(Work, "jacocoagent.jar"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_filter_chooses_from_the_list_of_tests()
    {
        _java.Answer(Lists(), Runs(), Reports());

        await MeasureAsync("Name~adds", preview: true);

        Assert.All(_java.Calls.Take(2), c => Assert.Contains("--enable-preview", c.Arguments));
        string chosen = Path.Combine(Work, "tests.txt");
        Assert.Equal(["MutateRunner", "once", chosen, "pattern", Classes], _java.Calls[1].Arguments[^5..]);
        Assert.Equal(["id-a"], await File.ReadAllLinesAsync(chosen, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task What_failed_is_named()
    {
        _java.Answer(Runs(counts: false));
        Assert.Equal("the tests gave no figures (exit code 1): a test failed", await ErrorAsync(null));

        _java.Answer(Lists(exitCode: 1));
        Assert.Equal("Listing the tests failed: no list", await ErrorAsync("Name~adds"));

        _java.Answer(Runs(), Reports(exitCode: 1));
        Assert.Equal("JaCoCo's report failed: bad counts", await ErrorAsync(null));

        async Task<string> ErrorAsync(string? filter) => (await Assert.ThrowsAsync<InvalidOperationException>(() => MeasureAsync(filter))).Message;
    }
}
