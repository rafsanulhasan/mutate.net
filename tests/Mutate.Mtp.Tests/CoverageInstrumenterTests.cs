using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using Mono.Cecil;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Mtp.Tests;

/// <summary>What the probes count as lines, branches and methods, in small programs compiled here, for debug and for release.</summary>
public sealed class CoverageInstrumenterTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-coverage-").FullName;

    private string ProjectPath => Path.Combine(_root, "Shop", "Shop.csproj");

    private string Output => Path.Combine(_root, "bin");

    private string Probed => Path.Combine(_root, "probed");

    public void Dispose() => TestSandbox.TryDeleteDirectory(_root);

    /// <summary>Compiles files of the project, by their path relative to it, to Shop.dll in the output.</summary>
    private string Compile(bool release, DebugInformationFormat? symbols, params (string Path, string Source)[] files)
    {
        Directory.CreateDirectory(Output);
        var trees = new List<SyntaxTree>();
        foreach ((string path, string source) in files)
        {
            string file = Path.GetFullPath(Path.Combine(_root, "Shop", path));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, source);
            trees.Add(CSharpSyntaxTree.ParseText(SourceText.From(source, Encoding.UTF8), path: file));
        }

        return Emit(release, symbols, trees);
    }

    private string Emit(bool release, DebugInformationFormat? symbols, IEnumerable<SyntaxTree> trees)
    {
        Directory.CreateDirectory(Output);
        string assembly = Path.Combine(Output, "Shop.dll");
        var compilation = CSharpCompilation.Create(
            "Shop",
            trees,
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Where(p => Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal)).Select(p => MetadataReference.CreateFromFile(p)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: release ? OptimizationLevel.Release : OptimizationLevel.Debug));
        using FileStream dll = File.Create(assembly);
        using FileStream? pdb = symbols is null or DebugInformationFormat.Embedded ? null : File.Create(Path.ChangeExtension(assembly, ".pdb"));
        EmitResult result = compilation.Emit(dll, pdb, options: symbols is { } format ? new EmitOptions(debugInformationFormat: format) : null);
        Assert.Empty(result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        return assembly;
    }

    /// <summary>Runs <c>Shop.Run()</c> in the assembly with probes, and reads what they counted.</summary>
    private ReportCoverage Run(CoverageInstrumenter instrumenter, bool run = true)
    {
        var context = new AssemblyLoadContext(null, isCollectible: true);
        try
        {
            Assembly assembly = context.LoadFromStream(new MemoryStream(File.ReadAllBytes(Path.Combine(Probed, "Shop.dll"))));
            Type probes = assembly.GetType("MutateNet.Runtime.CodeCoverageProbes", throwOnError: true)!;
            RuntimeHelpers.RunClassConstructor(probes.TypeHandle);
            IntPtr page = Address(probes.GetField("Page", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!);
            // Without a control file the probes count into memory of their own, which holds whatever was there.
            int[] counts = new int[instrumenter.Count + 1];
            Marshal.Copy(counts, 0, page + 32, counts.Length);
            if (run)
            {
                object? result = assembly.GetType("Shop", throwOnError: true)!.GetMethod("Run")!.Invoke(null, null);
                (result as Task)?.GetAwaiter().GetResult();
            }

            Marshal.Copy(page + 32, counts, 0, counts.Length);
            Assert.Equal(0, counts[0]);
            return instrumenter.Read(counts).Values.Single().ToReport();
        }
        finally
        {
            context.Unload();
        }
    }

    private static unsafe IntPtr Address(object pointer) => (IntPtr)Pointer.Unbox(pointer);

    private ReportCoverage Measure(bool release, params (string Path, string Source)[] files)
    {
        var instrumenter = new CoverageInstrumenter();
        Assert.Null(instrumenter.Instrument(Compile(release, DebugInformationFormat.PortablePdb, files), ProjectPath, Probed));
        return Run(instrumenter);
    }

    private static string Text(CoverageFigure? figure) => string.Create(CultureInfo.InvariantCulture, $"{figure!.Covered}/{figure.Total}");

    /// <summary>
    /// Measures one file whose comments say what to expect: <c>//-</c> at the end of a line that never runs, <c>//~</c> of one that
    /// runs partly. All three figures are compared too, for debug and release builds.
    /// </summary>
    private void Check(string source, string branches, string methods, string? releaseBranches = null)
    {
        foreach (bool release in (bool[])[false, true])
        {
            ReportCoverage coverage = Measure(release, ("Shop.cs", source));
            ReportFileCoverage file = Assert.Single(coverage.Files!);
            string[] lines = source.ReplaceLineEndings("\n").Split('\n');
            int[] Marked(string mark) => [.. lines.Index().Where(l => l.Item.EndsWith(mark, StringComparison.Ordinal)).Select(l => l.Index + 1)];
            IReadOnlySet<int> uncovered = ReportFileCoverage.Expand(file.UncoveredLines);
            // A release build has no code for braces and catch.
            Assert.Equal(Marked("//-").Where(l => !release || lines[l - 1].Trim() is not ("{ //-" or "} //-" or "}) //-" or "catch (InvalidOperationException) //-")), uncovered.Order());
            Assert.Equal(Marked("//~"), ReportFileCoverage.Expand(file.PartlyCoveredLines).Order());
            Assert.Equal((release, release && releaseBranches is not null ? releaseBranches : branches, methods), (release, Text(coverage.Branches), Text(coverage.Methods)));
        }
    }

    [Fact]
    public void Lines_branches_and_methods_of_plain_code() => Check(
        """
        public class Shop
        {
            public static int Run() => Price(5) + Price(50);
            static int Price(int items)
            {
                if (items > 100) //~
                { //-
                    return 1; //-
                }

                return items > 10
                    ? 2
                    : 3;
            }
            static int Never(int a)
            { //-
                return a > 0 ? 1 : 2; //-
            } //-
        }
        """,
        "3/6", "2/3");

    [Fact]
    public void Every_case_of_a_switch_is_a_branch() => Check(
        """
        public class Shop
        {
            public static int Run() => Number(1) + Number(3);
            static int Number(int n)
            {
                switch (n % 10) //~
                {
                    case 0: return 10; //-
                    case 1: return 11;
                    case 2: return 12; //-
                    case 3: return 13;
                    default: return 14; //-
                }
            }
        }
        """,
        "2/5", "2/2");

    [Fact]
    public void A_lambda_has_lines_of_its_own_and_none_for_the_way_it_is_kept() => Check(
        """
        using System;
        using System.Linq;
        public class Shop
        {
            public static int Run()
            {
                int[] none = System.Array.Empty<int>();
                Func<int, int> twice = Twice;
                return none
                    .Select(n =>
                    { //-
                        return n + 1; //-
                    }) //-
                    .Select(Twice)
                    .Sum();
            }
            static int Twice(int n) => n * 2; //-
        }
        """,
        "0/0", "1/3");

    [Fact]
    public void An_if_without_else_whose_condition_was_only_true_is_half_covered() => Check(
        """
        public class Shop
        {
            public static int Run() => Discount(50) + Short(50) + Both(50) + Both(5) + Last(50);
            static int Discount(int total)
            {
                int off = 0;
                if (total > 10) //~
                {
                    off = 1;
                }
                return off;
            }
            static int Short(int total)
            {
                if (total > 10) total--; //~
                return total;
            }
            static int Both(int total)
            {
                if (total > 10)
                {
                    total--;
                }
                return total;
            }
            static int s_last;
            static int Last(int total)
            {
                Set(total);
                return s_last;
            }
            static void Set(int total)
            {
                if (total > 10) //~
                    s_last = total;
            }
        }
        """,
        "5/8", "6/6");

    [Fact]
    public void A_lambda_within_a_line_that_never_ran_leaves_the_line_partly_covered() => Check(
        """
        using System;
        using System.Linq;
        public class Shop
        {
            public static int Run()
            {
                int[] none = System.Array.Empty<int>();
                Func<int, int> half = n => n / 2; //~
                Func<int, int> twice = n => n * 2;
                return none.Select(n => n + 1).Sum() + twice(1); //~
            }
        }
        """,
        "0/0", "2/4");

    [Fact]
    public void A_switch_is_covered_with_a_test_for_each_case_and_one_for_the_rest() => Check(
        """
        public class Shop
        {
            public static int Run()
            {
                int sum = 0;
                foreach (int n in (int[])[1, 3, 100, 2000, 30000, 7])
                {
                    sum += Dense(n) + Sparse(n) + Text(n.ToString());
                }
                return sum;
            }
            static int Dense(int n)
            {
                switch (n)
                {
                    case 1: return 1;
                    case 3: return 3;
                    case 7: return 7;
                    default: return 0;
                }
            }
            static int Sparse(int n) => n switch { 1 => 1, 3 => 3, 100 => 4, 2000 => 5, 30000 => 6, _ => 0 };
            static int Text(string n)
            {
                switch (n)
                {
                    case "1": return 1;
                    case "3": return 3;
                    default: return 0;
                }
            }
        }
        """,
        "22/22", "4/4", releaseBranches: "14/14");

    [Fact]
    public void A_condition_within_an_expression_or_a_try_block_counts_the_way_it_went() => Check(
        """
        using System;
        public class Shop
        {
            public static string Run() => Name(null) + Name("ab") + Other("x") + Kept("y") + Guarded(1);
            static string Name(string text) => string.Concat("a", text ?? "none", text?.Length.ToString());
            static string Other(string text) => string.Concat("a", text ?? "none"); //~
            static string Kept(string text) => text + (text == null ? "a" : "b"); //~
            static string Guarded(int n)
            {
                try
                {
                    if (n > 0) //~
                        n++;
                    while (true)
                    {
                        if (n++ > 5)
                            break;
                    }
                }
                finally
                {
                    if (n > 0) //~
                        n--;
                }
                return n.ToString();
            }
        }
        """,
        "10/14", "5/5");

    [Fact]
    public void A_condition_that_was_never_asked_covers_nothing() => Check(
        """
        public class Shop
        {
            public static int Run() => Either(9);
            static int Either(int n)
            {
                int kind = 0;
                if (n > 5) //~
                    kind = 1;
                else if (n > 3) //-
                    kind = 2; //-
                return kind;
            }
        }
        """,
        "1/4", "2/2");

    [Fact]
    public void An_async_lambda_and_a_local_function_count_where_they_are_written() => Check(
        """
        using System;
        using System.Threading.Tasks;
        public class Shop
        {
            public static async Task<int> Run()
            {
                Func<Task<int>> never = async () => await Task.FromResult(1); //~
                Func<Task<int>> once = async () => await Task.FromResult(2);
                int Local(int n) => n + 1; //-
                return await once();
            }
        }
        """,
        "0/0", "2/4");

    [Fact]
    public void A_lambda_is_covered_once_something_calls_it()
    {
        const string Source = "using System;\npublic class Shop\n{\n    public static int Run()\n    {\n        Func<int> one = () => 1;\n        return RUN;\n    }\n}\n";
        ReportFileCoverage never = Measure(false, ("Shop.cs", Source.Replace("RUN", "2", StringComparison.Ordinal))).Files!.Single();
        ReportFileCoverage once = Measure(false, ("Shop.cs", Source.Replace("RUN", "one()", StringComparison.Ordinal))).Files!.Single();

        Assert.Multiple(
            () => never.PartlyCoveredLines.ShouldBe(["6"]),
            () => never.Methods.ShouldBe(new CoverageFigure(1, 2)),
            () => once.PartlyCoveredLines.ShouldBeEmpty(),
            () => once.Methods.ShouldBe(new CoverageFigure(2, 2)));
    }

    [Fact]
    public void Making_async_code_adds_no_branches() => Check(
        """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        public class Shop
        {
            public static async Task Run()
            {
                await Task.Yield();
                await using (new Till())
                {
                    await Task.Delay(1);
                }
                try
                {
                    await Task.Yield();
                    throw new InvalidOperationException();
                }
                catch (InvalidOperationException)
                {
                    await Task.Yield();
                }
                finally
                {
                    await Task.Yield();
                }
                foreach (int n in Numbers())
                {
                    if (n > 1 && n < 9)
                    {
                        await Task.Yield();
                    }
                }
            }
            static IEnumerable<int> Numbers()
            {
                yield return 1;
                yield return 2;
            }
        }
        public class Till : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => default;
        }
        """,
        "6/6", "3/3");

    [Fact]
    public void Using_filters_and_text_switches_have_only_the_branches_of_the_source() => Check(
        """
        using System;
        using System.IO;
        public class Shop
        {
            public static int Run()
            {
                using (var text = new StringReader("a"))
                {
                    text.Read();
                }
                try
                {
                    throw new InvalidOperationException("x");
                }
                catch (InvalidOperationException e) when (e.Message.Length == 1)
                {
                    return Kind("a") + Kind("z") + Shape(1) + Shape(2);
                }
            }
            static int Kind(string text)
            {
                switch (text)
                {
                    case "a": return 1;
                    default: return 2;
                }
            }
            static int Shape(object o) => o switch { 1 => 1, _ => 2 };
        }
        """,
        "4/4", "3/3");

    [Fact]
    public void What_async_code_compares_itself_counts() => Check(
        """
        using System;
        using System.Threading.Tasks;
        public class Shop
        {
            static int s_kind = 7;
            public static async Task<int> Run()
            {
                await Task.Yield();
                if (s_kind == 7) //~
                {
                    s_kind = 8;
                }
                int a = s_kind, b = a + 1, c = b + 1, d = c + 1;
                GC.KeepAlive((a, b, c, d));
                if (a == 5) //~
                    a++; //-
                if (b == 5) //~
                    b++; //-
                if (c == 5) //~
                    c++; //-
                if (d == 5) //~
                    d++; //-
                return a + b + c + d;
            }
        }
        """,
        "5/10", "2/2");

    [Fact]
    public void Several_awaiting_catch_blocks_and_yield_in_a_try_add_no_branches() => Check(
        """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        public class Shop
        {
            public static async Task<int> Run()
            {
                int sum = 0;
                foreach (int n in Numbers())
                {
                    sum += n;
                }
                await foreach (int n in Stream())
                {
                    sum += n;
                }
                try
                {
                    await Task.Yield();
                    throw new ArgumentException("x");
                }
                catch (ArgumentException e)
                {
                    await Task.Yield();
                    return sum + (e.Message == "x" ? 1 : 2); //~
                }
                catch (InvalidOperationException)
                {
                    await Task.Yield(); //-
                    return 3; //-
                }
            }
            static IEnumerable<int> Numbers()
            {
                try
                {
                    yield return 1;
                }
                finally
                {
                    GC.KeepAlive(1);
                }
            }
            static async IAsyncEnumerable<int> Stream()
            {
                await Task.Yield();
                yield return 1;
            }
        }
        """.Replace("catch (InvalidOperationException)\n        {", "catch (InvalidOperationException) //-\n        { //-", StringComparison.Ordinal),
        "5/6", "4/4");

    [Fact]
    public void A_statement_that_a_jump_leads_to_counts_and_a_loop_ends_both_ways() => Check(
        """
        public class Shop
        {
            public static int Run()
            {
                int sum = 0;
                for (int i = 0; i < 5; i++)
                {
                    if (i == 2)
                    {
                        continue;
                    }
                    sum += i > 9 && sum > 3 ? 1 : 2; //~
                }
                return sum;
            }
        }
        """,
        "5/8", "1/1");

    [Fact]
    public void What_says_so_is_left_out()
    {
        const string Exclude = "[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]";
        ReportCoverage coverage = Measure(
            release: false,
            ("Shop.cs", $$"""
            using System;
            using System.Linq;
            public class Shop
            {
                public static int Run() => 1;
                {{Exclude}} static int Hidden(int[] n) => n.Select(i => i + Local(i)).Sum() + Local(1) + Same(1);
                {{Exclude}} static int WithLocal(int n) { int Inner(int i) => i + 1; return Inner(n); }
                {{Exclude}} static System.Collections.Generic.IEnumerable<int> Steps() { yield return 1; }
                static int Local(int n) => n;
                {{Exclude}} static int Same(int n) => n;
                static int Same(string n) { Func<int> f = () => 1; return f(); }
                {{Exclude}} static int Property { get => 1; set { } }
                {{Exclude}} static event Action Event { add { } remove { } }
                static int Shown { get => 1; set { } }
            }
            {{Exclude}} public class Other { public int A() => 1; public class Nested { public int B() => 1; } }
            """));

        ReportFileCoverage file = Assert.Single(coverage.Files!);
        Assert.Equal("1/4", Text(file.Lines));
        Assert.Equal(["9", "11", "14"], file.UncoveredLines);
        // The lambda within a line is one too.
        Assert.Equal("1/5", Text(file.Methods));
    }

    [Fact]
    public void An_assembly_that_says_so_is_left_out() => Assert.Equal(
        "Shop.dll has no code of the project's own files.",
        new CoverageInstrumenter().Instrument(
            Compile(false, DebugInformationFormat.PortablePdb, ("Shop.cs", "[assembly: System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage] public class Shop { public static int Run() => 1; }")), ProjectPath, Probed));

    [Fact]
    public void Generated_and_foreign_files_are_left_out()
    {
        const string Code = "public class {0} {{ public static int Run() => 1; }}";
        ReportCoverage coverage = Measure(
            release: true,
            ("Shop.cs", string.Format(CultureInfo.InvariantCulture, Code, "Shop")),
            ("obj/Made.cs", string.Format(CultureInfo.InvariantCulture, Code, "Made")),
            ("objects/Kept.cs", string.Format(CultureInfo.InvariantCulture, Code, "Kept")),
            ("contentFiles/Mine.cs", string.Format(CultureInfo.InvariantCulture, Code, "Mine")),
            ("lib/contentFiles/Own.cs", string.Format(CultureInfo.InvariantCulture, Code, "Own")),
            ("../packages/x/contentFiles/cs/Theirs.cs", string.Format(CultureInfo.InvariantCulture, Code, "Theirs")),
            ("../Shared/Linked.cs", string.Format(CultureInfo.InvariantCulture, Code, "Linked")));

        Assert.Equal(["../Shared/Linked.cs", "Shop.cs", "contentFiles/Mine.cs", "lib/contentFiles/Own.cs", "objects/Kept.cs"], coverage.Files!.Select(f => f.Path));
    }

    [Theory]
    [InlineData("/_/Shop/Mapped.cs", "Mapped.cs")]
    [InlineData("/_1/Mapped.cs", "Mapped.cs")]
    [InlineData("/_/Shop/Gone.cs", null)]
    [InlineData("/elsewhere/Shop/Mapped.cs", null)]
    [InlineData("C:/elsewhere/Shop/Mapped.cs", null)]
    [InlineData("/_nothing", null)]
    [InlineData("Mapped.cs", null)]
    public void Mapped_paths_are_found_in_the_repository(string document, string? expected)
    {
        Directory.CreateDirectory(Path.Combine(_root, "Shop"));
        const string Source = "public class Shop { public static int Run() => 1; }";
        File.WriteAllText(Path.Combine(_root, "Shop", "Mapped.cs"), Source);
        string assembly = Emit(release: true, DebugInformationFormat.PortablePdb, [CSharpSyntaxTree.ParseText(SourceText.From(Source, Encoding.UTF8), path: document, cancellationToken: TestContext.Current.CancellationToken)]);
        var instrumenter = new CoverageInstrumenter();

        string? problem = instrumenter.Instrument(assembly, ProjectPath, Probed);

        Assert.Equal(expected is null ? "Shop.dll has no code of the project's own files." : null, problem);
        if (expected is not null)
        {
            Assert.Equal(expected, Run(instrumenter).Files!.Single().Path);
        }
    }

    /// <summary>The probes change the content, so a strong name would no longer be true.</summary>
    [Fact]
    public void The_copy_does_not_say_that_it_is_signed()
    {
        string assembly = Compile(false, DebugInformationFormat.Embedded, ("Shop.cs", "public class Shop { public static int Run() => 1; }"));
        string signed = Path.Combine(Output, "signed.dll");
        using (var module = Mono.Cecil.ModuleDefinition.ReadModule(assembly, new Mono.Cecil.ReaderParameters { ReadSymbols = true }))
        {
            module.Attributes |= Mono.Cecil.ModuleAttributes.StrongNameSigned;
            module.Write(signed, new Mono.Cecil.WriterParameters { WriteSymbols = true });
        }

        File.Move(signed, assembly, overwrite: true);

        new CoverageInstrumenter().Instrument(assembly, ProjectPath, Probed).ShouldBeNull();

        Assert.Multiple(() => IsSigned(assembly).ShouldBeTrue(), () => IsSigned(Path.Combine(Probed, "Shop.dll")).ShouldBeFalse());

        static bool IsSigned(string file)
        {
            using var module = Mono.Cecil.ModuleDefinition.ReadModule(file);
            return module.Attributes.HasFlag(Mono.Cecil.ModuleAttributes.StrongNameSigned);
        }
    }

    [Fact]
    public void A_line_with_a_property_and_its_first_value_belongs_to_the_property() => Check(
        """
        public class Shop
        {
            static int One { get; } = 1;
            static int Two { get; } = 2;
            public static int Run() => One + Two;
        }
        """,
        "0/0", "3/3");

    [Fact]
    public void Symbols_inside_the_assembly_do_too()
    {
        var instrumenter = new CoverageInstrumenter();

        Assert.Null(instrumenter.Instrument(Compile(false, DebugInformationFormat.Embedded, ("Shop.cs", "public class Shop { public static int Run() => 1; }")), ProjectPath, Probed));

        Assert.Equal("1/1", Text(Run(instrumenter).Lines));
    }

    [Fact]
    public void An_assembly_that_cannot_be_measured_says_why_and_leaves_no_probes()
    {
        var instrumenter = new CoverageInstrumenter();
        string assembly = Compile(false, null, ("Shop.cs", "public class Shop { public static int Run() => 1; }"));

        Assert.Equal("Shop.dll has no debug symbols (.pdb).", instrumenter.Instrument(assembly, ProjectPath, Probed));
        File.WriteAllText(assembly, "no assembly");
        Assert.StartsWith("Shop.dll could not be prepared: ", instrumenter.Instrument(assembly, ProjectPath, Probed), StringComparison.Ordinal);
        // The folder to write to is a file: everything was placed by then.
        File.WriteAllText(Probed, "");
        assembly = Compile(false, DebugInformationFormat.PortablePdb, ("Shop.cs", "public class Shop { public static int Run() => 1; }"));
        Assert.StartsWith("Shop.dll could not be prepared: ", instrumenter.Instrument(assembly, ProjectPath, Probed), StringComparison.Ordinal);
        Assert.Equal(0, instrumenter.Count);
        Assert.Empty(instrumenter.Read([0]));

        // What another assembly placed stays.
        File.Delete(Probed);
        instrumenter.Instrument(assembly, ProjectPath, Probed).ShouldBeNull();
        instrumenter.Instrument(assembly, ProjectPath, Probed).ShouldBeNull();
        File.WriteAllText(Path.Combine(_root, "file"), "");
        instrumenter.Instrument(assembly, ProjectPath, Path.Combine(_root, "file")).ShouldNotBeNull().ShouldStartWith("Shop.dll could not be prepared: ", Case.Sensitive);
        instrumenter.Count.ShouldBe(2);
    }

    [Fact]
    public void The_copy_of_an_assembly_has_its_symbols_beside_it()
    {
        string assembly = Compile(false, DebugInformationFormat.PortablePdb, ("Shop.cs", "public class Shop { public static int Run() => 1; }"));

        new CoverageInstrumenter().Instrument(assembly, ProjectPath, Probed).ShouldBeNull();

        using ModuleDefinition module = ModuleDefinition.ReadModule(Path.Combine(Probed, "Shop.dll"), new ReaderParameters { ReadSymbols = true });
        module.GetType("Shop").Methods.Single(m => m.Name == "Run").DebugInformation.HasSequencePoints.ShouldBeTrue();
    }

    /// <summary>The class that finds the page, instruction by instruction: which of its ways runs depends on the process it is in.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_page_is_a_control_file_or_memory_of_its_own(bool standard)
    {
        string assembly = Compile(true, DebugInformationFormat.PortablePdb, ("Shop.cs", "public class Shop { public static int Run() => 1; }"));
        if (standard)
        {
            using ModuleDefinition original = ModuleDefinition.ReadModule(assembly, new ReaderParameters { InMemory = true, ReadSymbols = true });
            original.AssemblyReferences.Add(new AssemblyNameReference("netstandard", new Version(2, 1, 0, 0)));
            original.Write(assembly, new WriterParameters { WriteSymbols = true });
        }

        new CoverageInstrumenter().Instrument(assembly, ProjectPath, Probed).ShouldBeNull();

        using ModuleDefinition module = ModuleDefinition.ReadModule(Path.Combine(Probed, "Shop.dll"));
        TypeDefinition probes = module.GetType("MutateNet.Runtime.CodeCoverageProbes");
        Mono.Cecil.MethodDefinition attach = probes.Methods.Single(m => m.Name == "Attach");
        Assert.Multiple(
            () => module.AssemblyReferences.Where(r => r.Name == "netstandard").Select(r => r.FullName).ShouldBe(
                [standard ? "netstandard, Version=2.1.0.0, Culture=neutral, PublicKeyToken=null" : "netstandard, Version=2.0.0.0, Culture=neutral, PublicKeyToken=cc7b13ffcd2ddd51"]),
            () => probes.Attributes.ShouldBe(Mono.Cecil.TypeAttributes.Abstract | Mono.Cecil.TypeAttributes.Sealed | Mono.Cecil.TypeAttributes.BeforeFieldInit),
            () => attach.Body.InitLocals.ShouldBeTrue(),
            () => string.Join('\n', attach.Body.Instructions.Select(i => $"{i.OpCode.Name} {(i.Operand is Mono.Cecil.Cil.Instruction to ? attach.Body.Instructions.IndexOf(to) : i.Operand is MethodReference called ? called.DeclaringType.Name + "." + called.Name : i.Operand)}".TrimEnd()))
                .ShouldBe(
                    """
                    ldstr MUTATE_CONTROL_FILE
                    call Environment.GetEnvironmentVariable
                    dup
                    brtrue 8
                    pop
                    ldc.i4 40
                    call Marshal.AllocHGlobal
                    ret
                    ldc.i4 3
                    ldc.i4 3
                    ldc.i4 7
                    newobj FileStream..ctor
                    ldnull
                    ldc.i4.0
                    conv.i8
                    ldc.i4.0
                    ldc.i4.0
                    ldc.i4.0
                    call MemoryMappedFile.CreateFromFile
                    ldc.i4.0
                    conv.i8
                    ldc.i4.0
                    conv.i8
                    ldc.i4.0
                    callvirt MemoryMappedFile.CreateViewAccessor
                    callvirt MemoryMappedViewAccessor.get_SafeMemoryMappedViewHandle
                    ldloca V_0
                    callvirt SafeBuffer.AcquirePointer
                    ldloc V_0
                    ret
                    """.ReplaceLineEndings("\n")));
    }

    [Fact]
    public void A_line_is_covered_by_its_shortest_statement_and_not_by_where_its_branches_lead() => Check(
        """
        public class Shop
        {
            public static int Run() => First(1) + Skipped(9);
            static int First(int n)
            {
                if (n > 0) return 1; return Two(1, //~
                    2); //-
            }
            static int Two(int a, int b) => a + b; //-
            static int Skipped(int n)
            {
                if (n > 5) goto end; //~
                if (n > 3) n = 4; //-
                end:
                return n;
            }
        }
        """,
        branches: "2/6",
        methods: "3/4");

    /// <summary>In a debug build. In a release one the switch itself is a hidden point.</summary>
    [Fact]
    public void A_switch_without_a_match_goes_on_after_it()
    {
        ReportCoverage coverage = Measure(
            release: false,
            ("Shop.cs", """
            public class Shop
            {
                public static int Run()
                {
                    int n = System.Environment.ProcessId < 0 ? 2 : 1;
                    switch (n)
                    {
                        case 1:
                            n = 5;
                            break;
                        case 2:
                            n = 6;
                            break;
                        case 3:
                            return 7;
                    }
                    return n;
                }
            }
            """));

        // Of the four ways of the switch only the first case was taken: the code after it ran, but not since no case matched.
        Assert.Single(coverage.Files!).Branches.ShouldBe(new CoverageFigure(2, 6));
    }

    /// <summary>Methods whose compiler-made parts have the name of one that is left out, or of none.</summary>
    [Fact]
    public void What_is_left_out_is_told_from_what_only_looks_like_it()
    {
        const string Exclude = "[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]";
        ReportCoverage coverage = Measure(
            release: false,
            ("Shop.cs", $$"""
            using System;
            using System.Threading.Tasks;
            public interface IOpen { Task Open(); }
            public class Shop : IOpen
            {
                public static int Run() => 1;
                async Task IOpen.Open() => await Task.Yield();
                {{Exclude}} event Action Hidden { add { } remove { } }
                event Action Shown { add { } remove { } }
                public class Shelf
                {
                    {{Exclude}} public Func<int, int> Load() => i => i + 1;
                }
                {{Exclude}} static int Mix(int n) => n;
                static int Mix(string n)
                {
                    Func<int> f = () =>
                        3;
                    return f();
                }
            }
            """));

        // A lambda of an overload is only left out when every overload is.
        Assert.Single(coverage.Files!).UncoveredLines.ShouldBe(["7", "9", "16-20"]);
    }

    [Fact]
    public void An_assembly_with_native_code_is_not_measured()
    {
        string assembly = Compile(false, DebugInformationFormat.PortablePdb, ("Shop.cs", "public class Shop { public static int Run() => 1; }"));
        byte[] bytes = File.ReadAllBytes(assembly);
        using (var reader = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(bytes)))
        {
            // The flags are the fifth number of the header; the lowest bit says that there is only IL.
            bytes[reader.PEHeaders.CorHeaderStartOffset + 16] &= 0xFE;
        }

        File.WriteAllBytes(assembly, bytes);

        new CoverageInstrumenter().Instrument(assembly, ProjectPath, Probed).ShouldBe("Shop.dll is not a pure .NET assembly.");
    }

    [Fact]
    public void Without_a_run_nothing_is_covered()
    {
        var instrumenter = new CoverageInstrumenter();
        Assert.Null(instrumenter.Instrument(Compile(true, DebugInformationFormat.PortablePdb, ("Shop.cs", "public class Shop { public static int Run() => 1; }")), ProjectPath, Probed));

        ReportCoverage coverage = Run(instrumenter, run: false);

        Assert.Equal(("0/1", "0/0", "0/1"), (Text(coverage.Lines), Text(coverage.Branches), Text(coverage.Methods)));
    }

    [Fact]
    public async Task A_test_application_is_run_once_over_the_assembly_with_probes()
    {
        string application = Path.Combine(_root, "app", "FakeTestApp.dll");
        CopyApplication(Path.GetDirectoryName(application)!);
        Compile(false, DebugInformationFormat.PortablePdb, ("Shop.cs", "public class Shop\n{\n    public static void Run() => Two(1);\n    static int Two(int n) => n > 0 ? 1 : 2;\n    static int Never() => 1;\n}\n"));
        foreach (string file in Directory.GetFiles(Output))
        {
            File.Copy(file, Path.Combine(_root, "app", Path.GetFileName(file)));
        }

        DotnetCoverageRequest Request(string filter, string assembly = "Shop.dll", bool keep = false, string? path = null) => new()
        {
            Projects = [(ProjectPath, assembly)],
            Tests = new MtpTestRunnerOptions
            {
                TestApplicationPath = path ?? application,
                MutantCount = 0,
                WorkingDirectory = Path.Combine(_root, "work"),
                KeepWorkingDirectory = keep,
                TestFilter = TestFilter.Parse(filter),
            },
        };

        async Task<ReportCoverage> MeasureAsync(DotnetCoverageRequest request) =>
            (await DotnetCodeCoverage.MeasureAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(false))[ProjectPath.ToUpperInvariant()].ToReport();

        ReportCoverage ran = await new CallersContext().CheckAsync(() => MeasureAsync(Request("DisplayName=shops")));
        Assert.Equal("lines 66.7% (2/3) · branches 50.0% (1/2) · methods 66.7% (2/3)", ran.Text());
        Assert.Null(ran.Note);
        Assert.False(Directory.Exists(Path.Combine(_root, "work")));

        Assert.Equal("lines 0.0% (0/3) · branches 0.0% (0/2) · methods 0.0% (0/3)", (await MeasureAsync(Request("DisplayName=nothing"))).Text());
        Assert.Equal("Other.dll is not in the output of FakeTestApp.", (await MeasureAsync(Request("DisplayName=shops", "Other.dll"))).Note);
        (await MeasureAsync(Request("DisplayName=crashes", keep: true))).Note.ShouldNotBeNull().ShouldMatch(@"\AThe coverage run of FakeTestApp failed: \S.*\S\z");
        Directory.GetDirectories(Path.Combine(_root, "work")).Select(Path.GetFileName).Order(StringComparer.Ordinal).ShouldBe(["coverage", "run"]);

        File.WriteAllText(Path.Combine(_root, "app", "dotnet.native.wasm"), "");
        Assert.Equal("Coverage is not measured for tests that run in WebAssembly.", (await MeasureAsync(Request("DisplayName=shops"))).Note);
        File.Delete(Path.Combine(_root, "app", "dotnet.native.wasm"));

        Task MeasureWith(CancellationToken token) => DotnetCodeCoverage.MeasureAsync(Request("DisplayName=shops"), token);
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MeasureWith(stopped.Token));
        await Assert.ThrowsAsync<ArgumentNullException>("request", () => DotnetCodeCoverage.MeasureAsync(null!, stopped.Token));
    }

    private static void CopyApplication(string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in (string[])["FakeTestApp.dll", "FakeTestApp.runtimeconfig.json", "FakeTestApp.deps.json", "Microsoft.Testing.Platform.dll"])
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, file), Path.Combine(to, file));
        }
    }

    [Fact]
    public void A_jump_that_is_never_taken_is_not_covered_by_where_it_leads()
    {
        const string Source = """
        public class Shop
        {
            public static int Run()
            {
                int sum = 0;
                for (int i = 0; i < 5; i++)
                {
                    if (i > 9)
                        continue;
                    sum++;
                }
                return sum;
            }
        }
        """;

        // Only a debug build jumps to the jump that "continue" is.
        Assert.Single(Measure(release: false, ("Shop.cs", Source)).Files!).ShouldSatisfyAllConditions(
            file => file.UncoveredLines.ShouldBe(["9"]),
            file => file.PartlyCoveredLines.ShouldBe(["8"]),
            file => Text(file.Branches).ShouldBe("3/4"));
    }
}
