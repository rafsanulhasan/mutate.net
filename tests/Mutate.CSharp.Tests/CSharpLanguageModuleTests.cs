using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using MutateNet.Core;
using MutateNet.CSharp.Il;
using MutateNet.CSharp.Loading;
using MutateNet.Testing;

namespace MutateNet.CSharp.Tests;

/// <summary>A project's build result, from saved compiler inputs: no MSBuild runs. ProjectLoadingTests loads through MSBuild.</summary>
public sealed class CSharpLanguageModuleTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-module-").FullName;

    private string Project => Path.Combine(_root, "App.csproj");

    private string Output => Path.Combine(_root, "out", "deep");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Writes a project with one source file and builds it: its assembly, with a resource, and its saved inputs.</summary>
    private async Task<string> CreateProjectAsync(string source, string? sourceNow = null, Dictionary<string, string>? properties = null, bool signed = false)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(Project, "<Project />", token);
        string file = Path.Combine(_root, "A.cs");
        await File.WriteAllTextAsync(file, source, token);
        CSharpCompilation compilation = TestCompiler.Compile(source, file).WithAssemblyName("App.Built");
        if (signed)
        {
            // The public key of any strong name; public signing needs no private key.
            string key = Path.Combine(_root, "public.snk");
            await File.WriteAllBytesAsync(key, typeof(Uri).Assembly.GetName().GetPublicKey()!, token);
            compilation = compilation.WithOptions(compilation.Options.WithCryptoKeyFile(key).WithPublicSign(true));
        }

        string built = Path.Combine(_root, "App.Built.dll");
        Assert.True(compilation.Emit(
            built,
            manifestResources:
            [
                new ResourceDescription("hello", () => new MemoryStream([1, 2, 3]), isPublic: true),
                new ResourceDescription("secret", () => new MemoryStream([9]), isPublic: false),
            ],
            cancellationToken: token).Success);
        using var workspace = new AdhocWorkspace();
        ProjectId id = ProjectId.CreateNewId();
        Solution solution = workspace.CurrentSolution.AddProject(ProjectInfo.Create(
            id,
            VersionStamp.Default,
            "App",
            "App.Built",
            LanguageNames.CSharp,
            outputFilePath: built,
            compilationOptions: compilation.Options,
            parseOptions: compilation.SyntaxTrees[0].Options,
            documents: [DocumentInfo.Create(DocumentId.CreateNewId(id), "A.cs", filePath: file, loader: new FileTextLoader(file, System.Text.Encoding.UTF8))],
            metadataReferences: compilation.References));
        await InputsCache.WriteAsync(
            Project,
            await InputsCache.CaptureAsync(solution.GetProject(id)!, InputsCache.Fingerprint(Project, properties), InputsCache.SourceSetHash(Project), [], null, token),
            token);
        if (sourceNow is not null)
        {
            await File.WriteAllTextAsync(file, sourceNow, token);
        }

        return built;
    }

    [Fact]
    public async Task The_result_describes_the_project_and_its_mutated_assembly()
    {
        var properties = new Dictionary<string, string> { ["Configuration"] = "Release" };
        await CreateProjectAsync("public static class A { public static int Add(int a, int b) => a + b; public static int Same(int a) => a * 1; }", properties: properties);
        var module = new CSharpLanguageModule { MSBuildProperties = properties };

        MutationBuildResult result = await new CallersContext().CheckAsync(() => module.BuildAsync(
            new MutationBuildRequest(Project, Output, MutationFilter.All) { FirstMutantId = 7 }, TestContext.Current.CancellationToken));

        Assert.Multiple(
            () => result.Errors.ShouldBeEmpty(),
            () => result.Warnings.ShouldBeEmpty(),
            () => result.LoadedFromCache.ShouldBeTrue(),
            () => (result.ProjectName, result.ProjectPath, result.Language, result.ArtifactPath).ShouldBe(("App", Project, "csharp", Path.Combine(Output, "App.Built.dll"))),
            () => result.Mutants.Select(m => $"{m.Id} {m.FilePath} {m.MutatorId}").ShouldBe(["7 A.cs arith.plus-to-minus"]),
            () => result.EquivalentMutants.ShouldHaveSingleItem().OriginalText.ShouldBe("a * 1"),
            () => result.Variants.ShouldBeNull(),
            () => result.SourceTexts.ShouldBeEmpty(),
            () => result.Timings.Phases.Select(p => p.Key).ShouldBe(["load (cache)", "bind-refs", "generate", "exclusions", "static-reads", "place", "emit"]),
            () => (result.Timings.Samples[0].Use!.Value.AllocatedBytes > 0).ShouldBeTrue(),
            () => (new FileInfo(Path.Combine(Output, "App.Built.pdb")).Length > 0).ShouldBeTrue());
        Assembly mutated = Assembly.Load(await File.ReadAllBytesAsync(result.ArtifactPath!, TestContext.Current.CancellationToken));
        mutated.GetManifestResourceNames().ShouldBe(["hello", "secret"]);
        using var bytes = new MemoryStream();
        await mutated.GetManifestResourceStream("hello")!.CopyToAsync(bytes, TestContext.Current.CancellationToken);
        bytes.ToArray().ShouldBe([1, 2, 3]);
    }

    [Fact]
    public void Resources_keep_their_visibility_and_a_missing_assembly_has_none()
    {
        Assert.Empty(EmbeddedResources.Read(null));
        Assert.Empty(EmbeddedResources.Read(Path.Combine(_root, "missing.dll")));

        string path = Path.Combine(_root, "R.dll");
        Assert.True(TestCompiler.Compile("public class R;").Emit(
            path,
            manifestResources: [new ResourceDescription("a", () => new MemoryStream([5]), isPublic: true), new ResourceDescription("b", () => new MemoryStream(), isPublic: false)],
            cancellationToken: TestContext.Current.CancellationToken).Success);
        string copy = Path.Combine(_root, "Copy.dll");
        Assert.True(TestCompiler.Compile("public class R;").Emit(copy, manifestResources: EmbeddedResources.Read(path), cancellationToken: TestContext.Current.CancellationToken).Success);

        using var module = Mono.Cecil.ModuleDefinition.ReadModule(copy, new Mono.Cecil.ReaderParameters { InMemory = true });
        Assert.Equal(
            [("a", true, 1), ("b", false, 0)],
            module.Resources.Cast<Mono.Cecil.EmbeddedResource>().Select(r => (r.Name, r.IsPublic, r.GetResourceData().Length)));
    }

    [Fact]
    public async Task IL_mutants_come_with_their_warnings()
    {
        await CreateProjectAsync("public static class A { public static int Add(int a, int b) => a + b; }", signed: true);
        var module = new CSharpLanguageModule { IlMutation = IlMutationMode.All };

        MutationBuildResult result = await module.BuildAsync(new MutationBuildRequest(Project, Output, MutationFilter.All), TestContext.Current.CancellationToken);

        Assert.Equal(["il.arith.add-to-sub"], result.Mutants.Select(m => m.MutatorId));
        Assert.Contains("il", result.Timings.Phases.Select(p => p.Key));
        Assert.StartsWith("App.Built is strong-named: ", Assert.Single(result.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Architecture_mutants_follow_the_source_mutants_and_come_from_the_tests_copy_of_the_assembly()
    {
        string built = await CreateProjectAsync("namespace App { public sealed class A { public int Add(int a, int b) => a + b - 1; } }");
        // The first test application with a copy of the assembly counts: this one's is broken.
        string later = Path.Combine(_root, "later");
        Directory.CreateDirectory(later);
        await File.WriteAllTextAsync(Path.Combine(later, "App.Built.dll"), "not an assembly", TestContext.Current.CancellationToken);
        string tests = Path.Combine(_root, "tests");
        Directory.CreateDirectory(tests);
        File.Copy(built, Path.Combine(tests, "App.Built.dll"));
        var request = new MutationBuildRequest(Project, Output, MutationFilter.All) { FirstMutantId = 3 };

        MutationBuildResult without = await new CSharpLanguageModule().BuildAsync(
            request with { ArchitectureTestApplications = [Path.Combine(_root, "nowhere", "Rules.dll")] }, TestContext.Current.CancellationToken);
        MutationBuildResult with = await new CSharpLanguageModule().BuildAsync(
            request with { ArchitectureTestApplications = [Path.Combine(_root, "nowhere", "Rules.dll"), Path.Combine(tests, "Rules.dll"), Path.Combine(later, "Rules.dll")] }, TestContext.Current.CancellationToken);

        Assert.Equal([(3, "arith.minus-to-plus"), (4, "arith.plus-to-minus")], without.Mutants.Select(m => (m.Id, m.MutatorId)));
        Assert.Null(without.Variants);
        Assert.Equal([(3, "arith.minus-to-plus"), (4, "arith.plus-to-minus"), (5, "arch.unseal")], with.Mutants.Select(m => (m.Id, m.MutatorId)));
        Assert.Equal([5], with.Variants!.MutantIds);
        Assert.Equal("App.Built.dll", with.Variants.AssemblyFileName);
        Assert.Contains("architecture", with.Timings.Phases.Select(p => p.Key));

        // With no mutant in the source, the first architecture mutant gets the first id.
        MutationBuildResult only = await new CSharpLanguageModule().BuildAsync(
            request with { ArchitectureTestApplications = [Path.Combine(tests, "Rules.dll")], Filter = new MutationFilter { ExcludeMutators = ["arith.*"] } }, TestContext.Current.CancellationToken);
        Assert.Equal([(3, "arch.unseal")], only.Mutants.Select(m => (m.Id, m.MutatorId)));

        await File.WriteAllTextAsync(Path.Combine(tests, "App.Built.dll"), "not an assembly", TestContext.Current.CancellationToken);
        MutationBuildResult broken = await new CSharpLanguageModule().BuildAsync(
            request with { ArchitectureTestApplications = [Path.Combine(tests, "Rules.dll")] }, TestContext.Current.CancellationToken);
        Assert.StartsWith("No architecture mutants for App: BadImageFormatException: ", Assert.Single(broken.Warnings), StringComparison.Ordinal);
        Assert.Equal([3, 4], broken.Mutants.Select(m => m.Id));
        Assert.Empty(broken.Errors);
    }

    [Fact]
    public async Task A_missing_request_is_refused()
    {
        var module = new CSharpLanguageModule();
        await Assert.ThrowsAsync<ArgumentNullException>("request", () => module.BuildAsync(null!, TestContext.Current.CancellationToken));
        Assert.Equal("csharp", module.Language);
        Assert.Same(MutationEngine.Mutators, module.Mutators);
    }
}
