using MutateNet.Core;
using MutateNet.CSharp;
using MutateNet.FSharp;

namespace MutateNet.Cli;

/// <summary>
/// The mutator ids of every language, to tell a typo in <c>--exclude-mutator</c> from a name. The ids of the languages
/// whose engine is a program of its own come from mutators.txt: no engine has to be there, or to start, to check a name.
/// </summary>
internal static class MutatorNames
{
    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<string>>> s_all = new(Read);

    /// <summary>The ids by component.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> All => s_all.Value;

    /// <summary>What is wrong with the names a run was given; null when all are known.</summary>
    /// <param name="mutators">The option, its setting, and the names given to it.</param>
    /// <param name="filters">The names given to <c>--disable-equivalent-filter</c>.</param>
    public static string? Check(IEnumerable<(string Option, IEnumerable<string> Names)> mutators, IEnumerable<string> filters)
    {
        // The lists are only read when there is a name: those of C# and F# bring in both compilers, and a quarter of the memory of a small run.
        foreach ((string option, IEnumerable<string> names) in mutators)
        {
            if (names.FirstOrDefault(n => !IsKnown(n, All.Values.SelectMany(ids => ids))) is { } unknown)
            {
                return Unknown(option, unknown, All.Values.SelectMany(ids => ids), "Run 'list-mutators' to see them all.");
            }
        }

        string[] given = [.. filters];
        if (given.Length == 0)
        {
            return null;
        }

        string[] filterIds = [.. MutationEngine.EquivalentFilters.Select(f => f.Id)];
        return given.FirstOrDefault(n => !IsKnown(n, filterIds)) is { } filter
            ? Unknown("--disable-equivalent-filter", filter, filterIds, "Run 'list-mutators' to see them, below the mutators.")
            : null;
    }

    /// <summary>What is wrong with a name in the code or in .editorconfig; null when a mutator or a group of any language has it.</summary>
    public static string? Unknown(string name)
    {
        string[] ids = [.. All.Values.SelectMany(i => i)];
        return IsKnown(name, ids) ? null : $"there is no mutator '{name}'.{(Nearest(name, ids) is { } nearest ? $" Did you mean '{nearest}'?" : "")} Run 'list-mutators' to see them all.";
    }

    /// <summary>The names that no mutator of <paramref name="components"/> has.</summary>
    public static IReadOnlyList<string> OfOtherLanguages(IEnumerable<string> names, IEnumerable<string> components)
    {
        string[] given = [.. names.Distinct(StringComparer.Ordinal)];
        if (given.Length == 0)
        {
            return [];
        }

        string[] ids = [.. components.SelectMany(c => All.GetValueOrDefault(c, []))];
        return [.. given.Where(n => !IsKnown(n, ids))];
    }

    /// <summary>The id or group nearest to a name that is none; null when nothing is near.</summary>
    internal static string? Nearest(string name, IEnumerable<string> ids)
    {
        string plain = name.Trim().TrimEnd('*').TrimEnd('.').ToLowerInvariant();
        (string Name, int Distance) best = ("", int.MaxValue);
        foreach (string id in ids.SelectMany(IdAndGroups).Distinct(StringComparer.Ordinal))
        {
            string candidate = id.EndsWith(".*", StringComparison.Ordinal) ? id[..^2] : id;
            int distance = Distance(plain, candidate);
            if (distance < best.Distance)
            {
                best = (id, distance);
            }
        }

        // A third of the name may be wrong; more than that is no typo.
        return best.Distance <= Math.Max(1, plain.Length / 3) ? best.Name : null;
    }

    private static bool IsKnown(string name, IEnumerable<string> ids) => name == "*" || ids.Any(id => MutatorProfiles.Matches(name, id));

    private static string Unknown(string option, string name, IEnumerable<string> ids, string hint) =>
        $"{option}: there is no mutator '{name}'.{(Nearest(name, ids) is { } nearest ? $" Did you mean '{nearest}'?" : "")} {hint}".Replace(
            "no mutator", option == "--disable-equivalent-filter" ? "no filter" : "no mutator", StringComparison.Ordinal);

    /// <summary><c>store.redux.skip</c>, <c>store.redux.*</c> and <c>store.*</c>.</summary>
    private static IEnumerable<string> IdAndGroups(string id)
    {
        yield return id;
        for (int dot = id.LastIndexOf('.'); dot > 0; dot = id.LastIndexOf('.', dot - 1))
        {
            yield return id[..dot] + ".*";
        }
    }

    /// <summary>How many characters have to be put in, taken out, changed or swapped with the next.</summary>
    private static int Distance(string a, string b)
    {
        int[,] d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++)
        {
            d[i, 0] = i;
        }

        for (int j = 0; j <= b.Length; j++)
        {
            d[0, j] = j;
        }

        for (int i = 1; i <= a.Length; i++)
        {
            for (int j = 1; j <= b.Length; j++)
            {
                int change = d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
                d[i, j] = Math.Min(change, Math.Min(d[i - 1, j], d[i, j - 1]) + 1);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                }
            }
        }

        return d[a.Length, b.Length];
    }

    private static Dictionary<string, IReadOnlyList<string>> Read()
    {
        var all = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["csharp"] = [.. MutationEngine.Mutators.Select(m => m.Id)],
            ["fsharp"] = [.. new FSharpLanguageModule().Mutators.Select(m => m.Id)],
        };
        using Stream stream = typeof(MutatorNames).Assembly.GetManifestResourceStream("mutators.txt")!;
        using var reader = new StreamReader(stream);
        List<string> ids = [];
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('['))
            {
                ids = [];
                all[line.Trim('[', ']')] = ids;
            }
            else if (line.Length > 0)
            {
                ids.Add(line);
            }
        }

        return all;
    }
}
