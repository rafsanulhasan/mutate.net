using System.Text.Json;
using System.Text.RegularExpressions;

namespace MutateNet.Cpp;

/// <summary>What the tests of a built C or C++ project run with.</summary>
/// <param name="Tests">The tests CTest lists.</param>
/// <param name="MutantCount">The highest mutant id.</param>
/// <param name="Fingerprint">A hash of the code without mutants.</param>
public sealed record CppTestSetup(IReadOnlyList<CTest> Tests, int MutantCount = 0, string Fingerprint = "");

/// <summary>A test as CTest runs it.</summary>
public sealed record CTest
{
    /// <summary>Its name.</summary>
    public required string Name { get; init; }

    /// <summary>The program and its arguments.</summary>
    public required IReadOnlyList<string> Command { get; init; }

    /// <summary>The folder it runs in.</summary>
    public required string Directory { get; init; }

    /// <summary>Environment variables to set; null removes one.</summary>
    public IReadOnlyDictionary<string, string?> Environment { get; init; } = new Dictionary<string, string?>();

    /// <summary>Passes when the program fails (<c>WILL_FAIL</c>).</summary>
    public bool WillFail { get; init; }

    /// <summary>Passes when the output matches one of these, whatever the exit code (<c>PASS_REGULAR_EXPRESSION</c>).</summary>
    public IReadOnlyList<string> PassPatterns { get; init; } = [];

    /// <summary>Fails when the output matches one of these (<c>FAIL_REGULAR_EXPRESSION</c>).</summary>
    public IReadOnlyList<string> FailPatterns { get; init; } = [];

    /// <summary>The exit code that means skipped (<c>SKIP_RETURN_CODE</c>).</summary>
    public int? SkipCode { get; init; }

    /// <summary>Its labels (<c>LABELS</c>).</summary>
    public IReadOnlyList<string> Labels { get; init; } = [];

    /// <summary>Whether only the exit code decides.</summary>
    public bool IsPlain => !WillFail && PassPatterns.Count == 0 && FailPatterns.Count == 0 && SkipCode is null;

    /// <summary>Whether a finished run passed.</summary>
    public bool Passed(int exitCode, string output)
    {
        if (exitCode == SkipCode)
        {
            return true;
        }

        bool passed = PassPatterns.Count > 0 ? PassPatterns.Any(p => Regex.IsMatch(output, p)) : exitCode == 0 && !FailPatterns.Any(p => Regex.IsMatch(output, p));
        return passed != WillFail;
    }

    /// <summary>Reads what <c>ctest --show-only=json-v1</c> writes. Disabled tests are left out.</summary>
    /// <exception cref="InvalidOperationException">A test has no program: it was not built.</exception>
    public static IReadOnlyList<CTest> Read(string json, string build)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        var tests = new List<CTest>();
        foreach (JsonElement test in document.RootElement.GetProperty("tests").EnumerateArray())
        {
            string name = test.GetProperty("name").GetString()!;
            Dictionary<string, JsonElement> properties = test.TryGetProperty("properties", out JsonElement list)
                ? list.EnumerateArray().DistinctBy(p => p.GetProperty("name").GetString()).ToDictionary(p => p.GetProperty("name").GetString()!, p => p.GetProperty("value"), StringComparer.Ordinal)
                : [];
            if (Flag("DISABLED"))
            {
                continue;
            }

            if (!test.TryGetProperty("command", out JsonElement command))
            {
                throw new InvalidOperationException($"The program of the test {name} was not built.");
            }

            tests.Add(new CTest
            {
                Name = name,
                Command = [.. command.EnumerateArray().Select(a => a.GetString()!)],
                Directory = properties.TryGetValue("WORKING_DIRECTORY", out JsonElement folder) && folder.GetString() is { Length: > 0 } path ? path : build,
                Environment = ReadEnvironment(Texts("ENVIRONMENT"), Texts("ENVIRONMENT_MODIFICATION")),
                WillFail = Flag("WILL_FAIL"),
                PassPatterns = Texts("PASS_REGULAR_EXPRESSION"),
                FailPatterns = Texts("FAIL_REGULAR_EXPRESSION"),
                Labels = Texts("LABELS"),
                SkipCode = properties.TryGetValue("SKIP_RETURN_CODE", out JsonElement code) && code.TryGetInt32(out int skip) ? skip : null,
            });

            bool Flag(string property) => properties.TryGetValue(property, out JsonElement value) && value.ValueKind == JsonValueKind.True;
            string[] Texts(string property) => !properties.TryGetValue(property, out JsonElement value) ? []
                : value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray().Select(v => v.GetString()!)] : [value.GetString()!];
        }

        return tests;
    }

    /// <summary>Applies <c>ENVIRONMENT</c> (NAME=value) and <c>ENVIRONMENT_MODIFICATION</c> (NAME=operation:value).</summary>
    internal static IReadOnlyDictionary<string, string?> ReadEnvironment(IEnumerable<string> set, IEnumerable<string> changes)
    {
        var environment = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (string[] pair in set.Select(s => s.Split('=', 2)).Where(p => p.Length == 2))
        {
            environment[pair[0]] = pair[1];
        }

        foreach (string[] pair in changes.Select(s => s.Split('=', 2)).Where(p => p.Length == 2))
        {
            string name = pair[0];
            string[] change = pair[1].Split(':', 2);
            string value = change.Length > 1 ? change[1] : "";
            string? old = environment.TryGetValue(name, out string? known) ? known : System.Environment.GetEnvironmentVariable(name);
            environment[name] = change[0] switch
            {
                "set" => value,
                "unset" => null,
                "string_append" => old + value,
                "string_prepend" => value + old,
                "path_list_append" => Join(old, value, Path.PathSeparator),
                "path_list_prepend" => Join(value, old, Path.PathSeparator),
                "cmake_list_append" => Join(old, value, ';'),
                "cmake_list_prepend" => Join(value, old, ';'),
                _ => old,
            };
        }

        return environment;

        static string Join(string? first, string? second, char separator) => string.IsNullOrEmpty(first) ? second ?? "" : string.IsNullOrEmpty(second) ? first : first + separator + second;
    }
}
