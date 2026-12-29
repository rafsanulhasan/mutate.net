using MutateNet.Cli;

namespace MutateNet.Cli.Tests.Reuse;

/// <summary>The C# repository of <see cref="CSharpReuseTests"/>, after its first run.</summary>
public sealed class CSharpRepository : IAsyncLifetime
{
    internal static readonly string[] Arguments = ["--project", "{root}/Shop/Shop.csproj", "--test-project", "{root}/Shop.Tests/Shop.Tests.csproj"];

    // A test per sum, by what makes it strict.
    internal static readonly string[] Sums =
    [
        "Control", "Helper", "HelperOfHelper", "SharedFile", "Fixture", "BaseClass", "Generated", "Library", "Interface", "StaticField", "TestData", "Lambda", "Iterator", "Generic", "Attribute", "Reflection",
        "ReadFile", "CopiedFile", "Package", "Constant", "Setting", "Sdk",
    ];

    internal ReuseSandbox Sandbox { get; } = new();

    internal Verdicts Before { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await PackageFeed.WriteAsync(Sandbox);
        Sandbox.Write("Directory.Build.props", """
            <Project>
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
            </Project>
            """);
        Sandbox.Write("Shop/Shop.csproj", """<Project Sdk="Microsoft.NET.Sdk" />""");
        Sandbox.Write("Shop/Sums.cs", $$"""
            namespace Shop;

            public static class Sums
            {
            {{string.Join('\n', Sums.Select(s => $"    public static int {s}(int a, int b) => a + b;"))}}
            }
            """);
        Sandbox.Write("Library/Library.csproj", """<Project Sdk="Microsoft.NET.Sdk" />""");
        Sandbox.Write("Library/Rules.cs", "namespace Library; public static class Rules { public static bool Strict() => true; }");
        Sandbox.Write("Shared/Shared.cs", "internal static class Shared { public static bool Strict() => true; }");
        Sandbox.Write("Shop.Tests/generated.txt", "true");
        Sandbox.Write("Shop.Tests/read.txt", "strict");
        Sandbox.Write("Shop.Tests/copied.txt", "strict");
        Sandbox.Write("Shop.Tests/Shop.Tests.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <DefineConstants Condition="$(NETCoreSdkVersion.StartsWith('10.'))">$(DefineConstants);SDK10</DefineConstants>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="xunit.v3.mtp-v2" Version="4.0.4" />
                <PackageReference Include="Mutate.Reuse.Rates" Version="1.0.0" />
                <ProjectReference Include="../Shop/Shop.csproj" />
                <ProjectReference Include="../Library/Library.csproj" />
                <Compile Include="../Shared/Shared.cs" Link="Shared.cs" />
                <Content Include="copied.txt" CopyToOutputDirectory="PreserveNewest" />
                <RuntimeHostConfigurationOption Include="Shop.Lenient" Value="false" />
              </ItemGroup>
              <Target Name="Generate" BeforeTargets="CoreCompile">
                <PropertyGroup>
                  <Generated>$(IntermediateOutputPath)Generated.g.cs</Generated>
                  <Strict>$([System.IO.File]::ReadAllText('$(MSBuildProjectDirectory)/generated.txt').Trim())</Strict>
                </PropertyGroup>
                <WriteLinesToFile File="$(Generated)" Lines="internal static class Generated { public static bool Strict() => $(Strict)%3B }" Overwrite="true" WriteOnlyWhenDifferent="true" />
                <ItemGroup><Compile Include="$(Generated)" /></ItemGroup>
              </Target>
            </Project>
            """);
        Sandbox.Write("Shop.Tests/Checks.cs", """
            using Xunit;
            namespace Shop.Tests;

            internal static class Checks
            {
                public static void Five(int sum, bool strict)
                {
                    if (strict)
                    {
                        Assert.Equal(5, sum);
                    }
                }
            }
            """);
        Sandbox.Write("Shop.Tests/Helpers.cs", """
            using System.Collections;
            using Library;
            namespace Shop.Tests;

            internal static class Near { public static bool Strict() => true; }
            internal static class Far { public static bool Strict() => Farther.Strict(); }
            internal static class Farther { public static bool Strict() => true; }
            public sealed class Prepared { public bool Strict { get; } = true; }
            public abstract class StrictBase { protected StrictBase() => Strict = true; protected bool Strict { get; } }
            internal interface IRule { bool Strict { get; } }
            internal sealed class Rule : IRule { public bool Strict => true; }
            internal static class Fields { public static readonly bool Strict = true; }
            public sealed class Data : IEnumerable<object[]>
            {
                public IEnumerator<object[]> GetEnumerator() { yield return [true]; }
                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            }
            internal static class Lambdas { public static readonly Func<bool> Strict = () => true; }
            internal static class Iterators { public static IEnumerable<bool> Strict() { yield return true; } }
            internal sealed class Box<T> where T : IRule, new() { public bool Strict => new T().Strict; }
            internal sealed class BoxRule : IRule { public bool Strict => true; }
            [AttributeUsage(AttributeTargets.Class)]
            internal sealed class StrictAttribute(bool strict) : Attribute { public bool Strict => strict; }
            [Strict(true)] internal sealed class Marked;
            internal static class Hidden { public static bool Strict() => true; }
            """);
        Sandbox.Write("Shop.Tests/Tests.cs", """
            using System.Reflection;
            using System.Runtime.CompilerServices;
            using Xunit;
            namespace Shop.Tests;

            public class ControlTests { [Fact] public void Adds() => Assert.Equal(5, Sums.Control(2, 3)); }
            public class HelperTests { [Fact] public void Adds() => Checks.Five(Sums.Helper(2, 3), Near.Strict()); }
            public class HelperOfHelperTests { [Fact] public void Adds() => Checks.Five(Sums.HelperOfHelper(2, 3), Far.Strict()); }
            public class SharedFileTests { [Fact] public void Adds() => Checks.Five(Sums.SharedFile(2, 3), Shared.Strict()); }
            public class FixtureTests(Prepared prepared) : IClassFixture<Prepared> { [Fact] public void Adds() => Checks.Five(Sums.Fixture(2, 3), prepared.Strict); }
            public class BaseClassTests : StrictBase { [Fact] public void Adds() => Checks.Five(Sums.BaseClass(2, 3), Strict); }
            public class GeneratedTests { [Fact] public void Adds() => Checks.Five(Sums.Generated(2, 3), Generated.Strict()); }
            public class LibraryTests { [Fact] public void Adds() => Checks.Five(Sums.Library(2, 3), Library.Rules.Strict()); }
            public class InterfaceTests { [Fact] public void Adds() { IRule rule = new Rule(); Checks.Five(Sums.Interface(2, 3), rule.Strict); } }
            public class StaticFieldTests { [Fact] public void Adds() => Checks.Five(Sums.StaticField(2, 3), Fields.Strict); }
            public class TestDataTests { [Theory, ClassData(typeof(Data))] public void Adds(bool strict) => Checks.Five(Sums.TestData(2, 3), strict); }
            public class LambdaTests { [Fact] public void Adds() => Checks.Five(Sums.Lambda(2, 3), Lambdas.Strict()); }
            public class IteratorTests { [Fact] public void Adds() => Checks.Five(Sums.Iterator(2, 3), Iterators.Strict().First()); }
            public class GenericTests { [Fact] public void Adds() => Checks.Five(Sums.Generic(2, 3), new Box<BoxRule>().Strict); }
            public class AttributeTests { [Fact] public void Adds() => Checks.Five(Sums.Attribute(2, 3), typeof(Marked).GetCustomAttribute<StrictAttribute>()!.Strict); }
            public class ReflectionTests { [Fact] public void Adds() => Checks.Five(Sums.Reflection(2, 3), (bool)Type.GetType("Shop.Tests.Hidden")!.GetMethod("Strict")!.Invoke(null, null)!); }
            public class ReadFileTests
            {
                [Fact] public void Adds() => Checks.Five(Sums.ReadFile(2, 3), File.ReadAllText(Path.Combine(Folder(), "read.txt")) == "strict");
                private static string Folder([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
            }
            public class CopiedFileTests { [Fact] public void Adds() => Checks.Five(Sums.CopiedFile(2, 3), File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "copied.txt")) == "strict"); }
            public class PackageTests { [Fact] public void Adds() => Checks.Five(Sums.Package(2, 3), Rates.Rule.Strict()); }
            public class ConstantTests
            {
                [Fact] public void Adds() => Checks.Five(Sums.Constant(2, 3), Strict);
            #if LENIENT
                private const bool Strict = false;
            #else
                private const bool Strict = true;
            #endif
            }
            public class SettingTests { [Fact] public void Adds() => Checks.Five(Sums.Setting(2, 3), !(AppContext.TryGetSwitch("Shop.Lenient", out bool lenient) && lenient)); }
            public class SdkTests
            {
                [Fact] public void Adds() => Checks.Five(Sums.Sdk(2, 3), Strict);
            #if SDK10
                private const bool Strict = false;
            #else
                private const bool Strict = true;
            #endif
            }
            """);
        Directory.CreateDirectory(Sandbox.Path(".git"));
        Before = await Sandbox.RunAsync(Arguments);
    }

    public ValueTask DisposeAsync()
    {
        Sandbox.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>A folder with two versions of a small package: tests of the first are strict, of the second lenient.</summary>
internal static class PackageFeed
{
    public static async Task WriteAsync(ReuseSandbox sandbox)
    {
        sandbox.Write("nuget.config", """
            <configuration>
              <packageSources><add key="feed" value="feed" /></packageSources>
            </configuration>
            """);
        sandbox.Write("Rates/Rates.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <PackageId>Mutate.Reuse.Rates</PackageId>
                <DefineConstants Condition="'$(Version)' == '2.0.0'">$(DefineConstants);TWO</DefineConstants>
              </PropertyGroup>
            </Project>
            """);
        sandbox.Write("Rates/Rule.cs", """
            namespace Rates;
            public static class Rule
            {
            #if TWO
                public static bool Strict() => false;
            #else
                public static bool Strict() => true;
            #endif
            }
            """);
        await sandbox.DotnetAsync("pack", "Rates", "-o", "feed", "-p:Version=1.0.0", "-nologo", "-v:q");
        await sandbox.DotnetAsync("pack", "Rates", "-o", "feed", "-p:Version=2.0.0", "-nologo", "-v:q");
        Directory.Delete(sandbox.Path("Rates"), recursive: true);
    }
}

/// <summary>After each kind of change, a run that reuses verdicts gives the verdicts of a run that tests every mutant.</summary>
public sealed class CSharpReuseTests(CSharpRepository repository, ITestOutputHelper log) : IClassFixture<CSharpRepository>
{
    [Fact]
    public async Task Without_a_change_every_verdict_is_reused_in_another_folder_too()
    {
        repository.Before.All.ShouldAllBe(v => v.Status == "Killed");
        using ReuseSandbox copy = repository.Sandbox.Copy();

        Verdicts again = await copy.RunAsync(CSharpRepository.Arguments);

        Assert.Multiple(
            () => again.Statuses.ShouldBe(repository.Before.Statuses),
            () => again.All.Where(v => !v.Reused).ShouldBeEmpty());
    }

    // One edit for each, in one run: every sum has mutants and a test of its own.
    [Fact]
    public async Task After_changes_to_code_that_tests_reach()
    {
        Verdicts reusing = await CompareAsync(copy =>
        {
            copy.Replace("Shop.Tests/Helpers.cs", "class Near { public static bool Strict() => true", "class Near { public static bool Strict() => false");
            copy.Replace("Shop.Tests/Helpers.cs", "class Farther { public static bool Strict() => true", "class Farther { public static bool Strict() => false");
            copy.Replace("Shared/Shared.cs", "true", "false");
            copy.Replace("Shop.Tests/Helpers.cs", "class Prepared { public bool Strict { get; } = true", "class Prepared { public bool Strict { get; } = false");
            copy.Replace("Shop.Tests/Helpers.cs", "StrictBase() => Strict = true", "StrictBase() => Strict = false");
            copy.Write("Shop.Tests/generated.txt", "false");
            copy.Replace("Library/Rules.cs", "true", "false");
            copy.Replace("Shop.Tests/Helpers.cs", "class Rule : IRule { public bool Strict => true", "class Rule : IRule { public bool Strict => false");
            copy.Replace("Shop.Tests/Helpers.cs", "readonly bool Strict = true", "readonly bool Strict = false");
            copy.Replace("Shop.Tests/Helpers.cs", "yield return [true]", "yield return [false]");
            copy.Replace("Shop.Tests/Helpers.cs", "() => true; }\ninternal static class Iterators", "() => false; }\ninternal static class Iterators");
            copy.Replace("Shop.Tests/Helpers.cs", "yield return true", "yield return false");
            copy.Replace("Shop.Tests/Helpers.cs", "class BoxRule : IRule { public bool Strict => true", "class BoxRule : IRule { public bool Strict => false");
            copy.Replace("Shop.Tests/Helpers.cs", "[Strict(true)]", "[Strict(false)]");
            copy.Write("Shop.Tests/read.txt", "lenient");
        });

        string[] changed = ["Helper", "HelperOfHelper", "SharedFile", "Fixture", "BaseClass", "Generated", "Library", "Interface", "StaticField", "TestData", "Lambda", "Iterator", "Generic", "Attribute", "ReadFile"];
        // The comparison above would hold too if nothing had been reused.
        Assert.Multiple(
            () => Of(reusing, "Control").ShouldAllBe(v => v.Reused && v.Status == "Killed"),
            () => changed.ShouldAllBe(s => Of(reusing, s).All(v => !v.Reused && v.Status == "Survived")));
    }

    [Theory]
    [InlineData("a package", "Package")]
    [InlineData("a constant in the build settings", "Constant")]
    [InlineData("code that only reflection finds", "Reflection")]
    [InlineData("a runtime setting", "Setting")]
    [InlineData("a file that the build copies", "CopiedFile")]
    [InlineData("the SDK", "Sdk")]
    public async Task After_a_change_to(string what, string sum)
    {
        Assert.SkipWhen(what == "the SDK" && !HasSdk10(), "It needs the .NET 10 SDK beside the .NET 11 SDK.");

        Verdicts reusing = await CompareAsync(copy =>
        {
            switch (what)
            {
                case "a package":
                    copy.Replace("Shop.Tests/Shop.Tests.csproj", "\"Mutate.Reuse.Rates\" Version=\"1.0.0\"", "\"Mutate.Reuse.Rates\" Version=\"2.0.0\"");
                    break;
                case "a constant in the build settings":
                    copy.Replace("Directory.Build.props", "<Nullable>", "<DefineConstants>$(DefineConstants);LENIENT</DefineConstants><Nullable>");
                    break;
                case "code that only reflection finds":
                    copy.Replace("Shop.Tests/Helpers.cs", "class Hidden { public static bool Strict() => true", "class Hidden { public static bool Strict() => false");
                    break;
                case "a runtime setting":
                    copy.Replace("Shop.Tests/Shop.Tests.csproj", "Value=\"false\"", "Value=\"true\"");
                    break;
                case "a file that the build copies":
                    copy.Write("Shop.Tests/copied.txt", "lenient");
                    break;
                default:
                    copy.InItsFolder = true;
                    copy.Write("global.json", """{ "sdk": { "version": "10.0.100", "rollForward": "latestFeature" } }""");
                    break;
            }
        });

        Of(reusing, sum).ShouldAllBe(v => v.Status == "Survived");
    }

    private static bool HasSdk10() =>
        Environment.GetEnvironmentVariable("DOTNET_ROOT") is { } root && Directory.Exists(Path.Combine(root, "sdk")) && Directory.EnumerateDirectories(Path.Combine(root, "sdk"), "10.*").Any();

    private async Task<Verdicts> CompareAsync(Action<ReuseSandbox> edit)
    {
        Verdicts reusing = await repository.Sandbox.CompareAsync(repository.Before, edit, CSharpRepository.Arguments);
        log.WriteLine($"{reusing.Reused} of {reusing.All.Count} verdicts reused");
        return reusing;
    }

    private static Verdict[] Of(Verdicts verdicts, string sum)
    {
        // The sums start on the fifth line.
        string line = $"Sums.cs:{Array.IndexOf(CSharpRepository.Sums, sum) + 5} ";
        Verdict[] found = [.. verdicts.All.Where(v => v.Mutant.StartsWith(line, StringComparison.Ordinal))];
        found.ShouldNotBeEmpty();
        return found;
    }
}
