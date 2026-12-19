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
}
