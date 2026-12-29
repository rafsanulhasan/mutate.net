namespace MutateNet.Cli.Tests.Reuse;

/// <summary>For F#: after each kind of change, a run that reuses verdicts gives the verdicts of a run that tests every mutant.</summary>
public sealed class FSharpReuseTests(ITestOutputHelper log)
{
    private static readonly string[] s_arguments = ["--project", "{root}/Shop/Shop.fsproj", "--test-project", "{root}/Shop.Tests/Shop.Tests.fsproj"];

    private static readonly string[] s_sums = ["control", "helper", "helperOfHelper", "sharedFile", "fixture", "generated", "inlined", "closure", "union", "moduleValue"];

    private static void Write(ReuseSandbox sandbox)
    {
        Directory.CreateDirectory(sandbox.Path(".git"));
        sandbox.Write("Directory.Build.props", "<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        sandbox.Write("Shop/Shop.fsproj", """<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><Compile Include="Sums.fs" /></ItemGroup></Project>""");
        sandbox.Write("Shop/Sums.fs", "module Shop.Sums\n\n" + string.Concat(s_sums.Append("setting").Select(s => $"let {s} (a: int) (b: int) = a + b\n")));
        sandbox.Write("Shared/Shared.fs", "module Shared\n\nlet strict () = true\n");
        sandbox.Write("Shop.Tests/rule.txt", "true");
        sandbox.Write("Shop.Tests/Shop.Tests.fsproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><OutputType>Exe</OutputType></PropertyGroup>
              <ItemGroup>
                <Compile Include="../Shared/Shared.fs" Link="Shared.fs" />
                <Compile Include="$(IntermediateOutputPath)Generated.fs" />
                <Compile Include="Helpers.fs" />
                <Compile Include="Tests.fs" />
              </ItemGroup>
              <ItemGroup>
                <PackageReference Include="xunit.v3.mtp-v2" Version="4.0.4" />
                <ProjectReference Include="../Shop/Shop.fsproj" />
              </ItemGroup>
              <Target Name="Generate" BeforeTargets="CoreCompile">
                <PropertyGroup><Rule>$([System.IO.File]::ReadAllText('$(MSBuildProjectDirectory)/rule.txt').Trim())</Rule></PropertyGroup>
                <WriteLinesToFile File="$(IntermediateOutputPath)Generated.fs" Lines="module Generated;let strict () = $(Rule)" Overwrite="true" WriteOnlyWhenDifferent="true" />
              </Target>
            </Project>
            """);
        sandbox.Write("Shop.Tests/Helpers.fs", """
            module Shop.Tests.Helpers

            open Xunit

            let five strict (sum: int) = if strict then Assert.Equal(5, sum)

            module Near =
                let strict () = true

            module Farther =
                let strict () = true

            module Far =
                let strict () = Farther.strict ()

            type Prepared() =
                member _.Strict = true

            module Inlined =
                let inline strict () = true

            module Closures =
                let rule () = fun () -> true

            type Rule =
                | Strict
                | Lenient

            module Unions =
                let rule () = Strict

            module Values =
                let strict = [ true ]

            """);
        sandbox.Write("Shop.Tests/Tests.fs", """
            namespace Shop.Tests

            open Xunit
            open Shop
            open Shop.Tests.Helpers

            type ControlTests() =
                [<Fact>]
                member _.Adds() = five true (Sums.control 2 3)

            type HelperTests() =
                [<Fact>]
                member _.Adds() = five (Near.strict ()) (Sums.helper 2 3)

            type HelperOfHelperTests() =
                [<Fact>]
                member _.Adds() = five (Far.strict ()) (Sums.helperOfHelper 2 3)

            type SharedFileTests() =
                [<Fact>]
                member _.Adds() = five (Shared.strict ()) (Sums.sharedFile 2 3)

            type FixtureTests(prepared: Prepared) =
                interface IClassFixture<Prepared>
                [<Fact>]
                member _.Adds() = five prepared.Strict (Sums.fixture 2 3)

            type GeneratedTests() =
                [<Fact>]
                member _.Adds() = five (Generated.strict ()) (Sums.generated 2 3)

            type InlinedTests() =
                [<Fact>]
                member _.Adds() = five (Inlined.strict ()) (Sums.inlined 2 3)

            type ClosureTests() =
                [<Fact>]
                member _.Adds() = five (Closures.rule () ()) (Sums.closure 2 3)

            type UnionTests() =
                [<Fact>]
                member _.Adds() = five (Unions.rule () = Strict) (Sums.union 2 3)

            type ModuleValueTests() =
                [<Fact>]
                member _.Adds() = five (List.head Values.strict) (Sums.moduleValue 2 3)

            type SettingTests() =
                [<Fact>]
                member _.Adds() =
            #if LENIENT
                    five false (Sums.setting 2 3)
            #else
                    five true (Sums.setting 2 3)
            #endif

            """);
    }

    [Fact]
    public async Task A_run_that_reuses_verdicts_agrees_with_a_forced_one()
    {
        using var sandbox = new ReuseSandbox();
        Write(sandbox);
        Verdicts before = await sandbox.RunAsync(s_arguments);
        before.All.ShouldAllBe(v => v.Status == "Killed" && !v.Reused);

        using (ReuseSandbox copy = sandbox.Copy())
        {
            Verdicts again = await copy.RunAsync(s_arguments);
            again.Statuses.ShouldBe(before.Statuses);
            again.All.ShouldAllBe(v => v.Reused);
        }

        Verdicts code = await sandbox.CompareAsync(before, copy =>
        {
            copy.Replace("Shop.Tests/Helpers.fs", "module Near =\n    let strict () = true", "module Near =\n    let strict () = false");
            copy.Replace("Shop.Tests/Helpers.fs", "module Farther =\n    let strict () = true", "module Farther =\n    let strict () = false");
            copy.Replace("Shared/Shared.fs", "true", "false");
            copy.Replace("Shop.Tests/Helpers.fs", "member _.Strict = true", "member _.Strict = false");
            copy.Write("Shop.Tests/rule.txt", "false");
            copy.Replace("Shop.Tests/Helpers.fs", "let inline strict () = true", "let inline strict () = false");
            copy.Replace("Shop.Tests/Helpers.fs", "fun () -> true", "fun () -> false");
            copy.Replace("Shop.Tests/Helpers.fs", "let rule () = Strict", "let rule () = Lenient");
            copy.Replace("Shop.Tests/Helpers.fs", "[ true ]", "[ false ]");
        }, s_arguments);
        log.WriteLine($"code: {code.Reused} of {code.All.Count} reused");
        code.All.Count(v => v.Status == "Survived").ShouldBe(s_sums.Length - 1);

        Verdicts setting = await sandbox.CompareAsync(before, copy => copy.Replace("Directory.Build.props", "<TargetFramework>", "<DefineConstants>$(DefineConstants);LENIENT</DefineConstants><TargetFramework>"), s_arguments);
        log.WriteLine($"setting: {setting.Reused} of {setting.All.Count} reused");
        setting.All.Count(v => v.Status == "Survived").ShouldBe(1);
    }
}
