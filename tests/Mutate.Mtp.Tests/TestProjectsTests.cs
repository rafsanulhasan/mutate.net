namespace MutateNet.Mtp.Tests;

public sealed class TestProjectsTests
{
    [Fact]
    public void Finds_the_projects_that_reference_the_project_under_test()
    {
        string samples = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "samples"));

        IReadOnlyList<string> found = TestProjects.Find(Path.Combine(samples, "Calculator", "Calculator.csproj"));

        Assert.Equal([Path.Combine(samples, "Calculator.Tests", "Calculator.Tests.csproj")], found);
    }

    [Fact]
    public async Task Builds_a_test_project_that_was_never_built()
    {
        string samples = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "samples"));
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
