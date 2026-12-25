using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using MutateNet.CSharp.Loading;
using MutateNet.Testing;

namespace MutateNet.CSharp.Tests;

/// <summary>The saved compiler inputs of a project: what makes them stale, and that a compilation rebuilt from them is the same.</summary>
public sealed class InputsCacheTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-inputs-").FullName;
    private readonly string _project;

    public InputsCacheTests()
    {
        _project = Write(Path.Combine("App", "App.csproj"), "<Project />");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            // The generator that a rebuilt compilation ran stays loaded, and Windows keeps its file until the process ends.
        }
    }

    private string Write(string name, string text)
    {
        string path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void The_fingerprint_changes_with_everything_msbuild_reads()
    {
        string Now(Dictionary<string, string>? properties = null) => InputsCache.Fingerprint(_project, properties);
        string before = Now();
        var seen = new HashSet<string> { before };

        Assert.Equal(before, Now());
        Assert.Equal(before, Now([]));
        Assert.Matches("^[0-9A-F]{64}$", before);
        Assert.True(seen.Add(Now(new() { ["Configuration"] = "Release" })));
        Assert.True(seen.Add(Now(new() { ["Configuration"] = "Debug" })));
        Assert.Equal(Now(new() { ["A"] = "1", ["b"] = "2" }), Now(new() { ["b"] = "2", ["A"] = "1" }));
        foreach (string name in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Build.rsp", "Directory.Packages.props", "global.json", "nuget.config", "NuGet.config", "NuGet.Config" })
        {
            Write(name, name + "1");
            Assert.True(seen.Add(Now()), name);
            Write(name, name + "2");
            Assert.True(seen.Add(Now()), name);
            Write(Path.Combine("App", name), name + "2");
            Assert.True(seen.Add(Now()), name);
        }

        string assets = Write(Path.Combine("App", "obj", "project.assets.json"), "{}");
        Assert.True(seen.Add(Now()));
        File.SetLastWriteTimeUtc(assets, new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        Assert.True(seen.Add(Now()));
        Write(_project, "<Project></Project>");
        Assert.True(seen.Add(Now()));

        // A file MSBuild does not read changes nothing.
        string last = Now();
        Write("README.md", "x");
        Assert.Equal(last, Now());
    }

    private static string Hash(string text) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void Each_value_of_the_fingerprint_is_a_line_with_its_file_and_the_tool_build()
    {
        for (DirectoryInfo? folder = Directory.GetParent(_root); folder is not null; folder = folder.Parent)
        {
            Assert.SkipWhen(folder.EnumerateFiles().Any(f => f.Name.StartsWith("Directory.", StringComparison.OrdinalIgnoreCase) || f.Name.ToUpperInvariant() is "GLOBAL.JSON" or "NUGET.CONFIG"), $"{folder} has build files of its own.");
        }

        string props = Write("Directory.Build.props", "<Props />");
        string start = $"{CompilationInputs.FormatVersion}\n{typeof(InputsCache).Assembly.ManifestModule.ModuleVersionId}\n";

        Assert.Equal(
            Hash($"{start}A=1\nb=2\n{_project}\n<Project />{props}\n<Props />no-assets\n"),
            InputsCache.Fingerprint(_project, new Dictionary<string, string> { ["b"] = "2", ["A"] = "1" }));
    }

    [Fact]
    public void The_source_set_is_a_sorted_line_per_file()
    {
        string b = Write(Path.Combine("App", "b.cs"), "");
        string a = Write(Path.Combine("App", "A.cs"), "");
        // Neither what a tool keeps in a hidden folder nor what is behind a link is the project's.
        string hidden = Path.GetDirectoryName(Write(Path.Combine("App", ".tool", "C.cs"), ""))!;
        if (OperatingSystem.IsWindows())
        {
            File.SetAttributes(hidden, FileAttributes.Hidden | FileAttributes.Directory);
        }
        else
        {
            Write(Path.Combine("Other", "D.cs"), "");
            Directory.CreateSymbolicLink(Path.Combine(_root, "App", "Link"), Path.Combine(_root, "Other"));
        }

        Assert.Equal(Hash($"{a.ToUpperInvariant()}\n{b.ToUpperInvariant()}\n"), InputsCache.SourceSetHash(_project));
    }

    [Fact]
    public async Task A_save_that_is_stopped_leaves_the_last_one()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await new CallersContext().CheckAsync(() => InputsCache.WriteAsync(_project, new CompilationInputs { ProjectName = "Saved" }, token));

        await Should.ThrowAsync<OperationCanceledException>(() => InputsCache.WriteAsync(_project, new CompilationInputs { ProjectName = "Stopped" }, new CancellationToken(canceled: true)));

        (await new CallersContext().CheckAsync(() => InputsCache.TryReadAsync(_project, "", "", token)))!.ProjectName.ShouldBe("Saved");
    }

    [Fact]
    public async Task What_a_saved_file_leaves_out_is_empty()
    {
        await InputsCache.WriteAsync(_project, new CompilationInputs(), TestContext.Current.CancellationToken);
        File.WriteAllText(InputsCache.CachePath(_project), "{}");

        CompilationInputs inputs = (await InputsCache.TryReadAsync(_project, "", "", TestContext.Current.CancellationToken))!;

        Assert.Multiple(
            () => (inputs.ProjectName, inputs.AssemblyName).ShouldBe(("", "")),
            () => inputs.PreprocessorSymbols.ShouldBeEmpty(),
            () => inputs.GeneratorTypes.ShouldBeEmpty(),
            () => inputs.TargetFrameworks.ShouldBeEmpty());
    }

    [Fact]
    public void The_source_set_is_the_names_of_the_source_files_outside_bin_and_obj()
    {
        Write(Path.Combine("App", "A.cs"), "1");
        string before = InputsCache.SourceSetHash(_project);

        Write(Path.Combine("App", "A.cs"), "2");
        Write(Path.Combine("App", "notes.txt"), "");
        Write(Path.Combine("App", "bin", "B.cs"), "");
        Write(Path.Combine("App", "obj", "Debug", "B.cs"), "");
        Write(Path.Combine("Other", "B.cs"), "");
        Assert.Equal(before, InputsCache.SourceSetHash(_project));

        var seen = new HashSet<string> { before };
        foreach (string name in new[] { "B.cs", "C.CS", "D.razor", "E.cshtml", Path.Combine("Sub", "B.cs"), Path.Combine("Sub", "bin", "B.cs"), "binary.cs", "object.cs" })
        {
            string path = Write(Path.Combine("App", name), "");
            Assert.True(seen.Add(InputsCache.SourceSetHash(_project)), name);
            File.Delete(path);
            Assert.Equal(before, InputsCache.SourceSetHash(_project));
        }
    }

    [Fact]
    public async Task Saved_inputs_are_read_back_only_while_they_are_valid()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        string existing = Write("there.txt", "");
        string missing = Path.Combine(_root, "missing.txt");
        Assert.Equal(Path.Combine(_root, "App", "obj", "mutate", "App.inputs.json"), InputsCache.CachePath(_project));
        InputsCache.Delete(_project); // nothing there yet
        Assert.Null(await InputsCache.TryReadAsync(_project, "f", "s", token));

        async Task<CompilationInputs?> RoundTrip(Action<CompilationInputs> change)
        {
            var inputs = new CompilationInputs { Fingerprint = "f", SourceSetHash = "s", ProjectName = "App" };
            change(inputs);
            await InputsCache.WriteAsync(_project, inputs, token);
            Assert.Equal(["App.inputs.json"], Directory.GetFiles(Path.GetDirectoryName(InputsCache.CachePath(_project))!).Select(Path.GetFileName));
            return await InputsCache.TryReadAsync(_project, "f", "s", token);
        }

        Assert.Equal("App", (await RoundTrip(_ => { }))!.ProjectName);
        Assert.NotNull(await RoundTrip(i =>
        {
            i.Sources = [existing];
            i.References = [new CachedReference(existing, [], false)];
            i.GeneratorAssemblies = [existing];
            i.AnalyzerConfigs = [existing];
            i.AdditionalFiles = [existing];
        }));
        Assert.Null(await InputsCache.TryReadAsync(_project, "other", "s", token));
        Assert.Null(await InputsCache.TryReadAsync(_project, "f", "other", token));
        Assert.Null(await RoundTrip(i => i.Version++));
        Assert.Null(await RoundTrip(i => i.Sources = [existing, missing]));
        Assert.Null(await RoundTrip(i => i.References = [new CachedReference(missing, [], false)]));
        Assert.Null(await RoundTrip(i => i.GeneratorAssemblies = [missing]));
        Assert.Null(await RoundTrip(i => i.AnalyzerConfigs = [missing]));
        Assert.Null(await RoundTrip(i => i.AdditionalFiles = [missing]));

        File.WriteAllText(InputsCache.CachePath(_project), "null");
        Assert.Null(await InputsCache.TryReadAsync(_project, "f", "s", token));
        File.WriteAllText(InputsCache.CachePath(_project), "{ not json");
        Assert.Null(await InputsCache.TryReadAsync(_project, "f", "s", token));
        ProjectLoader.InvalidateCache(_project);
        Assert.False(File.Exists(InputsCache.CachePath(_project)));
    }

    /// <summary>Writes a class per wanted generator, whose code holds what the driver gave it.</summary>
    private const string Generators = """
        using System.Linq;
        using Microsoft.CodeAnalysis;
        [assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
        namespace Gen
        {
            [Generator]
            public sealed class Describe : IIncrementalGenerator
            {
                public void Initialize(IncrementalGeneratorInitializationContext context) =>
                    context.RegisterSourceOutput(context.AdditionalTextsProvider.Combine(context.AnalyzerConfigOptionsProvider).Collect().Combine(context.ParseOptionsProvider), (output, input) =>
                    {
                        _ = (Microsoft.CodeAnalysis.CSharp.CSharpParseOptions)input.Right; // the tool's type, not that of the copy beside the generator
                        string values = string.Join(";", input.Left.Select(t =>
                        {
                            t.Right.GetOptions(t.Left).TryGetValue("described_as", out string name);
                            t.Right.GlobalOptions.TryGetValue("build_property.shape", out string shape);
                            return name + GenHelper.Slash.Text + shape + "/" + t.Left.GetText().ToString() + "/" + string.Join(",", t.Right.GlobalOptions.Keys);
                        }));
                        output.AddSource("Described.g.cs", "public static class Described { public const string Values = \"" + values + "\"; public static int Next(int a) => a + 1; }");
                    });
            }

            [Generator]
            public sealed class Foldered : IIncrementalGenerator
            {
                public void Initialize(IncrementalGeneratorInitializationContext context) =>
                    context.RegisterSourceOutput(context.CompilationProvider.Combine(context.AnalyzerConfigOptionsProvider), (output, input) =>
                    {
                        // A source file has options too.
                        bool isDescribed = input.Right.GetOptions(input.Left.SyntaxTrees.First()).TryGetValue("described_as", out _);
                        output.AddSource("Pages/Shared/Foldered.g.cs", isDescribed ? "" : "public static class Foldered;");
                    });
            }

            [Generator]
            public sealed class Silent : IIncrementalGenerator
            {
                public void Initialize(IncrementalGeneratorInitializationContext context) => context.RegisterSourceOutput(context.CompilationProvider, (output, _) => { });
            }
        }
        """;

    private string EmitGenerators()
    {
        // A generator's own dependency lies beside it. So does Roslyn sometimes, but the tool's is the one to use.
        string helper = Path.Combine(_root, "GenHelper.dll");
        Assert.True(TestCompiler.Compile("namespace GenHelper { public static class Slash { public static string Text => \"/\"; } }").WithAssemblyName("GenHelper").Emit(helper, cancellationToken: TestContext.Current.CancellationToken).Success);
        File.Copy(typeof(Compilation).Assembly.Location, Path.Combine(_root, "Microsoft.CodeAnalysis.dll"), overwrite: true);
        File.Copy(typeof(CSharpCompilation).Assembly.Location, Path.Combine(_root, "Microsoft.CodeAnalysis.CSharp.dll"), overwrite: true);
        CSharpCompilation compilation = TestCompiler.Compile("public class Empty;")
            .WithAssemblyName("Gen")
            .AddReferences(MetadataReference.CreateFromFile(helper))
            .RemoveAllSyntaxTrees()
            .AddReferences(MetadataReference.CreateFromFile(typeof(Compilation).Assembly.Location), MetadataReference.CreateFromFile(typeof(CSharpCompilation).Assembly.Location))
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText(Generators, new CSharpParseOptions(LanguageVersion.Preview), cancellationToken: TestContext.Current.CancellationToken));
        string path = Path.Combine(_root, "Gen.dll");
        var emit = compilation.Emit(path, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        return path;
    }

    private sealed class Loader : IAnalyzerAssemblyLoader
    {
        public void AddDependencyLocation(string fullPath)
        {
        }

        public System.Reflection.Assembly LoadFromPath(string fullPath)
        {
            var context = new System.Runtime.Loader.AssemblyLoadContext("loaded");
            context.LoadFromStream(new MemoryStream(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(fullPath)!, "GenHelper.dll"))));
            return context.LoadFromStream(new MemoryStream(File.ReadAllBytes(fullPath)));
        }
    }

    private Project CreateProject(AdhocWorkspace workspace)
    {
        CSharpCompilation sample = TestCompiler.Compile("public class Empty;");
        MetadataReference core = sample.References.First(r => Path.GetFileName(r.Display) == "System.Collections.dll");
        ProjectId library = ProjectId.CreateNewId();
        ProjectId app = ProjectId.CreateNewId();
        string source = Write(Path.Combine("App", "A.cs"), "extern alias col; public static class A { public static int Add(int a, int b) => a + b; public static object List() => new col::System.Collections.Generic.List<int>(); }");
        string emitted = Path.Combine(_root, "Library.dll");
        Assert.True(TestCompiler.Compile("public class Library;").WithAssemblyName("Library").Emit(emitted, cancellationToken: TestContext.Current.CancellationToken).Success);
        Solution solution = workspace.CurrentSolution
            .AddProject(ProjectInfo.Create(library, VersionStamp.Default, "Library", "Library", LanguageNames.CSharp, outputFilePath: emitted))
            .AddProject(ProjectInfo.Create(
                app,
                VersionStamp.Default,
                "App",
                "App.Assembly",
                LanguageNames.CSharp,
                outputFilePath: Path.Combine(_root, "App.Assembly.dll"),
                compilationOptions: new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    moduleName: "App.Module",
                    mainTypeName: "A",
                    optimizationLevel: OptimizationLevel.Release,
                    checkOverflow: true,
                    allowUnsafe: true,
                    cryptoKeyContainer: "container",
                    cryptoKeyFile: "key.snk",
                    delaySign: true,
                    platform: Platform.X64,
                    warningLevel: 7,
                    specificDiagnosticOptions: [new("CS1591", ReportDiagnostic.Suppress), new("CS0162", ReportDiagnostic.Error)],
                    deterministic: true,
                    publicSign: true,
                    nullableContextOptions: NullableContextOptions.Warnings),
                parseOptions: new CSharpParseOptions(LanguageVersion.CSharp12, DocumentationMode.Diagnose, SourceCodeKind.Regular, ["ONE", "TWO"]).WithFeatures([new("feature", "on")]),
                documents: [DocumentInfo.Create(DocumentId.CreateNewId(app), "A.cs", filePath: source, loader: new FileTextLoader(source, Encoding.UTF8))],
                projectReferences: [new ProjectReference(library, ["lib"], embedInteropTypes: false)],
                metadataReferences: [.. sample.References.Where(r => r != core), core.WithAliases(["col", "global"])],
                analyzerReferences: [new Microsoft.CodeAnalysis.Diagnostics.AnalyzerFileReference(EmitGenerators(), new Loader())]));
        string text = Write(Path.Combine("App", "data.txt"), "body");
        string config = Write(Path.Combine("App", ".globalconfig"), $"is_global = true\nbuild_property.shape = round\n[{text.Replace('\\', '/')}]\ndescribed_as = data\n");
        solution = solution
            .AddAdditionalDocument(DocumentId.CreateNewId(app), "data.txt", SourceText.From("body"), filePath: text)
            .AddAnalyzerConfigDocument(DocumentId.CreateNewId(app), ".globalconfig", SourceText.From(File.ReadAllText(config)), filePath: config);
        return solution.GetProject(app)!;
    }

    [Fact]
    public async Task A_rebuilt_compilation_has_the_options_references_and_generated_code_of_the_loaded_one()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using var workspace = new AdhocWorkspace();
        Project project = CreateProject(workspace);
        var loaded = (CSharpCompilation)(await project.GetCompilationAsync(token))!;

        await InputsCache.WriteAsync(_project, await InputsCache.CaptureAsync(project, "f", "s", [], null, token), token);
        CompilationInputs inputs = (await InputsCache.TryReadAsync(_project, "f", "s", token))!;
        CSharpCompilation rebuilt = InputsCache.Rebuild(inputs, token);

        Assert.Equal(("f", "s", "App", "App.Assembly", Path.Combine(_root, "App.Assembly.dll")), (inputs.Fingerprint, inputs.SourceSetHash, inputs.ProjectName, inputs.AssemblyName, inputs.OutputPath));
        Assert.Equal(["Gen.Describe", "Gen.Foldered"], inputs.GeneratorTypes.Order(StringComparer.Ordinal)); // Foldered's file has folders in its name, as Razor's have
        Assert.Equal([Path.Combine(_root, "Gen.dll")], inputs.GeneratorAssemblies);
        Assert.Equal("App.Assembly", rebuilt.AssemblyName);
        // Whatever the workspace set on its own (the strong name provider and such) is not part of the inputs.
        CSharpCompilationOptions expected = loaded.Options;
        CSharpCompilationOptions actual = rebuilt.Options;
        Assert.Equal(
            (expected.OutputKind, expected.ModuleName, expected.MainTypeName, expected.OptimizationLevel, expected.CheckOverflow, expected.AllowUnsafe, expected.CryptoKeyContainer, expected.CryptoKeyFile),
            (actual.OutputKind, actual.ModuleName, actual.MainTypeName, actual.OptimizationLevel, actual.CheckOverflow, actual.AllowUnsafe, actual.CryptoKeyContainer, actual.CryptoKeyFile));
        Assert.Equal(
            (true, Platform.X64, 7, true, true, NullableContextOptions.Warnings),
            (actual.DelaySign, actual.Platform, actual.WarningLevel, actual.Deterministic, actual.PublicSign, actual.NullableContextOptions));
        Assert.Equal([KeyValuePair.Create("CS0162", ReportDiagnostic.Error), KeyValuePair.Create("CS1591", ReportDiagnostic.Suppress)], actual.SpecificDiagnosticOptions.OrderBy(o => o.Key, StringComparer.Ordinal));
        var parse = (CSharpParseOptions)rebuilt.SyntaxTrees[0].Options;
        Assert.Equal((LanguageVersion.CSharp12, DocumentationMode.Diagnose), (parse.LanguageVersion, parse.DocumentationMode));
        Assert.Equal(["ONE", "TWO"], parse.PreprocessorSymbolNames);
        Assert.Equal("on", parse.Features["feature"]);

        Assert.Equal(["col", "global"], rebuilt.References.Single(r => Path.GetFileName(r.Display) == "System.Collections.dll").Properties.Aliases);
        Assert.Equal(["lib"], rebuilt.References.Single(r => Path.GetFileName(r.Display) == "Library.dll").Properties.Aliases);
        Assert.Equal(
            loaded.References.OfType<PortableExecutableReference>().Select(r => Path.GetFileName(r.FilePath)).Append("Library.dll").Order(StringComparer.Ordinal),
            rebuilt.References.OfType<PortableExecutableReference>().Select(r => Path.GetFileName(r.FilePath)).Order(StringComparer.Ordinal));
        Assert.Equal(Errors(loaded), Errors(rebuilt)); // only what the mix of signing options above causes

        // The generators that produced code run again, with the additional file and its options.
        Assert.Equal(loaded.SyntaxTrees.Select(t => t.ToString()).Order(StringComparer.Ordinal), rebuilt.SyntaxTrees.Select(t => t.ToString()).Order(StringComparer.Ordinal));
        var values = (string)((IFieldSymbol)rebuilt.GetTypeByMetadataName("Described")!.GetMembers("Values").Single()).ConstantValue!;
        Assert.StartsWith("data/round/body/", values, StringComparison.Ordinal);
        Assert.Contains("build_property.shape", values, StringComparison.Ordinal);
        Assert.ThrowsAny<OperationCanceledException>(() => InputsCache.Rebuild(inputs, new CancellationToken(canceled: true)));

        IEnumerable<string> Errors(CSharpCompilation compilation) =>
            compilation.GetDiagnostics(token).Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).Order(StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_valid_cache_loads_without_msbuild_and_tells_generator_output_from_sources()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using var workspace = new AdhocWorkspace();
        Project project = CreateProject(workspace);
        CompilationInputs inputs = await InputsCache.CaptureAsync(project, InputsCache.Fingerprint(_project, null), InputsCache.SourceSetHash(_project), [], null, token);
        await InputsCache.WriteAsync(_project, inputs, token);

        LoadedProject loaded = await ProjectLoader.LoadAsync(_project, null, useCache: true, token);

        Assert.True(loaded.FromCache);
        Assert.Empty(loaded.Warnings);
        Assert.Equal(("App", _project, "App.Assembly", Path.Combine(_root, "App.Assembly.dll")), (loaded.Name, loaded.ProjectPath, loaded.AssemblyName, loaded.OutputPath));
        Assert.Empty(loaded.Warnings);
        Assert.Equal(["Described.g.cs", "Foldered.g.cs"], loaded.GeneratorOutput.Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.All(loaded.GeneratorOutput, f => Assert.Contains(loaded.Compilation.SyntaxTrees, t => t.FilePath == f));
    }

    [Theory]
    [InlineData("net10.0", "net10.0")]
    [InlineData("net11.0", "net11.0")]
    [InlineData(null, "net11.0")] // the newest
    public async Task Each_target_framework_has_its_own_saved_inputs(string? asked, string expected)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        List<string> frameworks = ["net10.0", "net11.0"];
        foreach (string framework in frameworks)
        {
            await InputsCache.WriteAsync(_project, new CompilationInputs { AssemblyName = "App", TargetFrameworks = frameworks, TargetFramework = framework }, token);
        }

        CompilationInputs? inputs = await InputsCache.TryReadAsync(_project, "", "", new MutateNet.Core.FrameworkSelection { Preferred = asked }, token);
        InputsCache.Delete(_project);

        Assert.Multiple(
            () => inputs!.TargetFramework.ShouldBe(expected),
            () => InputsCache.CachePath(_project, "net10.0").ShouldBe(Path.Combine(_root, "App", "obj", "mutate", "net10.0", "App.inputs.json")),
            () => Directory.GetFiles(Path.Combine(_root, "App", "obj"), "*", SearchOption.AllDirectories).ShouldBeEmpty());
    }
}
