using System.Globalization;
using System.Text.Json;

namespace MutateNet.JavaScript;

/// <summary>
/// What the TypeScript checker did during a build: it type-checks every pending mutant of a TypeScript file with
/// the project's own TypeScript and marks the ones that do not compile as compile errors.
/// </summary>
/// <param name="Version">The TypeScript version the project has installed.</param>
/// <param name="Checked">Mutants type-checked.</param>
/// <param name="Rejected">Mutants that did not compile and are now compile errors.</param>
/// <param name="Skipped">Pending mutants not checked (not in a TypeScript file).</param>
/// <param name="Files">Files checked.</param>
/// <param name="Checks">Type checks run (batches, the splits of failing batches and one baseline per file).</param>
/// <param name="Duration">The checker's time, start-up (loading TypeScript and the program) included.</param>
public sealed record TypeScriptCheck(string Version, int Checked, int Rejected, int Skipped, int Files, int Checks, TimeSpan Duration)
{
    /// <summary>The line the run prints after the build.</summary>
    public string Summary => string.Create(
        CultureInfo.InvariantCulture,
        $"TypeScript checker (typescript {Version}): {Rejected} of {Checked} mutants do not compile and are not tested; {Checks} checks in {Files} files, {Duration.TotalMilliseconds:F0} ms{(Skipped > 0 ? $"; {Skipped} mutants in JavaScript files not checked" : "")}");

    /// <summary>Reads the engine's <c>checker</c> object, or null when there is none.</summary>
    internal static TypeScriptCheck? Parse(JsonElement root)
    {
        if (!root.TryGetProperty("checker", out JsonElement c) || c.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        int Int(string name) => c.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
        return new TypeScriptCheck(
            c.TryGetProperty("version", out JsonElement version) ? version.GetString() ?? "" : "",
            Int("checked"),
            Int("rejected"),
            Int("skipped"),
            Int("files"),
            Int("checks"),
            TimeSpan.FromMilliseconds(Int("durationMs")));
    }
}
