using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using MutateNet.Core;
using Platform = Microsoft.CodeAnalysis.Platform;

namespace MutateNet.CSharp.Loading;

/// <summary>
/// Saves a project's compiler inputs after a full MSBuild load and rebuilds the compilation from them on
/// later runs. The cache lives in the project's obj folder (so <c>dotnet clean</c> clears it) and is only
/// used while its fingerprint still matches: the project file, every Directory.Build/Directory.Packages/
/// global.json/NuGet.config above it, the restore output, the MSBuild properties, the tool build and the
/// set of source files.
/// </summary>
internal static class InputsCache
{
    private static readonly string[] s_buildFiles =
    [
        "Directory.Build.props", "Directory.Build.targets", "Directory.Build.rsp", "Directory.Packages.props",
        "global.json", "NuGet.config", "nuget.config", "NuGet.Config",
    ];

    private static readonly EnumerationOptions s_recursive = new()
    {
        RecurseSubdirectories = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
    };

    public static string CachePath(string projectPath) =>
        Path.Combine(Path.GetDirectoryName(projectPath)!, "obj", "mutate", Path.GetFileNameWithoutExtension(projectPath) + ".inputs.json");

    /// <summary>Where the inputs for one of several target frameworks go: beside each other, so that switching costs no load.</summary>
    public static string CachePath(string projectPath, string? framework) =>
        framework is null ? CachePath(projectPath) : Path.Combine(Path.GetDirectoryName(CachePath(projectPath))!, framework, Path.GetFileName(CachePath(projectPath)));

    /// <summary>Hashes everything that can change the compiler inputs, except the source file list.</summary>
    public static string Fingerprint(string projectPath, IReadOnlyDictionary<string, string>? properties)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string text) => hash.AppendData(Encoding.UTF8.GetBytes(text + "\n"));

        Add(CompilationInputs.FormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Add(typeof(InputsCache).Assembly.ManifestModule.ModuleVersionId.ToString());
        foreach (var (key, value) in (properties ?? new Dictionary<string, string>()).OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
        {
            Add($"{key}={value}");
        }

        Add(projectPath);
        hash.AppendData(File.ReadAllBytes(projectPath));

        for (DirectoryInfo? directory = new FileInfo(projectPath).Directory; directory is not null; directory = directory.Parent)
        {
            foreach (string name in s_buildFiles)
            {
                string path = Path.Combine(directory.FullName, name);
                if (File.Exists(path))
                {
                    Add(path);
                    hash.AppendData(File.ReadAllBytes(path));
                }
            }
        }

        // Restore output: a package change rewrites it. Size and time are enough and avoid reading a large file.
        var assets = new FileInfo(Path.Combine(Path.GetDirectoryName(projectPath)!, "obj", "project.assets.json"));
        Add(assets.Exists ? $"{assets.Length}:{assets.LastWriteTimeUtc.Ticks}" : "no-assets");

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>Hashes the names of the user source files, Razor files included, that MSBuild's default globs would pick up (bin and obj excluded).</summary>
    public static string SourceSetHash(string projectPath)
    {
        string directory = Path.GetDirectoryName(projectPath)!;
        string bin = Path.Combine(directory, "bin") + Path.DirectorySeparatorChar;
        string obj = Path.Combine(directory, "obj") + Path.DirectorySeparatorChar;
        var files = Directory.EnumerateFiles(directory, "*", s_recursive)
            .Where(f => System.IO.Path.GetExtension(f).ToLowerInvariant() is ".cs" or ".razor" or ".cshtml")
            .Where(f => !f.StartsWith(bin, StringComparison.OrdinalIgnoreCase) && !f.StartsWith(obj, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string file in files)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(file.ToUpperInvariant() + "\n"));
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    public static Task<CompilationInputs?> TryReadAsync(string projectPath, string fingerprint, string sourceSetHash, CancellationToken cancellationToken) =>
        TryReadAsync(projectPath, fingerprint, sourceSetHash, FrameworkSelection.Default, cancellationToken);

    /// <summary>The valid saved inputs for the target framework that <paramref name="selection"/> picks, or null.</summary>
    public static async Task<CompilationInputs?> TryReadAsync(string projectPath, string fingerprint, string sourceSetHash, FrameworkSelection selection, CancellationToken cancellationToken)
    {
        foreach (string path in Saved(projectPath))
        {
            if (await ReadFileAsync(path, fingerprint, sourceSetHash, cancellationToken).ConfigureAwait(false) is { } inputs
                && (inputs.TargetFramework is null || inputs.TargetFramework == selection.Pick(inputs.AssemblyName, inputs.TargetFrameworks)))
            {
                return inputs;
            }
        }

        return null;
    }

    private static IEnumerable<string> Saved(string projectPath)
    {
        string path = CachePath(projectPath);
        string directory = Path.GetDirectoryName(path)!;
        return Directory.Exists(directory)
            ? new[] { path }.Concat(Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal).Select(d => Path.Combine(d, Path.GetFileName(path)))).Where(File.Exists)
            : [];
    }

    private static async Task<CompilationInputs?> ReadFileAsync(string path, string fingerprint, string sourceSetHash, CancellationToken cancellationToken)
    {
        try
        {
            await using FileStream stream = File.OpenRead(path);
            CompilationInputs? inputs = await JsonSerializer.DeserializeAsync(stream, CompilationInputsJsonContext.Default.CompilationInputs, cancellationToken).ConfigureAwait(false);
            if (inputs is null || inputs.Version != CompilationInputs.FormatVersion
                || inputs.Fingerprint != fingerprint || inputs.SourceSetHash != sourceSetHash)
            {
                return null;
            }

            bool allExist = inputs.Sources.All(File.Exists)
                && inputs.References.All(r => File.Exists(r.Path))
                && inputs.GeneratorAssemblies.All(File.Exists)
                && inputs.AnalyzerConfigs.All(File.Exists)
                && inputs.AdditionalFiles.All(File.Exists);
            return allExist ? inputs : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static async Task WriteAsync(string projectPath, CompilationInputs inputs, CancellationToken cancellationToken)
    {
        string path = CachePath(projectPath, inputs.TargetFramework);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        await using (FileStream stream = File.Create(temp))
        {
            await JsonSerializer.SerializeAsync(stream, inputs, CompilationInputsJsonContext.Default.CompilationInputs, cancellationToken).ConfigureAwait(false);
        }

        File.Move(temp, path, overwrite: true);
    }

    public static void Delete(string projectPath)
    {
        foreach (string path in Saved(projectPath).ToArray())
        {
            File.Delete(path);
        }
    }

    /// <summary>Captures the inputs of a project loaded by MSBuildWorkspace.</summary>
    public static async Task<CompilationInputs> CaptureAsync(Project project, string fingerprint, string sourceSetHash, CancellationToken cancellationToken)
    {
        var parse = (CSharpParseOptions)project.ParseOptions!;
        var options = (CSharpCompilationOptions)project.CompilationOptions!;
        var inputs = new CompilationInputs
        {
            Fingerprint = fingerprint,
            SourceSetHash = sourceSetHash,
            ProjectName = ProjectLoader.NameOf(project),
            AssemblyName = project.AssemblyName,
            OutputPath = project.OutputFilePath,
            LanguageVersion = (int)parse.SpecifiedLanguageVersion,
            PreprocessorSymbols = [.. parse.PreprocessorSymbolNames],
            Features = new Dictionary<string, string>(parse.Features),
            DocumentationMode = (int)parse.DocumentationMode,
            OutputKind = (int)options.OutputKind,
            ModuleName = options.ModuleName,
            MainTypeName = options.MainTypeName,
            OptimizationLevel = (int)options.OptimizationLevel,
            CheckOverflow = options.CheckOverflow,
            AllowUnsafe = options.AllowUnsafe,
            CryptoKeyFile = options.CryptoKeyFile,
            CryptoKeyContainer = options.CryptoKeyContainer,
            DelaySign = options.DelaySign,
            PublicSign = options.PublicSign,
            Platform = (int)options.Platform,
            NullableContextOptions = (int)options.NullableContextOptions,
            Deterministic = options.Deterministic,
            WarningLevel = options.WarningLevel,
            SpecificDiagnostics = options.SpecificDiagnosticOptions.ToDictionary(p => p.Key, p => (int)p.Value),
            Sources = [.. project.Documents.Select(d => d.FilePath).OfType<string>()],
            AnalyzerConfigs = [.. project.AnalyzerConfigDocuments.Select(d => d.FilePath).OfType<string>()],
            AdditionalFiles = [.. project.AdditionalDocuments.Select(d => d.FilePath).OfType<string>()],
        };

        foreach (MetadataReference reference in project.MetadataReferences)
        {
            if (reference is PortableExecutableReference { FilePath: { } path } pe)
            {
                inputs.References.Add(new CachedReference(path, [.. pe.Properties.Aliases], pe.Properties.EmbedInteropTypes));
            }
        }

        foreach (ProjectReference projectReference in project.ProjectReferences)
        {
            // A warm load reads the referenced project's built output instead of its sources.
            if (project.Solution.GetProject(projectReference.ProjectId)?.OutputFilePath is { } output)
            {
                inputs.References.Add(new CachedReference(output, [.. projectReference.Aliases], projectReference.EmbedInteropTypes));
            }
        }

        // Generated documents live at <generator assembly>/<generator type>/<hint name>, and a hint name can have
        // folders of its own (Razor names Pages/Index.cshtml "Pages/Index_cshtml.g.cs"). Remember which generators
        // produced code so a warm load runs only those.
        var generatorTypes = new HashSet<string>(StringComparer.Ordinal);
        var generatorAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (SourceGeneratedDocument generated in await project.GetSourceGeneratedDocumentsAsync(cancellationToken).ConfigureAwait(false))
        {
            string typeDirectory = Path.GetDirectoryName(generated.FilePath)!;
            foreach (char _ in generated.HintName.Where(c => c is '/' or '\\'))
            {
                typeDirectory = Path.GetDirectoryName(typeDirectory)!;
            }

            generatorTypes.Add(Path.GetFileName(typeDirectory));
            generatorAssemblies.Add(Path.GetFileName(Path.GetDirectoryName(typeDirectory)!));
        }

        inputs.GeneratorTypes = [.. generatorTypes];
        inputs.GeneratorAssemblies = [.. project.AnalyzerReferences
            .Select(r => r.FullPath)
            .OfType<string>()
            .Where(p => generatorAssemblies.Contains(Path.GetFileNameWithoutExtension(p)))];
        return inputs;
    }

    /// <summary>Rebuilds the compilation from cached inputs: parallel parse, file references, then only the generators that matter.</summary>
    public static CSharpCompilation Rebuild(CompilationInputs inputs, CancellationToken cancellationToken)
    {
        var parseOptions = new CSharpParseOptions(
            (LanguageVersion)inputs.LanguageVersion,
            (DocumentationMode)inputs.DocumentationMode,
            SourceCodeKind.Regular,
            inputs.PreprocessorSymbols).WithFeatures(inputs.Features);

        var trees = new SyntaxTree[inputs.Sources.Count];
        Parallel.For(0, trees.Length, new ParallelOptions { CancellationToken = cancellationToken }, i =>
        {
            string path = inputs.Sources[i];
            using FileStream stream = File.OpenRead(path);
            SourceText text = SourceText.From(stream, Encoding.UTF8, SourceHashAlgorithm.Sha256);
            trees[i] = CSharpSyntaxTree.ParseText(text, parseOptions, path, cancellationToken);
        });

        var references = new MetadataReference[inputs.References.Count];
        Parallel.For(0, references.Length, i =>
        {
            CachedReference reference = inputs.References[i];
            references[i] = MetadataReference.CreateFromFile(
                reference.Path,
                new MetadataReferenceProperties(MetadataImageKind.Assembly, [.. reference.Aliases], reference.EmbedInteropTypes));
        });

        var options = new CSharpCompilationOptions(
            (OutputKind)inputs.OutputKind,
            moduleName: inputs.ModuleName,
            mainTypeName: inputs.MainTypeName,
            optimizationLevel: (OptimizationLevel)inputs.OptimizationLevel,
            checkOverflow: inputs.CheckOverflow,
            allowUnsafe: inputs.AllowUnsafe,
            cryptoKeyContainer: inputs.CryptoKeyContainer,
            cryptoKeyFile: inputs.CryptoKeyFile,
            delaySign: inputs.DelaySign,
            platform: (Platform)inputs.Platform,
            warningLevel: inputs.WarningLevel,
            specificDiagnosticOptions: inputs.SpecificDiagnostics.Select(p => new KeyValuePair<string, ReportDiagnostic>(p.Key, (ReportDiagnostic)p.Value)),
            deterministic: inputs.Deterministic,
            publicSign: inputs.PublicSign,
            nullableContextOptions: (NullableContextOptions)inputs.NullableContextOptions);

        CSharpCompilation compilation = CSharpCompilation.Create(inputs.AssemblyName, trees, references, options);
        return inputs.GeneratorTypes.Count == 0 ? compilation : RunGenerators(compilation, parseOptions, inputs, cancellationToken);
    }

    private static CSharpCompilation RunGenerators(CSharpCompilation compilation, CSharpParseOptions parseOptions, CompilationInputs inputs, CancellationToken cancellationToken)
    {
        var loader = new AnalyzerLoader();
        var wanted = new HashSet<string>(inputs.GeneratorTypes, StringComparer.Ordinal);
        var generators = inputs.GeneratorAssemblies
            .SelectMany(path => new AnalyzerFileReference(path, loader).GetGenerators(LanguageNames.CSharp))
            .Where(g => wanted.Contains(g.GetGeneratorType().FullName!))
            .ToList();

        var configs = inputs.AnalyzerConfigs.Select(p => AnalyzerConfig.Parse(SourceText.From(File.ReadAllText(p)), p)).ToList();
        var additional = inputs.AdditionalFiles.Select(p => (AdditionalText)new FileText(p)).ToImmutableArray();
        var provider = new ConfigOptionsProvider(AnalyzerConfigSet.Create(configs));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(generators, additional, parseOptions, provider);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _, cancellationToken);
        return (CSharpCompilation)output;
    }

    private sealed class FileText(string path) : AdditionalText
    {
        public override string Path => path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(File.ReadAllText(path));
    }

    private sealed class ConfigOptionsProvider(AnalyzerConfigSet set) : AnalyzerConfigOptionsProvider
    {
        private readonly ConcurrentDictionary<string, AnalyzerConfigOptions> _byPath = new(StringComparer.Ordinal);

        public override AnalyzerConfigOptions GlobalOptions { get; } = new DictionaryOptions(set.GlobalConfigOptions.AnalyzerOptions);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => ForPath(tree.FilePath);

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => ForPath(textFile.Path);

        private AnalyzerConfigOptions ForPath(string path) =>
            _byPath.GetOrAdd(path, p => new DictionaryOptions(set.GetOptionsForSourcePath(p).AnalyzerOptions));
    }

    private sealed class DictionaryOptions(ImmutableDictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);

        public override IEnumerable<string> Keys => values.Keys;
    }

    /// <summary>Loads generator assemblies in their own context; Roslyn itself resolves from the default context.</summary>
    private sealed class AnalyzerLoader : IAnalyzerAssemblyLoader
    {
        private readonly Context _context = new();

        public void AddDependencyLocation(string fullPath) => _context.Directories.Add(Path.GetDirectoryName(fullPath)!);

        public Assembly LoadFromPath(string fullPath) => _context.LoadFromAssemblyPath(fullPath);

        private sealed class Context : AssemblyLoadContext
        {
            public ConcurrentBag<string> Directories { get; } = [];

            protected override Assembly? Load(AssemblyName assemblyName)
            {
                if (assemblyName.Name!.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal))
                {
                    return null; // generators must bind to the Roslyn the tool runs on
                }

                foreach (string directory in Directories)
                {
                    string candidate = Path.Combine(directory, assemblyName.Name + ".dll");
                    if (File.Exists(candidate))
                    {
                        return LoadFromAssemblyPath(candidate);
                    }
                }

                return null; // fall back to the default context (Roslyn, the runtime)
            }
        }
    }
}
