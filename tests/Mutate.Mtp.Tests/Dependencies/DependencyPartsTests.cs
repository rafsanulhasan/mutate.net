using System.Text;
using System.Text.Json;
using MutateNet.Mtp.Dependencies;

namespace MutateNet.Mtp.Tests.Dependencies;

/// <summary>The small parts that <see cref="TestDependencies"/> is made of.</summary>
public sealed class DependencyPartsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-parts-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("Npgsql", "Npgsql.NpgsqlConnection", ".ctor", "", false, "Outside")]
    [InlineData("System.Net.Sockets", "System.Net.Sockets.Socket", ".ctor", "", false, "Outside")]
    [InlineData("System.Runtime", "System.Environment", "GetEnvironmentVariable", "System.String", true, "Outside")]
    [InlineData("System.Runtime", "System.Environment", "get_NewLine", "", true, "None")]
    [InlineData("System.Net.Http", "System.Net.Http.HttpClient", ".ctor", "", false, "Outside")]
    [InlineData("System.Net.Http", "System.Net.Http.HttpClient", ".ctor", "System.Net.Http.HttpMessageHandler", false, "None")]
    [InlineData("System.Net.Http", "System.Net.Http.SocketsHttpHandler", ".ctor", "", false, "Outside")]
    [InlineData("System.Runtime", "System.IO.File", "ReadAllText", "System.String", true, "Files")]
    [InlineData("System.Runtime", "System.IO.StreamReader", ".ctor", "System.String", false, "Files")]
    [InlineData("System.Runtime", "System.IO.StreamReader", ".ctor", "System.IO.Stream", false, "None")]
    [InlineData("Microsoft.AspNetCore.Mvc.Core", "Microsoft.AspNetCore.Mvc.ControllerBase", ".ctor", "", false, "AnyCode")]
    [InlineData("Microsoft.AspNetCore.Components", "Microsoft.AspNetCore.Components.ComponentBase", ".ctor", "", false, "None")]
    [InlineData("System.Runtime", "System.Type", "GetType", "System.String", true, "AnyCode")]
    [InlineData("System.Runtime", "System.Type", "GetType", "", false, "None")]
    [InlineData("System.Runtime", "System.Type", "GetMethods", "", false, "AnyCode")]
    [InlineData("System.Runtime", "System.Type", "get_Name", "", false, "None")]
    [InlineData("System.Runtime", "System.Reflection.Assembly", "GetTypes", "", false, "AnyCode")]
    [InlineData("System.Runtime", "System.Reflection.Assembly", "GetManifestResourceStream", "System.String", false, "None")]
    [InlineData("System.Runtime", "System.Reflection.Assembly", "get_Location", "", false, "None")]
    [InlineData("System.Runtime", "System.AppDomain", "GetAssemblies", "", false, "AnyCode")]
    [InlineData("System.Runtime", "System.Activator", "CreateInstance", "System.Type", true, "AnyCode")]
    [InlineData("System.Runtime", "System.Activator", "CreateInstance", "", true, "None")]
    [InlineData("Microsoft.CSharp", "Microsoft.CSharp.RuntimeBinder.Binder", "InvokeMember", "", true, "AnyCode")]
    [InlineData("System.Runtime", "System.Math", "Max", "System.Int32", true, "None")]
    public void What_a_library_member_can_reach(string assembly, string type, string member, string parameters, bool isStatic, string expected) =>
        LibraryReach.Of(assembly, type, member, parameters.Length == 0 ? [] : [parameters], isStatic).ToString().ShouldBe(expected);

    [Fact]
    public void Parts_of_an_application_are_its_own_or_come_from_packages()
    {
        (HashSet<string> own, HashSet<string> packaged) = ApplicationFiles.Libraries(Encoding.UTF8.GetBytes("""
            {
              "libraries": { "Shop/1.0.0": { "type": "project" }, "Json/13.0.0": { "type": "package" }, "Plain/1.0.0": { "type": "reference" } },
              "targets": { "net11.0": {
                "Shop/1.0.0": { "runtime": { "Shop.dll": {} }, "resources": { "nl/Shop.resources.dll": {} } },
                "Json/13.0.0": { "runtime": { "lib/net6.0/Json.dll": {} }, "native": { "runtimes/linux/libjson.so": {} } },
                "Plain/1.0.0": { "runtime": { "Plain.dll": {} } } } }
            }
            """));

        Assert.Multiple(
            () => own.ShouldBe(["Shop.dll"]),
            () => packaged.ShouldBe(["Json.dll", "libjson.so"], ignoreOrder: true),
            () => Should.Throw<JsonException>(() => ApplicationFiles.Libraries("{"u8.ToArray())),
            () => Should.Throw<KeyNotFoundException>(() => ApplicationFiles.Libraries("{}"u8.ToArray())));
    }

    [Theory]
    [InlineData("TestResults/run.html", true)]
    [InlineData("shop.LOG", true)]
    [InlineData("a.trx", true)]
    [InlineData("appsettings.json", false)]
    public void What_a_test_run_leaves_does_not_count(string file, bool leftBehind) => ApplicationFiles.IsLeftBehind(file).ShouldBe(leftBehind);

    [Fact]
    public void The_runtimes_are_the_installed_ones_that_the_settings_ask_for()
    {
        string settings = Path.Combine(_root, "a.runtimeconfig.json");
        string Versions(string options)
        {
            File.WriteAllText(settings, $$"""{ "runtimeOptions": { {{options}} } }""");
            return ApplicationFiles.RuntimeVersions(settings);
        }

        string asked = $"{Environment.Version.Major}.{Environment.Version.Minor}.0";
        Assert.Multiple(
            () => Versions($$""" "framework": { "name": "Microsoft.NETCore.App", "version": "{{asked}}" } """).ShouldStartWith($"Microsoft.NETCore.App={asked}:"),
            () => Versions($$""" "framework": { "name": "Microsoft.NETCore.App", "version": "{{asked}}" } """).ShouldContain(Environment.Version.ToString(3)),
            () => Versions(""" "frameworks": [{ "name": "No.Such", "version": "1.0.0" }] """).ShouldBe("No.Such=1.0.0:"),
            () => Versions("").ShouldBeEmpty(),
            () => ApplicationFiles.RuntimeVersions(Path.Combine(_root, "none.json")).ShouldBeEmpty());
    }

    [Fact]
    public void A_library_that_asks_for_the_loaded_assemblies_looks_for_code()
    {
        string none = Path.Combine(_root, "none.dll");
        File.WriteAllText(none, "no assembly");
        Assert.Multiple(
            // xUnit's runner looks for tests; Shouldly only compares.
            () => ApplicationFiles.LooksThroughAssemblies(typeof(NSubstitute.Substitute).Assembly.Location).ShouldBeFalse(),
            () => ApplicationFiles.LooksThroughAssemblies(typeof(MutateNet.Mtp.Tests.Dependencies.Looking).Assembly.Location).ShouldBeTrue(),
            () => Should.Throw<BadImageFormatException>(() => ApplicationFiles.LooksThroughAssemblies(none)));
    }

    [Theory]
    [InlineData("Xunit.AutoGenerated._12ab/Main", "Xunit.AutoGenerated/Main")]
    [InlineData("Shop.Sums", "Shop.Sums")]
    public void The_random_part_of_a_name_is_left_out(string name, string expected) => CompilerNames.WithoutChance(name).ShouldBe(expected);

    [Theory]
    [InlineData("<Add>b__12_0", true)]
    [InlineData("Add", false)]
    [InlineData("a<b", false)]
    public void Names_made_by_the_compiler_have_angle_brackets(string name, bool generated) => CompilerNames.IsGenerated(name).ShouldBe(generated);
}

/// <summary>Looks through the loaded assemblies, as some libraries do.</summary>
internal static class Looking
{
    public static int Count() => AppDomain.CurrentDomain.GetAssemblies().Length;
}
