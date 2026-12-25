using System.Text.Json;
using MutateNet.Core;
using MutateNet.Tree;

namespace MutateNet.Php;

/// <summary>
/// The PHP language module: a Composer project with PHPUnit. The engine writes every mutant into a copy of the
/// project behind <c>\mutate_net_on(id)</c>, a function that an ini file loads before every script. A mutant that does
/// not parse is left out and marked a compile error. The artifact is the copy.
/// </summary>
public sealed class PhpLanguageModule(PhpEngine engine) : ILanguageModule
{
    internal static readonly HashSet<string> NotCopied = new(StringComparer.Ordinal) { "node_modules", ".idea", ".vscode", ".phpunit.cache" };
    private IReadOnlyList<MutatorDescriptor>? _mutators;

    /// <summary>The project file name that marks a PHP project.</summary>
    public const string ProjectFileName = "composer.json";

    /// <inheritdoc />
    public string Language => "php";

    /// <summary>The engine and PHP this module runs.</summary>
    public PhpEngine Engine => engine;

    /// <summary>The instrumented copy of the project.</summary>
    public string? SandboxDirectory { get; private set; }

    /// <summary>The folder with mutate.net's PHP files.</summary>
    public string? RuntimeDirectory { get; private set; }

    /// <summary>Composer's autoloader, relative to the project.</summary>
    public string AutoloadFile { get; private set; } = "vendor/autoload.php";

    /// <inheritdoc />
    public IReadOnlyList<MutatorDescriptor> Mutators => _mutators ??= engine.Core.Mutators("php");

    /// <summary>True when <paramref name="projectPath"/> names a composer.json.</summary>
    public static bool IsProject(string projectPath) =>
        string.Equals(Path.GetFileName(projectPath), ProjectFileName, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public async Task<MutationBuildResult> BuildAsync(MutationBuildRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string manifest = Path.GetFullPath(IsProject(request.ProjectPath) ? request.ProjectPath : Path.Combine(request.ProjectPath, ProjectFileName));
        string root = Path.GetDirectoryName(manifest)!;
        var timings = new PhaseTimings();
        ComposerProject composer;
        try
        {
            composer = ComposerProject.Read(await File.ReadAllTextAsync(manifest, cancellationToken).ConfigureAwait(false));
        }
        catch (JsonException ex)
        {
            return TreeBuild.Failed(Language, manifest, timings, [$"{manifest}: {ex.Message}"]);
        }

        string vendor = Path.Combine(root, composer.VendorDirectory);
        if (!File.Exists(Path.Combine(vendor, "autoload.php")))
        {
            return TreeBuild.Failed(Language, manifest, timings, [$"{Path.Combine(vendor, "autoload.php")} does not exist. Run 'composer install' first."]);
        }

        if (Directory.Exists(Path.Combine(vendor, "pestphp")))
        {
            return TreeBuild.Failed(Language, manifest, timings, ["This project uses Pest, which mutate.net does not run yet; it runs PHPUnit 9 and later."]);
        }

        if (!Directory.Exists(Path.Combine(vendor, "phpunit", "phpunit")))
        {
            return TreeBuild.Failed(Language, manifest, timings, ["PHPUnit is not installed in this project. Add it with 'composer require --dev phpunit/phpunit'."]);
        }

        string work = Path.Combine(Path.GetFullPath(request.OutputDirectory), "php");
        string sandbox = Path.Combine(work, "src");
        string runtime = Path.Combine(work, "runtime");
        using (timings.Measure("copy"))
        {
            if (Directory.Exists(sandbox))
            {
                Directory.Delete(sandbox, recursive: true);
            }

            TreeBuild.Copy(root, sandbox, Path.GetFullPath(request.OutputDirectory), NotCopied);
            await WriteRuntimeAsync(runtime, cancellationToken).ConfigureAwait(false);
        }

        TreeOutput output;
        try
        {
            output = await TreeBuild.RunAsync(
                engine.Core,
                new TreeInstrumentation(Language, root, sandbox, composer.Sources(root), request.Filter),
                (placed, token) => CheckAsync([.. placed.Placed.Keys], sandbox, runtime, token),
                timings,
                cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            return TreeBuild.Failed(Language, manifest, timings, [ex.Message]);
        }

        if (output.Errors.Count > 0)
        {
            return TreeBuild.Failed(Language, manifest, timings, output.Errors);
        }

        SandboxDirectory = sandbox;
        RuntimeDirectory = runtime;
        AutoloadFile = composer.VendorDirectory + "/autoload.php";
        return new MutationBuildResult
        {
            ProjectName = composer.Name ?? Path.GetFileName(root),
            ProjectPath = manifest,
            Language = Language,
            Mutants = output.Mutants,
            Warnings = output.Warnings,
            ArtifactPath = sandbox,
            Timings = timings,
        };
    }

    /// <summary>Writes mutate.net's PHP files and the ini file that loads the switch.</summary>
    internal static async Task WriteRuntimeAsync(string runtime, CancellationToken cancellationToken)
    {
        await TreeResources.WriteAsync(typeof(PhpLanguageModule).Assembly, ["mutate_runtime.php", "mutate_phpunit.php", "mutate_check.php"], runtime, cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(Path.Combine(runtime, "ini"));
        await File.WriteAllTextAsync(
            Path.Combine(runtime, "ini", "mutate.ini"),
            $"auto_prepend_file=\"{Path.Combine(runtime, "mutate_runtime.php")}\"\nmemory_limit=-1\n",
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Parses the instrumented files with PHP's own parser.</summary>
    private async Task<CompileOutcome> CheckAsync(IReadOnlyList<string> files, string sandbox, string runtime, CancellationToken cancellationToken)
    {
        if (files.Count == 0)
        {
            return CompileOutcome.Success;
        }

        // The names go through a file: they can be too many for a command line.
        string list = Path.Combine(runtime, "files.txt");
        await File.WriteAllLinesAsync(list, files, cancellationToken).ConfigureAwait(false);
        ProcessResult result = await ProcessRunner.RunAsync(
            engine.PhpPath, [Path.Combine(runtime, "mutate_check.php"), list], sandbox, PhpEngine.ProcessEnvironment(runtime), null, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            return new CompileOutcome(false, [], result.Error + result.Output);
        }

        using JsonDocument document = JsonDocument.Parse(result.Output);
        SourceError[] errors = [.. document.RootElement.EnumerateArray().Select(e => new SourceError(
            e.GetProperty("file").GetString()!, e.GetProperty("line").GetInt32(), 0, e.GetProperty("message").GetString()!))];
        return new CompileOutcome(errors.Length == 0, errors, "");
    }
}

/// <summary>What mutate.net reads from a composer.json.</summary>
/// <param name="Name">The package name.</param>
/// <param name="VendorDirectory">Where the packages are, relative to the project.</param>
/// <param name="Autoload">The folders and files of <c>autoload</c>: the project's own code, without its tests.</param>
internal sealed record ComposerProject(string? Name, string VendorDirectory, IReadOnlyList<string> Autoload)
{
    public static ComposerProject Read(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        JsonElement root = document.RootElement;
        var autoload = new List<string>();
        if (root.TryGetProperty("autoload", out JsonElement declared) && declared.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty kind in declared.EnumerateObject().Where(k => k.Name is "psr-4" or "psr-0" or "classmap" or "files"))
            {
                Add(kind.Value, autoload);
            }
        }

        string? name = root.TryGetProperty("name", out JsonElement n) ? n.GetString() : null;
        string vendor = root.TryGetProperty("config", out JsonElement config) && config.ValueKind == JsonValueKind.Object
            && config.TryGetProperty("vendor-dir", out JsonElement directory) && directory.GetString() is { Length: > 0 } given ? given.TrimEnd('/') : "vendor";
        return new ComposerProject(name, vendor, autoload);
    }

    /// <summary>The folders and files to mutate that exist; empty (the whole project) when <c>autoload</c> names none.</summary>
    public IReadOnlyList<string> Sources(string root) =>
        [.. Autoload.Select(s => s.Length == 0 ? "." : s).Where(s => Path.Exists(Path.Combine(root, s))).Distinct(StringComparer.Ordinal)];

    private static void Add(JsonElement value, List<string> into)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                into.Add(value.GetString()!.TrimEnd('/'));
                break;
            case JsonValueKind.Array:
                foreach (JsonElement item in value.EnumerateArray())
                {
                    Add(item, into);
                }

                break;
            case JsonValueKind.Object:
                foreach (JsonProperty item in value.EnumerateObject())
                {
                    Add(item.Value, into);
                }

                break;
        }
    }
}
