using System.Text.Json;
using MutateNet.Core;

namespace MutateNet.FSharp;

/// <summary>
/// The project's fsc command line, read from MSBuild with a design-time build (<c>ProvideCommandLineArgs</c>,
/// <c>SkipCompilerExecution</c>): the options, references and source files in compile order, and the compiler.
/// </summary>
internal sealed class CompilerCommand
{
    private CompilerCommand(string projectDirectory, string dotnet, string compiler, string targetFileName, IReadOnlyList<string> options, IReadOnlyList<string> sources)
    {
        ProjectDirectory = projectDirectory;
        Dotnet = dotnet;
        Compiler = compiler;
        TargetFileName = targetFileName;
        Options = options;
        Sources = sources;
    }

    public string ProjectDirectory { get; }

    /// <summary>The dotnet host that runs fsc.</summary>
    public string Dotnet { get; }

    /// <summary>fsc.dll.</summary>
    public string Compiler { get; }

    /// <summary>The output file name, such as <c>Calculator.dll</c>.</summary>
    public string TargetFileName { get; }

    /// <summary>Every argument that is not a source file, in order.</summary>
    public IReadOnlyList<string> Options { get; }

    /// <summary>The source files in compile order, as full paths.</summary>
    public IReadOnlyList<string> Sources { get; }

    /// <summary>
    /// Reads the command line. The project must have been built (its references are not built again); when its
    /// output is missing it is built first. <paramref name="dotnetCommand"/> starts the dotnet command line.
    /// </summary>
    public static async Task<CompilerCommand> ReadAsync(string project, IReadOnlyDictionary<string, string> properties, string dotnetCommand, CancellationToken cancellationToken)
    {
        string directory = Path.GetDirectoryName(project)!;
        JsonDocument? document = await DesignTimeBuildAsync(project, properties, dotnetCommand, cancellationToken).ConfigureAwait(false);
        string? targetPath = document is null ? null : Property(document, "TargetPath");
        if (targetPath is null || !File.Exists(targetPath) || Arguments(document!).Count == 0)
        {
            document?.Dispose();
            ProcessResult build = await ProcessRunner.RunAsync(
                dotnetCommand, ["build", project, "-nologo", "-v:q", .. properties.Select(p => $"-p:{p.Key}={p.Value}")], directory, null, null, cancellationToken).ConfigureAwait(false);
            if (build.ExitCode != 0)
            {
                throw new InvalidOperationException($"Building {Path.GetFileName(project)} failed (exit code {build.ExitCode}):{Environment.NewLine}{(build.Output + build.Error).Trim()}");
            }

            document = await DesignTimeBuildAsync(project, properties, dotnetCommand, cancellationToken).ConfigureAwait(false);
        }

        using (document)
        {
            if (document is null)
            {
                throw new InvalidOperationException($"MSBuild could not read the compiler command line of {Path.GetFileName(project)}.");
            }

            List<string> arguments = Arguments(document);
            if (arguments.Count == 0)
            {
                string frameworks = Property(document, "TargetFrameworks") ?? "";
                throw new InvalidOperationException(frameworks.Contains(';', StringComparison.Ordinal)
                    ? $"{Path.GetFileName(project)} targets several frameworks ({frameworks}). Pick one with --property TargetFramework=<tfm>."
                    : $"MSBuild gave no fsc command line for {Path.GetFileName(project)}.");
            }

            string compiler = (Property(document, "DotnetFscCompilerPath") ?? "").Trim().Trim('"');
            if (!File.Exists(compiler))
            {
                throw new InvalidOperationException($"The F# compiler (fsc.dll) of {Path.GetFileName(project)} was not found: DotnetFscCompilerPath is '{compiler}'.");
            }

            string dotnet = Property(document, "DOTNET_HOST_PATH") ?? dotnetCommand;
            var options = new List<string>();
            var sources = new List<string>();
            foreach (string argument in arguments)
            {
                if (argument.StartsWith('-') || argument.StartsWith('@'))
                {
                    options.Add(argument);
                }
                else
                {
                    sources.Add(Path.GetFullPath(Path.Combine(directory, argument)));
                }
            }

            return new CompilerCommand(directory, dotnet, compiler, Property(document, "TargetFileName") ?? Path.GetFileName(targetPath!), options, sources);
        }
    }

    /// <summary>
    /// Compiles with the project's options into <paramref name="output"/>: the control module first, then the
    /// sources, each replaced by its mutated copy where there is one. Warnings stay warnings.
    /// </summary>
    public Task<ProcessResult> CompileAsync(string output, string controlFile, IReadOnlyDictionary<string, string> replacements, string responseFile, CancellationToken cancellationToken)
    {
        var lines = new List<string>();
        foreach (string option in Options)
        {
            if (option.StartsWith("-o:", StringComparison.Ordinal) || option.StartsWith("--out:", StringComparison.Ordinal)
                || option.StartsWith("--refout:", StringComparison.Ordinal) || option.StartsWith("--refonly", StringComparison.Ordinal)
                || option.StartsWith("--doc:", StringComparison.Ordinal) || option.StartsWith("--pdb:", StringComparison.Ordinal)
                || option.StartsWith("--warnaserror", StringComparison.Ordinal))
            {
                continue;
            }

            lines.Add(option);
        }

        lines.Add("--out:" + output);
        lines.Add("--pdb:" + Path.ChangeExtension(output, ".pdb"));
        lines.Add(controlFile);
        foreach (string source in Sources)
        {
            lines.Add(replacements.TryGetValue(source, out string? mutated) ? mutated : source);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(responseFile)!);
        File.WriteAllLines(responseFile, lines.Select(Quote));
        return ProcessRunner.RunAsync(Dotnet, [Compiler, "@" + responseFile], ProjectDirectory, null, null, cancellationToken);
    }

    // A response file takes one argument per line; quote those with spaces.
    private static string Quote(string argument) =>
        argument.Contains(' ', StringComparison.Ordinal) && !argument.Contains('"', StringComparison.Ordinal) ? $"\"{argument}\"" : argument;

    private static async Task<JsonDocument?> DesignTimeBuildAsync(string project, IReadOnlyDictionary<string, string> properties, string dotnetCommand, CancellationToken cancellationToken)
    {
        ProcessResult result = await ProcessRunner.RunAsync(
            dotnetCommand,
            [
                "msbuild", project, "-nologo", "-t:Compile",
                "-p:ProvideCommandLineArgs=true", "-p:SkipCompilerExecution=true", "-p:BuildProjectReferences=false",
                "-p:NonExistentFile=__mutate_net_nonexistent__",
                "-getItem:FscCommandLineArgs", "-getProperty:TargetPath", "-getProperty:TargetFileName", "-getProperty:TargetFrameworks",
                "-getProperty:DotnetFscCompilerPath", "-getProperty:DOTNET_HOST_PATH",
                .. properties.Select(p => $"-p:{p.Key}={p.Value}"),
            ],
            Path.GetDirectoryName(project)!,
            null,
            null,
            cancellationToken).ConfigureAwait(false);
        int start = result.Output.IndexOf('{', StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(result.Output[start..]);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Property(JsonDocument document, string name) =>
        document.RootElement.TryGetProperty("Properties", out JsonElement properties) && properties.TryGetProperty(name, out JsonElement value) && value.GetString() is { Length: > 0 } text
            ? text
            : null;

    private static List<string> Arguments(JsonDocument document) =>
        document.RootElement.TryGetProperty("Items", out JsonElement items) && items.TryGetProperty("FscCommandLineArgs", out JsonElement args)
            ? [.. args.EnumerateArray().Select(a => a.GetProperty("Identity").GetString()).OfType<string>()]
            : [];
}
