using MutateNet.Testing;

namespace MutateNet.Mtp.Tests;

/// <summary>Finding test projects by their files, and building them with a dotnet that only writes down how it was called.</summary>
public sealed class TestProjectsUnitTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-projects-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string PathOf(string file) => Path.Combine([_root, .. file.Split('/')]);

    private string Write(string file, string content = "")
    {
        string path = PathOf(file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content.StartsWith('<') || content.Length == 0 ? $"<Project>{content}</Project>" : content);
        return path;
    }

    private string Referencing(string file, string project, string more = "") =>
        Write(file, $"""<ItemGroup><ProjectReference Include="{Path.GetRelativePath(Path.GetDirectoryName(PathOf(file))!, project)}" /></ItemGroup>{more}""");

    [Theory]
    [InlineData("src")]
    [InlineData("source")]
    public void Looks_beside_the_source_folder_up_to_four_levels_down(string source)
    {
        string project = Referencing($"app/{source}/Shop/Shop.csproj", PathOf($"app/{source}/Shop/Shop.csproj"));
        string deepest = Referencing("app/a/b/c/d/Shop.Tests.csproj", project);
        Referencing("app/a/b/c/d/e/Deeper.Tests.csproj", project);
        string fsharp = Referencing("app/tests/F.Tests.fsproj", project);
        string top = Referencing("app/Top.Tests.csproj", project);
        Referencing("Outside.Tests.csproj", project);
        Referencing("app/tests/Visual.Tests.vbproj", project);
        Write("app/tests/Other.Tests.csproj");
        foreach (string skipped in (string[])["bin", "obj", "node_modules", ".git", ".vs", ".mutate", "Bin"])
        {
            Referencing($"app/tests/{skipped}/Copy.Tests.csproj", project);
        }

        Assert.Equal([top, deepest, fsharp], TestProjects.Find(project));
    }

    [Fact]
    public void Looks_beside_the_project_when_there_is_no_source_folder()
    {
        string project = Write("app/Shop/Shop.csproj");
        string tests = Referencing("app/Shop.Tests/Shop.Tests.csproj", project);
        Referencing("Outside.Tests.csproj", project);

        Assert.Equal([tests], TestProjects.Find(project));
    }

    [Fact]
    public void Says_what_it_leaves_out_and_why()
    {
        string project = Write("src/Shop/Shop.csproj");
        var log = new List<string>();
        Assert.Empty(TestProjects.Find(project, log.Add));
        Assert.Empty(log);

        string layer = Referencing("src/Web/Web.csproj", project);
        string other = Referencing("src/Api/Api.csproj", project);
        Assert.Equal([other, layer], TestProjects.Find(project, log.Add));
        Assert.Equal(["no project that references Shop.csproj looks like a test project; trying all of them"], log);
        Assert.Equal([other, layer], TestProjects.Find(project));
        log.Clear();

        string tests = Referencing("tests/ShopUnitTests/ShopUnitTests.csproj", project);
        Assert.Equal([tests], TestProjects.Find(project, log.Add));
        Assert.Equal([$"not a test project: {other} (pass it with --test-project if it is one)", $"not a test project: {layer} (pass it with --test-project if it is one)"], log);
        Assert.Equal([tests], TestProjects.Find(project));
    }

    [Fact]
    public void References_are_full_paths_and_none_when_the_file_cannot_be_read()
    {
        string project = Write("a/a.csproj", """<ItemGroup><ProjectReference Include="..\b\b.csproj" /><ProjectReference /><PackageReference Include="x" /><ProjectReference Include="../c/c.csproj" /></ItemGroup>""");

        Assert.Equal([PathOf("b/b.csproj"), PathOf("c/c.csproj")], TestProjects.References(project));
        Assert.Empty(TestProjects.References(PathOf("missing.csproj")));
        Assert.Empty(TestProjects.References(Write("broken.csproj", "no xml")));
        Assert.False(TestProjects.IsTestProject(PathOf("missing.csproj")));
        Assert.False(TestProjects.LooksLikeTestProject(PathOf("broken.csproj")));
    }

    [Fact]
    public void The_closure_follows_references_once_even_in_a_circle()
    {
        string a = PathOf("a.csproj");
        string b = PathOf("b.csproj");
        Referencing("a.csproj", b, $"""<ItemGroup><ProjectReference Include="gone.csproj" /></ItemGroup>""");
        Referencing("b.csproj", a);

        Assert.True(TestProjects.ReferenceClosure(a).SetEquals([a, b, PathOf("gone.csproj")]));
        Assert.Contains(b.ToUpperInvariant(), TestProjects.ReferenceClosure(a));
    }

    [Theory]
    [InlineData("<PropertyGroup><IsTestProject> TRUE </IsTestProject></PropertyGroup>", true, true)]
    [InlineData("<PropertyGroup><IsTestProject>false</IsTestProject></PropertyGroup>", false, false)]
    [InlineData("<PropertyGroup><Other>true</Other></PropertyGroup>", false, false)]
    [InlineData("""<ItemGroup><PackageReference Include="Microsoft.NET.Test.Sdk" /></ItemGroup>""", true, true)]
    [InlineData("""<ItemGroup><PackageReference Include="XUNIT.v3" /></ItemGroup>""", true, true)]
    [InlineData("""<ItemGroup><PackageReference Include="MSTest" /></ItemGroup>""", true, true)]
    [InlineData("""<ItemGroup><PackageReference Include="NUnit" /></ItemGroup>""", true, true)]
    [InlineData("""<ItemGroup><PackageReference Include="TUnit" /></ItemGroup>""", true, true)]
    [InlineData("""<ItemGroup><PackageReference Include="My.xunit" /></ItemGroup>""", false, false)]
    [InlineData("""<ItemGroup><PackageReference Include="microsoft.testing.platform.servermode.client.sources" /></ItemGroup>""", false, false)]
    [InlineData("""<ItemGroup><PackageReference Update="xunit" /><Reference Include="xunit" /></ItemGroup>""", false, false)]
    [InlineData("<PropertyGroup><IsTestingPlatformApplication>true</IsTestingPlatformApplication></PropertyGroup>", false, true)]
    [InlineData("<PropertyGroup><EnableMSTestRunner> True </EnableMSTestRunner></PropertyGroup>", false, true)]
    [InlineData("<PropertyGroup><UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner></PropertyGroup>", false, true)]
    [InlineData("<PropertyGroup><EnableNUnitRunner>true</EnableNUnitRunner></PropertyGroup>", false, true)]
    [InlineData("<PropertyGroup><TestingPlatformDotnetTestSupport>true</TestingPlatformDotnetTestSupport></PropertyGroup>", false, true)]
    [InlineData("<PropertyGroup><EnableNUnitRunner>false</EnableNUnitRunner></PropertyGroup>", false, false)]
    public void A_project_file_tells_whether_it_holds_tests(string content, bool isTest, bool looksLikeTest)
    {
        string project = Write("Shop.csproj", content);

        Assert.Equal(isTest, TestProjects.IsTestProject(project));
        Assert.Equal(looksLikeTest, TestProjects.LooksLikeTestProject(project));
    }

    [Theory]
    [InlineData("mstest.sdk/4.0.0", true)]
    [InlineData("Microsoft.NET.Sdk", false)]
    [InlineData("My.MSTest.Sdk", false)]
    public void The_MSTest_sdk_makes_a_test_project(string sdk, bool expected)
    {
        string project = PathOf("Shop.csproj");
        File.WriteAllText(project, $"""<Project Sdk="{sdk}" />""");

        Assert.Equal(expected, TestProjects.IsTestProject(project));
    }

    [Theory]
    [InlineData("Shop.tests.csproj", true)]
    [InlineData("Shop.TEST.csproj", true)]
    [InlineData("ShopTests.csproj", false)]
    [InlineData("Shop.Tests.Shared.csproj", false)]
    public void The_name_alone_can_tell(string name, bool expected)
    {
        Assert.Equal(expected, TestProjects.LooksLikeTestProject(Write(name)));
        Assert.Equal(expected, TestProjects.LooksLikeTestProject(PathOf("missing/" + name)));
    }

    private static readonly Dictionary<string, string> s_release = new() { ["Configuration"] = "Release" };

    [Fact]
    public async Task A_build_asks_for_the_output_and_passes_the_properties()
    {
        string output = Write("bin/Shop.Tests.dll");
        using var dotnet = new FakeCommand(new FakeAnswer { Output = $"old.dll\n  {output}  \nwarning: x\n\n", Error = "note\n" });
        var log = new List<string>();

        Assert.Equal(output, await TestProjects.BuildAsync(dotnet.FilePath, "My Tests.csproj", s_release, log.Add, Token));

        FakeCall call = dotnet.Calls.Single();
        Assert.Equal(["build", "My Tests.csproj", "-nologo", "-v:q", "-t:Build", "-getProperty:TargetPath", "-p:Configuration=Release"], call.Arguments);
        Assert.Equal("1", call.Variables["DOTNET_CLI_TELEMETRY_OPTOUT"]);
        Assert.Equal("1", call.Variables["DOTNET_NOLOGO"]);
        Assert.Equal(["dotnet build \"My Tests.csproj\" -nologo -v:q -t:Build -getProperty:TargetPath -p:Configuration=Release", "  old.dll", "  " + output, "  warning: x", "  note"], log);
    }

    [Fact]
    public async Task The_output_may_be_a_program()
    {
        string output = Write("bin/Shop.Tests.EXE");
        using var dotnet = new FakeCommand(new FakeAnswer { Output = output });

        Assert.Equal(output, await TestProjects.BuildAsync(dotnet.FilePath, "a.csproj", s_release, null, Token));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public async Task A_failed_build_says_what_dotnet_said(int exitCode, bool there)
    {
        string output = there ? Write("bin/a.dll") : PathOf("gone.dll");
        using var dotnet = new FakeCommand(new FakeAnswer { Output = output + "\n", ExitCode = exitCode });

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() => TestProjects.BuildAsync(dotnet.FilePath, PathOf("a.csproj"), s_release, null, Token));

        Assert.Equal($"Building a.csproj failed (exit code {exitCode}):{Environment.NewLine}{output}", ex.Message);
        Assert.Single(dotnet.Calls);
    }

    private static readonly string s_runtimes = "Microsoft.NETCore.App 10.0.16 [/x]\nMicrosoft.NETCore.App 11.0.1 [/x]\n";

    private static FakeAnswer Frameworks(string frameworks) =>
        new() { WhenArgument = "msbuild", Output = $$"""{ "Properties": { "TargetFrameworks": "{{frameworks}}", "AssemblyName": "a" } }""" };

    [Theory]
    [InlineData(null, "net11.0")]
    [InlineData("net10.0", "net10.0")]
    [InlineData("net9.0", "net11.0")] // not one of the project's: the best of them
    public async Task Of_several_frameworks_one_is_built(string? asked, string expected)
    {
        string project = Write("a.csproj", "<PropertyGroup><TargetFrameworks>net11.0-android;net10.0;net11.0</TargetFrameworks></PropertyGroup>");
        string output = Write("bin/a.dll");
        using var dotnet = new FakeCommand(Frameworks("net11.0-android;net10.0;net11.0"), new FakeAnswer { WhenArgument = "--list-runtimes", Output = s_runtimes }, new FakeAnswer { Output = output });
        Dictionary<string, string> properties = new() { ["Configuration"] = "Release" };
        if (asked is not null)
        {
            properties["targetFramework"] = asked;
        }

        Assert.Equal(output, await TestProjects.BuildAsync(dotnet.FilePath, project, properties, null, Token));

        Assert.Equal(["msbuild", "--list-runtimes", "build"], dotnet.Calls.Select(c => c.Arguments[0]));
        Assert.Equal(["build", project, "-nologo", "-v:q", "-t:Build", "-getProperty:TargetPath", "-f", expected, "-p:Configuration=Release"], dotnet.Calls[2].Arguments);
    }

    [Fact]
    public async Task A_project_that_gets_its_frameworks_from_another_file_is_built_again_for_one()
    {
        string output = Write("bin/a.dll");
        using var dotnet = new FakeCommand(
            Frameworks("net10.0;net11.0"),
            new FakeAnswer { WhenArgument = "--list-runtimes", Output = s_runtimes },
            new FakeAnswer { WhenArgument = "-f", Output = output },
            new FakeAnswer { Output = "\n" });

        Assert.Equal(output, await TestProjects.BuildAsync(dotnet.FilePath, Write("a.csproj"), s_release, null, Token));

        Assert.Equal(["build", "msbuild", "--list-runtimes", "build"], dotnet.Calls.Select(c => c.Arguments[0]));
        Assert.Equal(["-f", "net11.0", "-p:Configuration=Release"], dotnet.Calls[3].Arguments.TakeLast(3));
    }

    [Fact]
    public async Task Tests_for_devices_alone_cannot_run_here()
    {
        string project = Write("a.csproj", "<PropertyGroup><TargetFrameworks>net11.0-android;net11.0-ios</TargetFrameworks></PropertyGroup>");
        using var dotnet = new FakeCommand(Frameworks("net11.0-android;net11.0-ios"), new FakeAnswer { WhenArgument = "--list-runtimes", Output = s_runtimes });

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() => TestProjects.BuildAsync(dotnet.FilePath, project, s_release, null, Token));

        Assert.StartsWith("a.csproj targets net11.0-android, net11.0-ios, whose tests do not run as a program on this machine:", ex.Message, StringComparison.Ordinal);
        ex.Message.ShouldContain("Android, iOS and Mac Catalyst tests need a device or an emulator, Windows ones Windows.", Case.Sensitive);
        Assert.Contains("docs/platforms.md", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tests_that_were_built_for_a_device_cannot_run_either()
    {
        string output = Path.Combine(_root, "a.dll");
        StandIns.Compile(output, """
            [assembly: System.Runtime.Versioning.TargetFramework(".NETCoreApp,Version=v11.0")]
            [assembly: System.Runtime.Versioning.TargetPlatform("Android36.0")]
            """);
        using var dotnet = new FakeCommand(new FakeAnswer { Output = output });

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(() => TestProjects.BuildAsync(dotnet.FilePath, "a.csproj", s_release, null, Token));

        ex.Message.ShouldStartWith("a.csproj targets net11.0-android36.0, whose tests do not run", Case.Sensitive);
    }

    [Fact]
    public async Task A_project_without_a_common_framework_gets_a_hint()
    {
        using var dotnet = new FakeCommand(new FakeAnswer { Output = "error NU1201: Project Shop is not compatible with net11.0", ExitCode = 1 });

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() => TestProjects.BuildAsync(dotnet.FilePath, Write("a.csproj"), s_release, null, Token));

        Assert.EndsWith("add the test project's framework, such as net11.0, to the app's TargetFrameworks (docs/platforms.md).", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task Other_builds_without_an_output_just_failed(int exitCode, bool chosen)
    {
        using var dotnet = new FakeCommand(new FakeAnswer { Output = "oops", ExitCode = exitCode });
        Dictionary<string, string> properties = chosen ? new() { ["TargetFramework"] = "net11.0" } : [];

        Assert.StartsWith($"Building a.csproj failed (exit code {exitCode}):",
            (await Assert.ThrowsAsync<InvalidOperationException>(() => TestProjects.BuildAsync(dotnet.FilePath, "a.csproj", properties, null, Token))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_solution_is_built_as_a_whole()
    {
        using var dotnet = new FakeCommand(new FakeAnswer { Output = "out", Error = "err", ExitCode = 3 });
        var log = new List<string>();

        Assert.Equal((3, "outerr"), await TestProjects.BuildSolutionAsync(dotnet.FilePath, "a.slnx", s_release, log.Add, Token));

        Assert.Equal(["build", "a.slnx", "-nologo", "-v:q", "-p:Configuration=Release"], dotnet.Calls.Single().Arguments);
        Assert.Equal(["dotnet build a.slnx -nologo -v:q -p:Configuration=Release", "  outerr"], log);
    }

    [Theory]
    [InlineData(0, true, true)]
    [InlineData(1, true, false)]
    [InlineData(0, false, false)]
    public async Task The_output_of_a_built_project_is_read_without_building(int exitCode, bool there, bool found)
    {
        string output = there ? Write("bin/a.dll") : PathOf("gone.dll");
        using var dotnet = new FakeCommand(new FakeAnswer { Output = output + "\n", ExitCode = exitCode });

        Assert.Equal(found ? output : null, await TestProjects.BuiltTargetPathAsync(dotnet.FilePath, "a.csproj", s_release, Token));

        Assert.Equal(["msbuild", "a.csproj", "-nologo", "-getProperty:TargetPath", "-p:Configuration=Release"], dotnet.Calls.Single().Arguments);
    }

    [Fact]
    public async Task A_project_without_an_output_has_none()
    {
        using var dotnet = new FakeCommand(new FakeAnswer { Output = "\n" });

        Assert.Null(await TestProjects.BuiltTargetPathAsync(dotnet.FilePath, "a.csproj", s_release, Token));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task The_run_settings_a_project_names_are_read_without_building(int exitCode, bool found)
    {
        using var dotnet = new FakeCommand(new FakeAnswer
        {
            Output = """{"Properties":{"VSTestSetting":"","RunSettingsFilePath":"a.runsettings","TestingPlatformCommandLineArguments":""}}""",
            ExitCode = exitCode,
        });

        ProjectRunSettings named = await TestProjects.RunSettingsAsync(dotnet.FilePath, PathOf("a.csproj"), s_release, Token);

        Assert.Equal(found ? new ProjectRunSettings(PathOf("a.runsettings"), PathOf("a.runsettings")) : ProjectRunSettings.None, named);
        Assert.Equal(["msbuild", PathOf("a.csproj"), "-nologo", "-getProperty:VSTestSetting,RunSettingsFilePath,TestingPlatformCommandLineArguments", "-p:Configuration=Release"], dotnet.Calls.Single().Arguments);
    }

    [Fact]
    public async Task Giving_up_a_build_ends_it()
    {
        using var dotnet = new FakeCommand(new FakeAnswer { DelayMilliseconds = 60_000 });
        using var cancel = new CancellationTokenSource();
        Task<(int, string)> build = TestProjects.BuildSolutionAsync(dotnet.FilePath, "a.sln", s_release, null, cancel.Token);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => build.WaitAsync(TimeSpan.FromSeconds(30), Token));
    }

    [Fact]
    public async Task A_build_given_up_leaves_no_process_behind()
    {
        using var dotnet = new FakeParent();
        using var cancel = new CancellationTokenSource();
        Task<(int, string)> build = TestProjects.BuildSolutionAsync(dotnet.FilePath, "a.sln", s_release, null, cancel.Token);
        dotnet.WaitForChild();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => build.WaitAsync(TimeSpan.FromSeconds(30), Token));
        dotnet.AssertEnded();
    }

    [Fact]
    public void Dotnet_is_told_to_be_quiet()
    {
        var environment = new Dictionary<string, string?> { ["DOTNET_NOLOGO"] = "0", ["PATH"] = "x" };

        TestProjects.SetEnvironment(environment);

        Assert.Equal(new Dictionary<string, string?> { ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1", ["DOTNET_NOLOGO"] = "1", ["PATH"] = "x" }, environment);
    }

    [Fact]
    public void Nothing_is_found_where_there_is_nothing()
    {
        Assert.Empty(TestProjects.Find(PathOf("gone/Shop/Shop.csproj")));
    }

    [Fact]
    public async Task The_real_dotnet_answers_too()
    {
        string project = PathOf("a.csproj");
        await File.WriteAllTextAsync(project, "<Project><PropertyGroup><TargetPath>gone.dll</TargetPath></PropertyGroup></Project>", Token);

        Assert.Null(await TestProjects.BuiltTargetPathAsync(project, s_none, Token));
    }

    private static readonly Dictionary<string, string> s_none = [];

    [Fact]
    public async Task The_real_dotnet_builds_a_solution()
    {
        (int exitCode, string output) = await TestProjects.BuildSolutionAsync(PathOf("gone.sln"), s_none, Token);

        Assert.Multiple(
            () => exitCode.ShouldNotBe(0),
            () => output.ShouldContain("gone.sln", Case.Sensitive));
    }

    [Fact]
    public async Task The_real_dotnet_builds_a_project() =>
        (await Should.ThrowAsync<InvalidOperationException>(() => TestProjects.BuildAsync(PathOf("gone.csproj"), s_none, Token))).Message.ShouldContain(PathOf("gone.csproj"), Case.Sensitive);

    [Fact]
    public async Task The_real_dotnet_names_the_run_settings()
    {
        string project = Write("a.csproj", "<PropertyGroup><RunSettingsFilePath>a.runsettings</RunSettingsFilePath></PropertyGroup>");

        (await TestProjects.RunSettingsAsync(project, s_none, Token)).VsTest.ShouldBe(PathOf("a.runsettings"));
    }

    [Fact]
    public async Task The_real_dotnet_names_the_frameworks()
    {
        string project = Write("a.csproj", "<PropertyGroup><TargetFrameworks>net11.0-android;net11.0</TargetFrameworks></PropertyGroup>");

        (await TestProjects.FrameworksAsync(project, s_none, Token)).All.ShouldBe(["net11.0-android", "net11.0"]);
    }

    [Fact]
    public async Task Builds_do_not_come_back_to_the_callers_context()
    {
        var context = new CallersContext();
        string output = Write("bin/a.dll");
        using var dotnet = new FakeCommand(
            Frameworks("net10.0;net11.0"),
            new FakeAnswer { WhenArgument = "--list-runtimes", Output = s_runtimes },
            new FakeAnswer { Output = output });

        // Of a project whose file names its frameworks, and of one whose file does not.
        string named = Write("named.csproj", "<PropertyGroup><TargetFrameworks>net10.0;net11.0</TargetFrameworks></PropertyGroup>");
        (await context.CheckAsync(() => TestProjects.BuildAsync(dotnet.FilePath, named, s_release, null, Token))).ShouldBe(output);
        (await context.CheckAsync(() => TestProjects.BuildAsync(dotnet.FilePath, Write("a.csproj"), s_release, null, Token))).ShouldBe(output);
        using var plain = new FakeCommand(new FakeAnswer { Output = output });
        (await context.CheckAsync(() => TestProjects.BuildSolutionAsync(plain.FilePath, "a.slnx", s_release, null, Token))).ShouldBe((0, output));
        (await context.CheckAsync(() => TestProjects.BuiltTargetPathAsync(plain.FilePath, "a.csproj", s_release, Token))).ShouldBe(output);
        await context.CheckAsync(() => TestProjects.RunSettingsAsync(plain.FilePath, "a.csproj", s_release, Token));
    }

    [Fact]
    public async Task A_project_for_WebAssembly_is_published_too()
    {
        string output = Write("bin/a.dll");
        Write("bin/dotnet.native.wasm");
        string script = Path.Combine(_root, "bin", "mutate-wasm", "wwwroot", "_framework", "dotnet.js");
        using var node = new FakeCommand(new FakeAnswer { Output = "v24.0.0", Times = 3 }, new FakeAnswer { ExitCode = 3 });
        using var dotnet = new FakeCommand(
            new FakeAnswer { WhenArgument = "build", Output = output },
            new FakeAnswer { WhenArgument = "publish", Output = " no room ", ExitCode = 1, Times = 1 },
            new FakeAnswer { WhenArgument = "publish", Output = " nothing written ", Times = 1 },
            new FakeAnswer { WhenArgument = "publish", FilePath = script });
        Environment.SetEnvironmentVariable(WasmTestApplication.NodeVariable, node.FilePath);
        try
        {
            (await ErrorAsync()).ShouldBe($"Publishing a.csproj for WebAssembly failed (exit code 1):{Environment.NewLine}no room");
            (await ErrorAsync()).ShouldBe($"Publishing a.csproj for WebAssembly failed (exit code 0):{Environment.NewLine}nothing written");
            (await new CallersContext().CheckAsync(BuildAsync)).ShouldBe(output);
            (await ErrorAsync()).ShouldBe($"a.csproj is compiled to WebAssembly, and mutate.net runs such tests with Node.js: '{node.FilePath} --version' failed (exit code 3). Install Node.js, or set MUTATE_NODE to its path.");
        }
        finally
        {
            Environment.SetEnvironmentVariable(WasmTestApplication.NodeVariable, null);
        }

        Assert.Multiple(
            () => Assert.All(node.Calls, c => c.Arguments.ShouldBe(["--version"])),
            () => WasmTestApplication.DotnetScript(output).ShouldBe(script),
            () => dotnet.Calls.Last(c => c.Arguments[0] == "publish").Arguments.ShouldBe(["publish", "a.csproj", "-nologo", "-v:q", "-p:Configuration=Release", "-p:PublishTrimmed=false", "-p:RunAOTCompilation=", "-p:WasmEnableWebcil=false", "-p:WasmFingerprintAssets=false",
                    "-p:WasmFingerprintDotnetJs=false", "-p:CompressionEnabled=false", $"-p:PublishDir={Path.Combine(_root, "bin", "mutate-wasm")}{Path.DirectorySeparatorChar}"]),
            () => WasmTestApplication.PublishArguments("a", output, "net11.0-browser", ["-p:A=b"]).Take(7).ShouldBe(["publish", "a", "-nologo", "-v:q", "-f", "net11.0-browser", "-p:A=b"]));

        // The framework goes with -f alone: as a property it would reach the projects it references.
        Task<string> BuildAsync() => TestProjects.BuildAsync(dotnet.FilePath, "a.csproj", new Dictionary<string, string>(s_release) { ["TargetFramework"] = "net11.0-browser" }, null, Token);

        async Task<string> ErrorAsync() => (await Should.ThrowAsync<InvalidOperationException>(BuildAsync)).Message;
    }

    [Fact]
    public async Task A_Node_that_is_not_there_is_a_problem()
    {
        (await WasmTestApplication.NodeProblemAsync(PathOf("no-node"), Token))!.ShouldNotBeEmpty();
        using var node = new FakeCommand(new FakeAnswer { DelayMilliseconds = 50 });
        (await new CallersContext().CheckAsync(() => WasmTestApplication.NodeProblemAsync(node.FilePath, Token))).ShouldBeNull();
        Should.Throw<ArgumentNullException>(() => WasmTestApplication.Node(null!)).ParamName.ShouldBe("variable");
    }

    [Fact]
    public async Task A_solution_is_built_for_the_frameworks_of_each_project()
    {
        using var dotnet = new FakeCommand(new FakeAnswer());

        await TestProjects.BuildSolutionAsync(dotnet.FilePath, "a.slnx", new Dictionary<string, string>(s_release) { ["TargetFramework"] = "net11.0" }, null, Token);

        dotnet.Calls.Single().Arguments.ShouldBe(["build", "a.slnx", "-nologo", "-v:q", "-p:Configuration=Release"]);
    }

    [Fact]
    public async Task A_project_with_one_framework_is_built_once()
    {
        using var dotnet = new FakeCommand(Frameworks(""), new FakeAnswer { Output = "\n" });

        await Should.ThrowAsync<InvalidOperationException>(() => TestProjects.BuildAsync(dotnet.FilePath, Write("a.csproj"), s_release, null, Token));

        dotnet.Calls.Select(c => c.Arguments[0]).ShouldBe(["build", "msbuild"]);
    }

    [Fact]
    public async Task The_last_framework_asked_for_counts_as_it_does_for_MSBuild()
    {
        using var dotnet = new FakeCommand(Frameworks("net10.0;net11.0"), new FakeAnswer { WhenArgument = "--list-runtimes", Output = s_runtimes });
        Dictionary<string, string> properties = new() { ["TargetFramework"] = "net11.0", ["targetframework"] = "net10.0" };

        (await TestProjects.ChooseFrameworkAsync(dotnet.FilePath, "a.csproj", properties, windows: false, Token)).ShouldBe("net10.0");
    }

    [Fact]
    public async Task The_frameworks_of_a_project_are_told_apart_by_what_runs_here()
    {
        using var dotnet = new FakeCommand(Frameworks("net11.0-android;net9.0;net10.0;net11.0"), new FakeAnswer { WhenArgument = "--list-runtimes", Output = s_runtimes });

        TestProjectFrameworks frameworks = await new CallersContext().CheckAsync(() => TestProjects.FrameworksAsync(dotnet.FilePath, "a.csproj", s_release, Token));

        Assert.Multiple(
            () => frameworks.All.ShouldBe(["net11.0-android", "net9.0", "net10.0", "net11.0"]),
            () => frameworks.Runnable.ShouldNotContain("net11.0-android"),
            () => frameworks.Installed.ShouldBe(["net10.0", "net11.0"], ignoreOrder: true));
    }

    [Theory]
    [InlineData("shop/src/Shop/Shop.csproj", "shop")]
    [InlineData("shop/source/Shop/Shop.csproj", "shop")]
    [InlineData("shop/Shop/Shop.csproj", "shop")]
    [InlineData("src/Shop/Shop.csproj", "")]
    [InlineData("Shop.csproj", "")]
    public void Tests_are_searched_above_the_project(string project, string expected)
    {
        string drive = Path.GetPathRoot(_root)!;

        TestProjects.SearchRoot(Path.Combine(drive, project)).TrimEnd(Path.DirectorySeparatorChar).ShouldBe(Path.Combine(drive, expected).TrimEnd(Path.DirectorySeparatorChar));
    }
}
