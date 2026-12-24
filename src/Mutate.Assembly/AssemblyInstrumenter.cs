using System.Text;
using System.Text.RegularExpressions;
using MutateNet.Core;
using MutateNet.Tree;

namespace MutateNet.Assembly;

/// <summary>What to instrument.</summary>
/// <param name="Root">The project's folder; file paths and globs are relative to it.</param>
/// <param name="OutputDirectory">Where the instrumented files go, at the same relative paths.</param>
/// <param name="Filter">Which files and mutators take part.</param>
/// <param name="Processor">What CMake calls the processor the build is for (<c>x86_64</c>, <c>aarch64</c>).</param>
/// <param name="Format">The object format of the build.</param>
public sealed record AssemblyInstrumentation(string Root, string OutputDirectory, MutationFilter Filter, string Processor, ObjectFormat Format);

/// <summary>Finds the mutants of a project's hand-written assembly files and writes them all into the files.</summary>
public static partial class AssemblyInstrumenter
{
    private static readonly string[] s_extensions = [".s", ".sx", ".asm", ".nasm"];
    private static readonly string[] s_included = [".inc", ".mac"];
    private static readonly HashSet<string> s_skippedFolders = [".git", ".mutate", ".gradle", ".idea", ".vs", ".vscode", "node_modules"];

    // The files the C and C++ engine leaves out too: tests, other people's code and builds.
    private static readonly Glob[] s_excluded =
    [
        .. ((string[])
        [
            "**/test/**", "**/tests/**", "**/testing/**", "**/*_test.*", "**/*_tests.*", "**/*_unittest.*", "**/test_*.*", "**/*Test.*", "**/*Tests.*", "**/third_party/**", "**/thirdparty/**",
            "**/3rdparty/**", "**/external/**", "**/extern/**", "**/vendor/**", "**/_deps/**", "**/build/**", "**/cmake-build-*/**", "**/CMakeFiles/**", "**/examples/**", "**/benchmark/**", "**/benchmarks/**",
        ]).Select(p => new Glob(p)),
    ];

    /// <summary>Whether a file holds assembly code, or something such code includes.</summary>
    public static bool IsCode(string path) =>
        Path.GetExtension(path) is { Length: > 0 } extension && (s_extensions.Contains(extension, StringComparer.OrdinalIgnoreCase) || s_included.Contains(extension, StringComparer.OrdinalIgnoreCase));

    /// <summary>Finds and places the mutants.</summary>
    /// <param name="what">The project.</param>
    /// <param name="firstId">The id of the first mutant.</param>
    /// <param name="skip">Mutants to leave out of the files.</param>
    public static TreeOutput Instrument(AssemblyInstrumentation what, int firstId, IReadOnlySet<int> skip)
    {
        ArgumentNullException.ThrowIfNull(what);
        ArgumentNullException.ThrowIfNull(skip);
        var mutants = new List<Mutant>();
        var warnings = new List<string>();
        var placed = new Dictionary<string, IReadOnlyList<PlacedMutant>>(StringComparer.Ordinal);
        string[] files = [.. FindFiles(what)];
        if (files.Length == 0)
        {
            return new TreeOutput([], [], [], placed);
        }

        if (ReadProcessor(what.Processor) is not { } processor)
        {
            return new TreeOutput([], [], [$"Assembly code for {what.Processor} is not mutated: mutate.net knows x86-64 and AArch64."], placed);
        }

        foreach (string file in files)
        {
            string text;
            try
            {
                text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(File.ReadAllBytes(Path.Combine(what.Root, file)));
            }
            catch (DecoderFallbackException)
            {
                warnings.Add($"{file} is not UTF-8 text and is not mutated.");
                continue;
            }

            text = text.TrimStart('\ufeff');
            if (AssemblySyntax.IsMasm(text))
            {
                warnings.Add($"{file} is written for Microsoft's assembler and is not mutated: mutate.net knows the GNU assembler and NASM.");
                continue;
            }

            // The extension's case counts: the C preprocessor reads .S and not .s.
            var target = new AssemblyTarget(processor, what.Format, AssemblySyntax.IsNasm(text), Path.GetExtension(file) is ".S" or ".sx");
            if (target.Nasm && processor != Processor.X64)
            {
                continue; // NASM is for x64 only, so this build does not use the file
            }

            if (!target.Nasm && what.Format == ObjectFormat.Coff)
            {
                warnings.Add($"{file} is not mutated: on Windows, mutate.net knows NASM only.");
                continue;
            }

            IReadOnlyList<Statement> code = AssemblySyntax.Read(text, target);
            AssemblyMutation[] mutations =
            [
                .. Enumerable.Range(0, code.Count).SelectMany(i => AssemblyMutators.Find(code, i, processor)
                    .Where(c => !what.Filter.ExcludeMutators.Any(p => AssemblyMutators.Matches(p, c.MutatorId)))
                    .Select(c => new AssemblyMutation(i, c))),
            ];
            if (mutations.Length == 0)
            {
                continue;
            }

            Mutant[] found = Describe(file, text, code, mutations, firstId + mutants.Count, target);
            mutants.AddRange(found);
            PlacedFile written = AssemblyPlacer.Place(text, code, [.. found.Zip(mutations, (m, change) => (m.Id, change)).Where(m => !skip.Contains(m.Id))], target);
            Write(Path.Combine(what.OutputDirectory, file), written.Text);
            placed[file] = written.Placed;
        }

        return new TreeOutput(mutants, [], warnings, placed);
    }

    /// <summary>
    /// Sorts out mutants the build did not assemble. A file that no object holds belongs to another processor or option:
    /// its mutants go. In a file that was used, code left out by an <c>#if</c> stays in the report as ignored.
    /// </summary>
    /// <param name="mutants">The assembly mutants.</param>
    /// <param name="build">The build's folder.</param>
    /// <returns>The mutants that stay, and the files that are not part of the build.</returns>
    public static (IReadOnlyList<Mutant> Mutants, IReadOnlyList<string> UnusedFiles) KeepAssembled(IReadOnlyList<Mutant> mutants, string build)
    {
        ArgumentNullException.ThrowIfNull(mutants);
        if (mutants.Count == 0)
        {
            return (mutants, []);
        }

        var assembled = new HashSet<int>();
        foreach (string file in Directory.EnumerateFiles(build, "*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f) is ".o" or ".obj"))
        {
            foreach (Match mark in MarkPattern().Matches(Encoding.Latin1.GetString(File.ReadAllBytes(file))))
            {
                assembled.UnionWith(mark.Groups["ids"].Value.Split(',').Select(id => int.Parse(id, System.Globalization.CultureInfo.InvariantCulture)));
            }
        }

        var kept = new List<Mutant>();
        var unused = new List<string>();
        foreach (IGrouping<string, Mutant> file in mutants.GroupBy(m => m.FilePath, StringComparer.Ordinal))
        {
            // One whose mutants all failed to assemble was used.
            if (!file.Any(m => assembled.Contains(m.Id) || m.Status == MutantStatus.CompileError))
            {
                unused.Add(file.Key);
                continue;
            }

            foreach (Mutant mutant in file)
            {
                if (mutant.Status == MutantStatus.Pending && !assembled.Contains(mutant.Id))
                {
                    mutant.Status = MutantStatus.Ignored;
                    mutant.StatusReason = "This build does not assemble the code: an #if or %if leaves it out.";
                }

                kept.Add(mutant);
            }
        }

        return (kept, unused);
    }

    private static Processor? ReadProcessor(string name) => name.ToUpperInvariant() switch
    {
        "X86_64" or "AMD64" or "X64" => Processor.X64,
        "AARCH64" or "ARM64" => Processor.Arm64,
        _ => null,
    };

    private static IEnumerable<string> FindFiles(AssemblyInstrumentation what)
    {
        Glob[] include = [.. what.Filter.IncludeFiles.Select(p => new Glob(p))];
        Glob[] exclude = [.. what.Filter.ExcludeFiles.Select(p => new Glob(p))];
        return Files(what.Root)
            .Where(f => s_extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Select(f => Path.GetRelativePath(what.Root, f).Replace('\\', '/'))
            .Where(f => (include.Length == 0 || include.Any(g => g.IsMatch(f))) && !s_excluded.Any(g => g.IsMatch(f)) && !exclude.Any(g => g.IsMatch(f)))
            .Order(StringComparer.Ordinal);
    }

    private static IEnumerable<string> Files(string folder) =>
        Directory.EnumerateFiles(folder).Concat(Directory.EnumerateDirectories(folder)
            .Where(d => !s_skippedFolders.Contains(Path.GetFileName(d)) && new DirectoryInfo(d).LinkTarget is null && !File.Exists(Path.Combine(d, "CMakeCache.txt")))
            .SelectMany(Files));

    private static Mutant[] Describe(string file, string text, IReadOnlyList<Statement> code, AssemblyMutation[] mutations, int firstId, AssemblyTarget target)
    {
        int[] lines = [0, .. Enumerable.Range(0, text.Length).Where(i => text[i] == '\n').Select(i => i + 1)];

        // A mutant keeps its key while its function stays the same, and what the file defines outside of functions.
        string shared = ResultCache.HashText(string.Join('\n', code.Where(s => s.Mnemonic.Length == 0 || !s.Open).Select(s => s.Text)));
        var functions = new List<(int First, string Name)> { (0, "") };
        for (int i = 0; i < code.Count; i++)
        {
            if (code[i].Labels.FirstOrDefault(l => AssemblyPlacer.IsFunction(l, target)) is { } name)
            {
                functions.Add((i, name));
            }
        }

        string[] bodies =
        [
            .. functions.Select((f, i) => string.Join('\n', code.Skip(f.First).Take((i + 1 < functions.Count ? functions[i + 1].First : code.Count) - f.First)
                .Select(s => string.Join(':', [.. s.Labels, s.Text])))),
        ];
        var result = new Mutant[mutations.Length];
        for (int i = 0; i < mutations.Length; i++)
        {
            (int at, Change change) = mutations[i];
            Statement s = code[at];
            int function = functions.FindLastIndex(f => f.First <= at);
            (int line, int column) = Position(s.Start);
            (int endLine, int endColumn) = Position(s.End);
            result[i] = new Mutant
            {
                Id = firstId + i,
                Key = MutantKeyBuilder.Create().Append(file).Append(functions[function].Name).Append(bodies[function]).Append(shared)
                    .Append(change.MutatorId).Append(change.Text).Append(at - functions[function].First).Build(),
                MutatorId = change.MutatorId,
                Description = AssemblyMutators.All.First(m => m.Id == change.MutatorId).Description,
                FilePath = file,
                Location = new SourceLocation(line, column, endLine, endColumn, s.Start, s.End - s.Start),
                OriginalText = s.Text,
                ReplacementText = change.Text,
                Status = MutantStatus.Pending,
            };
        }

        return result;

        (int Line, int Column) Position(int offset)
        {
            int found = Array.BinarySearch(lines, offset);
            int line = found >= 0 ? found : ~found - 1;
            return (line + 1, offset - lines[line] + 1);
        }
    }

    /// <summary>Writes a file unless it is the same: then it keeps its time, and is not assembled again.</summary>
    private static void Write(string path, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }
    }

    [GeneratedRegex(@"mutate\.net:asm:(?<ids>\d+(?:,\d+)*);")]
    private static partial Regex MarkPattern();
}
