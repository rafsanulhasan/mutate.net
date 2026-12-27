namespace MutateNet.Site.Tests;

/// <summary>The site of this repository: a broken link or a renamed heading in the docs fails here, before the site is published.</summary>
public sealed class RealSiteTests
{
    [Fact]
    public void The_docs_of_this_repository_build_without_a_problem()
    {
        string output = Path.Combine(Directory.CreateTempSubdirectory("mutate-real-site-").FullName, "site");
        try
        {
            using StringWriter log = new();
            using StringWriter error = new();
            int exitCode = Should.NotThrow(() => SiteApp.Run([output], AppContext.BaseDirectory, log, error));

            Assert.Multiple(() => error.ToString().ShouldBe(""), () => exitCode.ShouldBe(0), () => File.ReadAllText(Path.Combine(output, "index.html")).ShouldNotContain("{{"));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(output)!, recursive: true);
        }
    }
}
