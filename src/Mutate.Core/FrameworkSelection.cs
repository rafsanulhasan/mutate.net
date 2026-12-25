using System.Text.Json;
using System.Xml.Linq;

namespace MutateNet.Core;

/// <summary>
/// Which of its target frameworks a project is mutated for. Tests load one build of the project, so that is the one
/// to mutate: it is read from the copy of the project's assembly next to the built tests.
/// </summary>
public sealed record FrameworkSelection
{
    /// <summary>Nothing known: the newest framework without a platform.</summary>
    public static FrameworkSelection Default { get; } = new();

    /// <summary>The built test applications that load the project.</summary>
    public IReadOnlyList<string> TestApplications { get; init; } = [];

    /// <summary>The framework the user asked for; used when no test application says which it is.</summary>
    public string? Preferred { get; init; }

    /// <summary>
    /// One of <paramref name="frameworks"/>, as written there, for a project that builds <paramref name="assemblyName"/>;
    /// null when there are none.
    /// </summary>
    public string? Pick(string assemblyName, IReadOnlyList<string> frameworks)
    {
        ArgumentNullException.ThrowIfNull(frameworks);
        if (frameworks.Count < 2)
        {
            return frameworks.Count == 0 ? null : frameworks[0];
        }

        foreach (string application in TestApplications)
        {
            string copy = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(application))!, assemblyName + ".dll");
            if (File.Exists(copy) && TargetFramework.OfAssembly(copy) is { } built && TargetFrameworks.Find(frameworks, built) is { } used)
            {
                return used;
            }
        }

        return TargetFrameworks.Find(frameworks, Preferred) ?? TargetFrameworks.Newest(frameworks);
    }
}

/// <summary>Finds the target frameworks of .NET projects and chooses among them.</summary>
public static class TargetFrameworks
{
    /// <summary>The MSBuild property that names one framework.</summary>
    public const string Property = "TargetFramework";

    private const string ListProperty = "TargetFrameworks";

    private static readonly string[] s_importedFiles = ["Directory.Build.props", "Directory.Build.targets"];

    /// <summary>
    /// True when the project file, or a Directory.Build file above it, speaks of several frameworks. Only then is it worth
    /// asking MSBuild, which takes most of a second.
    /// </summary>
    public static bool MayBeSeveral(string projectPath)
    {
        string project = Path.GetFullPath(projectPath);
        if (Names(project))
        {
            return true;
        }

        for (DirectoryInfo? directory = new FileInfo(project).Directory; directory is not null; directory = directory.Parent)
        {
            if (s_importedFiles.Any(name => Names(Path.Combine(directory.FullName, name))))
            {
                return true;
            }
        }

        return false;

        static bool Names(string file)
        {
            try
            {
                return File.Exists(file) && XDocument.Load(file).Descendants().Any(e => e.Name.LocalName == ListProperty);
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// The frameworks a project targets on this machine, as MSBuild evaluates them (a MAUI project lists others on Windows
    /// than on Linux), and the name of its assembly. Empty when MSBuild cannot say.
    /// </summary>
    public static async Task<(IReadOnlyList<string> Frameworks, string AssemblyName)> ReadAsync(string dotnet, string projectPath, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(properties);
        string project = Path.GetFullPath(projectPath);
        string name = Path.GetFileNameWithoutExtension(project);
        ProcessResult result = await ProcessRunner.RunAsync(
            dotnet,
            [
                "msbuild", project, "-nologo", $"-getProperty:{ListProperty}", $"-getProperty:{Property}", "-getProperty:AssemblyName",
                .. properties.Where(p => !IsProperty(p.Key)).Select(p => $"-p:{p.Key}={p.Value}"),
            ],
            Path.GetDirectoryName(project)!,
            null,
            null,
            cancellationToken).ConfigureAwait(false);
        int start = result.Output.IndexOf('{', StringComparison.Ordinal);
        if (result.ExitCode != 0 || start < 0)
        {
            return ([], name);
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(result.Output[start..]);
            JsonElement values = document.RootElement.GetProperty("Properties");
            string Value(string property) => values.TryGetProperty(property, out JsonElement value) ? value.GetString() ?? "" : "";
            string[] frameworks = Split(Value(ListProperty));
            return (frameworks.Length > 0 ? frameworks : Split(Value(Property)), Value("AssemblyName") is { Length: > 0 } assembly ? assembly : name);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return ([], name);
        }
    }

    /// <summary>The names in an MSBuild list, each once.</summary>
    public static string[] Split(string list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return [.. list.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The name in <paramref name="frameworks"/> that means the same as <paramref name="name"/>, or null.</summary>
    public static string? Find(IReadOnlyList<string> frameworks, string? name)
    {
        ArgumentNullException.ThrowIfNull(frameworks);
        return frameworks.FirstOrDefault(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase))
            ?? (TargetFramework.TryParse(name, out TargetFramework? framework) ? Find(frameworks, framework) : null);
    }

    /// <summary>The name in <paramref name="frameworks"/> that builds for <paramref name="built"/>, or null.</summary>
    public static string? Find(IReadOnlyList<string> frameworks, TargetFramework built)
    {
        ArgumentNullException.ThrowIfNull(frameworks);
        return frameworks.FirstOrDefault(f => TargetFramework.TryParse(f, out TargetFramework? framework) && framework.Matches(built));
    }

    /// <summary>The newest .NET of the list, one without a platform before one with.</summary>
    public static string? Newest(IReadOnlyList<string> frameworks)
    {
        ArgumentNullException.ThrowIfNull(frameworks);
        return Ordered(frameworks).Select(f => f.Name).FirstOrDefault() ?? (frameworks.Count == 0 ? null : frameworks[0]);
    }

    /// <summary>
    /// The frameworks whose tests this machine can run, best first: without a platform before Windows ones, .NET before
    /// .NET Framework, newest first, and those whose runtime is not installed last. Browser builds, which run under Node.js, come
    /// after those that run as a program. Android, iOS and Mac Catalyst builds need a device or an emulator, so they are left out.
    /// </summary>
    public static IReadOnlyList<string> Runnable(IReadOnlyList<string> frameworks, IReadOnlyList<Version> runtimes, bool windows)
    {
        ArgumentNullException.ThrowIfNull(frameworks);
        return
        [
            .. Ordered(frameworks)
                .Where(f => CanRun(f.Framework, windows))
                .OrderByDescending(f => Installed(f.Framework, runtimes))
                .Select(f => f.Name),
        ];
    }

    /// <summary>True when tests built for the framework run on this system: as a program, or under Node.js for the browser.</summary>
    public static bool CanRun(TargetFramework framework, bool windows)
    {
        ArgumentNullException.ThrowIfNull(framework);
        return framework.Kind switch
        {
            FrameworkKind.Net => !framework.HasPlatform || framework.Platform == "browser" || (windows && framework.Platform == "windows"),
            FrameworkKind.NetFramework => windows,
            _ => false,
        };
    }

    /// <summary>The .NET runtimes that <paramref name="dotnet"/> has.</summary>
    public static async Task<IReadOnlyList<Version>> RuntimesAsync(string dotnet, CancellationToken cancellationToken)
    {
        ProcessResult result = await ProcessRunner.RunAsync(dotnet, ["--list-runtimes"], Path.GetTempPath(), null, null, cancellationToken).ConfigureAwait(false);
        return
        [
            .. result.Output.Split('\n')
                .Select(l => l.Split(' '))
                .Where(l => l.Length > 1 && l[0] == "Microsoft.NETCore.App")
                .Select(l => Version.TryParse(l[1].Split('-')[0], out Version? version) ? version : null)
                .OfType<Version>(),
        ];
    }

    /// <summary>True for the name of the property that sets the framework, in any case.</summary>
    public static bool IsProperty(string name) => string.Equals(name, Property, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// False for a .NET framework whose runtime is not among <paramref name="runtimes"/>. A program runs on a runtime with its own
    /// major version, and its minor version or a later one.
    /// </summary>
    public static bool Installed(TargetFramework framework, IReadOnlyList<Version> runtimes)
    {
        ArgumentNullException.ThrowIfNull(framework);
        return framework.Kind != FrameworkKind.Net || framework.Platform == "browser"
            || runtimes.Any(r => r.Major == framework.Version.Major && r.Minor >= framework.Version.Minor);
    }

    private static IEnumerable<(string Name, TargetFramework Framework)> Ordered(IReadOnlyList<string> frameworks) =>
        frameworks
            .Select(f => (Name: f, Framework: TargetFramework.TryParse(f, out TargetFramework? framework) ? framework : null))
            .Where(f => f.Framework is not null)
            .Select(f => (f.Name, Framework: f.Framework!))
            .OrderBy(f => f.Framework.Platform switch { "" => 0, "browser" => 2, _ => 1 })
            .ThenBy(f => f.Framework.Kind switch { FrameworkKind.Net => 0, FrameworkKind.NetStandard => 1, _ => 2 })
            .ThenByDescending(f => f.Framework.Version);
}
