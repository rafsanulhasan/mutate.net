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

        (await NoteAsync(project)).ShouldBe(CppCodeCoverage.Assembly);
        _tools.Calls.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("MSVC", "/vs/cl.exe", CppCodeCoverage.NoCounters)]
    [InlineData("Clang", "/llvm/clang-cl.exe", "Coverage is measured with GCC and Clang, and this project is built with clang-cl.exe.")]
    [InlineData("Clang", "/llvm/x64-clang-cl.exe", "Coverage is measured with GCC and Clang, and this project is built with x64-clang-cl.exe.")]
    [InlineData("Intel", "/intel/icc", "Coverage is measured with GCC and Clang, and this project is built with icc.")]
    public async Task Other_compilers_have_no_figures(string id, string path, string note)
    {
        Compiler(id, path);

        (await NoteAsync()).ShouldBe(note);
        _tools.Calls.ShouldNotContain(c => c.Arguments.Contains("--build"));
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

        (await NoteAsync()).ShouldBe($"The {reader} that belongs to {compiler} was not found.");
    }

    [Fact]
    public async Task Tests_that_write_no_counts_have_no_figures()
    {
        Compiler("Clang", Tool("clang"), new FakeAnswer { WhenArgument = "-print-prog-name=llvm-cov", Output = Tool("llvm-cov") });

        (await NoteAsync()).ShouldBe("No test wrote coverage counts.");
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

        (await Should.ThrowAsync<InvalidOperationException>(() => NoteAsync())).Message.ShouldBe(message);
    }

    [Fact]
    public async Task Libraries_of_the_first_build_are_used_again()
    {
        string library = Path.Combine(Output, "cpp", "build", "_deps", "json-src"), second = Path.Combine(Path.GetDirectoryName(library)!, "zip-src");
        Directory.CreateDirectory(second);
        Directory.CreateDirectory(library);
        Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(library)!, "json-build"));
        Compiler("MSVC", "cl");

        await NoteAsync();

        _tools.Calls.ShouldHaveSingleItem().Arguments.Where(a => a.Contains("FETCHCONTENT", StringComparison.Ordinal)).ShouldBe([$"-DFETCHCONTENT_SOURCE_DIR_JSON={library.Replace('\\', '/')}", $"-DFETCHCONTENT_SOURCE_DIR_ZIP={second.Replace('\\', '/')}"]);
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
    [InlineData("arm-gcc", "gcov-14", "14.1")]
    [InlineData("arm-gcc", "gcov", "14.1")]
    [InlineData("the-compiler", "gcov", "14.1")]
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

        Assert.Multiple(
            () => (report.Lines, report.Methods).ShouldBe((new CoverageFigure(1, 2), new CoverageFigure(1, 1))),
            () => _core.Calls.ShouldHaveSingleItem().Arguments.ShouldBe(["files", "--language", "cpp", "--root", Project, "--mutate", "*.c"]));
        FakeCall read = _tools.Calls.Where(c => c.Arguments.Contains("-t")).ShouldHaveSingleItem();
        Assert.Multiple(
            () => read.Arguments.ShouldBe(["-b", "-c", "-t", note]),
            () => read.Variables["LC_ALL"].ShouldBe("C"),
            () => Path.GetFileName(read.Directory).ShouldBe("build"),
            // Counts and files of the run before are gone.
            () => (File.Exists(old) || File.Exists(left) || File.Exists(count)).ShouldBeFalse(),
            () => File.Exists(Path.Combine(Sandbox, "CMakeLists.txt")).ShouldBeTrue(),
            () => File.Exists(Path.Combine(Work, "mutate_net_coverage.cmake")).ShouldBeTrue());
        FakeCall configured = _tools.Calls.Where(c => c.Arguments.Contains("-S")).ShouldHaveSingleItem();
        configured.Arguments.ShouldContain($"-DCMAKE_PROJECT_INCLUDE={Path.Combine(Work, "mutate_net_coverage.cmake").Replace('\\', '/')}");
    }

    [Theory]
    [InlineData(0, "gcov-13")]
    [InlineData(1, "gcov")]
    public async Task The_gcov_of_the_compilers_version_comes_first(int exitCode, string expected)
    {
        await PlaceAsync("build", "a.gcno");
        string gcc = Tool("gcc");
        Tool("gcov-13");
        Tool("gcov");
        Compiler(
            "GNU",
            gcc,
            new FakeAnswer { WhenArgument = "-dumpversion", Output = "13\n", ExitCode = exitCode },
            new FakeAnswer { WhenArgument = "-b", Output = "        -:    0:Source:../src/a.c\n        1:    1:x\n" });

        await Should.NotThrowAsync(() => ReportAsync(MutationFilter.All));

        _tools.Calls.Single(c => c.Arguments.Contains("-t")).Program.ShouldBe(expected);
    }

    [Fact]
    public async Task Every_note_of_GCC_is_read()
    {
        int count = Math.Max(2, Environment.ProcessorCount);
        string[] notes = new string[count];
        for (int i = 0; i < count; i++)
        {
            notes[i] = await PlaceAsync("build", $"n{i:000}.gcno");
        }

        Tool("gcov");
        static string Text(int line) => $"        -:    0:Source:../src/a.c\n        1:    {line}:x\n";
        Compiler(
            "GNU",
            Tool("gcc"),
            [new FakeAnswer { WhenArgument = "-dumpversion", Output = "13\n" }, .. notes.Select((n, i) => new FakeAnswer { WhenArgument = n, Output = Text(i + 1) })]);

        ReportCoverage report = await ShouldSucceed.NotThrowAsync(() => ReportAsync(MutationFilter.All));

        FakeCall[] reads = [.. _tools.Calls.Where(c => c.Arguments.Contains("-t"))];
        int each = count / Environment.ProcessorCount + 1;
        Assert.Multiple(
            () => reads.SelectMany(c => c.Arguments.Skip(3)).Order(StringComparer.Ordinal).ShouldBe(notes),
            () => reads.Length.ShouldBe((count + each - 1) / each),
            () => report.Lines.ShouldBe(new CoverageFigure(reads.Length, reads.Length)));
    }

    [Fact]
    public async Task A_relative_output_folder_is_made_whole()
    {
        Compiler("MSVC", "cl");

        CodeCoverage coverage = await ShouldSucceed.NotThrowAsync(() => CppCodeCoverage.MeasureAsync(
            new CppLanguageModule(new CppEngine(new TreeEngine(_core.FilePath), _tools.FilePath) { Variable = _ => null }),
            Project,
            MutationFilter.All,
            null,
            Path.GetRelativePath(Environment.CurrentDirectory, Output),
            TestContext.Current.CancellationToken));

        IReadOnlyList<string> arguments = _tools.Calls.ShouldHaveSingleItem().Arguments;
        Assert.Multiple(
            () => coverage.ToReport().Note.ShouldBe(CppCodeCoverage.NoCounters),
            () => arguments.ShouldContain(Build),
            () => arguments.ShouldContain(Sandbox));
    }

    /// <summary>What gcov writes, with the figures it stands for.</summary>
    [Theory]
    [InlineData("a line that ran in part", "        4*:    2:f();", "1/1 0/0 0/0")]
    [InlineData("code of a macro", "    =====:    2:f();", "0/1 0/0 0/0")]
    [InlineData("the end of a block", "    =====:    2: }", "0/0 0/0 0/0")]
    [InlineData("no code", "        -:    2:// text", "0/0 0/0 0/0")]
    [InlineData("a function that ran", "function f called 2 returned 100% blocks executed 100%|        2:    2:f", "1/1 0/0 1/1")]
    [InlineData("a function that did not", "function f called 0 returned 0% blocks executed 0%|    #####:    2:f", "0/1 0/0 0/1")]
    [InlineData("functions of the compiler", "function _GLOBAL__sub_I_f called 1 returned 100% blocks|function _Z41__static_initialization_and_destruction_0v called 1 returned 100% blocks|        1:    2:f", "1/1 0/0 0/0")]
    [InlineData("a function of the file before", "function f called 1 returned 100% blocks|        -:    0:Source:../src/a.c|        1:    2:f", "1/1 0/0 0/0")]
    [InlineData("two lambdas and the function around them", "function _Z3runi called 1 returned 100% blocks|function _ZZ3runiENKUliE_clEi called 0 returned 0% blocks|function _ZZ3runiENKUliE0_clEi called 1 returned 100% blocks|        1:    2:f", "1/1 0/0 2/3 partly 2")]
    [InlineData("a lambda of two copies of a template", "function _ZZ4eachIiEiT_ENKUliE_clEi called 0 returned 0% blocks|function _ZZ4eachIdEiT_ENKUldE_clEd called 1 returned 100% blocks|        1:    2:f", "1/1 0/0 1/1")]
    [InlineData("a decision", "        1:    2:if|branch  0 taken 1 (fallthrough)|branch  1 taken 0", "1/1 1/2 0/0")]
    [InlineData("a decision that went both ways", "        2:    2:if|branch  0 taken 1 (fallthrough)|branch  1 taken 1", "1/1 2/2 0/0")]
    [InlineData("a decision that nothing reached", "    #####:    2:if|branch  0 never executed (fallthrough)|branch  1 never executed", "0/1 0/2 0/0")]
    [InlineData("a call that can throw", "        1:    2:f();|branch  0 taken 1 (fallthrough)|branch  1 taken 0 (throw)", "1/1 0/0 0/0")]
    [InlineData("a call, then a decision", "        1:    2:f() ? a : b|branch  0 taken 1|branch  1 taken 0 (throw)|branch  2 taken 1|branch  3 taken 0", "1/1 1/2 0/0")]
    [InlineData("a throw first, then a decision", "        1:    2:f() ? a : b|branch  0 taken 0 (throw)|branch  1 taken 1|branch  2 taken 1|branch  3 taken 0", "1/1 1/2 0/0")]
    [InlineData("a throw alone", "        1:    2:f();|branch  0 taken 1 (throw)", "1/1 0/0 0/0")]
    [InlineData("a branch before any line", "branch  0 taken 1|        1:    2:f();", "1/1 0/0 0/0")]
    public void The_text_of_gcov_is_read(string what, string text, string expected)
    {
        var coverage = new CodeCoverage();

        Should.NotThrow(() => CppCodeCoverage.ReadGcov(
            ("        -:    0:Source:../src/a.c|" + text).Replace("|", "\r\n", StringComparison.Ordinal), Build, Sandbox, new HashSet<string> { "a.c" }, coverage));

        ReportCoverage report = coverage.ToReport();
        string[] partly = [.. report.Files?.SelectMany(f => f.PartlyCoveredLines) ?? []];
        static string Of(CoverageFigure? figure) => figure is null ? "0/0" : $"{figure.Covered}/{figure.Total}";
        $"{Of(report.Lines)} {Of(report.Branches)} {Of(report.Methods)}{(partly.Length > 0 && report.Branches!.Total == 0 ? " partly " + string.Join(' ', partly) : "")}".ShouldBe(expected, what);
    }

    [Fact]
    public void Text_that_gcov_does_not_write_is_an_error() =>
        Should.Throw<OverflowException>(() => CppCodeCoverage.ReadGcov("        1:99999999999:x", Build, Sandbox, new HashSet<string>(), new CodeCoverage()));

    [Fact]
    public async Task Llvm_cov_reads_what_Clang_counted()
    {
        string own = await PlaceAsync("build", "a.o", "__llvm_covmap"), cov = Tool("llvm-cov");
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
            new FakeAnswer { WhenArgument = "--format=lcov", Output = $"SF:{source}\nDA:1,1\nDA:2,0\nBRDA:1,0,0,1\nBRDA:1,0,1,0\nend_of_record\nSF:/usr/include/x.h\nDA:1,1\nend_of_record\n" },
            new FakeAnswer { WhenArgument = "export", Output = JsonSerializer.Serialize(new { data = new[] { new { files = Array.Empty<string>(), functions = new[] { new { count = 1, filenames = new[] { source }, regions = new[] { new[] { 1, 1, 2, 2 } } } } } } }) },
            new FakeAnswer { WhenArgument = "--run", FilePath = counts, FileText = "counts" });

        ReportCoverage report = await ReportAsync(MutationFilter.All);

        Assert.Multiple(
            () => report.Text().ShouldBe("lines 50.0% (1/2) · branches 50.0% (1/2) · methods 100.0% (1/1)"),
            () => _tools.Calls.Count(c => c.Arguments.Contains("export")).ShouldBe(2),
            () => report.Files!.Select(f => f.Path).ShouldBe(["a.c"]));
        (await File.ReadAllLinesAsync(Path.Combine(Work, "programs.txt"), TestContext.Current.CancellationToken)).ShouldBe([$"\"--object\" \"{own.Replace('\\', '/')}\""]);
        (await File.ReadAllLinesAsync(Path.Combine(Work, "counts.txt"), TestContext.Current.CancellationToken)).ShouldBe([counts]);
        _tools.Calls.Where(c => c.Arguments.Contains("--run")).ShouldHaveSingleItem().Variables["LLVM_PROFILE_FILE"].ShouldBe(counts);
    }

    [Fact]
    public async Task A_filter_that_matches_no_test_is_an_error()
    {
        string gcc = Tool("gcc");
        Tool("gcov");
        Compiler("GNU", gcc);

        await Should.ThrowAsync<NoTestsSelectedException>(() => CppCodeCoverage.MeasureAsync(
            new CppLanguageModule(new CppEngine(new TreeEngine(_core.FilePath), _tools.FilePath) { Variable = _ => null }), Project, MutationFilter.All, TestFilter.Parse("Name=none"), Output, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Arguments_are_required()
    {
        var module = new CppLanguageModule(new CppEngine(new TreeEngine(""), ""));
        (await Should.ThrowAsync<ArgumentNullException>(() => CppCodeCoverage.MeasureAsync(null!, "", MutationFilter.All, null, "", TestContext.Current.CancellationToken))).ParamName.ShouldBe("module");
        (await Should.ThrowAsync<ArgumentNullException>(() => CppCodeCoverage.MeasureAsync(module, "", null!, null, "", TestContext.Current.CancellationToken))).ParamName.ShouldBe("filter");
    }
}
