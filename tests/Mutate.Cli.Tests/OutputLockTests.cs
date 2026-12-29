namespace MutateNet.Cli.Tests;

/// <summary>Two runs that want the same output folder.</summary>
public sealed class OutputLockTests : IDisposable
{
    private readonly CliSandbox _cli = new();

    public void Dispose() => _cli.Dispose();

    [Fact]
    public void A_folder_is_for_one_run_at_a_time()
    {
        string folder = _cli.PathOf("new", "out");
        OutputLock? first = null;
        Should.NotThrow(() => first = OutputLock.TryTake(folder));

        first.ShouldNotBeNull();
        first.Directory.ShouldBe(folder);
        OutputLock.TryTake(folder).ShouldBeNull();
        using (OutputLock? other = OutputLock.TryTake(_cli.PathOf("other")))
        {
            other.ShouldNotBeNull();
        }

        first.Dispose();
        Directory.GetFiles(folder).ShouldBeEmpty("the lock leaves no file behind");
        using OutputLock? next = OutputLock.TryTake(folder);
        next.ShouldNotBeNull();
    }

    [Fact]
    public void A_file_that_a_killed_run_left_is_no_lock()
    {
        _cli.Write($"out/{OutputLock.FileName}", "");

        using OutputLock? taken = OutputLock.TryTake(_cli.PathOf("out"));

        taken.ShouldNotBeNull();
    }

    [Fact]
    public void Other_trouble_with_the_folder_is_not_another_run()
    {
        Directory.CreateDirectory(_cli.PathOf("out", OutputLock.FileName));

        Should.Throw<Exception>(() => OutputLock.TryTake(_cli.PathOf("out"))).ShouldBeAssignableTo<SystemException>();
    }

    [Theory]
    [InlineData(unchecked((int)0x80070020), true, true)]
    [InlineData(unchecked((int)0x80070021), true, true)]
    [InlineData(unchecked((int)0x80070070), true, false)] // disk full
    [InlineData(11, false, true)]
    [InlineData(35, false, true)]
    [InlineData(28, false, false)] // disk full
    public void Only_a_file_that_is_open_elsewhere_means_another_run(int code, bool windows, bool taken) => Assert.Multiple(
        () => OutputLock.IsTaken(new IOException("x", code), windows).ShouldBe(taken),
        () => OutputLock.IsTaken(new FileNotFoundException("x") { HResult = code }, windows).ShouldBeFalse());

    [Theory]
    [InlineData("--project", "src/Shop/Shop.csproj")]
    [InlineData("--project", "src/Shop/Shop.csproj", "--project", "src/Tax/Tax.csproj")]
    [InlineData("--project", "src/Shop/Shop.csproj", "--project", "web")]
    public async Task A_run_says_when_another_one_has_its_folder_and_leaves_that_alone(params string[] projects)
    {
        _cli.WriteShop();
        _cli.Write("src/Tax/Tax.csproj", "<Project />");
        _cli.Write("web/package.json", "{}");
        string verdicts = _cli.Write("out/keep.json", "theirs");
        (int Exit, string Output, string Error) result;
        using (OutputLock.TryTake(_cli.PathOf("out")))
        {
            result = await _cli.RunAsync([.. projects, "--output", "out"]);
        }

        Assert.Multiple(
            () => result.Exit.ShouldBe(CliApp.Failure),
            () => result.Error.ShouldBe("Another mutate.net run is using ~/out. Wait until it ends, or give this run a folder of its own with --output.\n"),
            () => _cli.BuiltTests.ShouldBeEmpty(),
            () => File.ReadAllText(verdicts).ShouldBe("theirs"));
    }

    [Fact]
    public async Task A_run_gives_its_folder_back()
    {
        _cli.WriteShop();

        for (int i = 0; i < 2; i++)
        {
            (int exit, _, string error) = await _cli.RunAsync("--project", "src/Shop/Shop.csproj", "--concurrency", "1", "--output", "out");
            (exit, error).ShouldBe((CliApp.Success, ""));
        }

        File.Exists(_cli.PathOf("out", OutputLock.FileName)).ShouldBeFalse();
    }
}
