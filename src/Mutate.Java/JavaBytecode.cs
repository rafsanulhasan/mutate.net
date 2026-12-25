using System.Globalization;
using MutateNet.Core;
using MutateNet.Tree;

namespace MutateNet.Java;

/// <summary>Which code is mutated in the compiled classes.</summary>
public enum BytecodeMutationMode
{
    /// <summary>None.</summary>
    Off,

    /// <summary>
    /// What the source mutants do not reach: what annotation processors such as Lombok generate, and Kotlin, Scala and
    /// Groovy code.
    /// </summary>
    Generated,

    /// <summary>Everything, instead of the source mutants.</summary>
    All,
}

/// <summary>Places mutants in compiled classes, with ASM in a JVM of its own.</summary>
/// <param name="engine">The JDK.</param>
/// <param name="mode">Which code takes part.</param>
internal sealed class JavaBytecode(JavaEngine engine, BytecodeMutationMode mode)
{
    /// <summary>The library that reads and writes the classes, resolved by the project's build tool.</summary>
    internal const string Library = "org.ow2.asm:asm-tree:9.11.1";

    private static readonly string[] s_languages = ["java", "kotlin", "scala", "groovy"];

    /// <summary>The mutators of compiled classes.</summary>
    public static IReadOnlyList<MutatorDescriptor> Mutators { get; } =
    [
        .. ((IEnumerable<(string Id, string Description)>)[
            ("arith.add-to-sub", "a + b → a - b, x++ → x--"),
            ("arith.sub-to-add", "a - b → a + b, x-- → x++"),
            ("arith.mul-to-div", "a * b → a / b"),
            ("arith.div-to-mul", "a / b → a * b"),
            ("arith.rem-to-mul", "a % b → a * b"),
            ("bitwise.and-to-or", "a & b → a | b"),
            ("bitwise.or-to-and", "a | b → a & b"),
            ("bitwise.xor-to-and", "a ^ b → a & b"),
            ("bitwise.shl-to-shr", "a << b → a >> b"),
            ("bitwise.shr-to-shl", "a >> b, a >>> b → a << b"),
            ("unary.negate-removal", "-x → x"),
            ("compare.lt-to-le", "a < b → a <= b"),
            ("compare.lt-to-ge", "a < b → a >= b"),
            ("compare.le-to-lt", "a <= b → a < b"),
            ("compare.le-to-gt", "a <= b → a > b"),
            ("compare.gt-to-ge", "a > b → a >= b"),
            ("compare.gt-to-le", "a > b → a <= b"),
            ("compare.ge-to-gt", "a >= b → a > b"),
            ("compare.ge-to-lt", "a >= b → a < b"),
            ("compare.eq-to-ne", "a == b → a != b"),
            ("compare.ne-to-eq", "a != b → a == b"),
            ("condition.negate", "Generated methods: a condition → its opposite"),
            ("number.increment", "10 → 11, -10 → -11"),
            ("boolean.true-to-false", "true → false"),
            ("boolean.false-to-true", "false → true"),
            ("string.to-empty", "\"text\" → \"\""),
            ("string.empty-to-text", "\"\" → \"mutate.net\""),
            ("call.remove-void", "Removes the call of one of the project's methods that return nothing"),
        ]).Select(m => new MutatorDescriptor("bytecode." + m.Id, "bytecode", "Compiled classes: " + m.Description)),
    ];

    /// <summary>The folders with sources in other languages than Java: Maven's and Gradle's own places for them.</summary>
    public static IEnumerable<string> OtherSources(JavaProject project) => project.Sources
        .Where(s => Path.GetFileName(s) == "java")
        .SelectMany(s => s_languages.Skip(1).Select(l => Path.Combine(Path.GetDirectoryName(s)!, l)))
        .Except(project.Sources)
        .Where(Directory.Exists);

    /// <summary>The folders with the sources that annotation processors wrote.</summary>
    public static IEnumerable<string> GeneratedSources(string module) =>
        ((string[])["target/generated-sources", "build/generated/sources/annotationProcessor", "build/generated/source/kapt", "build/generated/ksp/main"])
            .Select(f => Path.Combine(module, f))
            .Where(Directory.Exists);

    /// <summary>
    /// Writes the classes that have mutants to <paramref name="classes"/>, which has mutate.net's own classes and those of
    /// the source mutants.
    /// </summary>
    /// <param name="module">The project's folder.</param>
    /// <param name="project">The project.</param>
    /// <param name="libraries">The jars of <see cref="Library"/>.</param>
    /// <param name="harness">The folder with MutateBytecode.java.</param>
    /// <param name="classes">The folder for the classes, first on the tests' classpath.</param>
    /// <param name="firstId">The first mutant's id.</param>
    /// <param name="filter">Which files and mutators take part.</param>
    /// <param name="cancellationToken">Stops the program.</param>
    /// <exception cref="InvalidOperationException">The program failed.</exception>
    public async Task<(IReadOnlyList<Mutant> Mutants, IReadOnlyList<string> Warnings)> PlaceAsync(
        string module, JavaProject project, IReadOnlyList<string> libraries, string harness, string classes, int firstId, MutationFilter filter, CancellationToken cancellationToken)
    {
        string request = Path.Combine(harness, "bytecode.txt");
        string answer = Path.Combine(harness, "bytecode-mutants.txt");
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        await File.WriteAllLinesAsync(
            request,
            [
                $"first\t{firstId.ToString(CultureInfo.InvariantCulture)}",
                $"out\t{classes}",
                $"answer\t{answer}",
                .. Mutators.Where(m => MutatorProfiles.IsEnabled(m, filter)).Select(m => $"on\t{m.Id}"),
                $"classes\t{classes}",
                .. project.Classes.Where(Directory.Exists).Select(c => $"classes\t{c}"),
                .. Sources(module, project, filter).Select(s =>
                {
                    files[s.Path] = s.File;
                    return $"source\t{s.Kind}\t{s.Path}\t{s.File}";
                }),
            ],
            cancellationToken).ConfigureAwait(false);
        ProcessResult result = await ProcessRunner.RunAsync(
            engine.JavaPath,
            ["-XX:+UseSerialGC", "-Duser.language=en", "-cp", string.Join(Path.PathSeparator, libraries), Path.Combine(harness, "MutateBytecode.java"), request],
            module,
            null,
            null,
            cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"The compiled classes could not be mutated: {TreeBuild.Tail(result.Output + result.Error)}");
        }

        string[][] lines = [.. (await File.ReadAllLinesAsync(answer, cancellationToken).ConfigureAwait(false)).Select(l => l.Split('\t'))];
        var texts = new Dictionary<string, SourceText>(StringComparer.Ordinal);
        return (
            [.. lines.Where(l => l[0] != "warning").Select(l => Read(l, texts.TryGetValue(l[2], out SourceText? known) ? known : texts[l[2]] = new SourceText(File.ReadAllText(files[l[2]]))))],
            [.. lines.Where(l => l[0] == "warning").Select(l => Unescape(l[1]))]);
    }

    private IEnumerable<(string Kind, string Path, string File)> Sources(string module, JavaProject project, MutationFilter filter)
    {
        Glob[] include = [.. filter.IncludeFiles.Select(p => new Glob(p))];
        Glob[] exclude = [.. filter.ExcludeFiles.Select(p => new Glob(p))];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string folder, bool written) in project.Sources.Where(Directory.Exists).Concat(OtherSources(project)).Select(f => (f, true)).Concat(GeneratedSources(module).Select(f => (f, false))))
        {
            foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f) is ".java" or ".kt" or ".scala" or ".groovy").Order(StringComparer.Ordinal))
            {
                string path = Path.GetRelativePath(module, file).Replace('\\', '/');
                if (seen.Add(path) && (include.Length == 0 || include.Any(g => g.IsMatch(path))) && !exclude.Any(g => g.IsMatch(path)))
                {
                    yield return (!written || Path.GetExtension(file) != ".java" ? "all" : mode == BytecodeMutationMode.All ? "both" : "generated", path, file);
                }
            }
        }
    }

    private static Mutant Read(string[] line, SourceText text)
    {
        int start = int.Parse(line[3], CultureInfo.InvariantCulture);
        int length = int.Parse(line[4], CultureInfo.InvariantCulture);
        (int startLine, int startColumn) = text.Position(start);
        (int endLine, int endColumn) = text.Position(start + length);
        return new Mutant
        {
            Id = int.Parse(line[0], CultureInfo.InvariantCulture),
            Key = MutantKeyBuilder.Create().Append(line[2]).Append(line[8]).Append(line[1]).Append(line[6]).Build(),
            MutatorId = line[1],
            Description = Unescape(line[7]),
            FilePath = line[2],
            Location = new SourceLocation(startLine, startColumn, endLine, endColumn, start, length),
            OriginalText = text.Text.Substring(start, length),
            ReplacementText = Unescape(line[6]),
            RunsOncePerProcess = line[5] == "1",
            Origin = "bytecode",
            Status = MutantStatus.Pending,
        };
    }

    /// <summary>Undoes the escapes of MutateBytecode.java, which keep a value in its field.</summary>
    internal static string Unescape(string text)
    {
        var result = new System.Text.StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            result.Append(text[i] != '\\' ? text[i] : text[++i] switch { 't' => '\t', 'r' => '\r', 'n' => '\n', char other => other });
        }

        return result.ToString();
    }

    private sealed class SourceText(string text)
    {
        private readonly int[] _lines = [0, .. Enumerable.Range(0, text.Length).Where(i => text[i] == '\n').Select(i => i + 1)];

        public string Text => text;

        public (int Line, int Column) Position(int offset)
        {
            int found = Array.BinarySearch(_lines, offset);
            int line = found >= 0 ? found : ~found - 1;
            return (line + 1, offset - _lines[line] + 1);
        }
    }
}
