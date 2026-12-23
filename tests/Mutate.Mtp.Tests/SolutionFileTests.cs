namespace MutateNet.Mtp.Tests;

public sealed class SolutionFileTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-sln-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Reads_the_projects_of_an_slnx_in_any_folder()
    {
        string path = Path.Combine(_root, "app.slnx");
        File.WriteAllText(path, """
            <Solution>
              <Folder Name="/src/">
                <Project Path="src/Shop/Shop.csproj" />
              </Folder>
              <Folder Name="/tests/">
                <Project Path="tests\Shop.Tests\Shop.Tests.csproj" Type="Classic C#" />
              </Folder>
              <Project Path="tools/Build.fsproj" />
            </Solution>
            """);

        IReadOnlyList<string> projects = SolutionFile.ReadProjects(path);

        Assert.Equal(
            [Path.Combine(_root, "src", "Shop", "Shop.csproj"), Path.Combine(_root, "tests", "Shop.Tests", "Shop.Tests.csproj"), Path.Combine(_root, "tools", "Build.fsproj")],
            projects);
    }

    [Fact]
    public void Reads_the_projects_of_an_sln_and_leaves_out_solution_folders()
    {
        string path = Path.Combine(_root, "app.sln");
        File.WriteAllText(path, """
            Microsoft Visual Studio Solution File, Format Version 12.00
            # Visual Studio Version 17
            Project("{2150E333-8FDC-42A3-9474-1A3956D46DE8}") = "src", "src", "{11111111-1111-1111-1111-111111111111}"
            EndProject
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Shop", "src\Shop\Shop.csproj", "{22222222-2222-2222-2222-222222222222}"
            EndProject
            Project("{9A19103F-16F7-4668-BE54-9A1E7A4F7556}") = "Shop.Tests", "tests\Shop.Tests\Shop.Tests.csproj", "{33333333-3333-3333-3333-333333333333}"
            EndProject
            Global
            EndGlobal
            """);

        IReadOnlyList<string> projects = SolutionFile.ReadProjects(path);

        Assert.Equal([Path.Combine(_root, "src", "Shop", "Shop.csproj"), Path.Combine(_root, "tests", "Shop.Tests", "Shop.Tests.csproj")], projects);
    }

    [Theory]
    [InlineData("Shop.Tests", """<Project Sdk="Microsoft.NET.Sdk" />""", true)]
    [InlineData("Shop.Specs", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup></Project>""", true)]
    [InlineData("Shop.Checks", """<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="TUnit" /></ItemGroup></Project>""", true)]
    [InlineData("Shop.Checks", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><IsTestingPlatformApplication>true</IsTestingPlatformApplication></PropertyGroup></Project>""", true)]
    [InlineData("Shop.Testing", """<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="Newtonsoft.Json" /></ItemGroup></Project>""", false)]
    public void Tells_test_projects_from_the_projects_to_mutate(string name, string content, bool isTest)
    {
        string path = Path.Combine(_root, name + ".csproj");
        File.WriteAllText(path, content);

        Assert.Equal(isTest, TestProjects.LooksLikeTestProject(path));
    }

    [Fact]
    public void Follows_project_references_through_other_projects()
    {
        Directory.CreateDirectory(Path.Combine(_root, "a"));
        Directory.CreateDirectory(Path.Combine(_root, "b"));
        Directory.CreateDirectory(Path.Combine(_root, "c"));
        File.WriteAllText(Path.Combine(_root, "c", "c.csproj"), """<Project Sdk="Microsoft.NET.Sdk" />""");
        File.WriteAllText(Path.Combine(_root, "b", "b.csproj"), """<Project><ItemGroup><ProjectReference Include="..\c\c.csproj" /></ItemGroup></Project>""");
        File.WriteAllText(Path.Combine(_root, "a", "a.csproj"), """<Project><ItemGroup><ProjectReference Include="../b/b.csproj" /></ItemGroup></Project>""");

        IReadOnlySet<string> closure = TestProjects.ReferenceClosure(Path.Combine(_root, "a", "a.csproj"));

        Assert.True(closure.SetEquals([Path.Combine(_root, "b", "b.csproj"), Path.Combine(_root, "c", "c.csproj")]));
    }

    [Theory]
    [InlineData("a.sln", true)]
    [InlineData("a.SLNX", true)]
    [InlineData("a.SLN", true)]
    [InlineData("a.csproj", false)]
    [InlineData("a.slnf", false)]
    public void A_solution_is_known_by_its_extension(string path, bool expected)
    {
        Assert.Equal(expected, SolutionFile.IsSolution(path));
    }

    [Fact]
    public void The_same_project_counts_once_whatever_its_case()
    {
        string path = Path.Combine(_root, "app.SLNX");
        File.WriteAllText(path, """<Solution><Project Path="a/A.csproj" /><Project Path="a\a.csproj" /><Project Path="" /><Project /><File Path="b.csproj" /></Solution>""");

        Assert.Equal([Path.Combine(_root, "a", "A.csproj")], SolutionFile.ReadProjects(path));
    }

    [Fact]
    public void A_solution_folder_is_known_by_its_type_or_by_having_no_extension()
    {
        Assert.Equal(
            ["c.csproj", "d.csproj"],
            SolutionFile.ReadSln("""
                Project("{2150e333-8fdc-42a3-9474-1a3956d46de8}") = "a.b", "a.b", "{1}"
                Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "web", "web", "{2}"
                Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "c", " c.csproj ", "{3}"
                  Project ( "{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}" ) = "x", "x.csproj", "{4}"
                  Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}")="d","d.csproj","{5}"
                """));
    }
}
