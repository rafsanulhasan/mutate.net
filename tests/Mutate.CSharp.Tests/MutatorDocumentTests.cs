using System.Text;
using System.Text.RegularExpressions;
using MutateNet.Cli;

namespace MutateNet.CSharp.Tests;

/// <summary>
/// docs/mutators.md lists every mutator by language. Its tables are written from the code: after a change to the
/// mutators, run these tests once with MUTATE_UPDATE_DOCS=1 and commit the file.
/// </summary>
public sealed partial class MutatorDocumentTests
{
    private static readonly string s_document = Path.Combine(RepositoryRoot(), "docs", "mutators.md");
    private static readonly SemaphoreSlim s_file = new(1);

    private static readonly string[] s_languages = ["csharp", "fsharp", "javascript", "rust", "go", "python", "java", "cpp", "php"];

    /// <summary>The changes every language has. The engines name some of them differently: one id for all, or one for each language in order.</summary>
    private static readonly (string Kind, string Change, string[] Ids)[] s_common =
    [
        ("Arithmetic", "`+` → `-`", ["arith.plus-to-minus"]),
        ("", "`-` → `+`", ["arith.minus-to-plus"]),
        ("", "`*` → `/`", ["arith.mul-to-div"]),
        ("", "`/` → `*`", ["arith.div-to-mul"]),
        ("", "`%` → `*`, or `/` in Rust and Python", ["arith.mod-to-mul", "arith.mod-to-mul", "arith.mod-to-mul", "arith.mod-to-div", "arith.mod-to-mul", "arith.mod-to-div", "arith.mod-to-mul", "arith.mod-to-mul", "arith.mod-to-mul"]),
        ("Relational", "`<` → `<=`", ["rel.lt-to-le"]),
        ("", "`<=` → `<`", ["rel.le-to-lt"]),
        ("", "`<=` → `>`", ["rel.le-to-gt"]),
        ("", "`>` → `>=`", ["rel.gt-to-ge"]),
        ("", "`>=` → `>`", ["rel.ge-to-gt"]),
        ("", "`>=` → `<`", ["rel.ge-to-lt"]),
        ("Equality", "`==` → `!=` (`=` → `<>` in F#)", ["eq.eq-to-ne"]),
        ("", "`!=` → `==` (`<>` → `=` in F#)", ["eq.ne-to-eq"]),
        ("Logical", "`&&` → `||` (`and` → `or` in Python)", ["logic.and-to-or"]),
        ("", "`||` → `&&` (`or` → `and` in Python)", ["logic.or-to-and"]),
        ("", "`!x` → `x` (`not x` in F# and Python)", ["logic.remove-not", "logic.remove-not", "unary.not-removal", "unary.not-removal", "unary.not-removal", "unary.not-removal", "unary.not-removal", "unary.not-removal", "unary.not-removal"]),
        ("Bitwise", "`&` → `|` (`&&&` → `|||` in F#)", ["bit.and-to-or"]),
        ("", "`|` → `&` (`|||` → `&&&` in F#)", ["bit.or-to-and"]),
        ("", "`^` → `&` (`^^^` → `&&&` in F#)", ["bit.xor-to-and"]),
        ("", "`<<` → `>>` (`<<<` → `>>>` in F#)", ["bit.shl-to-shr"]),
        ("", "`>>` → `<<` (`>>>` → `<<<` in F#)", ["bit.shr-to-shl"]),
        ("Unary", "`-x` → `x` (`+x` in Python)", ["unary.remove-negate", "unary.remove-negate", "unary.negate-removal", "unary.negate-removal", "unary.negate-removal", "unary.minus-to-plus", "unary.negate-removal", "unary.negate-removal", "unary.negate-removal"]),
    ];

    [Fact]
    public async Task The_common_table_holds_what_every_language_has()
    {
        var ids = new Dictionary<string, HashSet<string>>();
        foreach (string language in s_languages)
        {
            ids[language] = [.. (await ListAsync(language)).Select(m => m.Id)];
        }

        Assert.All(s_common, row => Assert.All(s_languages, (language, i) => Assert.Contains(IdFor(row.Ids, i), ids[language])));
        string[] shared = [.. ids.Values.Aggregate((IEnumerable<string>)ids["csharp"], (all, next) => all.Intersect(next))];
        Assert.Empty(shared.Except(s_common.SelectMany(row => row.Ids)));

        var table = new StringBuilder("| Kind | Change | Id |\n| --- | --- | --- |\n");
        foreach ((string kind, string change, string[] names) in s_common)
        {
            string id = names.Length == 1
                ? $"`{names[0]}`"
                : string.Join("; ", names.Select((name, i) => (name, i)).GroupBy(n => n.name).Select(g => $"`{g.Key}` ({string.Join(", ", g.Select(n => DisplayName(s_languages[n.i])))})"));
            table.Append($"| {kind} | {change.Replace("|", "\\|", StringComparison.Ordinal)} | {id} |\n");
        }

        await CheckAsync("common", table.ToString());
    }

    [Theory]
    [InlineData("csharp")]
    [InlineData("fsharp")]
    [InlineData("javascript")]
    [InlineData("rust")]
    [InlineData("go")]
    [InlineData("python")]
    [InlineData("java")]
    [InlineData("cpp")]
    [InlineData("php")]
    public async Task The_document_lists_every_mutator_of(string language)
    {
        int index = Array.IndexOf(s_languages, language);
        HashSet<string> common = [.. s_common.Select(row => IdFor(row.Ids, index))];
        IReadOnlyList<Listed> all = await ListAsync(language);
        Listed[] listed = [.. all.Where(m => !common.Contains(m.Id))];
        Listed[] source = [.. listed.Where(m => !m.Id.StartsWith("il.", StringComparison.Ordinal) && !m.Id.StartsWith("bytecode.", StringComparison.Ordinal))];

        await CheckAsync(language, Table(source, profiles: language is "csharp" or "fsharp"));
        if (language is "csharp" or "java")
        {
            await CheckAsync(language == "csharp" ? "il" : "bytecode", Table([.. listed.Except(source)], profiles: false));
        }

        string name = language == "javascript" ? "JavaScript and TypeScript" : DisplayName(language);
        Assert.Contains($"| {name} | {all.Count} | {s_common.Length} |", await File.ReadAllTextAsync(s_document, TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("assembly", "Assembly")]
    [InlineData("wasm", "WebAssembly")]
    [InlineData("native", "Machine code")]
    [InlineData("llvm", "LLVM IR")]
    public async Task The_document_lists_every_mutator_of_languages_without_the_common_ones(string language, string name)
    {
        IReadOnlyList<Listed> all = await ListAsync(language);

        await CheckAsync(language, Table(all, profiles: false));
        Assert.Contains($"| {name} | {all.Count} | - |", await File.ReadAllTextAsync(s_document, TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_document_names_every_csharp_mutator_fsharp_does_not_have()
    {
        HashSet<string> fsharp = [.. (await ListAsync("fsharp")).Select(m => m.Id)];
        string document = (await File.ReadAllTextAsync(s_document, TestContext.Current.CancellationToken)).ReplaceLineEndings("\n");
        string reasons = document[document.IndexOf("### C# mutators F# does not have", StringComparison.Ordinal)..];
        reasons = reasons[..reasons.IndexOf("\n## ", StringComparison.Ordinal)];
        string[] patterns = [.. Code().Matches(reasons).Select(m => m.Groups[1].Value)];

        string[] unexplained = [.. (await ListAsync("csharp")).Select(m => m.Id)
            .Where(id => !fsharp.Contains(id) && !patterns.Any(p => MutateNet.Core.MutatorProfiles.Matches(p, id)))];
        Assert.Empty(unexplained);
    }

    /// <summary>The names that <c>--exclude-mutator</c> is checked against, without a start of the engines: src/Mutate.Cli/mutators.txt.</summary>
    [Theory]
    [InlineData("js", "javascript")]
    [InlineData("rust")]
    [InlineData("go")]
    [InlineData("python")]
    [InlineData("java")]
    [InlineData("cpp", "cpp", "assembly")]
    [InlineData("php")]
    [InlineData("wasm")]
    [InlineData("native")]
    [InlineData("llvm")]
    public async Task The_names_that_options_are_checked_against_are_those_of_the_engine(string component, params string[] languages)
    {
        var ids = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string language in languages.DefaultIfEmpty(component))
        {
            ids.UnionWith((await ListAsync(language)).Select(m => m.Id));
        }

        if (Environment.GetEnvironmentVariable("MUTATE_UPDATE_DOCS") == "1")
        {
            string file = Path.Combine(RepositoryRoot(), "src", "Mutate.Cli", "mutators.txt");
            await s_file.WaitAsync(TestContext.Current.CancellationToken);
            try
            {
                string text = (await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).ReplaceLineEndings("\n");
                int start = text.IndexOf($"[{component}]\n", StringComparison.Ordinal);
                int end = text.IndexOf("\n[", start, StringComparison.Ordinal);
                string section = $"[{component}]\n{string.Join('\n', ids)}\n";
                await File.WriteAllTextAsync(file, text[..start] + section + (end < 0 ? "" : text[(end + 1)..]), TestContext.Current.CancellationToken);
            }
            finally
            {
                s_file.Release();
            }

            return;
        }

        string.Join('\n', MutatorNames.All[component].Order(StringComparer.Ordinal)).ShouldBe(string.Join('\n', ids), "Run these tests once with MUTATE_UPDATE_DOCS=1.");
    }

    private static string IdFor(string[] ids, int language) => ids.Length == 1 ? ids[0] : ids[language];

    private static string DisplayName(string language) => language switch
    {
        "csharp" => "C#",
        "fsharp" => "F#",
        "javascript" => "JS/TS",
        "rust" => "Rust",
        "go" => "Go",
        "java" => "Java",
        "cpp" => "C and C++",
        "php" => "PHP",
        _ => "Python",
    };

    /// <summary>One row for each mutator, and one for the two directions of a swap.</summary>
    private static string Table(IReadOnlyList<Listed> mutators, bool profiles)
    {
        var table = new StringBuilder(profiles ? "| Kind | Id | Change | Profile | Level |\n| --- | --- | --- | --- | --- |\n" : "| Kind | Id | Change |\n| --- | --- | --- |\n");
        Dictionary<string, Listed> byId = mutators.ToDictionary(m => m.Id);
        var written = new HashSet<string>();
        foreach (IGrouping<string, Listed> kind in mutators.GroupBy(m => m.Id[..m.Id.LastIndexOf('.')]).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            string shown = $"`{kind.Key}`";
            foreach (Listed mutator in kind.OrderBy(m => m.Id, StringComparer.Ordinal))
            {
                if (!written.Add(mutator.Id))
                {
                    continue;
                }

                string id = $"`{mutator.Id}`";
                string change = mutator.Change;
                if (Swap().Match(mutator.Id) is { Success: true } swap
                    && byId.TryGetValue($"{swap.Groups[1].Value}.{swap.Groups[3].Value}-to-{swap.Groups[2].Value}", out Listed? back)
                    && Arrow().Split(mutator.Change) is [var from, var to] && Arrow().Split(back.Change) is [_, _]
                    && back.Profile == mutator.Profile && back.Level == mutator.Level && written.Add(back.Id))
                {
                    id += $", `{back.Id}`";
                    change = $"{from} ↔ {to}";
                }

                table.Append($"| {shown} | {id} | {Escape(change)} |");
                table.Append(profiles ? $" {mutator.Profile} | {mutator.Level} |\n" : "\n");
                shown = "";
            }
        }

        return table.ToString();
    }

    private static string Escape(string text) => MarkdownCharacter().Replace(Arrow().Replace(text, " → "), "\\$0");

    /// <summary>Compares a generated part of the document, between its markers, or writes it when asked to.</summary>
    private static async Task CheckAsync(string part, string expected)
    {
        await s_file.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            string document = (await File.ReadAllTextAsync(s_document, TestContext.Current.CancellationToken)).ReplaceLineEndings("\n");
            string start = $"<!-- mutators:{part} -->\n";
            int from = document.IndexOf(start, StringComparison.Ordinal);
            Assert.True(from >= 0, $"docs/mutators.md has no part '{part}'.");
            from += start.Length;
            int to = document.IndexOf("<!-- /mutators -->", from, StringComparison.Ordinal);
            if (Environment.GetEnvironmentVariable("MUTATE_UPDATE_DOCS") == "1")
            {
                await File.WriteAllTextAsync(s_document, document[..from] + expected + document[to..], TestContext.Current.CancellationToken);
                return;
            }

            Assert.True(document[from..to] == expected, $"The '{part}' table in docs/mutators.md is out of date. Run this test with MUTATE_UPDATE_DOCS=1 to write it.");
        }
        finally
        {
            s_file.Release();
        }
    }

    private static async Task<IReadOnlyList<Listed>> ListAsync(string language)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exit = await CliApp.RunAsync(["list-mutators", "--language", language], "dotnet mutate", output, error, TestContext.Current.CancellationToken);
        Assert.SkipWhen(exit != 0, $"The {language} engine is not built: {error}");
        // The C# list goes on, after a blank line, with the equivalent-mutant filters.
        return [.. output.ToString().Split('\n', StringSplitOptions.TrimEntries).TakeWhile(line => line.Length > 0)
            .Select(line => ListedLine().Match(line))
            .Select(m => new Listed(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value))];
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "mutate.net.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }

    private sealed record Listed(string Id, string Profile, string Level, string Change);

    [GeneratedRegex(@"^(\S+)\s+(\S+)\s+(\S+)\s+(.+)$")]
    private static partial Regex ListedLine();

    [GeneratedRegex(@"^(.+)\.([a-z0-9]+(?:-[a-z0-9]+)*?)-to-([a-z0-9-]+)$")]
    private static partial Regex Swap();

    // The JavaScript, Rust, Go and Python engines write "x to y", C# and F# "x → y".
    [GeneratedRegex(@" → | to (?!(?:an|the|that|ignore|its|swap)\b|a\b(?!\.| =| if|$))")]
    private static partial Regex Arrow();

    [GeneratedRegex(@"[\\`*_\[\]<>|{}$~]")]
    private static partial Regex MarkdownCharacter();

    [GeneratedRegex("`([^`]+)`")]
    private static partial Regex Code();
}
