using System.Globalization;
using MutateNet.Core;
using MutateNet.Tree;

namespace MutateNet.Java;

/// <summary>
/// The Java language module: a Maven or Gradle project. Its own build tool compiles it and its tests once. The engine
/// then writes every mutant behind <c>mutatenet.Switch.on(id)</c> into copies of the sources, and one warm compiler
/// compiles those into a folder that comes first on the tests' classpath; mutants that do not compile are left out and
/// marked compile errors. The project's own files are not touched. The artifact is the folder with the classes.
/// </summary>
public sealed class JavaLanguageModule(JavaEngine engine) : ILanguageModule
{
    private IReadOnlyList<MutatorDescriptor>? _mutators;

    /// <summary>The project file names that mark a Java project, in the order they are looked for.</summary>
    public static IReadOnlyList<string> ProjectFileNames { get; } = ["pom.xml", "build.gradle", "build.gradle.kts"];

    /// <inheritdoc />
    public string Language => "java";

    /// <summary>The engine and JDK this module runs.</summary>
    public JavaEngine Engine => engine;

    /// <summary>Which code is mutated in the compiled classes.</summary>
    public BytecodeMutationMode Bytecode { get; init; } = BytecodeMutationMode.Off;

    /// <summary>What <see cref="JavaTestRunner"/> needs from the last build.</summary>
    public JavaTestSetup? Tests { get; private set; }

    /// <summary>What <see cref="JavaCodeCoverage"/> needs from the last build.</summary>
    public JavaCoverageSetup? CoverageSetup { get; private set; }

    /// <inheritdoc />
    public IReadOnlyList<MutatorDescriptor> Mutators => _mutators ??= [.. engine.Core.Mutators("java"), .. JavaBytecode.Mutators];

    /// <summary>True when <paramref name="projectPath"/> names a pom.xml, build.gradle or build.gradle.kts.</summary>
    public static bool IsProject(string projectPath) => ProjectFileNames.Contains(Path.GetFileName(projectPath), StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public async Task<MutationBuildResult> BuildAsync(MutationBuildRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string manifest = Path.GetFullPath(request.ProjectPath);
        if (!IsProject(manifest))
        {
            manifest = ProjectFileNames.Select(n => Path.Combine(manifest, n)).FirstOrDefault(File.Exists) ?? Path.Combine(manifest, ProjectFileNames[0]);
        }

        string root = Path.GetDirectoryName(manifest)!;
        string work = Path.Combine(Path.GetFullPath(request.OutputDirectory), "java");
        var timings = new PhaseTimings();
        TestWorker? compiler = null;
        try
        {
            Directory.CreateDirectory(work);
            var tool = new JavaBuildTool(engine);
            JavaProject project;
            using (timings.Measure("build"))
            {
                project = await tool.BuildAsync(manifest, work, cancellationToken).ConfigureAwait(false);
            }

            IReadOnlyList<string> platform;
            IReadOnlyList<string> library = [];
            string harness = Path.Combine(work, "harness");
            using (timings.Measure("prepare"))
            {
                platform = await tool.PlatformAsync(manifest, project, work, cancellationToken).ConfigureAwait(false);
                if (Bytecode != BytecodeMutationMode.Off)
                {
                    library = await tool.ResolveAsync(manifest, "bytecode", [JavaBytecode.Library], work, cancellationToken).ConfigureAwait(false);
                }

                await TreeResources.WriteAsync(typeof(JavaLanguageModule).Assembly, ["Switch.java", "Bytecode.java", "MutateBytecode.java", "MutateCompiler.java", "MutateRunner.java"], harness, cancellationToken).ConfigureAwait(false);
                compiler = TestWorker.Start(engine.JavaPath, ["-XX:+UseSerialGC", "-Duser.language=en", Path.Combine(harness, "MutateCompiler.java")], root, new Dictionary<string, string?>());
            }

            int version = await compiler.ReadAsync(cancellationToken).ConfigureAwait(false) switch
            {
                { } ready when ready.StartsWith("ready ", StringComparison.Ordinal) => (int)double.Parse(ready["ready ".Length..], CultureInfo.InvariantCulture),
                "none" => throw new InvalidOperationException($"{engine.JavaPath} belongs to a JRE, which has no compiler. Point JAVA_HOME or {JavaEngine.JavaVariable} at a JDK."),
                _ => throw new InvalidOperationException($"{engine.JavaPath} could not start the compiler (mutate.net needs a JDK, version 11 or later): {TreeBuild.Tail(compiler.Log)}"),
            };

            ClassVersion target = ClassVersion.Of(project.Classes) ?? new ClassVersion(version, false);
            string sources = Path.Combine(work, "src");
            string classes = Path.Combine(work, "classes");
            if (Directory.Exists(sources))
            {
                Directory.Delete(sources, recursive: true);
            }

            string[] roots = [.. project.Sources.Where(Directory.Exists).Select(s => Path.GetRelativePath(root, s).Replace('\\', '/'))];
            if (roots.Length == 0 && (Bytecode == BytecodeMutationMode.Off || !JavaBytecode.OtherSources(project).Any()))
            {
                return TreeBuild.Failed(Language, manifest, timings, [$"{string.Join(", ", project.Sources)} does not exist: there is no code to mutate."]);
            }

            var what = new TreeInstrumentation(Language, root, sources, roots, request.Filter);
            TreeOutput output = await TreeBuild.RunAsync(
                (skip, token) => roots.Length == 0 || Bytecode == BytecodeMutationMode.All ? Task.FromResult(new TreeOutput([], [], [], new Dictionary<string, IReadOnlyList<PlacedMutant>>())) : engine.Core.InstrumentAsync(what, skip, token),
                sources,
                (placed, token) => CompileAsync(
                    compiler,
                    sources,
                    Path.Combine(work, "compile.txt"),
                    classes,
                    [
                        .. Options(version, target, [.. project.Classes, .. project.CompileClasspath], work),
                        Path.Combine(harness, "Switch.java"),
                        .. Bytecode == BytecodeMutationMode.Off ? (string[])[] : [Path.Combine(harness, "Bytecode.java")],
                        .. placed.Placed.Keys.Select(f => Path.Combine(sources, f)),
                    ],
                    token),
                timings,
                cancellationToken).ConfigureAwait(false);
            if (output.Errors.Count > 0)
            {
                return TreeBuild.Failed(Language, manifest, timings, output.Errors);
            }

            if (Bytecode != BytecodeMutationMode.Off)
            {
                using (timings.Measure("bytecode"))
                {
                    int first = output.Mutants.Select(m => m.Id).DefaultIfEmpty(0).Max() + 1;
                    (IReadOnlyList<Mutant> mutants, IReadOnlyList<string> warnings) = await new JavaBytecode(engine, Bytecode)
                        .PlaceAsync(root, project, library, harness, classes, first, request.Filter, cancellationToken).ConfigureAwait(false);
                    output = output with { Mutants = [.. output.Mutants, .. mutants], Warnings = [.. output.Warnings, .. warnings] };
                }
            }

            string runner = Path.Combine(harness, "classes");
            CoverageSetup = new JavaCoverageSetup(manifest, roots, project.Classes, [runner, .. project.TestClasspath, .. platform, classes]);
            string[] classpath = [runner, classes, .. project.TestClasspath, .. platform];
            CompileOutcome compiled = await CompileAsync(
                compiler, harness, Path.Combine(harness, "compile.txt"), runner, ["-cp", string.Join(Path.PathSeparator, classpath), "-proc:none", "-nowarn", Path.Combine(harness, "MutateRunner.java")], cancellationToken).ConfigureAwait(false);
            if (!compiled.Succeeded)
            {
                return TreeBuild.Failed(Language, manifest, timings, ["mutate.net's test runner does not compile against the project's JUnit:", .. compiled.Errors.Select(e => e.ToString())]);
            }

            Tests = new JavaTestSetup(root, classpath, project.TestClasses, project.TestSources, project.TestClassPattern, output.Mutants.Select(m => m.Id).DefaultIfEmpty(0).Max(), target.Preview);
            return new MutationBuildResult
            {
                ProjectName = project.Name,
                ProjectPath = manifest,
                Language = Language,
                Mutants = output.Mutants,
                Warnings = output.Warnings,
                ArtifactPath = classes,
                Timings = timings,
            };
        }
        catch (InvalidOperationException ex)
        {
            return TreeBuild.Failed(Language, manifest, timings, [ex.Message]);
        }
        catch (TreeRunFailedException ex)
        {
            return TreeBuild.Failed(Language, manifest, timings, [ex.Message]);
        }
        finally
        {
            if (compiler is not null)
            {
                await compiler.StopAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>The options of javac for the instrumented sources: the project's class file version, with its annotation processors.</summary>
    internal static IReadOnlyList<string> Options(int version, ClassVersion target, IReadOnlyList<string> classpath, string work)
    {
        string none = Path.Combine(work, "none");
        string generated = Path.Combine(work, "generated");
        Directory.CreateDirectory(none);
        Directory.CreateDirectory(generated);
        string release = target.Java.ToString(CultureInfo.InvariantCulture);
        return
        [
            "-cp", string.Join(Path.PathSeparator, classpath),
            // Only the instrumented files: everything else is there as classes.
            "-sourcepath", none,
            "-s", generated,
            "-source", release,
            "-target", release,
            "-encoding", "UTF-8",
            "-g",
            "-parameters",
            "-nowarn",
            "-Xlint:none",
            "-Xmaxerrs", "100000",
            // The default from Java 23 on is to run no annotation processors.
            .. version >= 21 ? (string[])["-proc:full"] : [],
            .. target.Preview ? (string[])["--enable-preview"] : [],
        ];
    }

    private static async Task<CompileOutcome> CompileAsync(TestWorker compiler, string root, string request, string classes, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        if (Directory.Exists(classes))
        {
            Directory.Delete(classes, recursive: true);
        }

        Directory.CreateDirectory(classes);
        await File.WriteAllLinesAsync(request, ["-d", classes, .. arguments], cancellationToken).ConfigureAwait(false);
        string? answer = await compiler.SendAsync(request, cancellationToken).ConfigureAwait(false) ? await compiler.ReadAsync(cancellationToken).ConfigureAwait(false) : null;
        return answer switch
        {
            "ok" => CompileOutcome.Success,
            null => new CompileOutcome(false, [], $"The compiler stopped: {compiler.Log}"),
            _ => new CompileOutcome(false, [.. (await File.ReadAllLinesAsync(answer, cancellationToken).ConfigureAwait(false)).Select(l => ParseError(l, root))], ""),
        };
    }

    private static SourceError ParseError(string line, string root)
    {
        string[] parts = line.Split('\t', 4);
        string file = parts[0].Length == 0 ? "" : Path.GetRelativePath(root, parts[0]).Replace('\\', '/');
        return new SourceError(file, int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture), parts[3]);
    }
}

/// <summary>What the tests of a built Java project run with.</summary>
/// <param name="Directory">The project's folder; the tests run there.</param>
/// <param name="Classpath">The classpath, mutate.net's runner and the instrumented classes first.</param>
/// <param name="TestClasses">The folders with the compiled tests.</param>
/// <param name="TestSources">The folders with the tests' sources.</param>
/// <param name="TestClassPattern">The names of the test classes, as a regular expression; empty for all classes.</param>
/// <param name="MutantCount">The highest mutant id.</param>
/// <param name="Preview">Whether the classes use preview features.</param>
public sealed record JavaTestSetup(
    string Directory,
    IReadOnlyList<string> Classpath,
    IReadOnlyList<string> TestClasses,
    IReadOnlyList<string> TestSources,
    string TestClassPattern,
    int MutantCount,
    bool Preview);

/// <summary>Where the original code of a built Java project is.</summary>
/// <param name="Manifest">The pom.xml or build.gradle.</param>
/// <param name="Sources">The folders with production code, relative to the project.</param>
/// <param name="Classes">The folders with its compiled classes, without mutants.</param>
/// <param name="Classpath">The classpath to run the tests over them: the instrumented classes come last, for the parts of mutate.net in them.</param>
public sealed record JavaCoverageSetup(string Manifest, IReadOnlyList<string> Sources, IReadOnlyList<string> Classes, IReadOnlyList<string> Classpath);

/// <summary>The Java version a class file was compiled for.</summary>
/// <param name="Java">The version: 8, 17, 21.</param>
/// <param name="Preview">Whether it uses preview features.</param>
internal sealed record ClassVersion(int Java, bool Preview)
{
    /// <summary>The version of the first class in the folders; null when there is none.</summary>
    public static ClassVersion? Of(IEnumerable<string> folders)
    {
        string? file = folders.Where(Directory.Exists)
            .SelectMany(f => Directory.EnumerateFiles(f, "*.class", SearchOption.AllDirectories))
            .FirstOrDefault(f => Path.GetFileName(f) != "module-info.class");
        if (file is null)
        {
            return null;
        }

        Span<byte> header = stackalloc byte[8];
        using FileStream stream = File.OpenRead(file);
        return stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length
            ? null
            : new ClassVersion((header[6] << 8) + header[7] - 44, header[4] == 0xFF && header[5] == 0xFF);
    }
}
