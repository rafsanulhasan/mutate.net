namespace MutateNet.Site.Tests;

public sealed class SiteAppTests : IDisposable
{
    private readonly TestRepository _repository = new();
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    public void Dispose()
    {
        _repository.Dispose();
        _output.Dispose();
        _error.Dispose();
    }

    [Fact]
    public void Builds_into_artifacts_from_any_folder_of_the_repository()
    {
        int exitCode = Should.NotThrow(() => Run(Path.Combine(_repository.Root, "docs", "notes")));

        string site = Path.Combine(_repository.Root, "artifacts", "site");
        Assert.Multiple(
            () => exitCode.ShouldBe(0),
            () => _output.ToString().ShouldBe($"9 pages in {site}{Environment.NewLine}"),
            () => _error.ToString().ShouldBe(""),
            () => File.Exists(Path.Combine(site, "index.html")).ShouldBeTrue());
    }

    [Fact]
    public void Builds_into_the_folder_it_is_given_again_and_again()
    {
        Directory.CreateDirectory(_repository.Output);

        Assert.Multiple(() => Run(_repository.Root, "out").ShouldBe(0), () => Run(_repository.Root, "out").ShouldBe(0), () => File.Exists(Path.Combine(_repository.Output, "index.html")).ShouldBeTrue());
    }

    [Fact]
    public void Leaves_a_folder_alone_that_is_no_site()
    {
        int exitCode = Run(_repository.Root, "docs");

        Assert.Multiple(
            () => exitCode.ShouldBe(1),
            () => _error.ToString().ShouldBe($"{Path.Combine(_repository.Root, "docs")} holds something else than a built site, so it is left alone{Environment.NewLine}"),
            () => File.Exists(Path.Combine(_repository.Root, "docs", "settings.md")).ShouldBeTrue());
    }

    [Theory]
    [InlineData("a", "b")]
    [InlineData("--help")]
    public void Explains_itself(params string[] args)
    {
        int exitCode = Run(_repository.Root, args);

        Assert.Multiple(
            () => exitCode.ShouldBe(2),
            () => _error.ToString().ShouldBe($"Usage: dotnet run --project src/Mutate.Site [-- <output folder>]   (default: artifacts/site){Environment.NewLine}"),
            () => _output.ToString().ShouldBe(""));
    }

    [Fact]
    public void Is_what_the_program_runs()
    {
        object? exitCode = Should.NotThrow(() => typeof(SiteApp).Assembly.EntryPoint!.Invoke(null, [new[] { "--help" }]));

        exitCode.ShouldBe(2);
    }

    [Fact]
    public void Tells_every_problem_on_a_line_of_its_own()
    {
        _repository.Write("site/features.html", "{{one}} {{two}}");
        string file = Path.Combine(_repository.Root, "site", "features.html");

        int exitCode = Run(_repository.Root);

        Assert.Multiple(
            () => exitCode.ShouldBe(1),
            () => _error.ToString().ShouldBe($"{file}: nothing is called {{{{one}}}}{Environment.NewLine}{file}: nothing is called {{{{two}}}}{Environment.NewLine}"));
    }

    [Fact]
    public void Needs_a_repository()
    {
        string folder = Directory.CreateTempSubdirectory("mutate-no-site-").FullName;
        try
        {
            Assert.Multiple(() => Run(folder).ShouldBe(1), () => _error.ToString().ShouldBe($"{folder} is not in a repository with a site/site.json{Environment.NewLine}"));
        }
        finally
        {
            Directory.Delete(folder);
        }
    }

    private int Run(string folder, params string[] args) => SiteApp.Run(args, folder, _output, _error);
}
