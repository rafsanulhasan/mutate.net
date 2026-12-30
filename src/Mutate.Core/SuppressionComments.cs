using System.Text.RegularExpressions;

namespace MutateNet.Core;

/// <summary>
/// Reads the comments that switch mutants off and on: <c>mutate-disable-next-line</c>, <c>mutate-disable-line</c> and the blocks from
/// <c>#START MUTATE_DISABLE_LINES</c> to <c>#END MUTATE_DISABLE_LINES</c>, the same with <c>ENABLE</c>, and C#'s <c>#region</c>.
/// </summary>
public static partial class SuppressionComments
{
    private sealed record Open(string Name, bool IsRegion, int Line, int EndLine, IReadOnlyList<string> Mutators, string? Reason);

    /// <summary>The exclusions of a file, and what is wrong with its comments.</summary>
    /// <param name="file">The file, as mutants name it. Its extension says the language.</param>
    /// <param name="text">Its text.</param>
    public static (IReadOnlyList<MutantExclusion> Exclusions, IReadOnlyList<ExclusionProblem> Problems) Read(string file, string text)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(text);
        if (!text.Contains("mutate-disable-", StringComparison.OrdinalIgnoreCase) && !text.Contains("mutate-enable-", StringComparison.OrdinalIgnoreCase)
            && !text.Contains("MUTATE_", StringComparison.OrdinalIgnoreCase))
        {
            return ([], []);
        }

        var exclusions = new List<MutantExclusion>();
        var problems = new List<ExclusionProblem>();
        var open = new Stack<Open>(); // blocks, and every #region, because #endregion ends the last one
        foreach (SourceComment comment in SourceComments.Read(file, text))
        {
            switch (comment.Kind)
            {
                case SourceCommentKind.Region:
                    Match region = Region().Match(comment.Text);
                    if (region.Success && !IsBlock(region.Groups["name"].Value))
                    {
                        problems.Add(Unknown(comment, "#region " + region.Groups["name"].Value));
                    }

                    (IReadOnlyList<string> names, string? why) = region.Success ? Rest(region) : ([], null);
                    open.Push(new(region.Success ? region.Groups["name"].Value.ToUpperInvariant() : "", IsRegion: true, comment.StartLine, comment.EndLine, names, why));
                    break;

                case SourceCommentKind.EndRegion:
                    End(comment, "", isRegion: true);
                    break;

                case SourceCommentKind.Comment when Line().Match(comment.Text) is { Success: true } line:
                    string form = line.Groups["name"].Value.ToLowerInvariant();
                    int at = form switch { "mutate-disable-line" => comment.StartLine, "mutate-disable-next-line" => comment.EndLine + 1, _ => 0 };
                    if (at == 0)
                    {
                        problems.Add(Unknown(comment, line.Groups["name"].Value));
                        break;
                    }

                    (IReadOnlyList<string> mutators, string? reason) = Rest(line);
                    exclusions.Add(new(file, at, 1, at + 1, 1, mutators, form, file, comment.StartLine) { IsLine = true, Reason = reason });
                    break;

                case SourceCommentKind.Comment when Block().Match(comment.Text) is { Success: true } block:
                    string name = block.Groups["name"].Value.ToUpperInvariant();
                    if (!IsBlock(name))
                    {
                        problems.Add(Unknown(comment, name));
                    }
                    else if (block.Groups["edge"].Value.Equals("START", StringComparison.OrdinalIgnoreCase))
                    {
                        (IReadOnlyList<string> of, string? because) = Rest(block);
                        open.Push(new(name, IsRegion: false, comment.StartLine, comment.EndLine, of, because));
                    }
                    else
                    {
                        End(comment, name, isRegion: false);
                    }

                    break;
            }
        }

        foreach (Open left in open.Where(o => IsBlock(o.Name)))
        {
            problems.Add(new(file, left.Line, $"the {Start(left)} that starts here has no end: {(left.IsRegion ? "#endregion" : $"#END {left.Name}")} is missing."));
        }

        return (exclusions, problems);

        ExclusionProblem Unknown(SourceComment comment, string name) =>
            new(file, comment.StartLine, $"there is no '{name}'. There are mutate-disable-line, mutate-disable-next-line, and blocks from #START to #END of MUTATE_DISABLE_LINES or MUTATE_ENABLE_LINES.");

        void End(SourceComment comment, string name, bool isRegion)
        {
            // A plain #region may cross a block: only what switches mutants has to be nested.
            Open? inner = open.FirstOrDefault(o => isRegion ? o.IsRegion : IsBlock(o.Name));
            Open? innermost = open.FirstOrDefault(o => IsBlock(o.Name));
            if (inner is null)
            {
                if (!isRegion)
                {
                    problems.Add(new(file, comment.StartLine, $"#END {name} ends nothing: no #START {name} is open here."));
                }

                return;
            }

            bool matches = isRegion ? !IsBlock(inner.Name) || inner == innermost : !inner.IsRegion && inner.Name == name;
            if (!matches)
            {
                string end = isRegion ? "#endregion" : $"#END {name}";
                problems.Add(new(file, comment.StartLine, $"{end} crosses the {Start(innermost!)} of line {innermost!.Line}, which has to end first."));
                // One message is enough for what follows from it.
                Open[] rest = [.. open.Where(o => !IsBlock(o.Name)).Reverse()];
                open.Clear();
                Array.ForEach(rest, open.Push);
                return;
            }

            Open[] kept = [.. open.Where(o => o != inner).Reverse()];
            open.Clear();
            Array.ForEach(kept, open.Push);
            if (IsBlock(inner.Name))
            {
                exclusions.Add(new(file, inner.EndLine + 1, 1, comment.StartLine, 1, inner.Mutators, inner.Name, file, inner.Line)
                {
                    StandsAt = (inner.Line, 1),
                    Enables = inner.Name == EnableBlock,
                    Reason = inner.Reason,
                });
            }
        }
    }

    /// <summary>True for the text of a comment that this class would read.</summary>
    internal static bool IsControl(string text) => Line().IsMatch(text) || Block().IsMatch(text);

    private const string DisableBlock = "MUTATE_DISABLE_LINES";
    private const string EnableBlock = "MUTATE_ENABLE_LINES";

    private static bool IsBlock(string name) => name.ToUpperInvariant() is DisableBlock or EnableBlock;

    private static string Start(Open open) => $"{(open.IsRegion ? "#region" : "#START")} {open.Name}";

    /// <summary>The names, separated by spaces or commas, and the reason behind <c>--</c>.</summary>
    private static (IReadOnlyList<string> Names, string? Reason) Rest(Match match)
    {
        string rest = match.Groups["rest"].Value;
        int dashes = rest.IndexOf("--", StringComparison.Ordinal);
        string reason = dashes < 0 ? "" : string.Join(' ', rest[(dashes + 2)..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return ([.. (dashes < 0 ? rest : rest[..dashes]).Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)], reason.Length == 0 ? null : reason);
    }

    [GeneratedRegex(@"^\s*(?<name>mutate-(?:disable|enable)-\w[\w-]*)(?<rest>.*)$", RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Line();

    // Without # too: where # starts a comment, "#START" is one already.
    [GeneratedRegex(@"^\s*#?(?<edge>START|END)\s+(?<name>MUTATE_\w+)(?<rest>.*)$", RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Block();

    [GeneratedRegex(@"^\s*(?<name>MUTATE_(?:DISABLE|ENABLE)\w*)(?<rest>.*)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Region();
}
