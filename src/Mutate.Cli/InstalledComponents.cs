using MutateNet.FSharp;
using MutateNet.Go;
using MutateNet.JavaScript;
using MutateNet.Python;
using MutateNet.Rust;

namespace MutateNet.Cli;

/// <summary>
/// Which languages a standalone install has. The installers (build/installers.sh) let the user leave languages out,
/// and mark each installed part with a file in <c>components/</c> next to the tool: <c>components/core</c> holds one
/// line that says how to add a part ({0} is its name), <c>components/&lt;name&gt;</c> marks an installed part. The
/// dotnet tool and a source build have no such folder, and always have everything.
/// </summary>
internal sealed class InstalledComponents(string directory)
{
    private readonly string _directory = Path.Combine(directory, "components");

    /// <summary>The components of the running tool.</summary>
    public static InstalledComponents Current { get; } = new(AppContext.BaseDirectory);

    /// <summary>The component that mutates a project (.csproj, .fsproj, package.json, ...).</summary>
    public static string ForProject(string project) =>
        JavaScriptLanguageModule.IsProject(project) ? "js"
        : RustLanguageModule.IsProject(project) ? "rust"
        : GoLanguageModule.IsProject(project) ? "go"
        : PythonLanguageModule.IsProject(project) ? "python"
        : FSharpLanguageModule.IsProject(project) ? "fsharp"
        : "csharp";

    /// <summary>The component behind a <c>--language</c> value; null for a value no component has.</summary>
    public static string? ForLanguage(string? language) => language?.ToLowerInvariant() switch
    {
        null or "csharp" or "cs" or "c#" => "csharp",
        "fsharp" or "fs" or "f#" => "fsharp",
        "javascript" or "js" or "typescript" or "ts" => "js",
        "rust" or "rs" => "rust",
        "go" or "golang" => "go",
        "python" or "py" => "python",
        _ => null,
    };

    /// <summary>The message for a component that was left out of the install, or null when it is there.</summary>
    public string? MissingMessage(string component)
    {
        string core = Path.Combine(_directory, "core");
        if (!File.Exists(core) || File.Exists(Path.Combine(_directory, component)))
        {
            return null;
        }

        string hint = File.ReadAllText(core).Trim().Replace("{0}", component, StringComparison.Ordinal);
        return $"This install of mutate.net has no {DisplayName(component)} support (component '{component}'). {hint}".TrimEnd();
    }

    private static string DisplayName(string component) => component switch
    {
        "csharp" => "C#",
        "fsharp" => "F#",
        "js" => "JavaScript/TypeScript",
        "rust" => "Rust",
        "go" => "Go",
        "python" => "Python",
        _ => component,
    };
}
