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
        new FakeAnswer { WhenArgument = "--show-only=json-v1", Output = JsonSerializer.Serialize(new { tests = new[] { new { name = "t", command = new[] { _tools.FilePath } } } }) },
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
}
