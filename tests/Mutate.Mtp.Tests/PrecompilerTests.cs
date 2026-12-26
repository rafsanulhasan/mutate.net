using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using MutateNet.Testing;

namespace MutateNet.Mtp.Tests;

/// <summary>Compiling ahead of time, with a dotnet that only writes down how it was called.</summary>
public sealed class PrecompilerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-precompile-").FullName;
    private readonly FakeCommand _dotnet = new();

    // dotnet runs the compiler here, as it does with the one of .NET 8.
    private static readonly FakeAnswer s_compiles = new() { FileArgument = "-o", FileText = "compiled" };

    private static Precompiler.Target Here => Precompiler.Target.Current!;

    private static string Package => $"microsoft.netcore.app.crossgen2.{Here.Rid}";

    private string Cache => Path.Combine(_root, "cache");

    private string Packages => Path.Combine(_root, "packages");

    private string Output => Path.Combine(_root, "output");

    private string Application => Path.Combine(Output, "Shop.Tests.dll");

    private FakeAnswer Runtimes => new()
    {
        WhenArgument = "--list-runtimes",
        Output = $"""
            Microsoft.AspNetCore.App 10.0.2 [{_root}/shared/Microsoft.AspNetCore.App]
            Microsoft.NETCore.App 9.0.1 [{_root}/shared/Microsoft.NETCore.App]
            Microsoft.NETCore.App 10.0.1 [{_root}/shared/Microsoft.NETCore.App]
            Microsoft.NETCore.App 10.0.2 [{_root}/shared/Microsoft.NETCore.App]
            Microsoft.NETCore.App 11.0.0 [{_root}/shared/Microsoft.NETCore.App]

            """,
    };

    public PrecompilerTests()
    {
        Directory.CreateDirectory(Output);
        StandIns.Compile(Application, "public class Tests { }");
        StandIns.Compile(Path.Combine(Output, "Shop.dll"), "public class Shop { }");
        File.WriteAllBytes(Path.Combine(Output, "native.dll"), StandIns.NativeProgram());
        File.WriteAllText(Path.Combine(Output, "broken.dll"), "no assembly");
        Runs("10.0.0");
        _dotnet.Answer(Runtimes, s_compiles);
    }

    public void Dispose()
    {
        _dotnet.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private void Runs(string version) => File.WriteAllText(
        Path.Combine(Output, "Shop.Tests.runtimeconfig.json"),
        $$"""{ "runtimeOptions": { "framework": { "name": "Microsoft.NETCore.App", "version": "{{version}}" } } }""");

    /// <summary>Puts the fake compiler where NuGet would.</summary>
    private static void Install(string folder, bool complete = true)
    {
        string package = Path.Combine(folder, Package, "10.0.2");
        Directory.CreateDirectory(Path.Combine(package, "tools"));
        File.WriteAllText(Path.Combine(package, "tools", "crossgen2.dll"), "");
        if (complete)
        {
            File.WriteAllText(Path.Combine(package, ".nupkg.metadata"), "{}");
        }
    }

    private Precompiler New(long limit = long.MaxValue, TimeProvider? time = null) => new(Cache, _dotnet.FilePath, Packages, limit, time ?? TimeProvider.System);

    private List<FakeCall> Compilations => [.. _dotnet.Calls.Where(c => c.Arguments[0].EndsWith("crossgen2.dll", StringComparison.Ordinal))];

    private string Text(string file) => File.ReadAllText(Path.Combine(Output, file));

    [Fact]
    public void Every_assembly_is_compiled_once_and_replaced()
    {
        Install(Packages);
        string original = Path.Combine(_root, "original.dll");
        File.Move(Path.Combine(Output, "Shop.dll"), original);
        Assert.True(TestSandbox.TryCreateHardLink(Path.Combine(Output, "Shop.dll"), original, OperatingSystem.IsWindows()));
        byte[] before = File.ReadAllBytes(original);
        byte[] tests = File.ReadAllBytes(Application);
        Precompiler precompiler = New();

        Assert.Equal(2, precompiler.Compile(Application));

        Assert.Equal(("compiled", "compiled", "no assembly"), (Text("Shop.dll"), Text("Shop.Tests.dll"), Text("broken.dll")));
        Assert.Equal(before, File.ReadAllBytes(original));
        Assert.Equal(2, Compilations.Count);
        IReadOnlyList<string> arguments = Compilations.Single(c => c.Arguments[1].EndsWith("Shop.dll", StringComparison.Ordinal)).Arguments;
        Assert.Equal(
            ["-r", Path.Combine(Output, "*.dll"), "-r", Path.Combine(_root + "/shared/Microsoft.AspNetCore.App", "10.0.2", "*.dll"), "-r", Path.Combine(_root + "/shared/Microsoft.NETCore.App", "10.0.2", "*.dll"),
                "--targetos:" + Here.Os, "--targetarch:" + Here.Architecture, "-O"],
            arguments.Skip(4));

        // The same assemblies again, in this process and in the next.
        foreach (Precompiler again in (Precompiler[])[precompiler, New()])
        {
            File.WriteAllBytes(Path.Combine(Output, "Shop.dll"), before);
            File.WriteAllBytes(Application, tests);
            Assert.Equal(2, again.Compile(Application));
            Assert.Equal("compiled", Text("Shop.dll"));
        }

        Assert.Equal(2, Compilations.Count);
    }

    [Fact]
    public async Task Preparing_fills_the_cache_and_changes_nothing()
    {
        Install(Packages);
        byte[] before = File.ReadAllBytes(Application);
        Precompiler precompiler = New();

        await precompiler.PrepareAsync([Application], ["shop"]);

        Assert.Equal(before, File.ReadAllBytes(Application));
        Assert.EndsWith("Shop.Tests.dll", Assert.Single(Compilations).Arguments[1], StringComparison.Ordinal);
        Assert.Equal(2, precompiler.Compile(Application));
        Assert.Equal(2, Compilations.Count);
    }

    [Fact]
    public async Task Preparing_a_missing_application_does_nothing()
    {
        await New().PrepareAsync([Path.Combine(_root, "nowhere", "Shop.Tests.dll")], []);

        Assert.Empty(Compilations);
    }

    [Fact]
    public void What_a_stopped_run_left_half_done_is_deleted_after_an_hour()
    {
        Install(Packages);
        Directory.CreateDirectory(Cache);
        string old = Path.Combine(Cache, "a.dll.1");
        string recent = Path.Combine(Cache, "b.dll.2");
        File.WriteAllText(old, "");
        File.WriteAllText(recent, "");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-2));

        New().Compile(Application);

        Assert.Equal((false, true), (File.Exists(old), File.Exists(recent)));
    }

    [Fact]
    public void A_compiler_that_is_a_program_is_started_itself()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Symbolic links need a privilege on Windows.");
        Install(Packages);
        using var compiler = new FakeCommand(s_compiles);
        File.CreateSymbolicLink(Path.Combine(Packages, Package, "10.0.2", "tools", "crossgen2"), compiler.FilePath);

        Assert.Equal(2, New().Compile(Application));

        Assert.Equal(2, compiler.Calls.Count);
        Assert.Empty(Compilations);
    }

    [Fact]
    public void An_assembly_that_cannot_be_compiled_stays_as_it_is()
    {
        Install(Packages);
        _dotnet.Answer(Runtimes, new FakeAnswer { FileArgument = "-o", FileText = "half", ExitCode = 1 });
        byte[] before = File.ReadAllBytes(Application);

        Assert.Equal(0, New().Compile(Application));

        Assert.Equal(before, File.ReadAllBytes(Application));
        Assert.Empty(Directory.GetFiles(Cache));
    }

    [Fact]
    public void The_compiler_is_restored_once_when_NuGet_does_not_have_it()
    {
        // Restored, but not complete: the metadata file is missing.
        Install(Packages, complete: false);
        // A clock of its own: the times of the files are from it, not from the machine.
        var time = new SettableTime(DateTimeOffset.UtcNow.AddDays(-30));

        Assert.Multiple(
            () => New(time: time).Compile(Application).ShouldBe(0),
            () => File.ReadAllText(Directory.GetFiles(Path.Combine(Cache, "crossgen2"), "*.failed").ShouldHaveSingleItem()).ShouldBeEmpty());

        FakeCall restore = _dotnet.Calls.Where(c => c.Arguments[0] == "restore").ShouldHaveSingleItem();
        Assert.Multiple(
            () => restore.Arguments[2..].ShouldBe(["-nologo", "-v:q", "-p:RestorePackagesPath=" + Path.Combine(Cache, "crossgen2"), "-p:ImportDirectoryBuildProps=false", "-p:ImportDirectoryBuildTargets=false", "-p:ImportDirectoryPackagesProps=false"]),
            () => File.ReadAllText(restore.Arguments[1]).ShouldContain($"""<PackageDownload Include="{Package}" Version="[10.0.2]" />""", Case.Sensitive));

        // Not tried again the same day, but the next.
        time.Now += TimeSpan.FromHours(23);
        Assert.Multiple(
            () => New(time: time).Compile(Application).ShouldBe(0),
            () => _dotnet.Calls.Where(c => c.Arguments[0] == "restore").ShouldHaveSingleItem());
        time.Now += TimeSpan.FromHours(1);
        Install(Path.Combine(Cache, "crossgen2"));
        File.Delete(Path.Combine(Cache, "crossgen2", Package, "10.0.2", ".nupkg.metadata"));
        Assert.Multiple(
            () => New(time: time).Compile(Application).ShouldBe(0),
            () => _dotnet.Calls.Count(c => c.Arguments[0] == "restore").ShouldBe(2));

        File.WriteAllText(Path.Combine(Cache, "crossgen2", Package, "10.0.2", ".nupkg.metadata"), "{}");
        New(time: time).Compile(Application).ShouldBe(2);
    }

    [Theory]
    [InlineData("12.0.0")]
    [InlineData("ten")]
    public void Nothing_is_compiled_for_a_runtime_that_is_not_there(string version)
    {
        Install(Packages);
        Runs(version);

        Assert.Equal(0, New().Compile(Application));
        Assert.Empty(Compilations);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/nuget")]
    public void Compiled_assemblies_and_packages_are_in_the_users_folders(string? packages)
    {
        (string, string, string) places = Precompiler.Defaults(name => name == "NUGET_PACKAGES" ? packages : "other", f => f == Environment.SpecialFolder.LocalApplicationData ? "/local" : "/home");

        places.ShouldBe((Path.Combine("/local", "mutate.net", "precompiled"), "dotnet", packages is "/nuget" ? "/nuget" : Path.Combine("/home", ".nuget", "packages")));
    }

    [Fact]
    public void The_users_own_cache_is_left_alone_when_there_is_nothing_to_compile()
    {
        File.Delete(Path.ChangeExtension(Application, ".runtimeconfig.json"));

        new Precompiler().Compile(Application).ShouldBe(0);
    }

    [Fact]
    public void Nothing_is_compiled_without_dotnet_or_a_runtime_configuration()
    {
        Install(Packages);
        Assert.Equal(0, new Precompiler(Cache, Path.Combine(_root, "no-dotnet"), Packages, long.MaxValue, TimeProvider.System).Compile(Application));
        File.Delete(Path.ChangeExtension(Application, ".runtimeconfig.json"));
        Assert.Equal(0, New().Compile(Application));
        Assert.Empty(Compilations);
    }

    [Fact]
    public void A_cache_that_cannot_be_written_is_no_reason_to_fail()
    {
        Install(Packages);
        File.WriteAllText(Cache, "a file, not a folder");

        Assert.Equal(0, New().Compile(Application));
    }

    [Fact]
    public void The_cache_keeps_what_was_used_last()
    {
        Install(Packages);
        Directory.CreateDirectory(Cache);
        string old = Path.Combine(Cache, "old.dll");
        File.WriteAllText(old, "12345678");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-3));

        New(limit: 24).Compile(Application);
        Assert.True(File.Exists(old));
        Assert.Equal(3, Directory.GetFiles(Cache, "*.dll").Length);

        New(limit: 23).Compile(Application);
        Assert.False(File.Exists(old));
        Assert.Equal(2, Directory.GetFiles(Cache, "*.dll").Length);
    }

    [Fact]
    public void The_key_changes_with_the_content_the_runtime_and_the_machine()
    {
        Precompiler.Target other = Here with { Rid = "other" };
        string[] keys = [Precompiler.Key([1], "10.0.1", Here), Precompiler.Key([2], "10.0.1", Here), Precompiler.Key([1], "10.0.2", Here), Precompiler.Key([1], "10.0.1", other)];

        Assert.Equal(4, keys.Distinct().Count());
        Assert.Equal(keys[0], Precompiler.Key([1], "10.0.1", Here));
    }

    [Theory]
    [InlineData("""{ "runtimeOptions": { "framework": { "name": "Microsoft.NETCore.App", "version": "10.0.0" } } }""", "10.0.0")]
    [InlineData("""{ "runtimeOptions": { "framework": { "name": "Microsoft.AspNetCore.App", "version": "10.0.3" } } }""", "10.0.3")]
    [InlineData("""{ "runtimeOptions": { "frameworks": [{ "name": "Microsoft.AspNetCore.App", "version": "9.0.0" }, { "name": "Microsoft.NETCore.App", "version": "10.0.0" }] } }""", "10.0.0")]
    [InlineData("""{ "runtimeOptions": { } }""", null)]
    [InlineData("""{ "runtimeOptions": { "frameworks": [] } }""", null)]
    [InlineData("{ }", null)]
    [InlineData("""{ "runtimeOptions": { "framework": "x" } }""", null)]
    [InlineData("no json", null)]
    public void The_runtime_configuration_says_which_version_runs(string text, string? expected)
    {
        string path = Path.Combine(_root, "a.runtimeconfig.json");
        File.WriteAllText(path, text);

        Assert.Equal(expected, Precompiler.Framework(path));
        Assert.Null(Precompiler.Framework(path + ".missing"));
    }

    [Fact]
    public void Runtimes_are_read_from_dotnets_list()
    {
        IReadOnlyList<Precompiler.Runtime> runtimes = Precompiler.Runtimes("A.App 10.0.1-rc.1 [/a b/A.App]\r\nnot a runtime\nA.App x [/a]\n\n");

        Precompiler.Runtime runtime = Assert.Single(runtimes);
        Assert.Equal(new Precompiler.Runtime("A.App", "10.0.1-rc.1", 10, Path.Combine("/a b/A.App", "10.0.1-rc.1")), runtime);
        Assert.Same(runtime, Precompiler.Best(runtimes, "A.App", "10.0.0"));
        Assert.Null(Precompiler.Best(runtimes, "B.App", "10.0.0"));
        Assert.Null(Precompiler.Best(runtimes, "A.App", "9.0.0"));
    }

    [Theory]
    [InlineData("windows", Architecture.X64, "win-x64", "windows", "x64", "win-x64")]
    [InlineData("osx", Architecture.Arm64, "osx-arm64", "osx", "arm64", "osx-arm64")]
    [InlineData("linux", Architecture.X64, "ubuntu.24.04-x64", "linux", "x64", "linux-x64")]
    [InlineData("linux", Architecture.Arm64, "linux-musl-arm64", "linux", "arm64", "linux-musl-arm64")]
    [InlineData("linux", Architecture.X64, "alpine.3.20-x64", "linux", "x64", "linux-musl-x64")]
    public void The_target_is_this_machine(string os, Architecture architecture, string identifier, string targetOs, string targetArchitecture, string rid)
    {
        Precompiler.Target target = Precompiler.Target.For(os, architecture, identifier)!;

        Assert.Equal((targetOs, targetArchitecture, rid), (target.Os, target.Architecture, target.Rid));
        Assert.Equal(architecture == Architecture.X64 ? Machine.Amd64 : Machine.Arm64, target.Machine);
        Assert.Null(Precompiler.Target.For(null, architecture, identifier));
        Assert.Null(Precompiler.Target.For(os, Architecture.S390x, identifier));
    }

    [Fact]
    public void Only_assemblies_of_intermediate_language_that_run_here_can_be_compiled()
    {
        Assert.True(Precompiler.CanCompile(Application, Here));
        Assert.False(Precompiler.CanCompile(Path.Combine(Output, "native.dll"), Here));
        Assert.False(Precompiler.CanCompile(Path.Combine(Output, "broken.dll"), Here));
        // The core library is compiled already.
        Assert.False(Precompiler.CanCompile(typeof(object).Assembly.Location, Here));
    }

    [Fact]
    public async Task A_program_that_takes_too_long_is_stopped_with_all_it_started()
    {
        using var slow = new FakeCommand(new FakeAnswer { StartsChild = true, DelayMilliseconds = 60_000 });

        Precompiler.Run(slow.FilePath, [], TimeSpan.FromSeconds(5)).ShouldBe((-1, ""));

        FakeCall call = slow.Starts.ShouldHaveSingleItem();
        (await FakeCommand.EndsAsync(call.ProcessId)).ShouldBeTrue();
        (await FakeCommand.EndsAsync(call.ChildId!.Value)).ShouldBeTrue();
    }

    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void An_assembly_that_is_used_again_counts_as_used_now()
    {
        Install(Packages);
        byte[] tests = File.ReadAllBytes(Application), shop = File.ReadAllBytes(Path.Combine(Output, "Shop.dll"));
        New().Compile(Application);
        File.WriteAllBytes(Application, tests);
        File.WriteAllBytes(Path.Combine(Output, "Shop.dll"), shop);
        var time = new SettableTime(new DateTimeOffset(2040, 1, 1, 0, 0, 0, TimeSpan.Zero));

        Assert.Multiple(
            () => New(time: time).Compile(Application).ShouldBe(2),
            () => Assert.All(Directory.GetFiles(Cache, "*.dll"), f => File.GetLastWriteTimeUtc(f).ShouldBe(time.Now.UtcDateTime)));
    }

    /// <summary>The place of a file of the test application in the cache.</summary>
    private string Cached(string file) => Path.Combine(Cache, Precompiler.Key(File.ReadAllBytes(Path.Combine(Output, file)), "10.0.2", Here) + ".dll");

    [Fact]
    public void One_assembly_that_cannot_be_compiled_does_not_stop_the_others()
    {
        Install(Packages);
        _dotnet.Answer(Runtimes, new FakeAnswer { WhenArgument = Path.Combine(Output, "Shop.dll"), ExitCode = 1 }, s_compiles);
        byte[] shop = File.ReadAllBytes(Path.Combine(Output, "Shop.dll"));

        Assert.Multiple(
            () => New().Compile(Application).ShouldBe(1),
            () => Text("Shop.Tests.dll").ShouldBe("compiled"),
            () => File.ReadAllBytes(Path.Combine(Output, "Shop.dll")).ShouldBe(shop));
    }

    [Fact]
    public void Only_libraries_are_compiled()
    {
        Install(Packages);
        File.Copy(Path.Combine(Output, "Shop.dll"), Path.Combine(Output, "Shop.bak"));

        New().Compile(Application).ShouldBe(2);

        Text("Shop.bak").ShouldNotBe("compiled");
    }

    [Fact]
    public void A_replacement_left_by_a_stopped_run_is_overwritten()
    {
        Install(Packages);
        File.WriteAllText(Path.Combine(Output, "Shop.dll.mutate"), "half");

        Assert.Multiple(
            () => New().Compile(Application).ShouldBe(2),
            () => Text("Shop.dll").ShouldBe("compiled"));
    }

    [Fact]
    public void An_assembly_that_cannot_be_replaced_is_no_reason_to_fail()
    {
        Install(Packages);
        Directory.CreateDirectory(Path.Combine(Output, "Shop.dll.mutate"));

        Should.NotThrow(() => New().Compile(Application)).ShouldBe(0);
    }

    [Fact]
    public async Task Two_runs_can_compile_the_same_assembly_at_once()
    {
        Install(Packages);
        _dotnet.Answer(Runtimes, new FakeAnswer { FileArgument = "-o", FileText = "compiled", DelayMilliseconds = 2000 });
        string other = Directory.CreateDirectory(Path.Combine(_root, "other")).FullName;
        foreach (string file in Directory.GetFiles(Output))
        {
            File.Copy(file, Path.Combine(other, Path.GetFileName(file)));
        }

        int[] compiled = await Task.WhenAll(
            Task.Run(() => New().Compile(Application), TestContext.Current.CancellationToken),
            Task.Run(() => New().Compile(Path.Combine(other, "Shop.Tests.dll")), TestContext.Current.CancellationToken));

        Assert.Multiple(
            () => compiled.ShouldBe([2, 2]),
            () => Compilations.Count.ShouldBe(4));
    }

    [Fact]
    public void An_assembly_for_this_processor_alone_can_be_compiled_and_one_for_another_cannot()
    {
        string file = Path.Combine(Output, "Shop.dll");
        byte[] bytes = File.ReadAllBytes(file);
        int machine = BitConverter.ToInt32(bytes, 0x3c) + 4;
        bool For(Machine processor)
        {
            BitConverter.GetBytes((ushort)processor).CopyTo(bytes, machine);
            File.WriteAllBytes(file, bytes);
            return Precompiler.CanCompile(file, Here);
        }

        Assert.Multiple(
            () => For(Machine.I386).ShouldBeTrue(),
            () => For(Here.Machine).ShouldBeTrue(),
            () => For(Here.Machine == Machine.Amd64 ? Machine.Arm64 : Machine.Amd64).ShouldBeFalse());
    }

    [Fact]
    public void A_compiler_that_was_restored_is_used_at_once()
    {
        Install(Path.Combine(Cache, "crossgen2"), complete: false);
        _dotnet.Answer(Runtimes, new FakeAnswer { WhenArgument = "restore", FilePath = Path.Combine(Cache, "crossgen2", Package, "10.0.2", ".nupkg.metadata"), FileText = "{}" }, s_compiles);

        Assert.Multiple(
            () => New().Compile(Application).ShouldBe(2),
            () => Directory.GetFiles(Path.Combine(Cache, "crossgen2")).ShouldBeEmpty());
    }

    [Fact]
    public void A_package_without_a_compiler_is_no_reason_to_fail()
    {
        Install(Packages);
        File.Delete(Path.Combine(Packages, Package, "10.0.2", "tools", "crossgen2.dll"));

        Assert.Multiple(
            () => Should.NotThrow(() => New().Compile(Application)).ShouldBe(0),
            () => _dotnet.Calls.Count(c => c.Arguments[0] == "restore").ShouldBe(1));
    }

    [Fact]
    public void The_compiler_can_be_a_program_for_Windows()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Symbolic links need a privilege on Windows.");
        Install(Packages);
        using var compiler = new FakeCommand(s_compiles);
        File.CreateSymbolicLink(Path.Combine(Packages, Package, "10.0.2", "tools", "crossgen2.exe"), compiler.FilePath);

        New().Compile(Application).ShouldBe(2);

        compiler.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public void Only_assemblies_and_unfinished_ones_are_deleted_from_the_cache()
    {
        Install(Packages);
        Directory.CreateDirectory(Cache);
        var time = new SettableTime(new DateTimeOffset(2040, 1, 1, 0, 0, 0, TimeSpan.Zero));
        string notes = Path.Combine(Cache, "notes.txt"), hour = Path.Combine(Cache, "a.dll.1"), more = Path.Combine(Cache, "b.dll.2");
        foreach ((string file, TimeSpan age) in (ReadOnlySpan<(string, TimeSpan)>)[(notes, TimeSpan.FromDays(9)), (hour, TimeSpan.FromHours(1)), (more, TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1))])
        {
            File.WriteAllText(file, "more than the limit");
            File.SetLastWriteTimeUtc(file, (time.Now - age).UtcDateTime);
        }

        New(limit: 16, time).Compile(Application);

        Directory.GetFiles(Cache).Order().ShouldBe(new[] { notes, hour, Directory.GetFiles(Cache, "*.dll")[0], Directory.GetFiles(Cache, "*.dll")[1] }.Order());
    }

    [Fact]
    public void An_assembly_that_left_the_cache_is_compiled_again()
    {
        Install(Packages);
        byte[] tests = File.ReadAllBytes(Application), shop = File.ReadAllBytes(Path.Combine(Output, "Shop.dll"));
        string[] cached = [Cached("Shop.dll"), Cached("Shop.Tests.dll")];
        Precompiler precompiler = New(limit: 0);
        precompiler.Compile(Application).ShouldBe(2);
        cached.ShouldAllBe(f => !File.Exists(f));
        File.WriteAllBytes(Application, tests);
        File.WriteAllBytes(Path.Combine(Output, "Shop.dll"), shop);

        Assert.Multiple(
            () => precompiler.Compile(Application).ShouldBe(2),
            () => Compilations.Count.ShouldBe(4));
    }

    [Fact]
    public void A_program_that_cannot_be_started_gives_no_output() =>
        Precompiler.Run(Path.Combine(_root, "nothing"), [], TimeSpan.FromSeconds(5)).ShouldBe((-1, ""));

    [Fact]
    public void Output_that_never_ends_is_left_out()
    {
        // What it started keeps the pipe open.
        using var program = new FakeCommand(new FakeAnswer { StartsChild = true, Output = "text", ExitCode = 3 });
        try
        {
            Precompiler.Run(program.FilePath, [], TimeSpan.FromSeconds(30)).ShouldBe((3, ""));
        }
        finally
        {
            using var child = System.Diagnostics.Process.GetProcessById(program.Calls[0].ChildId!.Value);
            child.Kill();
        }
    }

    [Fact]
    public void Programs_start_without_the_variables_of_this_process()
    {
        using var program = new FakeCommand(new FakeAnswer { Output = "text" });

        Precompiler.Run(program.FilePath, ["a b"], TimeSpan.FromSeconds(30)).ShouldBe((0, "text"));

        Assert.Multiple(
            () => program.Calls[0].Arguments.ShouldBe(["a b"]),
            () => program.Calls[0].Variables["DOTNET_NOLOGO"].ShouldBe("1"));
    }

    [Fact]
    public void This_machine_is_named_as_the_compiler_names_it() =>
        Here.Os.ShouldBe(OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "osx" : "linux");
}
