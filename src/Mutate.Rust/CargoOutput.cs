using System.Text.Json;
using MutateNet.Core;

namespace MutateNet.Rust;

/// <summary>A test binary cargo built.</summary>
/// <param name="Name">The target's name.</param>
/// <param name="Kind">The target's kind: lib, bin, test (an integration test) and so on.</param>
/// <param name="Path">The executable.</param>
public sealed record TestBinary(string Name, string Kind, string Path)
{
    /// <summary>The name a report shows, such as <c>lib</c> or <c>test collections</c>.</summary>
    public string DisplayName => Kind == "lib" ? "lib" : $"{Kind} {Name}";
}

/// <summary>A compiler error and the places it points at.</summary>
/// <param name="Message">The rendered message.</param>
/// <param name="Spans">The primary spans: file (as rustc printed it) and byte range.</param>
internal sealed record CompilerError(string Message, IReadOnlyList<(string File, int Start, int End)> Spans);

/// <summary>Reads the JSON lines of <c>cargo test --no-run --message-format=json</c> and <c>cargo metadata</c>.</summary>
internal static class CargoOutput
{
    /// <summary>The test binaries of the package at <paramref name="manifestPath"/>, and every compiler error.</summary>
    public static (List<TestBinary> Binaries, List<CompilerError> Errors) ParseBuild(string output, string manifestPath)
    {
        var binaries = new List<TestBinary>();
        var errors = new List<CompilerError>();
        foreach (string line in output.Split('\n', StringSplitOptions.TrimEntries))
        {
            if (!line.StartsWith('{'))
            {
                continue;
            }

            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            switch (root.TryGetProperty("reason", out JsonElement reason) ? reason.GetString() : null)
            {
                case "compiler-artifact":
                    if (root.TryGetProperty("executable", out JsonElement executable) && executable.ValueKind == JsonValueKind.String
                        && root.GetProperty("profile").GetProperty("test").GetBoolean()
                        && SamePath(root.GetProperty("manifest_path").GetString(), manifestPath))
                    {
                        JsonElement target = root.GetProperty("target");
                        binaries.Add(new TestBinary(
                            target.GetProperty("name").GetString()!,
                            target.GetProperty("kind")[0].GetString()!,
                            executable.GetString()!));
                    }

                    break;
                case "compiler-message":
                    JsonElement message = root.GetProperty("message");
                    if (message.GetProperty("level").GetString() is "error" or "error: internal compiler error")
                    {
                        var spans = message.GetProperty("spans").EnumerateArray()
                            .Where(s => s.GetProperty("is_primary").GetBoolean())
                            .Select(s => (s.GetProperty("file_name").GetString()!, s.GetProperty("byte_start").GetInt32(), s.GetProperty("byte_end").GetInt32()))
                            .ToList();
                        string rendered = message.TryGetProperty("rendered", out JsonElement r) && r.GetString() is { } text
                            ? text
                            : message.GetProperty("message").GetString() ?? "";
                        errors.Add(new CompilerError(rendered.Trim(), spans));
                    }

                    break;
            }
        }

        // cargo lists artifacts as their builds finish, which varies between runs; test ids carry the binary's
        // index, so the library's own tests come first and the rest by kind and name.
        binaries = [.. binaries.OrderBy(b => b.Kind == "lib" ? 0 : 1).ThenBy(b => b.Kind, StringComparer.Ordinal).ThenBy(b => b.Name, StringComparer.Ordinal)];
        return (binaries, errors);
    }

    /// <summary>Every program a build made, the tests and those that tests start, from cargo's JSON lines.</summary>
    public static string[] Programs(string output)
    {
        var programs = new List<string>();
        foreach (string line in output.Split('\n', StringSplitOptions.TrimEntries).Where(l => l.StartsWith('{')))
        {
            using JsonDocument document = JsonDocument.Parse(line);
            if (document.RootElement.TryGetProperty("executable", out JsonElement executable) && executable.GetString() is { } path)
            {
                programs.Add(path);
            }
        }

        return [.. programs];
    }

    /// <summary>The package's name, the workspace root and the source files of its crate roots (absolute).</summary>
    public static (string Name, string WorkspaceRoot, List<string> CrateRoots) ParseMetadata(string json, string manifestPath)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        string workspace = root.GetProperty("workspace_root").GetString()!;
        foreach (JsonElement package in root.GetProperty("packages").EnumerateArray())
        {
            if (!SamePath(package.GetProperty("manifest_path").GetString(), manifestPath))
            {
                continue;
            }

            var crateRoots = new List<string>();
            foreach (JsonElement target in package.GetProperty("targets").EnumerateArray())
            {
                string[] kinds = [.. target.GetProperty("kind").EnumerateArray().Select(k => k.GetString()!)];
                if (kinds.Any(k => k is "lib" or "rlib" or "bin" or "cdylib" or "staticlib" or "dylib"))
                {
                    crateRoots.Add(target.GetProperty("src_path").GetString()!);
                }
            }

            return (package.GetProperty("name").GetString()!, workspace, crateRoots);
        }

        throw new InvalidOperationException($"{manifestPath} has no [package]. Point --project at a package's Cargo.toml, not a virtual workspace.");
    }

    internal static bool SamePath(string? a, string? b) =>
        a is not null && b is not null && string.Equals(
            Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar),
            Platform.PathComparison(OperatingSystem.IsWindows()));
}
