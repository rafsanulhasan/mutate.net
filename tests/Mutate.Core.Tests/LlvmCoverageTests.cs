using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Core.Tests;

/// <summary>Reading what llvm-cov writes, as rustc's and Clang's users get it.</summary>
public sealed class LlvmCoverageTests
{
    private const string Lcov = """
        SF:/work/a.cpp
        FN:3,_Z4pickIiET_S0_S0_
        FN:3,_Z4pickIdET_S0_S0_
        FN:9,main
        FN:20,a,b
        FNDA:0,_Z4pickIiET_S0_S0_
        FNDA:2,_Z4pickIdET_S0_S0_
        FNDA:0,main
        FNDA:1,a,b
        FNDA:1,unknown
        FNF:3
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
        FN:1,x
        FNDA:1,x
        DA:1,1
        BRDA:1,0,0,1
        end_of_record

        """;

    private static ReportCoverage Read(string? json, Func<string, int, bool>? leftOut = null)
    {
        var coverage = new CodeCoverage();
        LlvmCoverage.Read(new LlvmCoverage.Export(Lcov, json), path => path.StartsWith("/work/", StringComparison.Ordinal) ? path[6..] : null, leftOut ?? ((_, _) => false), coverage);
        return coverage.ToReport();
    }

    private static string Json(string branches, string expansions = "") =>
        $$"""{"data":[{"files":[{"filename":"/usr/include/vector","expansions":[],"branches":[[1,1,1,2,1,0,0,0,4]]},{"filename":"/work/a.cpp","branches":[{{branches}}],"expansions":[{{expansions}}]}]}]}""";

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
    [InlineData(null)]
    // Two conditions, not one twice.
    [InlineData("[4,5,4,9,0,1,0,0,4],[4,15,4,19,3,0,0,0,4]")]
    // A count that does not fit: better too many than wrong ones.
    [InlineData("[4,5,4,9,0,1,0,0,4],[4,5,4,9,0,1,0,0,4],[4,5,4,9,3,0,0,0,4]")]
    [InlineData("[4,5,4,9,0,1,0,0,4],[4,15,4,19,0,1,0,0,4],[4,5,4,9,3,0,0,0,4],[4,15,4,19,0,1,0,0,4],[4,5,4,9,3,0,0,0,4]")]
    public void Other_branches_of_a_line_stay_apart(string? branches)
    {
        ReportFileCoverage file = Read(branches is null ? null : Json(branches)).Files!.ShouldHaveSingleItem();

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
        ReportCoverage report = Read(null, (file, line) => file == "a.cpp" && line >= 9);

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

            InvalidOperationException error = await Should.ThrowAsync<InvalidOperationException>(() => LlvmCoverage.ExportAsync(work, ["a"], ["b"], branches: true, work, TestContext.Current.CancellationToken));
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
        const string Two = "SF:/work/a.c\nFN:3,main\nFN:5,main\nFNDA:0,main\nDA:3,1\nDA:4,1\nBRDA:3,0,0,1\nBRDA:3,0,1,1\nBRDA:4,0,0,1\nend_of_record\nSF:/work/b.c\nFN:7,g\nFNDA:4,main\nFNDA:4,g\nDA:7,1\nBRDA:7,0,0,0\nend_of_record\n";
        var coverage = new CodeCoverage();

        LlvmCoverage.Read(new LlvmCoverage.Export(Two, null), path => path[6..], (file, line) => (file, line) == ("a.c", 3), coverage);

        IReadOnlyList<ReportFileCoverage> files = coverage.ToReport().Files!;
        // The last place of a name counts, so main is not in the line that is left out.
        Assert.Multiple(
            () => files[0].Methods.ShouldBe(new CoverageFigure(0, 1)),
            () => (files[1].Methods, files[1].Branches).ShouldBe((new CoverageFigure(1, 1), new CoverageFigure(0, 1))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_counts_are_merged_and_exported(bool branches)
    {
        string root = Directory.CreateTempSubdirectory("mutate-llvm-").FullName, bin = Path.Combine(root, "bin"), work = Path.Combine(root, "work");
        try
        {
            Directory.CreateDirectory(work);
            using FakeCommand tools = FakeCommand.Tools(bin, ["llvm-profdata", "llvm-cov"],
                new FakeAnswer { WhenArgument = "--format=lcov", Output = "lcov" },
                new FakeAnswer { WhenArgument = "--skip-functions", Output = "json" },
                new FakeAnswer { WhenArgument = "merge" });

            LlvmCoverage.Export export = await new CallersContext().CheckAsync(() => LlvmCoverage.ExportAsync(bin, ["1.profraw", "2.profraw"], ["b/a.o", @"b\b.o"], branches, work, TestContext.Current.CancellationToken));

            ((export.Lcov.Trim(), export.Json?.Trim())).ShouldBe(("lcov", branches ? "json" : null));
            string merged = $"--instr-profile={Path.Combine(work, "counts.profdata")}", programs = "@" + Path.Combine(work, "programs.txt");
            Assert.Multiple(
                () => tools.Calls[0].Arguments.ShouldBe(["merge", "-sparse", "--failure-mode=all", $"--input-files={Path.Combine(work, "counts.txt")}", "-o", Path.Combine(work, "counts.profdata")]),
                () => tools.Calls.Skip(1).Select(c => c.Arguments).OrderBy(a => a[1], StringComparer.Ordinal).ShouldBe(branches ? [["export", "--format=lcov", merged, programs], ["export", "--skip-functions", merged, programs]] : [["export", "--format=lcov", merged, programs]]));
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
        var export = new LlvmCoverage.Export("", null);
        (await Should.ThrowAsync<ArgumentNullException>(() => LlvmCoverage.ExportAsync("", null!, [], false, "", TestContext.Current.CancellationToken))).ParamName.ShouldBe("counts");
        (await Should.ThrowAsync<ArgumentNullException>(() => LlvmCoverage.ExportAsync("", [], null!, false, "", TestContext.Current.CancellationToken))).ParamName.ShouldBe("programs");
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
