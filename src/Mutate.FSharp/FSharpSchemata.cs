using System.Text;

namespace MutateNet.FSharp;

/// <summary>Where one placed mutant ended up in the mutated file: its whole switch, and its own branch.</summary>
/// <param name="Id">The mutant's id.</param>
/// <param name="SiteStart">Start of the <c>(if ... else original)</c> expression that holds the mutant.</param>
/// <param name="SiteEnd">End of that expression.</param>
/// <param name="CodeStart">Start of the mutant's own branch.</param>
/// <param name="CodeEnd">End of the mutant's own branch.</param>
internal sealed record PlacedMutant(int Id, int SiteStart, int SiteEnd, int CodeStart, int CodeEnd);

/// <summary>
/// Writes mutant schemata into F# source. Every mutated expression becomes, on its own line,
/// <c>(if MutantControl.Is 1 then mutated elif MutantControl.Is 2 then other else original)</c>; an <c>if</c> is an
/// expression in F#, so this works wherever the original stood. Mutants inside the original part nest.
/// </summary>
internal static class FSharpSchemata
{
    /// <summary>The switch each mutant calls.</summary>
    public const string IsFunction = "global.MutateNet.Runtime.MutantControl.Is";

    /// <summary>
    /// Keeps the candidates whose expressions nest properly (any two are disjoint or one holds the other). The
    /// syntax tree guarantees that in practice; a candidate that would overlap another is dropped.
    /// </summary>
    public static List<FSharpCandidate> Nestable(IReadOnlyList<FSharpCandidate> candidates)
    {
        var kept = new List<FSharpCandidate>();
        var open = new Stack<(int Start, int End)>();
        foreach (FSharpCandidate candidate in candidates.OrderBy(c => c.Start).ThenByDescending(c => c.End))
        {
            while (open.Count > 0 && open.Peek().End <= candidate.Start)
            {
                open.Pop();
            }

            if (open.Count > 0 && candidate.End > open.Peek().End)
            {
                continue;
            }

            kept.Add(candidate);
            if (open.Count == 0 || open.Peek() != (candidate.Start, candidate.End))
            {
                open.Push((candidate.Start, candidate.End));
            }
        }

        return kept;
    }

    /// <summary>Places the mutants (each with its id) in the text; returns the new text and where each went.</summary>
    public static (string Text, List<PlacedMutant> Placed) Place(string text, IReadOnlyList<(FSharpCandidate Candidate, int Id)> mutants)
    {
        List<Site> sites = [.. mutants
            .GroupBy(m => (m.Candidate.Start, m.Candidate.End))
            .Select(g => new Site(g.Key.Start, g.Key.End, [.. g]))
            .OrderBy(s => s.Start).ThenByDescending(s => s.End)];

        // Build the nesting: each site's children are the sites directly inside it.
        var roots = new List<Site>();
        var stack = new Stack<Site>();
        foreach (Site site in sites)
        {
            while (stack.Count > 0 && stack.Peek().End <= site.Start)
            {
                stack.Pop();
            }

            if (stack.Count > 0 && site.End <= stack.Peek().End)
            {
                stack.Peek().Children.Add(site);
            }
            else
            {
                roots.Add(site);
            }

            stack.Push(site);
        }

        var output = new StringBuilder(text.Length + (mutants.Count * 64));
        var placed = new List<PlacedMutant>();
        Copy(text, 0, text.Length, roots, output, placed);
        return (output.ToString(), placed);
    }

    private static void Copy(string text, int start, int end, List<Site> children, StringBuilder output, List<PlacedMutant> placed)
    {
        int at = start;
        foreach (Site child in children)
        {
            output.Append(text, at, child.Start - at);
            Render(text, child, output, placed);
            at = child.End;
        }

        output.Append(text, at, end - at);
    }

    private static void Render(string text, Site site, StringBuilder output, List<PlacedMutant> placed)
    {
        int siteStart = output.Length;
        var codes = new List<(int Id, int Start, int End)>();
        output.Append('(');
        for (int i = 0; i < site.Mutants.Count; i++)
        {
            (FSharpCandidate candidate, int id) = site.Mutants[i];
            output.Append(i == 0 ? "if " : " elif ").Append(IsFunction).Append(' ').Append(id).Append(" then ");
            int codeStart = output.Length;
            output.Append(candidate.Code);
            codes.Add((id, codeStart, output.Length));
        }

        output.Append(" else ");
        Copy(text, site.Start, site.End, site.Children, output, placed);
        output.Append(')');
        foreach ((int id, int start, int end) in codes)
        {
            placed.Add(new PlacedMutant(id, siteStart, output.Length, start, end));
        }
    }

    private sealed record Site(int Start, int End, List<(FSharpCandidate Candidate, int Id)> Mutants)
    {
        public List<Site> Children { get; } = [];
    }
}
