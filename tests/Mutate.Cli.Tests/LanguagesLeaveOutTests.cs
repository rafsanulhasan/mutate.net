using System.Globalization;
using System.Text.Json;
using MutateNet.Core;
using MutateNet.Cpp;
using MutateNet.Go;
using MutateNet.Java;
using MutateNet.JavaScript;
using MutateNet.Mtp;
using MutateNet.Php;
using MutateNet.Python;
using MutateNet.Rust;
using MutateNet.Tree;
using MutateNet.Testing;

namespace MutateNet.Cli.Tests;

/// <summary>
/// The comments and blocks that leave mutants out, .editorconfig and names that do not exist, in every language: the same program of eight
/// functions, with the real engine, up to where the tests would start.
/// </summary>
public sealed class LanguagesLeaveOutTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-out-").FullName;

    public void Dispose() => TestSandbox.TryDeleteDirectory(_root);

    /// <summary>How a language writes the program.</summary>
    /// <param name="Fixture">The project in tests/fixtures that it goes into.</param>
    /// <param name="Project">Its project file.</param>
    /// <param name="File">The new file, relative to the project file's folder.</param>
    /// <param name="Function">One function, on one line; {0} is its number.</param>
    /// <param name="Mutator">The group of mutators the disable-line comment names; other groups have mutants there too.</param>
    /// <param name="Locate">Throws when the engine is not there.</param>
    private sealed record Form(string Fixture, string Project, string File, string Function, string Mutator, Action? Locate = null)
    {
        public string Start { get; init; } = "//";

        public string End { get; init; } = "";

        public string Before { get; init; } = "";

        public string After { get; init; } = "";

        public Action<string>? Prepare { get; init; }

        /// <summary>A real program beside the engine.</summary>
        public string? Tool { get; init; }
    }

    private static readonly Dictionary<string, Form> s_forms = new(StringComparer.Ordinal)
    {
        ["csharp"] = new("Calculator", "Calculator.csproj", "Probe.cs", "public static bool F{0}(int a, int b) => a + b > 7;", "arith") { Before = "public static class Probe {\n", After = "}\n" },
        ["fsharp"] = new("fsharp-calculator/Calculator", "Calculator.fsproj", "Probe.fs", "let f{0} a b = a + b > 7", "arith")
        {
            Before = "module Probe\n",
            Prepare = root => Replace(Path.Combine(root, "Calculator.fsproj"), "<Compile Include=\"Calculator.fs\" />", "<Compile Include=\"Probe.fs\" /><Compile Include=\"Calculator.fs\" />"),
        },
        ["blazor markup"] = new("Blazor/Shop.Components", "Shop.Components.csproj", "Probe.razor", "<p class=\"a\">@(A + B > {0})</p>", "arith") { Start = "@*", End = " *@", After = "@code { [Parameter] public int A { get; set; } [Parameter] public int B { get; set; } }\n" },
        ["blazor code"] = new("Blazor/Shop.Components", "Shop.Components.csproj", "Probe.razor", "public static bool F{0}(int a, int b) => a + b > 7;", "arith") { Before = "<p>a</p>\n@code {\n", After = "}\n" },
        ["razor"] = new("RazorPages/Shop.Pages", "Shop.Pages.csproj", "Pages/Probe.cshtml", "<p>@(Model.Length + 1 > {0})</p>", "arith") { Start = "@*", End = " *@", Before = "@page\n@model string\n" },
        ["javascript"] = new("js-calculator", "package.json", "src/probe.js", "export const f{0} = (a, b) => a + b > 7;", "arith", () => NodeEngine.Locate(null)),
        ["typescript"] = new("js-calculator", "package.json", "src/probe.ts", "export const f{0} = (a: number, b: number): boolean => a + b > 7;", "arith", () => NodeEngine.Locate(null)),
        ["python"] = new("python-calculator", "pyproject.toml", "calculator/probe.py", "def f{0}(a, b): return a + b > 7", "arith", () => PythonEngine.Locate(Directory.GetCurrentDirectory())) { Start = "#" },
        ["go"] = new("go-calculator", "go.mod", "probe.go", "func F{0}(a, b int) bool {{ return a+b > 7 }}", "arith", () => GoEngine.Locate()) { Before = "package calculator\n" },
        ["rust"] = new("rust-calculator", "Cargo.toml", "src/probe.rs", "pub fn f{0}(a: i32, b: i32) -> bool {{ a + b > 7 }}", "arith", () => RustEngine.Locate())
        {
            Prepare = root => File.AppendAllText(Path.Combine(root, "src", "lib.rs"), "\npub mod probe;\n"),
        },
        ["java"] = new("java-calculator", "pom.xml", "src/main/java/calculator/Probe.java", "static boolean f{0}(int a, int b) {{ return a + b > 7; }}", "arith", () => JavaEngine.Locate()) { Before = "package calculator;\nclass Probe {\n", After = "}\n", Tool = "mvn" },
        ["c"] = new("c-calculator", "CMakeLists.txt", "src/probe.c", "int f{0}(int a, int b) {{ return a + b > 7; }}", "arith", () => CppEngine.Locate())
        {
            Start = "/*", End = " */", Prepare = root => Replace(Path.Combine(root, "CMakeLists.txt"), "src/calculator.c)", "src/calculator.c src/probe.c)"), Tool = "cmake",
        },
        ["cpp"] = new("cpp-calculator", "CMakeLists.txt", "src/probe.cpp", "bool f{0}(int a, int b) {{ return a + b > 7; }}", "arith", () => CppEngine.Locate())
        {
            Prepare = root => Replace(Path.Combine(root, "CMakeLists.txt"), "src/calculator.cpp", "src/calculator.cpp src/probe.cpp"), Tool = "cmake",
        },
        ["php"] = new("php-calculator", "composer.json", "src/Probe.php", "function f{0}($a, $b) {{ return $a + $b > 7; }}", "arith", () => PhpEngine.Locate()) { Prepare = Autoload, Before = "<?php\nnamespace Calculator;\n" },
        ["php with #"] = new("php-calculator", "composer.json", "src/Probe.php", "function f{0}($a, $b) {{ return $a + $b > 7; }}", "arith", () => PhpEngine.Locate()) { Prepare = Autoload, Start = "#", Before = "<?php\nnamespace Calculator;\n" },
        ["gnu assembly"] = new("assembly-calculator", "CMakeLists.txt", "src/x64/search.s", "addl %esi, %eax", "asm") { Start = "#", Before = "        .text\n        .globl find, count_above, fill, apply\nfind:\ncount_above:\nfill:\napply:\n", After = "        ret\n", Tool = "cmake" },
        ["nasm"] = new("assembly-calculator", "CMakeLists.txt", "src/x64/vectors.asm", "add eax, esi", "asm") { Start = ";", Before = "bits 64\nsection .text\nglobal dot\nglobal scale\ndot:\nscale:\n", After = "        ret\n", Tool = "nasm" },
    };

    public static TheoryData<string> Languages => [.. s_forms.Keys];

    /// <summary>What composer would write; nothing is run here.</summary>
    private static void Autoload(string root)
    {
        Directory.CreateDirectory(Path.Combine(root, "vendor", "phpunit", "phpunit"));
        File.WriteAllText(Path.Combine(root, "vendor", "autoload.php"), "<?php\n");
    }

    private static void Replace(string file, string old, string text)
    {
        string before = File.ReadAllText(file);
        before.ShouldContain(old);
        File.WriteAllText(file, before.Replace(old, text, StringComparison.Ordinal));
    }

    /// <summary>The program: which mutants are left out of each function's line is <see cref="s_expected"/>.</summary>
    private static string Program(Form form, string bad = "")
    {
        string C(string text) => $"{form.Start} {text}{form.End}";
        string F(int number) => string.Format(CultureInfo.InvariantCulture, form.Function.Contains("{{", StringComparison.Ordinal) ? form.Function : form.Function.Replace("{0}", number.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal), number);
        string[] lines =
        [
            F(1),
            C("mutate-disable-next-line"),
            F(2),
            F(3) + " " + C($"mutate-disable-line loop.*, {form.Mutator}.* -- the bank asked for it"),
            C("#START MUTATE_DISABLE_LINES"),
            F(4),
            C($"#START MUTATE_ENABLE_LINES {form.Mutator}.*"),
            F(5),
            F(6) + " " + C("mutate-disable-line"),
            C("#END MUTATE_ENABLE_LINES"),
            F(7),
            C("#END MUTATE_DISABLE_LINES"),
            F(8) + (bad.Length > 0 ? " " + C(bad) : ""),
        ];
        return form.Before + string.Concat(lines.Select(l => l + "\n")) + form.After;
    }

    /// <summary>By line of the program: "all", "group" (of the mutator), "rest" (all but it) or "none" are left out.</summary>
    private static readonly Dictionary<int, string> s_expected = new() { [1] = "none", [3] = "all", [4] = "group", [6] = "all", [8] = "rest", [9] = "all", [11] = "all", [13] = "none" };

    [Theory]
    [MemberData(nameof(Languages))]
    public async Task Comments_and_blocks_leave_out_what_they_say(string language)
    {
        Form form = await PrepareAsync(language);
        Write(form.File, Program(form));

        (int exit, _, string error) = await RunAsync(form);

        exit.ShouldBe(0, error);
        int offset = form.Before.Count(c => c == '\n');
        ILookup<int, (string Mutator, bool Out, string Reason)> byLine = Mutants(form).ToLookup(m => m.Line - offset, m => (m.Mutator, m.Status == "Ignored", m.Reason));
        string prefix = form.Mutator + ".";
        string[] wrong = [.. s_expected.SelectMany(line => byLine[line.Key].Where(m => m.Out != line.Value switch
        {
            "all" => true,
            "none" => false,
            "group" => m.Mutator.StartsWith(prefix, StringComparison.Ordinal),
            _ => !m.Mutator.StartsWith(prefix, StringComparison.Ordinal),
        }).Select(m => $"line {line.Key} ({line.Value}): {m.Mutator} {m.Out} {m.Reason}"))];
        Assert.Multiple(
            () => wrong.ShouldBeEmpty(),
            () => s_expected.Keys.ShouldAllBe(line => byLine[line].Any(m => m.Mutator.StartsWith(prefix, StringComparison.Ordinal))),
            () => byLine[4].First(m => m.Out).Reason.ShouldBe($"Left out by mutate-disable-line ({form.File}:{4 + offset}): the bank asked for it"),
            () => byLine[7 + 4].ShouldAllBe(m => m.Reason == $"Left out by MUTATE_DISABLE_LINES ({form.File}:{5 + offset})."));
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public async Task An_unknown_name_stops_the_run_and_editorconfig_leaves_out_what_no_comment_enables(string language)
    {
        Form form = await PrepareAsync(language);
        int offset = form.Before.Count(c => c == '\n');
        Write(form.File, Program(form, "mutate-disable-line arit.*"));

        (int exit, _, string error) = await RunAsync(form);

        Write(form.File, Program(form));
        Write(".editorconfig", $"root = true\n[*{Path.GetExtension(form.File)}]\nmutate_mutator.default.severity = none\n");
        (int second, _, string secondError) = await RunAsync(form);

        second.ShouldBe(0, secondError);
        Assert.Multiple(
            () => exit.ShouldBe(CliApp.UsageError),
            () => error.ShouldContain($"{Path.GetFileName(form.File)}:{13 + offset}: there is no mutator 'arit.*'. Did you mean 'arith.*'?"),
            () => Mutants(form).Where(m => m.Status != "Ignored").ShouldAllBe(m => m.Line == 8 + offset && m.Mutator.StartsWith(form.Mutator + ".", StringComparison.Ordinal)),
            () => Mutants(form).ShouldContain(m => m.Status != "Ignored"));
    }

    private (int Line, string Mutator, string Status, string Reason)[] Mutants(Form form) =>
    [
        .. JsonElement.Parse(File.ReadAllText(Path.Combine(_root, ".mutate", "mutate-report.json"))).GetProperty("projects")[0].GetProperty("files").EnumerateArray()
            .Single(f => f.GetProperty("path").GetString() == form.File).GetProperty("mutants").EnumerateArray()
            .Where(m => m.GetProperty("status").GetString() != "CompileError")
            .Select(m => (m.GetProperty("location").GetProperty("startLine").GetInt32(), m.GetProperty("mutatorId").GetString()!, m.GetProperty("status").GetString()!, m.TryGetProperty("statusReason", out JsonElement reason) ? reason.GetString() ?? "" : "")),
    ];

    private async Task<Form> PrepareAsync(string language)
    {
        Form form = s_forms[language];
        try
        {
            form.Locate?.Invoke();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
        }

        Assert.SkipWhen(form.Tool is not null && ToolPath.Find(form.Tool, null, Environment.GetEnvironmentVariable) is null, $"{form.Tool} was not found.");
        Assert.SkipWhen(form.Fixture.StartsWith("assembly", StringComparison.Ordinal) && (!OperatingSystem.IsLinux() || System.Runtime.InteropServices.RuntimeInformation.OSArchitecture != System.Runtime.InteropServices.Architecture.X64), "The program is in assembly for x64 Linux.");
        string fixtures = Path.Combine(RepositoryRoot(), "tests", "fixtures");
        foreach (string file in Directory.GetFiles(fixtures, "Directory.*.props"))
        {
            File.Copy(file, Path.Combine(_root, Path.GetFileName(file)));
        }

        string source = Path.Combine(fixtures, form.Fixture.Replace('/', Path.DirectorySeparatorChar));
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, file);
            if (!relative.Split(Path.DirectorySeparatorChar).Any(p => p is "target" or "bin" or "obj" or ".mutate" or "__pycache__" or ".pytest_cache" or ".venv" or "node_modules" or "vendor" or "build"))
            {
                Write(relative, await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken));
            }
        }

        form.Prepare?.Invoke(_root);
        if (form.Project.EndsWith("proj", StringComparison.Ordinal))
        {
            ProcessResult restore = await ProcessRunner.RunAsync("dotnet", ["restore", form.Project], _root, null, null, TestContext.Current.CancellationToken);
            restore.ExitCode.ShouldBe(0, restore.Output);
        }

        return form;
    }

    private async Task<(int Exit, string Output, string Error)> RunAsync(Form form)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exit = await CliApp.RunAsync(
            ["run", "--project", Path.Combine(_root, form.Project), "--output", Path.Combine(_root, ".mutate"), "--no-test", "--concurrency", "2", "--reporter", "json", "--mutate", form.File],
            "mutate", output, error, TestContext.Current.CancellationToken);
        return (exit, output.ToString(), error.ToString().Replace('\\', '/'));
    }

    private void Write(string path, string text)
    {
        string full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "mutate.net.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository was not found.");
    }
}
