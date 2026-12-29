using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using MutateNet.Core;
using MutateNet.Tree;

namespace MutateNet.Java;

/// <summary>
/// Measures the code coverage of a built Java project with JaCoCo: one run of all its tests over its own classes, without
/// mutants. JaCoCo comes from the project's own repositories, once. The figures are those of its reports.
/// </summary>
public static class JavaCodeCoverage
{
    /// <summary>The version of JaCoCo.</summary>
    internal const string Version = "0.8.16";

    private const string Agent = "jacocoagent.jar";

    /// <summary>Runs the tests and reads what they covered.</summary>
    /// <param name="engine">The engine and the JDK.</param>
    /// <param name="setup">What <see cref="JavaLanguageModule"/> built.</param>
    /// <param name="tests">How the tests run.</param>
    /// <param name="filter">The files to report.</param>
    /// <param name="testFilter">The tests to run; null for all.</param>
    /// <param name="work">A folder for its files.</param>
    /// <param name="tools">A folder for what is kept for the next run.</param>
    /// <param name="cancellationToken">Stops the tests.</param>
    public static async Task<CodeCoverage> MeasureAsync(
        JavaEngine engine, JavaCoverageSetup setup, JavaTestSetup tests, MutationFilter filter, TestFilter? testFilter, string work, string tools, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(tests);
        await OffContext.Leave();
        Directory.CreateDirectory(work);
        IReadOnlyList<string> jars = await new JavaBuildTool(engine)
            .ResolveAsync(setup.Manifest, "jacoco", [$"org.jacoco:org.jacoco.agent:{Version}", $"org.jacoco:org.jacoco.cli:{Version}"], tools, cancellationToken);

        // The agent is a file inside its jar.
        string agent = Path.Combine(work, Agent);
        await using (System.IO.Compression.ZipArchive archive = await System.IO.Compression.ZipFile.OpenReadAsync(
            jars.ToDictionary(JavaBuildTool.ArtifactOf)["org.jacoco.agent"], cancellationToken))
        {
            await using Stream from = await archive.GetEntry(Agent)!.OpenAsync(cancellationToken);
            await using FileStream to = File.Create(agent);
            await from.CopyToAsync(to, cancellationToken);
        }

        string classpath = Path.Combine(work, "classpath.args");
        string counts = Path.Combine(work, "jacoco.exec");
        string report = Path.Combine(work, "jacoco.xml");
        JavaTestRunner.WriteClasspath(classpath, setup.Classpath);
        string[] java =
        [
            "-XX:+UseSerialGC", "-XX:TieredStopAtLevel=1", "-ea", $"-Dbasedir={tests.Directory}", .. tests.Preview ? (string[])["--enable-preview"] : [], "@" + classpath,
        ];
        string[] folders = [tests.TestClassPattern, .. tests.TestClasses.Where(Directory.Exists)];
        string chosen = "";
        if (testFilter is not null)
        {
            string list = Path.Combine(work, "all-tests.txt");
            chosen = Path.Combine(work, "tests.txt");
            Succeeded(await RunAsync([.. java, "MutateRunner", "list", list, .. folders]), "Listing the tests");
            await File.WriteAllLinesAsync(
                chosen,
                (await File.ReadAllLinesAsync(list, cancellationToken)).Select(l => l.Split('\t')).Where(t => testFilter.Matches(JavaTestRunner.InfoOf(t[1], t[2], t[3]))).Select(t => t[0]),
                cancellationToken);
        }

        // Tests that fail do not matter.
        ProcessResult run = await RunAsync([$"-javaagent:{agent}=destfile={counts},excludes=mutatenet.*:MutateRunner*", .. java, "MutateRunner", "once", chosen, .. folders]);
        if (!File.Exists(counts))
        {
            throw new InvalidOperationException($"the tests gave no figures (exit code {run.ExitCode}): {TreeBuild.Tail(run.Output + run.Error)}");
        }

        Succeeded(
            await RunAsync(["-cp", string.Join(Path.PathSeparator, jars), "org.jacoco.cli.internal.Main", "report", counts, .. setup.Classes.Where(Directory.Exists).SelectMany(c => (string[])["--classfiles", c]), "--xml", report]),
            "JaCoCo's report");
        IReadOnlyList<string> files = await engine.Core.FilesAsync("java", tests.Directory, setup.Sources, filter, cancellationToken);
        return Read(await File.ReadAllTextAsync(report, cancellationToken), setup.Sources, files);

        Task<ProcessResult> RunAsync(IEnumerable<string> arguments) => ProcessRunner.RunAsync(engine.JavaPath, arguments, tests.Directory, null, null, cancellationToken);
    }

    /// <summary>Reads JaCoCo's XML report.</summary>
    /// <param name="xml">The report.</param>
    /// <param name="sources">The folders with production code, relative to the project.</param>
    /// <param name="files">The files to report, relative to the project.</param>
    internal static CodeCoverage Read(string xml, IReadOnlyList<string> sources, IReadOnlyList<string> files)
    {
        // JaCoCo names a file by its package.
        var known = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string file in files)
        {
            string? folder = sources.Where(s => file.StartsWith(s + "/", StringComparison.Ordinal)).MaxBy(s => s.Length);
            // The project's own folder is ".".
            known[folder is null ? file : file[(folder.Length + 1)..]] = file;
        }

        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
        var coverage = new CodeCoverage();
        foreach (XElement package in XDocument.Load(reader).Root!.Descendants("package"))
        {
            foreach (XElement source in package.Elements("sourcefile"))
            {
                if (FileOf(package, source.Attribute("name")) is not { } file)
                {
                    continue;
                }

                foreach (XElement line in source.Elements("line"))
                {
                    int number = Number(line, "nr");
                    coverage.AddLine(file, number, Number(line, "ci") > 0);
                    int covered = Number(line, "cb");
                    for (int way = 0; way < covered + Number(line, "mb"); way++)
                    {
                        // It tells how many ways of a line were taken, not which.
                        coverage.AddBranch(file, way.ToString(CultureInfo.InvariantCulture), number, way < covered);
                    }
                }
            }

            foreach (XElement type in package.Elements("class"))
            {
                if (FileOf(package, type.Attribute("sourcefilename")) is { } file)
                {
                    foreach (XElement method in type.Elements("method"))
                    {
                        bool ran = method.Elements("counter").Any(c => (string?)c.Attribute("type") == "METHOD" && Number(c, "covered") > 0);
                        string name = $"{(string?)type.Attribute("name")}.{(string?)method.Attribute("name")}{(string?)method.Attribute("desc")}";
                        coverage.AddMethod(file, name, ran);

                        // javac makes a method of a lambda. The line it is in runs without it.
                        if (((string?)method.Attribute("name"))?.StartsWith("lambda$", StringComparison.Ordinal) == true && method.Attribute("line") is not null)
                        {
                            coverage.AddPart(file, name, Number(method, "line"), ran);
                        }
                    }
                }
            }
        }

        return coverage;

        string? FileOf(XElement package, XAttribute? name) =>
            name is null ? null : known.GetValueOrDefault((string?)package.Attribute("name") is { Length: > 0 } folder ? $"{folder}/{name.Value}" : name.Value);
        static int Number(XElement element, string name) => int.Parse((string)element.Attribute(name)!, CultureInfo.InvariantCulture);
    }

    private static void Succeeded(ProcessResult result, string what)
    {
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"{what} failed: {TreeBuild.Tail(result.Output + result.Error)}");
        }
    }
}
