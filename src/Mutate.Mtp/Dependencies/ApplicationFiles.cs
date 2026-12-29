using System.IO.Hashing;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace MutateNet.Mtp.Dependencies;

/// <summary>What the folder of a built .NET application says about it: which assemblies are its own, which come from packages, and what it runs on.</summary>
internal static class ApplicationFiles
{
    /// <summary>The file names of the application's own assemblies, and of everything that comes from packages, whose versions the file itself names.</summary>
    public static (HashSet<string> Own, HashSet<string> Packaged) Libraries(byte[] dependencies)
    {
        var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var packaged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using JsonDocument document = JsonDocument.Parse(dependencies);
        JsonElement root = document.RootElement;
        var projects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var packages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonProperty library in root.GetProperty("libraries").EnumerateObject())
        {
            string? type = library.Value.GetProperty("type").GetString();
            // A plain reference to a file has the type "reference": that file's content counts.
            if (type is "project" or "package")
            {
                (type == "project" ? projects : packages).Add(library.Name);
            }
        }

        foreach (JsonProperty library in root.GetProperty("targets").EnumerateObject().SelectMany(t => t.Value.EnumerateObject()))
        {
            HashSet<string>? into = projects.Contains(library.Name) ? own : packages.Contains(library.Name) ? packaged : null;
            if (into is null)
            {
                continue;
            }

            foreach (string kind in (string[])["runtime", "native", "runtimeTargets", "resources"])
            {
                if (library.Value.TryGetProperty(kind, out JsonElement assets) && (kind == "runtime" || into == packaged))
                {
                    into.UnionWith(assets.EnumerateObject().Select(a => a.Name[(a.Name.LastIndexOf('/') + 1)..]));
                }
            }
        }

        packaged.ExceptWith(own);
        return (own, packaged);
    }

    /// <summary>What a test run leaves next to the application.</summary>
    public static bool IsLeftBehind(string relative) =>
        relative.StartsWith("TestResults/", StringComparison.OrdinalIgnoreCase)
        || Path.GetExtension(relative).ToLowerInvariant() is ".log" or ".trx" or ".coverage" or ".diag";

    /// <summary>The versions of the shared frameworks that the application runs on: those that its settings ask for, as far as they are installed here.</summary>
    public static string RuntimeVersions(string settings)
    {
        if (!File.Exists(settings))
        {
            return "";
        }

        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(settings));
        JsonElement options = document.RootElement.GetProperty("runtimeOptions");
        IEnumerable<JsonElement> frameworks = options.TryGetProperty("frameworks", out JsonElement several) ? several.EnumerateArray()
            : options.TryGetProperty("framework", out JsonElement one) ? [one] : [];
        // .../shared/Microsoft.NETCore.App/11.0.1/
        string shared = Path.GetFullPath(Path.Combine(DotnetRoot(), "shared"));
        var found = new List<string>();
        foreach (JsonElement framework in frameworks)
        {
            string name = framework.GetProperty("name").GetString()!;
            string asked = framework.GetProperty("version").GetString()!;
            string folder = Path.Combine(shared, name);
            string prefix = string.Join('.', asked.Split('.').Take(2)) + ".";
            string[] installed = Directory.Exists(folder) ? [.. Directory.EnumerateDirectories(folder).Select(d => Path.GetFileName(d)).Order(StringComparer.Ordinal)] : [];
            string[] same = [.. installed.Where(v => v.StartsWith(prefix, StringComparison.Ordinal))];
            // Without the version asked for, any later one may take its place.
            found.Add($"{name}={asked}:{string.Join(',', same.Length > 0 ? same : installed)}");
        }

        return string.Join(';', found);
    }

    private static string DotnetRoot()
    {
        if (Environment.GetEnvironmentVariable("DOTNET_ROOT") is { Length: > 0 } root && Directory.Exists(root))
        {
            return root;
        }

        string file = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string path = Path.Combine(folder, file);
            if (File.Exists(path))
            {
                return Path.GetDirectoryName(File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path)!;
            }
        }

        return Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..");
    }

    /// <summary>Whether a library goes through the types of assemblies that nobody gave it.</summary>
    public static bool LooksThroughAssemblies(string path)
    {
        using var file = new PEReader(new MemoryStream(File.ReadAllBytes(path)));
        if (!file.HasMetadata)
        {
            return false;
        }

        MetadataReader reader = file.GetMetadataReader();
        foreach (MemberReferenceHandle handle in reader.MemberReferences)
        {
            MemberReference member = reader.GetMemberReference(handle);
            if (member.Parent.Kind == HandleKind.TypeReference
                && (reader.GetString(reader.GetTypeReference((TypeReferenceHandle)member.Parent).Name), reader.GetString(member.Name)) is
                    ("AppDomain", "GetAssemblies") or ("Assembly", "GetEntryAssembly") or ("Assembly", "GetCallingAssembly") or ("DependencyContext", _) or ("AssemblyLoadContext", "get_Assemblies"))
            {
                return true;
            }
        }

        return false;
    }

    public static string Hash(string file)
    {
        using FileStream stream = File.OpenRead(file);
        var hash = new XxHash128();
        hash.Append(stream);
        return Convert.ToHexStringLower(hash.GetCurrentHash());
    }
}
