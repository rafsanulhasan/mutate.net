using System.Text.Json.Serialization;

namespace MutateNet.CSharp.Loading;

/// <summary>
/// Everything the compiler needs to rebuild a project's compilation without MSBuild: the result of one
/// design-time build, saved so later runs skip it.
/// </summary>
internal sealed class CompilationInputs
{
    public const int FormatVersion = 2;

    public int Version { get; set; } = FormatVersion;

    public string Fingerprint { get; set; } = "";

    public string SourceSetHash { get; set; } = "";

    public string ProjectName { get; set; } = "";

    public string AssemblyName { get; set; } = "";

    public string? OutputPath { get; set; }

    /// <summary>Every target framework of the project when it has several; empty for one.</summary>
    public List<string> TargetFrameworks { get; set; } = [];

    /// <summary>The one these inputs are for, when it has several.</summary>
    public string? TargetFramework { get; set; }

    // Parse options
    public int LanguageVersion { get; set; }

    public List<string> PreprocessorSymbols { get; set; } = [];

    public Dictionary<string, string> Features { get; set; } = [];

    public int DocumentationMode { get; set; }

    // Compilation options
    public int OutputKind { get; set; }

    public string? ModuleName { get; set; }

    public string? MainTypeName { get; set; }

    public int OptimizationLevel { get; set; }

    public bool CheckOverflow { get; set; }

    public bool AllowUnsafe { get; set; }

    public string? CryptoKeyFile { get; set; }

    public string? CryptoKeyContainer { get; set; }

    public bool? DelaySign { get; set; }

    public bool PublicSign { get; set; }

    public int Platform { get; set; }

    public int NullableContextOptions { get; set; }

    public bool Deterministic { get; set; }

    public int WarningLevel { get; set; }

    public Dictionary<string, int> SpecificDiagnostics { get; set; } = [];

    // Inputs
    public List<string> Sources { get; set; } = [];

    public List<CachedReference> References { get; set; } = [];

    /// <summary>Analyzer assemblies holding the generators that produced code on the full load.</summary>
    public List<string> GeneratorAssemblies { get; set; } = [];

    /// <summary>Full type names of the generators that produced code on the full load.</summary>
    public List<string> GeneratorTypes { get; set; } = [];

    public List<string> AnalyzerConfigs { get; set; } = [];

    public List<string> AdditionalFiles { get; set; } = [];
}

/// <summary>A metadata reference: a file path plus its aliases.</summary>
internal sealed record CachedReference(string Path, List<string> Aliases, bool EmbedInteropTypes);

[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(CompilationInputs))]
internal sealed partial class CompilationInputsJsonContext : JsonSerializerContext;
