using System.Text.Json;
using MutateNet.Core;
using MutateNet.Testing;
using MutateNet.Tree;

namespace MutateNet.Cpp.Tests;

/// <summary><see cref="CppCodeCoverage"/> with a fake engine, CMake and compiler: what it says when there are no figures.</summary>
public sealed class CppCodeCoverageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-cpp-coverage-").FullName;
    private readonly FakeCommand _core = new(new FakeAnswer { Output = """["a.c"]""" });
    private readonly FakeCommand _tools = new();

    private string Project => Path.Combine(_root, "shop");

    private string Output => Path.Combine(_root, "out");

    private string Build => Path.Combine(Output, "cpp", "code-coverage", "build");

    public CppCodeCoverageTests()
    {
        Directory.CreateDirectory(Project);
        Directory.CreateDirectory(Build);
        File.WriteAllText(Path.Combine(Project, "CMakeLists.txt"), "project(x)\n");
        // CTest is next to CMake.
        File.Copy(_tools.FilePath, new CppEngine(new TreeEngine(""), _tools.FilePath).CTestPath);
    }

    public void Dispose()
    {
        _core.Dispose();
        _tools.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    /// <summary>A copy of the fake program next to it.</summary>
    private string Tool(string name)
    {
        string path = Path.Combine(Path.GetDirectoryName(_tools.FilePath)!, Platform.Executable(name, OperatingSystem.IsWindows()));
        File.Copy(_tools.FilePath, path);
        return path;
    }

    /// <summary>CMake finds this compiler.</summary>
    private void Compiler(string id, string path, params FakeAnswer[] more) => _tools.Answer(
    [
        .. more,
        new FakeAnswer { WhenArgument = "-S", FilePath = Path.Combine(Build, "mutate-net-compiler.txt"), FileText = $"{id}\n{path}\n" },
        new FakeAnswer { WhenArgument = "--show-only=json-v1", Output = JsonSerializer.Serialize(new { tests = new[] { new { name = "t", command = new[] { _tools.FilePath, "--run" } } } }) },
        new FakeAnswer(),
    ]);

    private async Task<string?> NoteAsync(string project = "") => (await CppCodeCoverage.MeasureAsync(
        new CppLanguageModule(new CppEngine(new TreeEngine(_core.FilePath), _tools.FilePath) { Variable = _ => null }),
        Path.Combine(Project, project),
        MutationFilter.All,
        null,
        Output,
        TestContext.Current.CancellationToken)).ToReport().Note;

    [Theory]
    [InlineData("")]
    [InlineData("CMakeLists.txt")]
    public async Task Assembly_has_no_figures(string project)
    {
        _core.Answer(new FakeAnswer { Output = "[]" });

        Assert.Equal(CppCodeCoverage.Assembly, await NoteAsync(project));
        Assert.Empty(_tools.Calls);
    }

    [Theory]
    [InlineData("MSVC", "/vs/cl.exe", CppCodeCoverage.NoCounters)]
    [InlineData("Clang", "/llvm/clang-cl.exe", "Coverage is measured with GCC and Clang, and this project is built with clang-cl.exe.")]
    [InlineData("Intel", "/intel/icc", "Coverage is measured with GCC and Clang, and this project is built with icc.")]
    public async Task Other_compilers_have_no_figures(string id, string path, string note)
    {
        Compiler(id, path);

        Assert.Equal(note, await NoteAsync());
        Assert.DoesNotContain(_tools.Calls, c => c.Arguments.Contains("--build"));
    }

    [Theory]
    [InlineData("GNU", "gcov", "", 1)]
    [InlineData("Clang", "llvm-cov", "llvm-cov", 0)]
    [InlineData("AppleClang", "llvm-cov", "/no/such/llvm-cov", 0)]
    [InlineData("Clang", "llvm-cov", "", 1)]
    public async Task Without_the_compilers_reader_there_are_no_figures(string id, string reader, string answer, int exitCode)
    {
        string compiler = Tool("the-compiler");
        Compiler(
            id,
            compiler,
            new FakeAnswer { WhenArgument = "-dumpversion", Output = answer, ExitCode = exitCode },
            new FakeAnswer { WhenArgument = "-print-prog-name=llvm-cov", Output = answer, ExitCode = exitCode });

        Assert.Equal($"The {reader} that belongs to {compiler} was not found.", await NoteAsync());
    }

    [Fact]
    public async Task Tests_that_write_no_counts_have_no_figures()
    {
        Compiler("Clang", Tool("clang"), new FakeAnswer { WhenArgument = "-print-prog-name=llvm-cov", Output = Tool("llvm-cov") });

        Assert.Equal("No test wrote coverage counts.", await NoteAsync());
    }

    [Theory]
    [InlineData("--build", "the build with coverage counters failed: broken")]
    [InlineData("-b", "gcov failed: broken")]
    public async Task A_tool_that_fails_is_an_error(string argument, string message)
    {
        string gcc = Tool("arm-g++-13");
        Tool("arm-gcov-13");
        await File.WriteAllTextAsync(Path.Combine(Build, "a.gcno"), "", TestContext.Current.CancellationToken);
        Compiler("GNU", gcc, new FakeAnswer { WhenArgument = argument, Error = "broken", ExitCode = 1 }, new FakeAnswer { WhenArgument = "-dumpversion", Output = "13.2.0\n" });

        Assert.Equal(message, (await Assert.ThrowsAsync<InvalidOperationException>(() => NoteAsync())).Message);
    }

    [Fact]
    public async Task Libraries_of_the_first_build_are_used_again()
    {
        string library = Path.Combine(Output, "cpp", "build", "_deps", "json-src");
        Directory.CreateDirectory(library);
        Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(library)!, "json-build"));
        Compiler("MSVC", "cl");

        await NoteAsync();

        Assert.Equal(
            [$"-DFETCHCONTENT_SOURCE_DIR_JSON={library.Replace('\\', '/')}"],
            Assert.Single(_tools.Calls).Arguments.Where(a => a.Contains("FETCHCONTENT", StringComparison.Ordinal)));
    }

    private string Work => Path.Combine(Output, "cpp", "code-coverage");

    private string Sandbox => Path.Combine(Work, "src");

    private async Task<string> PlaceAsync(string folder, string name, string text = "")
    {
        string path = Path.Combine(Work, folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, text, TestContext.Current.CancellationToken);
        return path;
    }

    private async Task<ReportCoverage> ReportAsync(MutationFilter filter) => (await new CallersContext().CheckAsync(() => CppCodeCoverage.MeasureAsync(
        new CppLanguageModule(new CppEngine(new TreeEngine(_core.FilePath), _tools.FilePath) { Variable = _ => null }),
        Project,
        filter,
        null,
        Output,
        TestContext.Current.CancellationToken))).ToReport();

    [Theory]
    [InlineData("arm-g++-13", "arm-gcov-13", "13.2.0")]
    [InlineData("arm-g++", "arm-gcov", "13")]
    [InlineData("g++-13", "gcov-13", "13")]
    [InlineData("c++", "gcov-14", "14.1")]
    [InlineData("gcc", "gcov", "14.1")]
    public async Task Gcov_reads_what_GCC_counted(string gcc, string gcov, string version)
    {
        string note = await PlaceAsync("build", "a.gcno"), old = await PlaceAsync(Path.Combine("build", "sub"), "a.gcda"), left = await PlaceAsync("src", "left.c"), count = await PlaceAsync("counts", "old.profraw");
        string compiler = Tool(gcc);
        Tool(gcov);
        Compiler(
            "GNU",
            compiler,
            new FakeAnswer { WhenArgument = "-dumpversion", Output = version + "\n" },
            new FakeAnswer { WhenArgument = "-b", Output = "        -:    0:Source:../src/a.c\nfunction f called 1 returned 100% blocks executed 100%\n        1:    1:int f() {\n    #####:    2:return 1;\n" });

        ReportCoverage report = await ReportAsync(new MutationFilter { IncludeFiles = ["*.c"] });

        Assert.Equal((new CoverageFigure(1, 2), new CoverageFigure(1, 1)), (report.Lines, report.Methods));
        Assert.Equal(["files", "--language", "cpp", "--root", Project, "--mutate", "*.c"], Assert.Single(_core.Calls).Arguments);
        FakeCall read = Assert.Single(_tools.Calls, c => c.Arguments.Contains("-t"));
        Assert.Equal(["-b", "-c", "-t", note], read.Arguments);
        Assert.Equal("C", read.Variables["LC_ALL"]);
        Assert.Equal("build", Path.GetFileName(read.Directory));
        // Counts and files of the run before are gone.
        Assert.False(File.Exists(old) || File.Exists(left) || File.Exists(count));
        Assert.True(File.Exists(Path.Combine(Sandbox, "CMakeLists.txt")));
        Assert.True(File.Exists(Path.Combine(Work, "mutate_net_coverage.cmake")));
        FakeCall configured = Assert.Single(_tools.Calls, c => c.Arguments.Contains("-S"));
        Assert.Contains($"-DCMAKE_PROJECT_INCLUDE={Path.Combine(Work, "mutate_net_coverage.cmake").Replace('\\', '/')}", configured.Arguments);
    }

    [Fact]
    public async Task Llvm_cov_reads_what_Clang_counted()
    {
        string own = await PlaceAsync("build", "a.o", "x__llvm_covmap"), cov = Tool("llvm-cov");
        // An object of a library has no counters, and other files are no objects.
        await PlaceAsync("build", "library.o", "x");
        await PlaceAsync("build", "a.old", "x__llvm_covmap");
        Tool("llvm-profdata");
        string counts = Path.Combine(Work, "counts", "%p-%m.profraw"), source = Path.Combine(Sandbox, "a.c");
        Compiler(
            "Clang",
            Tool("clang"),
            new FakeAnswer { WhenArgument = "-print-prog-name=llvm-cov", Output = cov + "\n" },
            new FakeAnswer { WhenArgument = "merge" },
            new FakeAnswer { WhenArgument = "--format=lcov", Output = $"SF:{source}\nFN:1,f\nFNDA:1,f\nDA:1,1\nDA:2,0\nBRDA:1,0,0,1\nBRDA:1,0,1,0\nend_of_record\nSF:/usr/include/x.h\nDA:1,1\nend_of_record\n" },
            new FakeAnswer { WhenArgument = "--skip-functions", Output = """{"data":[{"files":[]}]}""" },
            new FakeAnswer { WhenArgument = "--run", FilePath = counts, FileText = "counts" });

        ReportCoverage report = await ReportAsync(MutationFilter.All);

        Assert.Equal("lines 50.0% (1/2) · branches 50.0% (1/2) · methods 100.0% (1/1)", report.Text());
        Assert.Equal(["a.c"], report.Files!.Select(f => f.Path));
        Assert.Equal([$"\"--object\" \"{own.Replace('\\', '/')}\""], await File.ReadAllLinesAsync(Path.Combine(Work, "programs.txt"), TestContext.Current.CancellationToken));
        Assert.Equal([counts], await File.ReadAllLinesAsync(Path.Combine(Work, "counts.txt"), TestContext.Current.CancellationToken));
        Assert.Equal(counts, Assert.Single(_tools.Calls, c => c.Arguments.Contains("--run")).Variables["LLVM_PROFILE_FILE"]);
    }

    [Fact]
    public async Task A_filter_that_matches_no_test_is_an_error()
    {
        string gcc = Tool("gcc");
        Tool("gcov");
        Compiler("GNU", gcc);

        await Assert.ThrowsAsync<NoTestsSelectedException>(() => CppCodeCoverage.MeasureAsync(
            new CppLanguageModule(new CppEngine(new TreeEngine(_core.FilePath), _tools.FilePath) { Variable = _ => null }), Project, MutationFilter.All, TestFilter.Parse("Name=none"), Output, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Arguments_are_required()
    {
        var module = new CppLanguageModule(new CppEngine(new TreeEngine(""), ""));
        await Assert.ThrowsAsync<ArgumentNullException>("module", () => CppCodeCoverage.MeasureAsync(null!, "", MutationFilter.All, null, "", TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentNullException>("filter", () => CppCodeCoverage.MeasureAsync(module, "", null!, null, "", TestContext.Current.CancellationToken));
    }
}
