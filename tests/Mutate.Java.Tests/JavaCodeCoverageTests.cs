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

    private string[] Jars => [.. new[] { "cli", "agent" }.Select(n => Path.Combine(Tools, $"org.jacoco.{n}-{JavaCodeCoverage.Version}.jar"))];

    private string Classes => Path.Combine(_root, "classes");

    public JavaCodeCoverageTests()
    {
        Directory.CreateDirectory(Tools);
        Directory.CreateDirectory(Classes);
        using (ZipArchive archive = ZipFile.Open(Jars[1], ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(archive.CreateEntry("jacocoagent.jar").Open());
            writer.Write("the agent");
        }

        File.WriteAllText(Jars[0], "");
        // What an earlier run resolved.
        File.WriteAllLines(Path.Combine(Tools, "jacoco.txt"), [$"org.jacoco:org.jacoco.agent:{JavaCodeCoverage.Version},org.jacoco:org.jacoco.cli:{JavaCodeCoverage.Version}", .. Jars]);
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

        (await new CallersContext().CheckAsync(() => MeasureAsync())).ToReport().Lines.ShouldBe(new CoverageFigure(1, 1));

        _java.Calls.Count.ShouldBe(2);
        string classpath = Path.Combine(Work, "classpath.args");
        _java.Calls[0].Arguments.ShouldBe([
                $"-javaagent:{Path.Combine(Work, "jacocoagent.jar")}=destfile={Counts},excludes=mutatenet.*:MutateRunner*",
                "-XX:+UseSerialGC", "-XX:TieredStopAtLevel=1", "-ea", $"-Dbasedir={_root}", "@" + classpath,
                "MutateRunner", "once", "", "pattern", Classes,
            ]);
        (await File.ReadAllTextAsync(classpath, TestContext.Current.CancellationToken)).ShouldBe("-cp\n\"a.jar\"\n");
        Assert.Multiple(
            () => _java.Calls[1].Arguments.ShouldBe(["-cp", string.Join(Path.PathSeparator, Jars), "org.jacoco.cli.internal.Main", "report", Counts, "--classfiles", Classes, "--xml", Path.Combine(Work, "jacoco.xml")]),
            () => _core.Calls.ShouldHaveSingleItem().Arguments.ShouldBe(["files", "--language", "java", "--root", _root, "--source", "src"]));
        (await File.ReadAllTextAsync(Path.Combine(Work, "jacocoagent.jar"), TestContext.Current.CancellationToken)).ShouldBe("the agent");
    }

    [Fact]
    public async Task A_filter_chooses_from_the_list_of_tests()
    {
        _java.Answer(Lists(), Runs(), Reports());

        await MeasureAsync("Name~adds&Category=fast", preview: true);

        Assert.All(_java.Calls.Take(2), c => c.Arguments.ShouldContain("--enable-preview"));
        string chosen = Path.Combine(Work, "tests.txt");
        Assert.Multiple(
            () => _java.Calls[0].Arguments[^5..].ShouldBe(["MutateRunner", "list", Path.Combine(Work, "all-tests.txt"), "pattern", Classes]),
            () => _java.Calls[1].Arguments[^5..].ShouldBe(["MutateRunner", "once", chosen, "pattern", Classes]));
        (await File.ReadAllLinesAsync(chosen, TestContext.Current.CancellationToken)).ShouldBe(["id-a"]);
    }

    [Fact]
    public async Task What_failed_is_named()
    {
        _java.Answer(Runs(counts: false));
        (await ErrorAsync(null)).ShouldBe("the tests gave no figures (exit code 1): a test failed");

        _java.Answer(Lists(exitCode: 1));
        (await ErrorAsync("Name~adds")).ShouldBe("Listing the tests failed: no list");

        _java.Answer(Runs(), Reports(exitCode: 1));
        (await ErrorAsync(null)).ShouldBe("JaCoCo's report failed: bad counts");

        async Task<string> ErrorAsync(string? filter) => (await Should.ThrowAsync<InvalidOperationException>(() => MeasureAsync(filter))).Message;
    }

    [Fact]
    public async Task Arguments_are_required()
    {
        var engine = new JavaEngine(new TreeEngine(""), "");
        var setup = new JavaCoverageSetup("", [], [], []);
        var tests = new JavaTestSetup("", [], [], [], "", 0, false);
        CancellationToken token = TestContext.Current.CancellationToken;
        (await Should.ThrowAsync<ArgumentNullException>(() => JavaCodeCoverage.MeasureAsync(null!, setup, tests, MutationFilter.All, null, Work, Tools, token))).ParamName.ShouldBe("engine");
        (await Should.ThrowAsync<ArgumentNullException>(() => JavaCodeCoverage.MeasureAsync(engine, null!, tests, MutationFilter.All, null, Work, Tools, token))).ParamName.ShouldBe("setup");
        (await Should.ThrowAsync<ArgumentNullException>(() => JavaCodeCoverage.MeasureAsync(engine, setup, null!, MutationFilter.All, null, Work, Tools, token))).ParamName.ShouldBe("tests");
    }

    [Fact]
    public void A_report_is_read_by_package_and_file()
    {
        const string xml = """
            <report><group name="all">
              <package name="shop">
                <class name="shop/Gone" sourcefilename="Gone.java"><method name="m" desc="()V"><counter type="METHOD" missed="0" covered="1"/></method></class>
                <class name="shop/Cart" sourcefilename="Cart.java">
                  <method name="add" desc="(I)V"><counter type="LINE" missed="1" covered="0"/><counter type="METHOD" missed="0" covered="1"/></method>
                  <method name="add" desc="()V"><counter type="LINE" missed="0" covered="1"/><counter type="METHOD" missed="1" covered="0"/></method>
                  <method name="end" desc="()V"><counter type="METHOD" missed="1" covered="0"/></method>
                </class>
                <sourcefile name="Gone.java"><line nr="1" mi="0" ci="1" mb="0" cb="0"/></sourcefile>
                <sourcefile name="Cart.java"><line nr="3" mi="0" ci="2" mb="3" cb="1"/><line nr="4" mi="2" ci="0" mb="0" cb="0"/></sourcefile>
              </package>
              <package name="">
                <class name="Lambda"><method name="m" desc="()V"/></class>
                <class name="Main" sourcefilename="Main.java"><method name="main" desc="()V"><counter type="METHOD" missed="0" covered="1"/></method></class>
              </package>
            </group></report>
            """;

        ReportCoverage report = JavaCodeCoverage.Read(xml, ["src", "src/more", "other"], ["src/shop/Cart.java", "src/more/Main.java", "src2/shop/Gone.java", "src2shop/Cart.java"]).ToReport();

        report.Files!.Select(f => (f.Path, f.Lines, f.Branches, f.Methods)).ShouldBe(
            [
                ("src/more/Main.java", new CoverageFigure(0, 0), new CoverageFigure(0, 0), new CoverageFigure(1, 1)),
                ("src/shop/Cart.java", new CoverageFigure(1, 2), new CoverageFigure(1, 4), new CoverageFigure(1, 3)),
            ],
            ignoreOrder: true);
        report.Files!.Single(f => f.Path == "src/shop/Cart.java").UncoveredLines.ShouldBe(["4"]);
    }

    [Theory]
    [InlineData("lambda$total$0", 0, 1, "3")]
    [InlineData("lambda$total$0", 1, 0, "")]
    [InlineData("total", 0, 1, "")]
    public void A_lambda_that_never_ran_leaves_its_line_partly_covered(string method, int covered, int missed, string partly)
    {
        string xml = $"""<report><package name="shop"><class name="shop/Cart" sourcefilename="Cart.java"><method name="{method}" desc="(I)I" line="3"><counter type="METHOD" missed="{missed}" covered="{covered}"/></method></class><sourcefile name="Cart.java"><line nr="3" mi="2" ci="2" mb="0" cb="0"/></sourcefile></package></report>""";

        ReportFileCoverage file = JavaCodeCoverage.Read(xml, ["src"], ["src/shop/Cart.java"]).ToReport().Files!.ShouldHaveSingleItem();

        Assert.Multiple(
            () => string.Join(' ', file.PartlyCoveredLines).ShouldBe(partly),
            () => file.Methods.ShouldBe(new CoverageFigure(covered, 1)));
    }

    [Fact]
    public void Sources_can_be_in_the_projects_own_folder() =>
        JavaCodeCoverage.Read(Xml, ["."], ["shop/Cart.java"]).ToReport().Lines.ShouldBe(new CoverageFigure(1, 1));
}
