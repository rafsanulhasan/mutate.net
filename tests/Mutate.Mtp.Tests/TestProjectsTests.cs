namespace MutateNet.Mtp.Tests;

public sealed class TestProjectsTests
{
    [Fact]
    public void Finds_the_projects_that_reference_the_project_under_test()
    {
        string samples = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tests", "fixtures"));

        IReadOnlyList<string> found = TestProjects.Find(Path.Combine(samples, "Calculator", "Calculator.csproj"));

        Assert.Equal([Path.Combine(samples, "Calculator.Tests", "Calculator.Tests.csproj")], found);
    }

    [Fact]
    public void Leaves_out_a_layer_that_references_the_project_but_has_no_tests()
    {
        using var solution = new LayeredSolution();
        string unit = solution.Add("tests/Bank.Application.Tests");
        string checks = solution.Add("tests/BankUnitTests");
        string layer = solution.Add("src/Bank.Infrastructure");
        var log = new List<string>();

        IReadOnlyList<string> found = TestProjects.Find(solution.Project, log.Add);

        Assert.Equal([unit, checks], found);
        Assert.Contains(layer, Assert.Single(log), StringComparison.Ordinal);
    }

    [Fact]
    public void Returns_every_referencing_project_when_none_looks_like_a_test_project()
    {
        using var solution = new LayeredSolution();
        string checks = solution.Add("tests/Bank.Checks");
        string layer = solution.Add("src/Bank.Infrastructure");

        Assert.Equal([layer, checks], TestProjects.Find(solution.Project));
    }

    [Theory]
    [InlineData("Microsoft.Testing.Platform.ServerMode.Client.Sources", false)]
    [InlineData("Microsoft.Testing.Platform", true)]
    [InlineData("Microsoft.Testing.Platform.MSBuild", true)]
    [InlineData("xunit.v3.mtp-v2", true)]
    [InlineData("Mono.Cecil", false)]
    public void A_project_that_only_drives_test_hosts_is_not_a_test_project(string package, bool isTestProject)
    {
        using var solution = new LayeredSolution();
        string project = solution.Write("src/Runner", $"""<ItemGroup><PackageReference Include="{package}" /></ItemGroup>""");

        Assert.Equal(isTestProject, TestProjects.IsTestProject(project));
        Assert.Equal(isTestProject, TestProjects.LooksLikeTestProject(project));
    }

    private sealed class LayeredSolution : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("mutate-layers-").FullName;

        public LayeredSolution() => Project = Write("src/Bank.Application", "");

        public string Project { get; }

        public string Add(string folder) =>
            Write(folder, """<ItemGroup><ProjectReference Include="..\..\src\Bank.Application\Bank.Application.csproj" /></ItemGroup>""");

        public void Dispose() => Directory.Delete(_root, recursive: true);

        public string Write(string folder, string content)
        {
            string directory = Path.Combine([_root, .. folder.Split('/')]);
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, Path.GetFileName(directory) + ".csproj");
            File.WriteAllText(path, $"<Project Sdk=\"Microsoft.NET.Sdk\">{content}</Project>");
            return path;
        }
    }

    [Fact]
    public async Task Builds_a_test_project_that_was_never_built()
    {
        string samples = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tests", "fixtures"));
        string root = Directory.CreateTempSubdirectory("mutate-fresh-").FullName;
        try
        {
            foreach (string file in new[] { "Directory.Build.props", "Directory.Packages.props" })
            {
                File.Copy(Path.Combine(samples, file), Path.Combine(root, file));
            }

            foreach (string project in new[] { "Calculator", "Calculator.Tests" })
            {
                Directory.CreateDirectory(Path.Combine(root, project));
                foreach (string file in Directory.GetFiles(Path.Combine(samples, project), "*.cs*"))
                {
                    File.Copy(file, Path.Combine(root, project, Path.GetFileName(file)));
                }
            }

            string targetPath = await TestProjects.BuildAsync(
                Path.Combine(root, "Calculator.Tests", "Calculator.Tests.csproj"),
                new Dictionary<string, string>(),
                TestContext.Current.CancellationToken);

            Assert.True(File.Exists(targetPath), targetPath);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
