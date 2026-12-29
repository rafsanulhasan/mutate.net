using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Core.Tests;

/// <summary>Reading what llvm-cov writes, as rustc's and Clang's users get it.</summary>
public sealed class LlvmCoverageTests
{
    private const string Lcov = """
        SF:/work/a.cpp
        DA:3,2
        DA:4,1
        DA:9,0
        DA:20,1
        BRDA:4,0,0,0
        BRDA:4,0,1,1
        BRDA:4,1,2,3
        BRDA:4,1,3,0
        BRDA:9,0,0,-
        BRDA:9,0,1,-
        BRDA:20,0,0,5
        end_of_record
        SF:/usr/include/vector
        DA:1,1
        BRDA:1,0,0,1
        end_of_record

        """;

    // pick is a template with two copies, of which one ran. The last function is of another file.
    private const string Functions =
        """{"count":0,"filenames":["/work/a.cpp"],"regions":[[3,30,5,2,0,0,0,0]]},{"count":2,"filenames":["/work/a.cpp"],"regions":[[3,30,5,2,2,0,0,0]]},{"count":0,"filenames":["/work/a.cpp"],"regions":[[9,12,12,2,0,0,0,0]]},{"count":1,"filenames":["/work/a.cpp"],"regions":[[20,5,22,2,1,0,0,0],[21,1,21,2,0,0,0,0]]},{"count":1,"filenames":["/usr/include/vector"],"regions":[[1,1,1,9,1,0,0,0]]}""";

    private static ReportCoverage Read(string json, Func<string, int, bool>? leftOut = null)
    {
        var coverage = new CodeCoverage();
        LlvmCoverage.Read(new LlvmCoverage.Export(Lcov, json), path => path.StartsWith("/work/", StringComparison.Ordinal) ? path[6..] : null, leftOut ?? ((_, _) => false), coverage);
        return coverage.ToReport();
    }

    private static string Json(string branches, string expansions = "") =>
        $$"""{"data":[{"files":[{"filename":"/usr/include/vector","expansions":[],"branches":[[1,1,1,2,1,0,0,0,4]]},{"filename":"/work/a.cpp","branches":[{{branches}}],"expansions":[{{expansions}}]}],"functions":[{{Functions}}]}]}""";

    [Fact]
    public void Copies_of_a_template_are_one_function_and_one_set_of_branches()
    {
        ReportCoverage report = Read(Json("[4,5,4,9,0,1,0,0,4],[4,5,4,9,3,0,0,0,4],[9,1,9,2,0,0,0,0,4]"));

        ReportFileCoverage file = Assert.Single(report.Files!);
        Assert.Equal("a.cpp", file.Path);
        Assert.Equal((3, 4), (file.Lines!.Covered, file.Lines.Total));
        Assert.Equal((2, 3), (file.Methods!.Covered, file.Methods.Total));
        // Both ways of line 4 ran, each in another copy.
        Assert.Equal((3, 5), (file.Branches!.Covered, file.Branches.Total));
        Assert.Equal(["9"], file.UncoveredLines);
        Assert.Empty(file.PartlyCoveredLines);
    }

    [Theory]
    [InlineData("")]
    // Two conditions, not one twice.
    [InlineData("[4,5,4,9,0,1,0,0,4],[4,15,4,19,3,0,0,0,4]")]
    // A count that does not fit: better too many than wrong ones.
    [InlineData("[4,5,4,9,0,1,0,0,4],[4,5,4,9,0,1,0,0,4],[4,5,4,9,3,0,0,0,4]")]
    [InlineData("[4,5,4,9,0,1,0,0,4],[4,15,4,19,0,1,0,0,4],[4,5,4,9,3,0,0,0,4],[4,15,4,19,0,1,0,0,4],[4,5,4,9,3,0,0,0,4]")]
    public void Other_branches_of_a_line_stay_apart(string branches)
    {
        ReportFileCoverage file = Read(Json(branches)).Files!.ShouldHaveSingleItem();

        Assert.Multiple(
            () => (file.Branches!.Covered, file.Branches.Total).ShouldBe((3, 7)),
            () => file.PartlyCoveredLines.ShouldBe(["4"]));
    }

    [Fact]
    public void Branches_of_a_macro_count_where_it_is_used()
    {
        const string Use = """{"filenames":["/work/a.cpp"],"source_region":[4,3,4,9,1,0,0,1],"branches":[[2,20,2,24,0,1,1,0,4]]}""";
        const string Again = """{"filenames":["/work/a.cpp"],"source_region":[4,30,4,39,1,0,0,1],"branches":[[2,20,2,24,3,0,1,0,4]]}""";
        const string Nothing = """{"filenames":["/work/a.cpp"],"source_region":[4,30,4,39,1,0,0,1]}""";

        Assert.Equal(5, Read(Json("", $"{Use},{Use},{Nothing}")).Branches!.Total);
        Assert.Equal(7, Read(Json("", $"{Use},{Again}")).Branches!.Total);
    }

    [Fact]
    public void Lines_that_are_left_out_have_no_figures()
    {
        ReportCoverage report = Read(Json(""), (file, line) => file == "a.cpp" && line >= 9);

        Assert.Equal((2, 2), (report.Lines!.Covered, report.Lines.Total));
        Assert.Equal((1, 1), (report.Methods!.Covered, report.Methods.Total));
        Assert.Equal(4, report.Branches!.Total);
    }

    [Fact]
    public async Task A_tool_that_fails_is_named()
    {
        string work = Directory.CreateTempSubdirectory("mutate-llvm-").FullName;
        using var tool = new FakeCommand(new FakeAnswer { ExitCode = 1, Error = "no counts\n" });
        try
        {
            foreach (string file in Directory.GetFiles(Path.GetDirectoryName(tool.FilePath)!))
            {
                string name = Path.GetFileName(file);
                File.Copy(file, Path.Combine(work, name == Path.GetFileName(tool.FilePath) ? Path.GetFileName(LlvmCoverage.Tool(work, "llvm-profdata")) : name));
            }

            InvalidOperationException error = await Should.ThrowAsync<InvalidOperationException>(() => LlvmCoverage.ExportAsync(work, ["a"], ["b"], work, TestContext.Current.CancellationToken));
            Assert.Multiple(
                () => error.Message.ShouldBe("llvm-profdata failed: no counts"),
                () => File.ReadAllLines(Path.Combine(work, "programs.txt")).ShouldBe(["\"--object\" \"b\""]));
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    [Fact]
    public void Each_file_has_its_own_functions_and_branches()
    {
        const string Two = "SF:/work/a.c\nDA:3,1\nDA:4,1\nBRDA:3,0,0,1\nBRDA:3,0,1,1\nBRDA:4,0,0,1\nend_of_record\nSF:/work/b.c\nDA:7,1\nBRDA:7,0,0,0\nend_of_record\n";
        const string Json = """{"data":[{"files":[],"functions":[{"count":7,"filenames":["/work/a.c"],"regions":[[3,1,4,2]]},{"count":0,"filenames":["/work/a.c"],"regions":[[5,1,6,2]]},{"count":4,"filenames":["/work/b.c"],"regions":[[7,1,8,2]]}]}]}""";
        var coverage = new CodeCoverage();

        LlvmCoverage.Read(new LlvmCoverage.Export(Two, Json), path => path[6..], (file, line) => (file, line) == ("a.c", 3), coverage);

        IReadOnlyList<ReportFileCoverage> files = coverage.ToReport().Files!;
        Assert.Multiple(
            () => files[0].Methods.ShouldBe(new CoverageFigure(0, 1)),
            () => (files[1].Methods, files[1].Branches).ShouldBe((new CoverageFigure(1, 1), new CoverageFigure(0, 1))));
    }

    [Fact]
    public void Lambdas_of_one_line_are_told_apart_and_one_that_never_ran_leaves_it_partly_covered()
    {
        const string Json = """{"data":[{"files":[],"functions":[{"count":1,"filenames":["/work/a.rs"],"regions":[[1,1,4,2]]},{"count":0,"filenames":["/work/a.rs"],"regions":[[2,20,2,30]]},{"count":3,"filenames":["/work/a.rs"],"regions":[[2,40,2,50]]},{"count":3,"filenames":["/work/a.rs"],"regions":[[3,40,3,50]]}]}]}""";
        var coverage = new CodeCoverage { HasBranches = false };

        LlvmCoverage.Read(new LlvmCoverage.Export("SF:/work/a.rs\nDA:1,1\nDA:2,3\nDA:3,3\nend_of_record\n", Json), path => path[6..], (_, _) => false, coverage);

        ReportFileCoverage file = coverage.ToReport().Files!.ShouldHaveSingleItem();
        Assert.Multiple(
            () => file.Methods.ShouldBe(new CoverageFigure(3, 4)),
            () => file.Lines.ShouldBe(new CoverageFigure(3, 3)),
            () => file.PartlyCoveredLines.ShouldBe(["2"]));
    }

    [Fact]
    public async Task The_counts_are_merged_and_exported()
    {
        string root = Directory.CreateTempSubdirectory("mutate-llvm-").FullName, bin = Path.Combine(root, "bin"), work = Path.Combine(root, "work");
        try
        {
            Directory.CreateDirectory(work);
            using FakeCommand tools = FakeCommand.Tools(bin, ["llvm-profdata", "llvm-cov"],
                new FakeAnswer { WhenArgument = "--format=lcov", Output = "lcov" },
                new FakeAnswer { WhenArgument = "merge" },
                new FakeAnswer { Output = "json" });

            LlvmCoverage.Export export = await new CallersContext().CheckAsync(() => LlvmCoverage.ExportAsync(bin, ["1.profraw", "2.profraw"], ["b/a.o", @"b\b.o"], work, TestContext.Current.CancellationToken));

            (export.Lcov.Trim(), export.Json.Trim()).ShouldBe(("lcov", "json"));
            string merged = $"--instr-profile={Path.Combine(work, "counts.profdata")}", programs = "@" + Path.Combine(work, "programs.txt");
            Assert.Multiple(
                () => tools.Calls[0].Arguments.ShouldBe(["merge", "-sparse", "--failure-mode=all", $"--input-files={Path.Combine(work, "counts.txt")}", "-o", Path.Combine(work, "counts.profdata")]),
                () => tools.Calls.Skip(1).Select(c => c.Arguments).OrderBy(a => a[1], StringComparer.Ordinal).ShouldBe([["export", "--format=lcov", merged, programs], ["export", merged, programs]]));
            (await File.ReadAllLinesAsync(Path.Combine(work, "counts.txt"), TestContext.Current.CancellationToken)).ShouldBe(["1.profraw", "2.profraw"]);
            (await File.ReadAllLinesAsync(Path.Combine(work, "programs.txt"), TestContext.Current.CancellationToken)).ShouldBe(["\"--object\" \"b/a.o\"", "\"--object\" \"b/b.o\""]);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Arguments_are_required()
    {
        var export = new LlvmCoverage.Export("", "{}");
        (await Should.ThrowAsync<ArgumentNullException>(() => LlvmCoverage.ExportAsync("", null!, [], "", TestContext.Current.CancellationToken))).ParamName.ShouldBe("counts");
        (await Should.ThrowAsync<ArgumentNullException>(() => LlvmCoverage.ExportAsync("", [], null!, "", TestContext.Current.CancellationToken))).ParamName.ShouldBe("programs");
        Assert.Multiple(
            () => Should.Throw<ArgumentNullException>(() => LlvmCoverage.Read(null!, p => p, (_, _) => false, new CodeCoverage())).ParamName.ShouldBe("export"),
            () => Should.Throw<ArgumentNullException>(() => LlvmCoverage.Read(export, null!, (_, _) => false, new CodeCoverage())).ParamName.ShouldBe("fileOf"),
            () => Should.Throw<ArgumentNullException>(() => LlvmCoverage.Read(export, p => p, null!, new CodeCoverage())).ParamName.ShouldBe("isLeftOut"),
            () => Should.Throw<ArgumentNullException>(() => LlvmCoverage.Read(export, p => p, (_, _) => false, null!)).ParamName.ShouldBe("coverage"));
    }

    [Fact]
    public void The_ways_of_a_branch_keep_their_order_in_every_copy()
    {
        // The first way ran in both copies, the second in none.
        const string Two = "SF:/work/a.c\nDA:3,1\nBRDA:3,0,0,1\nBRDA:3,0,1,0\nBRDA:3,1,0,2\nBRDA:3,1,1,-\nend_of_record\n";
        const string Json = """{"data":[{"files":[{"filename":"/work/a.c","expansions":[],"branches":[[3,1,3,5,1,0,0,0,4],[3,1,3,5,2,0,0,0,4]]}]}]}""";
        var coverage = new CodeCoverage();

        LlvmCoverage.Read(new LlvmCoverage.Export(Two, Json), path => path[6..], (_, _) => false, coverage);

        coverage.ToReport().Branches.ShouldBe(new CoverageFigure(1, 2));
    }
}
