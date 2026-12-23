using System.Globalization;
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
/// expression in F#, so this works wherever the original stood. Mutants inside the original part nest. When the original
/// or a mutant spans lines, each branch goes on lines of its own, moved right as a block, so that the lines of
/// a branch keep their places relative to each other and the offside rule reads them as before.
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

        var output = new Output(new StringBuilder(text.Length + (mutants.Count * 64)));
        var placed = new List<PlacedMutant>();
        Copy(text, 0, text.Length, 0, roots, output, placed);
        return (output.Text.ToString(), placed);
    }

    /// <summary>Copies source text with the switches of the sites in it; lines after the first move right by <paramref name="shift"/>.</summary>
    private static void Copy(string text, int start, int end, int shift, List<Site> children, Output output, List<PlacedMutant> placed)
    {
        int at = start;
        foreach (Site child in children)
        {
            output.Append(text.AsSpan(at, child.Start - at), shift);
            Render(text, child, output, placed);
            at = child.End;
        }

        output.Append(text.AsSpan(at, end - at), shift);
    }

    private static void Render(string text, Site site, Output output, List<PlacedMutant> placed)
    {
        int siteStart = output.Text.Length;
        var codes = new List<(int Id, int Start, int End)>();
        if (site.Mutants[0].Candidate.Placement == FSharpPlacement.Guard)
        {
            output.Append(" when not (");
            for (int i = 0; i < site.Mutants.Count; i++)
            {
                int start = output.Text.Length;
                output.Append(string.Create(CultureInfo.InvariantCulture, $"{(i == 0 ? "" : " || ")}{IsFunction} {site.Mutants[i].Id}"));
                codes.Add((site.Mutants[i].Id, start, output.Text.Length));
            }

            output.Append(")");
        }
        else
        {
            bool parentheses = site.Mutants.All(m => m.Candidate.Placement == FSharpPlacement.Expression);
            bool lines = text.AsSpan(site.Start, site.End - site.Start).Contains('\n') || site.Mutants.Any(m => m.Candidate.Code.Contains('\n', StringComparison.Ordinal));
            output.Append(parentheses ? "(" : "");
            int column = output.Column;
            int inner = column + 4;
            int shift = inner - (site.Start - (site.Start == 0 ? 0 : text.LastIndexOf('\n', site.Start - 1) + 1));
            string gap = lines ? "\n" + new string(' ', inner) : " ";
            string next = lines ? "\n" + new string(' ', column) : " ";
            for (int i = 0; i < site.Mutants.Count; i++)
            {
                (FSharpCandidate candidate, int id) = site.Mutants[i];
                output.Append(string.Create(CultureInfo.InvariantCulture, $"{(i == 0 ? "if " : next + "elif ")}{IsFunction} {id} then{gap}"));
                int start = output.Text.Length;
                output.Append(candidate.Code, shift);
                codes.Add((id, start, output.Text.Length));
            }

            output.Append(next + "else" + gap);
            Copy(text, site.Start, site.End, lines ? shift : 0, site.Children, output, placed);
            output.Append(parentheses ? ")" : "");
        }

        foreach ((int id, int start, int end) in codes)
        {
            placed.Add(new PlacedMutant(id, siteStart, output.Text.Length, start, end));
        }
    }

    /// <summary>The text written so far, with the column the next character goes in.</summary>
    private sealed class Output(StringBuilder text)
    {
        public StringBuilder Text { get; } = text;

        public int Column { get; private set; }

        /// <summary>Appends text whose lines after the first move right by <paramref name="shift"/> columns; empty lines stay empty.</summary>
        public void Append(ReadOnlySpan<char> value, int shift = 0)
        {
            while (value.IndexOf('\n') is var end and >= 0)
            {
                Text.Append(value[..(end + 1)]);
                Column = 0;
                value = value[(end + 1)..];
                if (shift > 0 && !(value.Length > 0 && value[0] is '\r' or '\n'))
                {
                    Text.Append(' ', shift);
                    Column = shift;
                }
            }

            Text.Append(value);
            Column += value.Length;
        }
    }

    private sealed record Site(int Start, int End, List<(FSharpCandidate Candidate, int Id)> Mutants)
    {
        public List<Site> Children { get; } = [];
    }
}
