using System.Collections.Concurrent;
using MutateNet.Core;

namespace MutateNet.CSharp.Mutators;

/// <summary>Decides which C# mutator ids a filter turns on: its profile, its include patterns, minus its exclusions.</summary>
internal static class MutatorSelection
{
    private static readonly Dictionary<string, MutatorDescriptor> s_byId =
        MutationEngine.Mutators.DistinctBy(d => d.Id).ToDictionary(d => d.Id, StringComparer.Ordinal);

    /// <summary>A predicate over mutator ids; each id's answer is computed once.</summary>
    public static Func<string, bool> For(MutationFilter filter)
    {
        var answers = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
        return id => answers.GetOrAdd(id, static (id, filter) =>
            MutatorProfiles.IsEnabled(s_byId[id], filter), filter);
    }
}
