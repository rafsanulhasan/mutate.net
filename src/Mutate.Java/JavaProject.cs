using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using MutateNet.Core;
using MutateNet.Tree;

namespace MutateNet.Java;

/// <summary>A built Java project: where its sources, classes and libraries are.</summary>
internal sealed record JavaProject
{
    /// <summary>The project's name in the reports.</summary>
    public required string Name { get; init; }

    /// <summary>The folders with production code.</summary>
    public required IReadOnlyList<string> Sources { get; init; }

    /// <summary>The folders with test code.</summary>
    public required IReadOnlyList<string> TestSources { get; init; }

    /// <summary>The folders with the compiled production code.</summary>
    public required IReadOnlyList<string> Classes { get; init; }

    /// <summary>The folders with the compiled tests.</summary>
    public required IReadOnlyList<string> TestClasses { get; init; }

    /// <summary>What the production code compiles against.</summary>
    public required IReadOnlyList<string> CompileClasspath { get; init; }

    /// <summary>What the tests run with.</summary>
    public required IReadOnlyList<string> TestClasspath { get; init; }

    /// <summary>The names of the test classes, as a regular expression; empty for all classes.</summary>
    public string TestClassPattern { get; init; } = "";
}

/// <summary>Builds a project with its own build tool, and finds the JUnit Platform parts it needs to run the tests.</summary>
internal sealed class JavaBuildTool(JavaEngine engine)
{
    /// <summary>Which classes Maven's Surefire takes for unit tests; others, such as *IT, are not run by <c>mvn test</c> either.</summary>
    internal const string SurefireClasses = @"^(.*[.$])?(Test[^.$]*|[^.$]*Tests?|[^.$]*TestCase)$";

    // For projects without the JUnit Platform: JUnit 4 and TestNG run on it through an engine.
    private const string Jupiter = "5.13.4";
    private const string TestNgEngine = "1.0.5";

    /// <summary>True when a file name is that of a project this module builds.</summary>
    public static bool IsProject(string name) => name is "pom.xml" or "build.gradle" or "build.gradle.kts";

    /// <summary>Compiles the project and its tests; <paramref name="work"/> is a folder for the files this needs.</summary>
    /// <exception cref="InvalidOperationException">The build failed.</exception>
    public async Task<JavaProject> BuildAsync(string manifest, string work, CancellationToken cancellationToken) =>
        Path.GetFileName(manifest) == "pom.xml"
            ? await MavenAsync(manifest, work, cancellationToken).ConfigureAwait(false)
            : await GradleAsync(manifest, work, cancellationToken).ConfigureAwait(false);

    private async Task<JavaProject> MavenAsync(string pom, string work, CancellationToken cancellationToken)
    {
        string module = Path.GetDirectoryName(pom)!;
        string root = ReactorRoot(module);
        MavenPom declared = MavenPom.Read(pom);
        string maven = Program("mvn", "mvnw", root) ?? throw new InvalidOperationException("Maven was not found. Put mvn on the PATH, or add the Maven wrapper (mvnw) to the project.");
        string classpath = Path.Combine(work, "classpath.txt");
        File.Delete(classpath);
        string[] one = root == module ? [] : ["-pl", Path.GetRelativePath(root, module).Replace('\\', '/'), "-am"];
        await RunAsync(
            maven,
            ["-q", "-B", "-f", Path.Combine(root, "pom.xml"), .. one, "test-compile", "org.apache.maven.plugins:maven-dependency-plugin:build-classpath", $"-Dmdep.outputFile={classpath}"],
            root,
            null,
            cancellationToken).ConfigureAwait(false);
        string target = Path.Combine(module, "target");
        string[] libraries = File.Exists(classpath)
            ? (await File.ReadAllTextAsync(classpath, cancellationToken).ConfigureAwait(false)).Trim().Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            : [];
        string classes = Path.Combine(target, "classes");
        string testClasses = Path.Combine(target, "test-classes");
        return new JavaProject
        {
            Name = declared.ArtifactId ?? Path.GetFileName(module),
            Sources = [Path.GetFullPath(declared.SourceDirectory ?? Path.Combine("src", "main", "java"), module)],
            TestSources = [Path.GetFullPath(declared.TestSourceDirectory ?? Path.Combine("src", "test", "java"), module)],
            Classes = [classes],
            TestClasses = [testClasses],
            CompileClasspath = libraries,
            TestClasspath = [testClasses, classes, .. libraries],
            TestClassPattern = SurefireClasses,
        };
    }

    /// <summary>The topmost pom.xml whose modules lead to this one.</summary>
    internal static string ReactorRoot(string module)
    {
        string root = module;
        while (Path.GetDirectoryName(root) is { } parent
            && FindParent(parent, root) is { } above)
        {
            root = above;
        }

        return root;

        static string? FindParent(string from, string child)
        {
            // A module can be more than one folder below the pom.xml that lists it.
            for (string? folder = from; folder is not null; folder = Path.GetDirectoryName(folder))
            {
                string pom = Path.Combine(folder, "pom.xml");
                if (File.Exists(pom))
                {
                    return MavenPom.Read(pom).Modules.Any(m => Path.GetFullPath(m, folder).TrimEnd(Path.DirectorySeparatorChar) is { } path && (path == child || path == Path.Combine(child, "pom.xml")))
                        ? folder
                        : null;
                }
            }

            return null;
        }
    }

    private async Task<JavaProject> GradleAsync(string script, string work, CancellationToken cancellationToken)
    {
        string module = Path.GetDirectoryName(script)!;
        string gradle = Program("gradle", "gradlew", module) ?? throw new InvalidOperationException("Gradle was not found. Put gradle on the PATH, or add the Gradle wrapper (gradlew) to the project.");
        Dictionary<string, List<string>> info = await GradleInfoAsync(gradle, module, work, [], cancellationToken).ConfigureAwait(false);
        return new JavaProject
        {
            Name = info["name"][0],
            Sources = Of("sources"),
            TestSources = Of("testSources"),
            Classes = Of("classes"),
            TestClasses = Of("testClasses"),
            CompileClasspath = Of("compile"),
            TestClasspath = Of("test"),
        };

        List<string> Of(string kind) => info.GetValueOrDefault(kind, []);
    }

    private static async Task<Dictionary<string, List<string>>> GradleInfoAsync(string gradle, string module, string work, IReadOnlyList<string> artifacts, CancellationToken cancellationToken)
    {
        await TreeResources.WriteAsync(typeof(JavaBuildTool).Assembly, ["mutate.init.gradle"], work, cancellationToken).ConfigureAwait(false);
        string answer = Path.Combine(work, "gradle.txt");
        File.Delete(answer);
        await RunAsync(
            gradle,
            ["-q", "--console=plain", "--no-configuration-cache", "--init-script", Path.Combine(work, "mutate.init.gradle"), "-p", module, "mutateNetInfo"],
            module,
            new Dictionary<string, string?> { ["MUTATE_PROJECT"] = module, ["MUTATE_INFO"] = answer, ["MUTATE_ARTIFACTS"] = string.Join(',', artifacts) },
            cancellationToken).ConfigureAwait(false);
        return File.Exists(answer)
            ? (await File.ReadAllLinesAsync(answer, cancellationToken).ConfigureAwait(false)).Select(l => l.Split('\t', 2)).GroupBy(l => l[0], l => l[1], StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal)
            : throw new InvalidOperationException($"{module} is not a Java project: the Gradle plugin 'java' is not applied to it.");
    }

    /// <summary>
    /// The jars the tests need to run on the JUnit Platform that the project does not have itself: Maven and Gradle add
    /// them on their own too.
    /// </summary>
    public async Task<IReadOnlyList<string>> PlatformAsync(string manifest, JavaProject project, string work, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> artifacts = MissingArtifacts(project.TestClasspath);
        if (artifacts.Count == 0)
        {
            return [];
        }

        // The project's own versions come first.
        HashSet<string> present = [.. project.TestClasspath.Select(ArtifactOf)];
        return [.. (await ResolveAsync(manifest, "platform", artifacts, work, cancellationToken).ConfigureAwait(false)).Where(j => !present.Contains(ArtifactOf(j)))];
    }

    /// <summary>
    /// The jars of some artifacts, given as group:name:version, and of what they need, from the project's own
    /// repositories. They are resolved once and remembered in <paramref name="work"/> under <paramref name="name"/>.
    /// </summary>
    public async Task<IReadOnlyList<string>> ResolveAsync(string manifest, string name, IReadOnlyList<string> artifacts, string work, CancellationToken cancellationToken)
    {
        string known = Path.Combine(work, name + ".txt");
        string key = string.Join(',', artifacts);
        if (File.Exists(known) && await File.ReadAllLinesAsync(known, cancellationToken).ConfigureAwait(false) is [string first, .. string[] jars] && first == key && jars.All(File.Exists))
        {
            return jars;
        }

        string module = Path.GetDirectoryName(manifest)!;
        IReadOnlyList<string> resolved;
        if (Path.GetFileName(manifest) == "pom.xml")
        {
            string folder = Path.Combine(work, name);
            string classpath = Path.Combine(folder, "classpath.txt");
            Directory.CreateDirectory(folder);
            File.Delete(classpath);
            string pom = Path.Combine(folder, "pom.xml");
            await File.WriteAllTextAsync(pom, PlatformPom(artifacts), cancellationToken).ConfigureAwait(false);
            string root = ReactorRoot(module);
            await RunAsync(Program("mvn", "mvnw", root)!, ["-q", "-B", "-f", pom, "org.apache.maven.plugins:maven-dependency-plugin:build-classpath", $"-Dmdep.outputFile={classpath}"], root, null, cancellationToken).ConfigureAwait(false);
            resolved = (await File.ReadAllTextAsync(classpath, cancellationToken).ConfigureAwait(false)).Trim().Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        }
        else
        {
            resolved = (await GradleInfoAsync(Program("gradle", "gradlew", module)!, module, work, artifacts, cancellationToken).ConfigureAwait(false)).GetValueOrDefault("extra", []);
        }

        await File.WriteAllLinesAsync(known, [key, .. resolved], cancellationToken).ConfigureAwait(false);
        return resolved;
    }

    /// <summary>The artifacts, as group:name:version, that a test classpath lacks to run on the JUnit Platform.</summary>
    internal static IReadOnlyList<string> MissingArtifacts(IReadOnlyList<string> classpath)
    {
        var versions = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string jar in classpath)
        {
            string name = Path.GetFileNameWithoutExtension(jar);
            string artifact = ArtifactOf(jar);
            versions.TryAdd(artifact, name.Length > artifact.Length ? name[(artifact.Length + 1)..] : "");
        }

        var missing = new List<string>();
        string? jupiter = versions.GetValueOrDefault("junit-jupiter-engine") ?? versions.GetValueOrDefault("junit-jupiter-api");
        string platform = versions.GetValueOrDefault("junit-platform-engine") ?? PlatformOf(jupiter ?? Jupiter);
        if (jupiter is not null)
        {
            if (!versions.ContainsKey("junit-jupiter-engine"))
            {
                missing.Add($"org.junit.jupiter:junit-jupiter-engine:{jupiter}");
            }
        }
        else if (!versions.ContainsKey("junit-platform-engine"))
        {
            if (versions.ContainsKey("junit") || versions.ContainsKey("junit-dep"))
            {
                missing.Add($"org.junit.vintage:junit-vintage-engine:{Jupiter}");
            }

            if (versions.ContainsKey("testng"))
            {
                missing.Add($"org.junit.support:testng-engine:{TestNgEngine}");
            }

            if (missing.Count == 0)
            {
                throw new InvalidOperationException("The project has no JUnit 5, JUnit 4 or TestNG among its test dependencies.");
            }
        }

        if (!versions.ContainsKey("junit-platform-launcher"))
        {
            // Named too, since an engine can ask for an older one.
            missing.Add($"org.junit.platform:junit-platform-engine:{platform}");
            missing.Add($"org.junit.platform:junit-platform-launcher:{platform}");
        }

        return missing;
    }

    /// <summary>JUnit Platform 1.x goes with Jupiter 5.x; from 6 on the numbers are the same.</summary>
    internal static string PlatformOf(string jupiter) => jupiter.StartsWith("5.", StringComparison.Ordinal) ? "1." + jupiter[2..] : jupiter;

    /// <summary>The name of a jar without its version: <c>junit-platform-engine</c> for <c>junit-platform-engine-1.11.4.jar</c>.</summary>
    internal static string ArtifactOf(string jar)
    {
        string name = Path.GetFileNameWithoutExtension(jar);
        for (int dash = name.IndexOf('-'); dash >= 0 && dash + 1 < name.Length; dash = name.IndexOf('-', dash + 1))
        {
            if (char.IsAsciiDigit(name[dash + 1]))
            {
                return name[..dash];
            }
        }

        return name;
    }

    private static string PlatformPom(IEnumerable<string> artifacts)
    {
        XNamespace ns = "http://maven.apache.org/POM/4.0.0";
        return new XDocument(new XElement(
            ns + "project",
            new XElement(ns + "modelVersion", "4.0.0"),
            new XElement(ns + "groupId", "net.mutate"),
            new XElement(ns + "artifactId", "junit-platform"),
            new XElement(ns + "version", "1"),
            new XElement(ns + "dependencies", artifacts.Select(a => a.Split(':')).Select(a => new XElement(
                ns + "dependency", new XElement(ns + "groupId", a[0]), new XElement(ns + "artifactId", a[1]), new XElement(ns + "version", a[2])))))).ToString();
    }

    /// <summary>The project's own wrapper, in <paramref name="from"/> or a folder above it, else the program on the PATH.</summary>
    private string? Program(string program, string wrapper, string from)
    {
        string name = OperatingSystem.IsWindows() ? wrapper + (wrapper == "mvnw" ? ".cmd" : ".bat") : wrapper;
        for (string? folder = from; folder is not null; folder = Path.GetDirectoryName(folder))
        {
            string path = Path.Combine(folder, name);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return ToolPath.Find(program, null, engine.Variable);
    }

    private static async Task RunAsync(string program, IReadOnlyList<string> arguments, string directory, IReadOnlyDictionary<string, string?>? environment, CancellationToken cancellationToken)
    {
        // A wrapper checked out without its execute bit still runs with sh.
        bool script = !OperatingSystem.IsWindows() && Path.GetFileName(program) is "mvnw" or "gradlew";
        ProcessResult result = await ProcessRunner.RunAsync(
            script ? "/bin/sh" : program, script ? [program, .. arguments] : arguments, directory, environment, null, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(string.Create(
                CultureInfo.InvariantCulture, $"{Path.GetFileName(program)} could not build the project and its tests (exit code {result.ExitCode}):{Environment.NewLine}{TreeBuild.Tail(result.Output + result.Error)}"));
        }
    }
}

/// <summary>What mutate.net reads from a pom.xml.</summary>
internal sealed record MavenPom(string? ArtifactId, IReadOnlyList<string> Modules, string? SourceDirectory, string? TestSourceDirectory)
{
    public static MavenPom Read(string path)
    {
        XElement project;
        try
        {
            project = XDocument.Load(path).Root!;
        }
        catch (XmlException ex)
        {
            throw new InvalidOperationException($"{path}: {ex.Message}", ex);
        }

        XElement? build = Child(project, "build");
        return new MavenPom(
            Child(project, "artifactId")?.Value.Trim(),
            [
                .. project.Descendants().Where(e => e.Name.LocalName == "module" && e.Parent!.Name.LocalName == "modules").Select(e => e.Value.Trim()),
            ],
            Folder(Child(build, "sourceDirectory")),
            Folder(Child(build, "testSourceDirectory")));

        static XElement? Child(XElement? of, string name) => of?.Elements().FirstOrDefault(e => e.Name.LocalName == name);
        static string? Folder(XElement? element) => element?.Value.Trim().Replace("${project.basedir}/", "", StringComparison.Ordinal).Replace("${basedir}/", "", StringComparison.Ordinal);
    }
}
