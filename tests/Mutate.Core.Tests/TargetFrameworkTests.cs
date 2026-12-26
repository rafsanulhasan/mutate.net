using MutateNet.Testing;

namespace MutateNet.Core.Tests;

/// <summary>Target framework names, and the choice among several.</summary>
public sealed class TargetFrameworkTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-tfm-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string name, string text)
    {
        string path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Theory]
    [InlineData("net11.0", FrameworkKind.Net, "11.0", "", null, "net11.0")]
    [InlineData(" NET10.0 ", FrameworkKind.Net, "10.0", "", null, "net10.0")]
    [InlineData("netcoreapp3.1", FrameworkKind.Net, "3.1", "", null, "netcoreapp3.1")]
    [InlineData("netstandard2.0", FrameworkKind.NetStandard, "2.0", "", null, "netstandard2.0")]
    [InlineData("net48", FrameworkKind.NetFramework, "4.8", "", null, "net48")]
    [InlineData("net481", FrameworkKind.NetFramework, "4.8.1", "", null, "net481")]
    [InlineData("net11.0-android", FrameworkKind.Net, "11.0", "android", null, "net11.0-android")]
    [InlineData("net11.0-android37", FrameworkKind.Net, "11.0", "android", "37.0", "net11.0-android37.0")]
    [InlineData("net10.0-Browser", FrameworkKind.Net, "10.0", "browser", null, "net10.0-browser")]
    [InlineData("net11.0-windows10.0.19041.0", FrameworkKind.Net, "11.0", "windows", "10.0.19041.0", "net11.0-windows10.0.19041.0")]
    public void Names_are_read_and_written(string name, FrameworkKind kind, string version, string platform, string? platformVersion, string written)
    {
        Assert.True(TargetFramework.TryParse(name, out TargetFramework? framework));
        Assert.Equal(new TargetFramework(kind, Version.Parse(version), platform, platformVersion is null ? null : Version.Parse(platformVersion)), framework);
        Assert.Equal(platform.Length > 0, framework.HasPlatform);
        Assert.Equal(written, framework.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("net")]
    [InlineData("-android")]
    [InlineData("uap10.0")]
    [InlineData("$(MyFramework)")]
    [InlineData("net11.0-android1.2.3.4.5")]
    public void Other_text_is_no_framework(string? name)
    {
        Assert.False(TargetFramework.TryParse(name, out TargetFramework? framework));
        Assert.Null(framework);
    }

    [Theory]
    [InlineData("net11.0", "net11.0", true)]
    [InlineData("net11.0", "net10.0", false)]
    [InlineData("net11.0", "net11.0-android", false)]
    [InlineData("net11.0-android", "net11.0-android37.0", true)] // the SDK fills the version in
    [InlineData("net11.0-android36.0", "net11.0-android37.0", false)]
    [InlineData("net11.0-windows10.0.19041", "net11.0-windows10.0.19041.0", true)]
    [InlineData("net11.0-windows10.0.19041", "net11.0-windows10.0.17763", false)]
    [InlineData("net11.0-ios", "net11.0-android", false)]
    [InlineData("netstandard2.0", "netcoreapp2.0", false)]
    public void A_name_matches_what_is_built_for_it(string name, string built, bool expected)
    {
        Assert.True(TargetFramework.TryParse(name, out TargetFramework? framework));
        Assert.True(TargetFramework.TryParse(built, out TargetFramework? other));
        Assert.Equal(expected, framework.Matches(other));
    }

    [Fact]
    public void An_assembly_says_what_it_was_built_for()
    {
        Assert.Equal(new TargetFramework(FrameworkKind.Net, new Version(Environment.Version.Major, 0)), TargetFramework.OfAssembly(typeof(TargetFrameworkTests).Assembly.Location));
        Assert.Null(TargetFramework.OfAssembly(Path.Combine(_root, "missing.dll")));
        Assert.Null(TargetFramework.OfAssembly(Write("text.dll", "not an assembly")));
    }

    [Fact]
    public void The_framework_of_the_tests_copy_wins_then_the_asked_one_then_the_newest()
    {
        string framework = $"net{Environment.Version.Major}.0";
        string[] frameworks = ["net12.0-android", "net12.0", framework, "net9.0"];
        string tests = Path.Combine(_root, "bin", "Shop.Tests.dll");
        string other = Write("other/Other.Tests.dll", "");
        Directory.CreateDirectory(Path.GetDirectoryName(tests)!);
        File.Copy(typeof(TargetFrameworkTests).Assembly.Location, Path.Combine(_root, "bin", "Shop.dll"));
        var selection = new FrameworkSelection { TestApplications = [other, tests], Preferred = "NET9.0" };

        Assert.Equal(framework, selection.Pick("Shop", frameworks));
        Assert.Equal("net9.0", selection.Pick("Bank", frameworks)); // no copy next to the tests
        Assert.Equal("net9.0", selection.Pick("Shop", ["net12.0", "net9.0"])); // the copy is of none of them
        Assert.Equal("net12.0", FrameworkSelection.Default.Pick("Shop", frameworks));
        Assert.Equal("net12.0-android", selection.Pick("Shop", ["net12.0-android"]));
        Assert.Null(selection.Pick("Shop", []));
    }

    [Theory]
    [InlineData("net11.0-android;net10.0;net11.0;netstandard2.0;net48", "net11.0")]
    [InlineData("net48;netstandard2.0", "netstandard2.0")]
    [InlineData("net11.0-browser;net10.0-ios", "net10.0-ios")]
    [InlineData("odd;strange", "odd")]
    [InlineData("", null)]
    public void The_newest_has_no_platform_when_there_is_one(string frameworks, string? expected) =>
        Assert.Equal(expected, TargetFrameworks.Newest(TargetFrameworks.Split(frameworks)));

    [Theory]
    [InlineData("net11.0-android;net10.0;net11.0-browser;net11.0;net9.0;netstandard2.0", false, "net11.0;net10.0;net11.0-browser;net9.0")] // no .NET 9 runtime here
    [InlineData("net11.0-windows;net11.0-ios;net48;net10.0", false, "net10.0")]
    [InlineData("net48;net11.0-browser;net11.0-windows;net11.0-ios;net10.0", true, "net10.0;net48;net11.0-windows;net11.0-browser")]
    [InlineData("net11.0-android;net11.0-ios;net11.0-maccatalyst", true, "")]
    public void Tests_run_for_the_frameworks_of_this_machine(string frameworks, bool windows, string expected) =>
        Assert.Equal(expected, string.Join(';', TargetFrameworks.Runnable(TargetFrameworks.Split(frameworks), [new Version(10, 0, 16), new Version(11, 0, 1)], windows)));

    [Fact]
    public void A_runtime_runs_its_own_major_version_from_its_minor_on() =>
        Assert.Equal(["net8.0", "net9.1", "net7.0"], TargetFrameworks.Runnable(["net9.1", "net8.0", "net7.0"], [new Version(9, 0, 1), new Version(8, 0, 1)], windows: false));

    [Theory]
    [InlineData("<Project><PropertyGroup><TargetFrameworks>net10.0;net11.0</TargetFrameworks></PropertyGroup></Project>", null, true)]
    [InlineData("<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>", null, false)]
    [InlineData("<Project />", "<Project><PropertyGroup><TargetFrameworks>net10.0</TargetFrameworks></PropertyGroup></Project>", true)]
    [InlineData("<Project />", "<Project />", false)]
    [InlineData("<Project", null, false)]
    public void Project_and_props_files_tell_whether_there_may_be_several(string project, string? props, bool expected)
    {
        Write("Directory.Build.props", props ?? "<Project />");

        Assert.Equal(expected, TargetFrameworks.MayBeSeveral(Write("src/Shop/Shop.csproj", project)));
    }

    [Fact]
    public async Task MSBuild_lists_the_frameworks_and_the_assembly()
    {
        string project = Write("Shop.csproj", "<Project />");
        using var dotnet = new FakeCommand(new FakeAnswer { Output = """
            some note
            { "Properties": { "TargetFrameworks": " net11.0-android;; net11.0;NET11.0 ", "TargetFramework": "", "AssemblyName": "Shop.App" } }
            """ });

        (IReadOnlyList<string> frameworks, string assembly) = await TargetFrameworks.ReadAsync(dotnet.FilePath, project, new Dictionary<string, string> { ["Configuration"] = "Release", ["targetframework"] = "net9.0" }, Token);

        Assert.Equal(["net11.0-android", "net11.0"], frameworks);
        Assert.Equal("Shop.App", assembly);
        Assert.Equal(["msbuild", project, "-nologo", "-getProperty:TargetFrameworks", "-getProperty:TargetFramework", "-getProperty:AssemblyName", "-p:Configuration=Release"], Assert.Single(dotnet.Calls).Arguments);
    }

    [Theory]
    [InlineData("""{ "Properties": { "TargetFrameworks": "", "TargetFramework": "net11.0", "AssemblyName": "" } }""", 0, "net11.0")]
    [InlineData("""{ "Properties": { "TargetFramework": "net11.0" } }""", 1, "")]
    [InlineData("{ broken", 0, "")]
    [InlineData("{}", 0, "")]
    [InlineData("nothing", 0, "")]
    [InlineData("""{ "Properties": [] }""", 0, "")]
    public async Task One_framework_or_no_answer(string output, int exitCode, string expected)
    {
        using var dotnet = new FakeCommand(new FakeAnswer { Output = output, ExitCode = exitCode });

        (IReadOnlyList<string> frameworks, string assembly) = await TargetFrameworks.ReadAsync(dotnet.FilePath, Write("Shop.csproj", "<Project />"), new Dictionary<string, string>(), Token);

        Assert.Multiple(
            () => frameworks.ShouldBe(expected.Length == 0 ? [] : [expected]),
            () => assembly.ShouldBe("Shop"));
    }

    [Fact]
    public async Task Dotnet_lists_its_runtimes()
    {
        using var dotnet = new FakeCommand(new FakeAnswer { Output = """
            Microsoft.AspNetCore.App 9.0.1 [/dotnet/shared/Microsoft.AspNetCore.App]
            Microsoft.NETCore.App 10.0.16 [/dotnet/shared/Microsoft.NETCore.App]
            Microsoft.NETCore.App 11.0.0-rc.1.2345 [/dotnet/shared/Microsoft.NETCore.App]
            Microsoft.NETCore.App
            Microsoft.NETCore.App odd [/dotnet/shared/Microsoft.NETCore.App]
            """ });

        (await TargetFrameworks.RuntimesAsync(dotnet.FilePath, Token)).ShouldBe([new Version(10, 0, 16), new Version(11, 0, 0)]);
        dotnet.Calls.ShouldHaveSingleItem().Arguments.ShouldBe(["--list-runtimes"]);
    }

    [Fact]
    public void One_framework_is_taken_as_it_is_even_when_unknown()
    {
        Assert.Multiple(
            () => new FrameworkSelection { Preferred = "net9.0" }.Pick("Shop", ["odd"]).ShouldBe("odd"),
            () => TargetFrameworks.Find(["net10.0", "net11.0"], (string?)null).ShouldBeNull(),
            () => TargetFrameworks.Find(["NET11.0", "net11.0"], "net11.0").ShouldBe("NET11.0")); // the first of equals
        TargetFramework.TryParse("net11.0", out TargetFramework? framework).ShouldBeTrue();
        TargetFrameworks.Find(["odd", "net11.0-android36.0", "net11.0-android"], framework with { Platform = "android", PlatformVersion = new Version(36, 0) }).ShouldBe("net11.0-android36.0");
    }

    [Fact]
    public void A_framework_is_found_by_what_it_means()
    {
        Assert.Multiple(
            () => TargetFrameworks.Find(["net10.0", "net11.0-windows10.0.19041.0"], "net11.0-windows10.0.19041").ShouldBe("net11.0-windows10.0.19041.0"),
            () => TargetFrameworks.Find(["net10.0", "odd"], "net11.0").ShouldBeNull());
    }

    [Fact]
    public void A_targets_file_counts_too()
    {
        Write("Directory.Build.targets", "<Project><PropertyGroup><TargetFrameworks>net10.0;net11.0</TargetFrameworks></PropertyGroup></Project>");

        TargetFrameworks.MayBeSeveral(Write("src/Shop/Shop.csproj", "<Project />")).ShouldBeTrue();
    }

    [Theory]
    [InlineData("net5.0", "net5.0")]
    [InlineData("netcoreapp5.0", "net5.0")]
    [InlineData("net11.0-9.0", "net11.0-9.0")] // a platform that is only a number
    [InlineData("net11.0-7", "net11.0-7.0")]
    [InlineData("net11.0-a-b1", "net11.0-a-b1.0")]
    public void Odd_names_keep_their_parts(string name, string written)
    {
        TargetFramework.TryParse(name, out TargetFramework? framework).ShouldBeTrue();
        (framework.ToString() is var text && framework.Platform.Length == 0 && framework.PlatformVersion is not null ? $"net{framework.Version}-{framework.PlatformVersion}" : text).ShouldBe(written);
    }

    [Fact]
    public void Arguments_are_needed()
    {
        TargetFramework framework = new(FrameworkKind.Net, new Version(11, 0));
        Assert.Multiple(
            () => Should.Throw<ArgumentNullException>(() => FrameworkSelection.Default.Pick("Shop", null!)).ParamName.ShouldBe("frameworks"),
            () => Should.Throw<ArgumentNullException>(() => TargetFrameworks.Split(null!)).ParamName.ShouldBe("list"),
            () => Should.Throw<ArgumentNullException>(() => TargetFrameworks.Find(null!, "net11.0")).ParamName.ShouldBe("frameworks"),
            () => Should.Throw<ArgumentNullException>(() => TargetFrameworks.Find(null!, framework)).ParamName.ShouldBe("frameworks"),
            () => Should.Throw<ArgumentNullException>(() => TargetFrameworks.Newest(null!)).ParamName.ShouldBe("frameworks"),
            () => Should.Throw<ArgumentNullException>(() => TargetFrameworks.Runnable(null!, [], windows: false)).ParamName.ShouldBe("frameworks"),
            () => Should.Throw<ArgumentNullException>(() => TargetFrameworks.CanRun(null!, windows: false)).ParamName.ShouldBe("framework"),
            () => Should.Throw<ArgumentNullException>(() => TargetFrameworks.Installed(null!, [])).ParamName.ShouldBe("framework"),
            () => Should.Throw<ArgumentNullException>(() => framework.Matches(null!)).ParamName.ShouldBe("built"));
    }

    [Fact]
    public async Task The_properties_are_needed() =>
        (await Should.ThrowAsync<ArgumentNullException>(() => TargetFrameworks.ReadAsync("dotnet", "Shop.csproj", null!, Token))).ParamName.ShouldBe("properties");

    [Theory]
    [InlineData(".NETFramework,Version=v4.8", null, "net48")]
    [InlineData(".NETStandard,Version=v2.0", null, "netstandard2.0")]
    [InlineData(".NETCoreApp,Version=v11.0", "Android36.0", "net11.0-android36.0")]
    [InlineData(".NETCoreApp,Version=v11.0", "", "net11.0")]
    [InlineData(".NETCoreApp,Version=v11.0", "Android36.x", "net11.0")]
    [InlineData("Silverlight,Version=v5.0", null, null)]
    [InlineData("Silverlight,Version=v5.0", "Android36.0", null)]
    [InlineData(null, "Android36.0", null)]
    public void The_attributes_of_an_assembly_are_read(string? framework, string? platform, string? expected)
    {
        var assembly = new System.Reflection.Emit.PersistedAssemblyBuilder(new System.Reflection.AssemblyName("Shop"), typeof(object).Assembly);
        System.Reflection.Emit.TypeBuilder own = assembly.DefineDynamicModule("Shop").DefineType("OwnAttribute", System.Reflection.TypeAttributes.Public, typeof(Attribute));
        System.Reflection.Emit.ConstructorBuilder made = own.DefineDefaultConstructor(System.Reflection.MethodAttributes.Public);
        own.CreateType();
        assembly.SetCustomAttribute(new System.Reflection.Emit.CustomAttributeBuilder(made, []));
        void Set(Type attribute, string value) =>
            assembly.SetCustomAttribute(new System.Reflection.Emit.CustomAttributeBuilder(attribute.GetConstructor([typeof(string)])!, [value]));
        Set(typeof(System.Reflection.AssemblyTitleAttribute), "Other"); // not one of the two
        if (platform is not null)
        {
            Set(typeof(System.Runtime.Versioning.TargetPlatformAttribute), platform);
        }

        if (framework is not null)
        {
            Set(typeof(System.Runtime.Versioning.TargetFrameworkAttribute), framework);
        }

        string path = Path.Combine(_root, "Shop.dll");
        assembly.Save(path);

        (TargetFramework.OfAssembly(path)?.ToString()).ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("4.8")]
    [InlineData("other1.0")]
    public void What_is_no_framework_is_refused(string? name)
    {
        TargetFramework.TryParse(name, out TargetFramework? framework).ShouldBeFalse();
        framework.ShouldBeNull();
    }

    [Fact]
    public async Task A_runtime_without_a_number_is_left_out()
    {
        using var dotnet = new FakeCommand(new FakeAnswer { Output = "Microsoft.NETCore.App next [x]\nMicrosoft.NETCore.App 11.0.1-rc.1 [x]\n" });

        (await TargetFrameworks.RuntimesAsync(dotnet.FilePath, Token)).ShouldBe([new Version(11, 0, 1)]);
    }
}
