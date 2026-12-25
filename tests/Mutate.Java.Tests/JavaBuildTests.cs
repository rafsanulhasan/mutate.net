using System.Text.Json;
using MutateNet.Core;
using MutateNet.Testing;
using MutateNet.Tree;

namespace MutateNet.Java.Tests;

/// <summary><see cref="JavaLanguageModule"/> with a fake engine, Java, Maven and Gradle.</summary>
public sealed class JavaBuildTests : IDisposable
{
    private const string Junit = "junit-jupiter-engine-5.11.4.jar";
    private const string Launcher = "junit-platform-launcher-1.11.4.jar";
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-java-build-").FullName;
    private readonly FakeCommand _core = new(new FakeAnswer { Output = Json() });
    private readonly FakeCommand _java = new();
    private readonly FakeCommand _tool = new();

    private string Project => Path.Combine(_root, "shop");

    private string Work => Path.Combine(_root, "out", "java");

    private string Harness => Path.Combine(Work, "harness");

    private string Target => Path.Combine(Project, "target");

    private string Main => Path.Combine(Project, "src", "main", "java");

    private string Errors => Path.Combine(_root, "errors.txt");

    public JavaBuildTests()
    {
        Directory.CreateDirectory(Main);
        Directory.CreateDirectory(Path.Combine(Target, "classes"));
        File.WriteAllText(Path.Combine(Main, "A.java"), "class A {\nint x = 1 + 2;\n}\n");
        File.WriteAllBytes(Path.Combine(Target, "classes", "A.class"), [0xCA, 0xFE, 0xBA, 0xBE, 0, 0, 0, 61]);
        File.WriteAllText(Path.Combine(Project, "pom.xml"), "<project><artifactId>the-shop</artifactId></project>");
        Script(OperatingSystem.IsWindows() ? "mvnw.cmd" : "mvnw");
        Maven(Junit + Path.PathSeparator + Launcher);
        Java();
    }

    public void Dispose()
    {
        _core.Dispose();
        _java.Dispose();
        _tool.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    /// <summary>A build tool's wrapper script, which starts the fake one.</summary>
    private void Script(string name) => File.WriteAllText(
        Path.Combine(Project, name),
        OperatingSystem.IsWindows() ? $"@\"{_tool.FilePath}\" %*\r\n" : $"exec '{_tool.FilePath}' \"$@\"\n");

    private void Maven(string classpath, params FakeAnswer[] first) =>
        _tool.Answer([.. first, new FakeAnswer { WhenArgument = "test-compile", FilePath = Path.Combine(Work, "classpath.txt"), FileText = classpath + "\n" }]);

    private static FakeReply Says(string answer, int times = 0) => new() { Output = $"@@mutate {answer}\n", Times = times };

    private static FakeAnswer Compiler(string ready, params FakeReply[] replies) => new() { WhenArgument = "-Duser.language=en", Output = $"hello\n@@mutate {ready}\n", Replies = [.. replies, Says("ok")] };

    private void Java(params FakeReply[] replies) => _java.Answer(Compiler("ready 21.0", replies));

    private static string Json(string[]? errors = null, int[]? placed = null) => JsonSerializer.Serialize(new
    {
        mutants = new[] { 1, 2 }.Select(id => new
        {
            id,
            key = new string('a', 31) + id,
            mutatorId = "arith.plus-to-minus",
            description = "+ to -",
            filePath = "src/main/java/A.java",
            location = new { startLine = 2, startColumn = 9, endLine = 2, endColumn = 14, spanStart = 18, spanLength = 5 },
            originalText = "1 + 2",
            replacementText = "1 - 2",
            @static = false,
        }),
        errors = errors ?? [],
        warnings = new[] { "passed over" },
        placed = new Dictionary<string, int[][]> { ["src/main/java/A.java"] = [.. (placed ?? [1, 2]).Select(id => new[] { id, 10 * id, (10 * id) + 3, 10 * id, (10 * id) + 3, 0, 40 })] },
    });

    private JavaLanguageModule Create(BytecodeMutationMode bytecode = BytecodeMutationMode.Off) =>
        new(new JavaEngine(new TreeEngine(_core.FilePath), _java.FilePath) { Variable = _ => null }) { Bytecode = bytecode };

    private Task<MutationBuildResult> BuildAsync(JavaLanguageModule? module = null, string? project = null, MutationFilter? filter = null) =>
        (module ?? Create()).BuildAsync(new MutationBuildRequest(project ?? Path.Combine(Project, "pom.xml"), Path.Combine(_root, "out"), filter ?? MutationFilter.All), TestContext.Current.CancellationToken);

    /// <summary>The compiler gets a file with the arguments of javac; this is what it held at the end.</summary>
    private static string[] Request(string folder) => File.ReadAllLines(Path.Combine(folder, "compile.txt"));

    [Theory]
    [InlineData("pom.xml")]
    [InlineData("")]
    public async Task A_Maven_project_is_built_and_its_mutants_are_compiled(string project)
    {
        Directory.CreateDirectory(Path.Combine(Work, "src", "old"));
        Directory.CreateDirectory(Path.Combine(Work, "classes", "old"));
        JavaLanguageModule module = Create();
        (module.Language, module.Tests).ShouldBe(("java", null));

        MutationBuildResult result = await new CallersContext().CheckAsync(() => BuildAsync(module, Path.Combine(Project, project), new MutationFilter { ExcludeFiles = ["x.java"] }));

        result.Errors.ShouldBeEmpty();
        string classes = Path.Combine(Work, "classes");
        Assert.Multiple(
            () => (result.ProjectName, result.ProjectPath, result.Language, result.ArtifactPath).ShouldBe(("the-shop", Path.Combine(Project, "pom.xml"), "java", classes)),
            () => result.Mutants.Select(m => m.Id).ShouldBe([1, 2]),
            () => result.Warnings.ShouldBe(["passed over"]),
            () => result.Timings.Phases.Select(p => p.Key).ShouldBe(["build", "prepare", "analyze", "compile"]),
            () => Directory.Exists(Path.Combine(Work, "src", "old")).ShouldBeFalse(),
            () => Directory.Exists(Path.Combine(classes, "old")).ShouldBeFalse());

        FakeCall maven = _tool.Calls.ShouldHaveSingleItem();
        Assert.Multiple(
            () => maven.Arguments.ShouldBe(["-q", "-B", "-f", Path.Combine(Project, "pom.xml"), "test-compile", "org.apache.maven.plugins:maven-dependency-plugin:build-classpath", $"-Dmdep.outputFile={Path.Combine(Work, "classpath.txt")}"]),
            () => Path.GetFileName(maven.Directory).ShouldBe("shop"),
            () => _core.Calls.ShouldHaveSingleItem().Arguments.ShouldBe(["instrument", "--language", "java", "--root", Project, "--out", Path.Combine(Work, "src"), "--source", "src/main/java", "--mutate", "!x.java", "--skip", ""]));
        FakeCall compiler = _java.Starts.ShouldHaveSingleItem();
        compiler.Arguments.ShouldBe(["-XX:+UseSerialGC", "-Duser.language=en", Path.Combine(Harness, "MutateCompiler.java")]);
        (await FakeCommand.EndsAsync(compiler.ProcessId)).ShouldBeTrue();
        Assert.Multiple(
            () => Directory.GetFiles(Harness, "*.java").Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ShouldBe(["Bytecode.java", "MutateBytecode.java", "MutateCompiler.java", "MutateRunner.java", "Switch.java"]),
            () => _java.Inputs.ShouldBe([Path.Combine(Work, "compile.txt"), Path.Combine(Harness, "compile.txt")]));
        string own = Path.Combine(Target, "classes");
        string tests = Path.Combine(Target, "test-classes");
        Request(Work).ShouldBe([
                "-d", classes, "-cp", string.Join(Path.PathSeparator, own, Junit, Launcher), "-sourcepath", Path.Combine(Work, "none"), "-s", Path.Combine(Work, "generated"), "-source", "17", "-target", "17",
                "-encoding", "UTF-8", "-g", "-parameters", "-nowarn", "-Xlint:none", "-Xmaxerrs", "100000", "-proc:full", Path.Combine(Harness, "Switch.java"), Path.Combine(Work, "src", "src/main/java/A.java"),
            ]);
        string runner = Path.Combine(Harness, "classes");
        string[] classpath = [runner, classes, tests, own, Junit, Launcher];
        Request(Harness).ShouldBe(["-d", runner, "-cp", string.Join(Path.PathSeparator, classpath), "-proc:none", "-nowarn", Path.Combine(Harness, "MutateRunner.java")]);

        JavaTestSetup setup = module.Tests!;
        Assert.Multiple(
            () => (setup.Directory, setup.TestClassPattern, setup.MutantCount, setup.Preview).ShouldBe((Project, JavaBuildTool.SurefireClasses, 2, false)),
            () => setup.Classpath.ShouldBe(classpath),
            () => setup.TestClasses.ShouldBe([tests]),
            () => setup.TestSources.ShouldBe([Path.Combine(Project, "src", "test", "java")]));
    }

    [Theory]
    [InlineData(20, false)]
    [InlineData(21, true)]
    public void Annotation_processors_and_previews_need_an_option(int version, bool named)
    {
        IReadOnlyList<string> options = JavaLanguageModule.Options(version, new ClassVersion(version, Preview: named), [], _root);

        Assert.Multiple(
            () => options.Contains("-proc:full").ShouldBe(named),
            () => options.Contains("--enable-preview").ShouldBe(named),
            () => Directory.Exists(Path.Combine(_root, "none")).ShouldBeTrue(),
            () => Directory.Exists(Path.Combine(_root, "generated")).ShouldBeTrue());
    }

    [Fact]
    public async Task Without_classes_the_compilers_version_counts()
    {
        Directory.Delete(Path.Combine(Target, "classes"), recursive: true);

        (await BuildAsync()).Errors.ShouldBeEmpty();

        Request(Work).ShouldContain("21");
    }

    [Fact]
    public async Task A_mutant_that_does_not_compile_is_left_out()
    {
        string placed = Path.Combine(Work, "src", "src", "main", "java", "A.java");
        const string text = "class A {\nint x = 1 + 2;\n}\n";
        File.WriteAllText(Errors, $"{placed}\t2\t2\tincompatible types\n");
        _core.Answer(new FakeAnswer { Output = Json(), Times = 1, FilePath = placed, FileText = text }, new FakeAnswer { Output = Json(placed: [2]), FilePath = placed, FileText = text });
        Java(Says(Errors, times: 1));

        MutationBuildResult result = await BuildAsync();

        Assert.Multiple(
            () => result.Errors.ShouldBeEmpty(),
            () => result.Mutants.Select(m => (m.Status, m.StatusReason)).ShouldBe([(MutantStatus.CompileError, "incompatible types"), (MutantStatus.Pending, null)]),
            () => _core.Calls[1].Arguments[^1].ShouldBe("1"));
    }

    [Fact]
    public async Task A_compiler_that_stops_fails_the_build()
    {
        Java(new FakeReply { Error = "out of memory\n", ExitCode = 1 });

        (await BuildAsync()).Errors.ShouldBe(["The mutated project does not compile, and the errors are not in a mutant:", "The compiler stopped: hello\nout of memory"]);
    }

    [Fact]
    public async Task A_runner_that_does_not_compile_fails_the_build()
    {
        File.WriteAllText(Errors, "\t0\t0\tno JUnit\n" + Path.Combine(Harness, "MutateRunner.java") + "\t3\t4\tbad\tcall\n");
        Java(Says("ok", times: 1), Says(Errors));

        MutationBuildResult result = await BuildAsync();

        result.Errors.ShouldBe(["mutate.net's test runner does not compile against the project's JUnit:", ":0:0: no JUnit", "MutateRunner.java:3:4: bad\tcall"]);
    }

    [Fact]
    public async Task Java_without_a_compiler_fails_the_build()
    {
        _java.Answer(Compiler("none"));
        (await BuildAsync()).Errors.ShouldBe([$"{_java.FilePath} belongs to a JRE, which has no compiler. Point JAVA_HOME or MUTATE_JAVA at a JDK."]);

        _java.Answer(new FakeAnswer { Output = "too old\n", ExitCode = 1 });
        (await BuildAsync()).Errors.ShouldBe([$"{_java.FilePath} could not start the compiler (mutate.net needs a JDK, version 11 or later): too old"]);

        var missing = new JavaLanguageModule(new JavaEngine(new TreeEngine(_core.FilePath), Path.Combine(_root, "no-java")) { Variable = _ => null });
        (await BuildAsync(missing)).Errors.ShouldHaveSingleItem().ShouldStartWith($"Could not start {Path.Combine(_root, "no-java")}: ", Case.Sensitive);
    }

    [Fact]
    public async Task What_stops_the_build_or_the_engine_is_shown()
    {
        _core.Answer(new FakeAnswer { Output = Json(errors: ["cannot read A.java"]) });
        (await BuildAsync()).Errors.ShouldBe(["cannot read A.java"]);

        Directory.Delete(Main, recursive: true);
        (await BuildAsync()).Errors.ShouldBe([$"{Main} does not exist: there is no code to mutate."]);

        _tool.Answer(new FakeAnswer { ExitCode = 1, Output = "[ERROR] ", Error = "bad pom" });
        string wrapper = OperatingSystem.IsWindows() ? "mvnw.cmd" : "mvnw";
        MutationBuildResult result = await BuildAsync();
        Assert.Multiple(
            () => result.Errors.ShouldBe([$"{wrapper} could not build the project and its tests (exit code 1):{Environment.NewLine}[ERROR] bad pom"]),
            () => (result.ProjectName, result.Language).ShouldBe(("shop", "java")));

        File.WriteAllText(Path.Combine(Project, "pom.xml"), "<project>");
        (await BuildAsync()).Errors.ShouldHaveSingleItem().ShouldStartWith($"{Path.Combine(Project, "pom.xml")}: ", Case.Sensitive);
        File.WriteAllText(Path.Combine(Project, "pom.xml"), "<project></project>");

        File.Delete(Path.Combine(Project, wrapper));
        (await BuildAsync()).Errors.ShouldBe(["Maven was not found. Put mvn on the PATH, or add the Maven wrapper (mvnw) to the project."]);
        File.Delete(Path.Combine(Project, "pom.xml"));
        File.WriteAllText(Path.Combine(Project, "build.gradle.kts"), "");
        (await BuildAsync(project: Project)).Errors.ShouldBe(["Gradle was not found. Put gradle on the PATH, or add the Gradle wrapper (gradlew) to the project."]);
    }

    [Fact]
    public async Task A_program_on_the_path_builds_a_project_without_a_wrapper()
    {
        string wrapper = OperatingSystem.IsWindows() ? "mvnw.cmd" : "mvnw";
        string bin = Path.Combine(_root, "bin");
        Directory.CreateDirectory(bin);
        string program = Path.Combine(bin, OperatingSystem.IsWindows() ? "mvn.cmd" : "mvn");
        File.WriteAllText(program, (OperatingSystem.IsWindows() ? "" : "#!/bin/sh\n") + File.ReadAllText(Path.Combine(Project, wrapper)));
        File.Delete(Path.Combine(Project, wrapper));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var module = new JavaLanguageModule(new JavaEngine(new TreeEngine(_core.FilePath), _java.FilePath) { Variable = v => v == "PATH" ? bin : null });

        (await BuildAsync(module)).Errors.ShouldBeEmpty();
        _tool.Calls.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_module_is_built_from_the_topmost_pom_with_what_it_needs()
    {
        File.WriteAllText(
            Path.Combine(_root, "pom.xml"), "<project><artifactId>all</artifactId><modules><module>shop</module></modules></project>");
        File.WriteAllText(Path.Combine(Project, "pom.xml"), "<project><build><sourceDirectory>code</sourceDirectory><testSourceDirectory>${basedir}/checks</testSourceDirectory></build></project>");
        Directory.Move(Main, Path.Combine(Project, "code"));
        string wrapper = OperatingSystem.IsWindows() ? "mvnw.cmd" : "mvnw";
        File.Move(Path.Combine(Project, wrapper), Path.Combine(_root, wrapper));
        JavaLanguageModule module = Create();

        MutationBuildResult result = await BuildAsync(module);

        Assert.Multiple(
            () => result.Errors.ShouldBeEmpty(),
            () => result.ProjectName.ShouldBe("shop"));
        FakeCall maven = _tool.Calls.ShouldHaveSingleItem();
        Assert.Multiple(
            () => maven.Arguments[..8].ShouldBe(["-q", "-B", "-f", Path.Combine(_root, "pom.xml"), "-pl", "shop", "-am", "test-compile"]),
            () => Path.GetFileName(maven.Directory).ShouldBe(Path.GetFileName(_root)),
            () => _core.Calls[0].Arguments.ShouldContain("code"),
            () => module.Tests!.TestSources.ShouldBe([Path.Combine(Project, "checks")]));
    }

    [Fact]
    public async Task The_JUnit_Platform_parts_that_a_Maven_project_lacks_are_resolved_once()
    {
        string platform = Path.Combine(Work, "platform");
        string launcher = Path.Combine(_root, Launcher);
        File.WriteAllText(launcher, "");
        // It brings another version of a jar the project has: the project's own stays.
        Maven(Junit, new FakeAnswer { WhenArgument = Path.Combine(platform, "pom.xml"), FilePath = Path.Combine(platform, "classpath.txt"), FileText = launcher + Path.PathSeparator + "junit-jupiter-engine-5.0.0.jar\n" });
        JavaLanguageModule module = Create();

        (await BuildAsync(module)).Errors.ShouldBeEmpty();

        module.Tests!.Classpath.TakeLast(2).ShouldBe([Junit, launcher]);
        FakeCall resolve = _tool.Calls[1];
        Assert.Multiple(
            () => resolve.Arguments.ShouldBe(["-q", "-B", "-f", Path.Combine(platform, "pom.xml"), "org.apache.maven.plugins:maven-dependency-plugin:build-classpath", $"-Dmdep.outputFile={Path.Combine(platform, "classpath.txt")}"]),
            () => Path.GetFileName(resolve.Directory).ShouldBe("shop"),
            () => Assert.Equal(
                """
                <project xmlns="http://maven.apache.org/POM/4.0.0">
                  <modelVersion>4.0.0</modelVersion>
                  <groupId>net.mutate</groupId>
                  <artifactId>junit-platform</artifactId>
                  <version>1</version>
                  <dependencies>
                    <dependency>
                      <groupId>org.junit.platform</groupId>
                      <artifactId>junit-platform-engine</artifactId>
                      <version>1.11.4</version>
                    </dependency>
                    <dependency>
                      <groupId>org.junit.platform</groupId>
                      <artifactId>junit-platform-launcher</artifactId>
                      <version>1.11.4</version>
                    </dependency>
                  </dependencies>
                </project>
                """,
                File.ReadAllText(Path.Combine(platform, "pom.xml")),
                ignoreLineEndingDifferences: true));

        // A jar that is gone, or other artifacts, are resolved again.
        await BuildAsync(module);
        _tool.Calls.Count.ShouldBe(4);
        File.WriteAllText(Path.Combine(Work, "platform.txt"), File.ReadAllLines(Path.Combine(Work, "platform.txt"))[0] + "\n" + launcher + "\n");
        await BuildAsync(module);
        Assert.Multiple(
            () => _tool.Calls.Count.ShouldBe(5),
            () => module.Tests!.Classpath[^1].ShouldBe(launcher));
        File.WriteAllText(Path.Combine(Work, "platform.txt"), "others\n" + launcher + "\n");
        await BuildAsync(module);
        _tool.Calls.Count.ShouldBe(7);
    }

    [Fact]
    public async Task A_Gradle_project_says_itself_where_everything_is()
    {
        File.WriteAllText(Path.Combine(Project, "build.gradle"), "");
        Script(OperatingSystem.IsWindows() ? "gradlew.bat" : "gradlew");
        string answer = Path.Combine(Work, "gradle.txt");
        _tool.Answer(
            new FakeAnswer { WhenVariable = "MUTATE_ARTIFACTS=", FilePath = answer, FileText = $"name\tgradle-shop\nsources\t{Main}\ntestSources\ttests\ntestClasses\ttc\ncompile\tc.jar\ntest\t{Junit}\n" },
            new FakeAnswer { FilePath = answer, FileText = $"extra\t{Launcher}\nextra\tmore.jar\n" });
        JavaLanguageModule module = Create();

        MutationBuildResult result = await new CallersContext().CheckAsync(() => BuildAsync(module, Path.Combine(Project, "build.gradle")));

        Assert.Multiple(
            () => result.Errors.ShouldBeEmpty(),
            () => result.ProjectName.ShouldBe("gradle-shop"),
            () => module.Tests!.TestSources.ShouldBe(["tests"]),
            () => module.Tests!.TestClasses.ShouldBe(["tc"]),
            () => module.Tests!.TestClassPattern.ShouldBe(""),
            () => module.Tests!.Classpath.TakeLast(3).ShouldBe([Junit, Launcher, "more.jar"]));
        FakeCall info = _tool.Calls[0];
        Assert.Multiple(
            () => info.Arguments.ShouldBe(["-q", "--console=plain", "--no-configuration-cache", "--init-script", Path.Combine(Work, "mutate.init.gradle"), "-p", Project, "mutateNetInfo"]),
            () => (info.Variables["MUTATE_PROJECT"], info.Variables["MUTATE_INFO"]).ShouldBe((Project, answer)),
            () => File.Exists(Path.Combine(Work, "mutate.init.gradle")).ShouldBeTrue(),
            () => _tool.Calls[1].Variables["MUTATE_ARTIFACTS"].ShouldBe("org.junit.platform:junit-platform-engine:1.11.4,org.junit.platform:junit-platform-launcher:1.11.4"));

        _tool.Answer(new FakeAnswer());
        (await BuildAsync(module, Path.Combine(Project, "build.gradle"))).Errors.ShouldBe([$"{Project} is not a Java project: the Gradle plugin 'java' is not applied to it."]);
    }

    [Theory]
    [InlineData(BytecodeMutationMode.Generated, 2, "generated")]
    [InlineData(BytecodeMutationMode.All, 0, "both")]
    public async Task Compiled_classes_get_mutants_too(BytecodeMutationMode mode, int fromSource, string kind)
    {
        string kotlin = Path.Combine(Project, "src", "main", "kotlin");
        string generated = Path.Combine(Project, "target", "generated-sources");
        Directory.CreateDirectory(kotlin);
        Directory.CreateDirectory(generated);
        File.WriteAllText(Path.Combine(kotlin, "B.kt"), "val a = 1\nval b = a + 2\n");
        File.WriteAllText(Path.Combine(kotlin, "notes.txt"), "");
        File.WriteAllText(Path.Combine(generated, "G.java"), "class G {}");
        File.WriteAllText(Path.Combine(generated, "Skipped.java"), "class S {}");
        string library = Path.Combine(Work, "bytecode");
        Maven(Junit + Path.PathSeparator + Launcher, new FakeAnswer { WhenArgument = Path.Combine(library, "pom.xml"), FilePath = Path.Combine(library, "classpath.txt"), FileText = "asm.jar" + Path.PathSeparator + "asm-tree.jar" });
        string request = Path.Combine(Harness, "bytecode.txt");
        _java.Answer(
            new FakeAnswer
            {
                WhenArgument = request,
                FilePath = Path.Combine(Harness, "bytecode-mutants.txt"),
                FileText = "3\tbytecode.arith.add-to-sub\tsrc/main/kotlin/B.kt\t18\t5\t1\ta\\t- 2\ta + b\\\\\tm()\nwarning\tno\\nlines\n4\tbytecode.number.increment\tsrc/main/kotlin/B.kt\t10\t3\t0\tx\ty\tm()\n",
            },
            Compiler("ready 21"));
        JavaLanguageModule module = Create(mode);

        MutationBuildResult result = await BuildAsync(module, filter: new MutationFilter { ExcludeFiles = ["**/Skipped.java"], ExcludeMutators = ["bytecode.string.*"] });

        Assert.Multiple(
            () => result.Errors.ShouldBeEmpty(),
            () => result.Mutants.Count.ShouldBe(fromSource + 2),
            () => result.Timings.Phases.Select(p => p.Key).ShouldBe(["build", "prepare", "analyze", "compile", "bytecode"]),
            () => result.Warnings.ShouldBe([.. fromSource > 0 ? (string[])["passed over"] : [], "no\nlines"]));
        Mutant mutant = result.Mutants[^2];
        Assert.Multiple(
            () => (mutant.Id, mutant.MutatorId, mutant.Description, mutant.FilePath).ShouldBe((3, "bytecode.arith.add-to-sub", "a + b\\", "src/main/kotlin/B.kt")),
            () => mutant.Location.ShouldBe(new SourceLocation(2, 9, 2, 14, 18, 5)),
            () => (mutant.OriginalText, mutant.ReplacementText, mutant.RunsOncePerProcess, mutant.Origin, mutant.Status).ShouldBe(("a + 2", "a\t- 2", true, "bytecode", MutantStatus.Pending)));
        Mutant second = result.Mutants[^1];
        Assert.Multiple(
            () => (second.Location, second.RunsOncePerProcess).ShouldBe((new SourceLocation(2, 1, 2, 4, 10, 3), false)),
            () => second.Key.ShouldNotBe(mutant.Key),
            () => module.Tests!.MutantCount.ShouldBe(4),
            () => Request(Work).ShouldContain(Path.Combine(Harness, "Bytecode.java")));

        FakeCall place = _java.Calls.Where(c => c.Arguments.Contains(request)).ShouldHaveSingleItem();
        Assert.Multiple(
            () => place.Arguments.ShouldBe(["-XX:+UseSerialGC", "-Duser.language=en", "-cp", "asm.jar" + Path.PathSeparator + "asm-tree.jar", Path.Combine(Harness, "MutateBytecode.java"), request]),
            () => Path.GetFileName(place.Directory).ShouldBe("shop"));
        string[] lines = File.ReadAllLines(request);
        string classes = Path.Combine(Work, "classes");
        Assert.Multiple(
            () => lines[..3].ShouldBe([$"first\t{fromSource + 1}", $"out\t{classes}", $"answer\t{Path.Combine(Harness, "bytecode-mutants.txt")}"]),
            () => lines.ShouldContain("on\tbytecode.arith.add-to-sub"),
            () => lines.ShouldNotContain("on\tbytecode.string.to-empty"),
            () => lines.Where(l => l.StartsWith("classes", StringComparison.Ordinal) || l.StartsWith("source", StringComparison.Ordinal)).ShouldBe([
                    $"classes\t{classes}", $"classes\t{Path.Combine(Target, "classes")}",
                    $"source\t{kind}\tsrc/main/java/A.java\t{Path.Combine(Main, "A.java")}",
                    $"source\tall\tsrc/main/kotlin/B.kt\t{Path.Combine(kotlin, "B.kt")}",
                    $"source\tall\ttarget/generated-sources/G.java\t{Path.Combine(generated, "G.java")}",
                ]));

        _java.Answer(new FakeAnswer { WhenArgument = request, ExitCode = 1, Output = "bad ", Error = "class" }, Compiler("ready 21"));
        (await BuildAsync(module)).Errors.ShouldBe(["The compiled classes could not be mutated: bad class"]);
    }

    [Fact]
    public async Task A_project_with_Kotlin_only_needs_mutants_in_its_classes()
    {
        Directory.Move(Main, Path.Combine(Project, "src", "main", "kotlin"));
        (await BuildAsync()).Errors.ShouldHaveSingleItem().ShouldStartWith(Main, Case.Sensitive);

        string library = Path.Combine(Work, "bytecode");
        Maven(Junit + Path.PathSeparator + Launcher, new FakeAnswer { WhenArgument = Path.Combine(library, "pom.xml"), FilePath = Path.Combine(library, "classpath.txt"), FileText = "asm.jar" });
        _java.Answer(new FakeAnswer { WhenArgument = Path.Combine(Harness, "bytecode.txt"), FilePath = Path.Combine(Harness, "bytecode-mutants.txt") }, Compiler("ready 21"));
        JavaLanguageModule module = Create(BytecodeMutationMode.Generated);

        MutationBuildResult result = await BuildAsync(module, filter: new MutationFilter { IncludeFiles = ["none/**"] });

        Assert.Multiple(
            () => result.Errors.ShouldBeEmpty(),
            () => result.Mutants.ShouldBeEmpty(),
            () => module.Tests!.MutantCount.ShouldBe(0));
        string[] lines = File.ReadAllLines(Path.Combine(Harness, "bytecode.txt"));
        Assert.Multiple(
            () => lines[0].ShouldBe("first\t1"),
            () => lines.ShouldNotContain(l => l.StartsWith("source", StringComparison.Ordinal)));
    }

    [Fact]
    public void Projects_and_mutators()
    {
        Assert.Multiple(
            () => new[] { "x/POM.xml", "build.gradle", "build.gradle.kts", "settings.gradle" }.Select(JavaLanguageModule.IsProject).ShouldBe([true, true, true, false]),
            () => new[] { "pom.xml", "build.gradle", "build.gradle.kts", "x.xml" }.Select(JavaBuildTool.IsProject).ShouldBe([true, true, true, false]));
        _core.Answer(new FakeAnswer { Output = "arith.plus-to-minus\t+ to -\n" });
        JavaLanguageModule module = Create();
        Assert.Multiple(
            () => module.Mutators.Select(m => m.Id).ShouldBe(["arith.plus-to-minus", .. JavaBytecode.Mutators.Select(m => m.Id)]),
            () => module.Mutators.ShouldBeSameAs(module.Mutators),
            () => _core.Calls.ShouldHaveSingleItem(),
            () => JavaBytecode.Mutators.Count.ShouldBe(28),
            () => Assert.All(JavaBytecode.Mutators, m => (m.Id.StartsWith("bytecode.", StringComparison.Ordinal), m.Description.StartsWith("Compiled classes: ", StringComparison.Ordinal), m.Group).ShouldBe((true, true, "bytecode"))));
    }

    [Fact]
    public async Task A_request_is_required() =>
        (await Should.ThrowAsync<ArgumentNullException>(() => Create().BuildAsync(null!, TestContext.Current.CancellationToken))).ParamName.ShouldBe("request");
}
