namespace MutateNet.Cli.Tests;

/// <summary>The changed files of a real repository.</summary>
public sealed class GitChangesTests : IDisposable
{
    private readonly CliSandbox _cli = new();

    public void Dispose() => _cli.Dispose();

    [Fact]
    public async Task Committed_staged_unstaged_and_untracked_changes_are_all_found_from_any_folder()
    {
        _cli.Write(".gitignore", "ignored.cs\n");
        foreach (string file in (string[])["same.cs", "committed.cs", "staged.cs", "sub/edited.cs", "sub/deleted.cs", "sub/old name.cs"])
        {
            _cli.Write(file, file);
        }

        GitRepository.Commit(_cli.Root);
        GitRepository.Git(_cli.Root, "tag", "start");
        _cli.Write("committed.cs", "changed");
        GitRepository.Commit(_cli.Root);
        _cli.Write("staged.cs", "changed");
        GitRepository.Git(_cli.Root, "add", "staged.cs");
        _cli.Write("sub/edited.cs", "changed");
        File.Delete(_cli.PathOf("sub", "deleted.cs"));
        File.Move(_cli.PathOf("sub", "old name.cs"), _cli.PathOf("sub", "ünï çödé.cs"));
        _cli.Write("ignored.cs");

        HashSet<string> changes = await GitChanges.SinceAsync(_cli.PathOf("sub"), "start", TestContext.Current.CancellationToken);

        // The repository's own path may go through a link (macOS), so only what comes after it counts.
        Assert.Equal(
            ["committed.cs", "staged.cs", "sub/deleted.cs", "sub/edited.cs", "sub/old name.cs", "sub/ünï çödé.cs"],
            changes.Select(c => c[(c.IndexOf(Path.GetFileName(_cli.Root), StringComparison.Ordinal) + Path.GetFileName(_cli.Root).Length + 1)..].Replace('\\', '/')).Order(StringComparer.Ordinal));
        Assert.Equal(OperatingSystem.IsWindows(), changes.Contains(changes.First().ToUpperInvariant()));
        Assert.All(changes, c => Assert.True(Path.IsPathFullyQualified(c)));
    }

    [Fact]
    public async Task What_git_says_is_wrong_is_in_the_message()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => GitChanges.SinceAsync(_cli.Root, "HEAD", TestContext.Current.CancellationToken));

        Assert.StartsWith("git rev-parse --show-toplevel failed: fatal: ", ex.Message, StringComparison.Ordinal);
        Assert.False(char.IsWhiteSpace(ex.Message[^1]));
    }

    private static string[] Names(IEnumerable<string> changes) => [.. changes.Select(c => Path.GetFileName(c)).Order(StringComparer.Ordinal)];

    /// <summary>main and feature, which left it after the first commit; both went on.</summary>
    private void TwoBranches()
    {
        GitRepository.Git(_cli.Root, "init", "-q", "-b", "main");
        _cli.Write("shared.cs", "1");
        _cli.Write("old.cs", "1");
        GitRepository.Commit(_cli.Root);
        GitRepository.Git(_cli.Root, "checkout", "-q", "-b", "feature");
        _cli.Write("mine.cs", "1");
        GitRepository.Commit(_cli.Root);
        GitRepository.Git(_cli.Root, "checkout", "-q", "main");
        _cli.Write("shared.cs", "2");
        _cli.Write("theirs.cs", "1");
        GitRepository.Commit(_cli.Root);
        GitRepository.Git(_cli.Root, "checkout", "-q", "feature");
    }

    [Fact]
    public async Task What_others_added_to_the_branch_since_is_no_change()
    {
        TwoBranches();
        _cli.Write("old.cs", "2");
        List<string> notes = [];
        HashSet<string> changes = [];

        await Should.NotThrowAsync(async () => changes = await GitChanges.SinceAsync(_cli.Root, "main", TestContext.Current.CancellationToken, notes.Add));

        Assert.Multiple(
            () => Names(changes).ShouldBe(["mine.cs", "old.cs"]),
            () => notes.ShouldBeEmpty());
    }

    [Fact]
    public async Task Branches_without_a_common_commit_are_compared_as_they_are_with_a_note()
    {
        TwoBranches();
        GitRepository.Git(_cli.Root, "checkout", "-q", "--orphan", "alone");
        GitRepository.Commit(_cli.Root);
        List<string> notes = [];

        HashSet<string> changes = await GitChanges.SinceAsync(_cli.Root, "main", TestContext.Current.CancellationToken, notes.Add);

        Assert.Multiple(
            () => Names(changes).ShouldBe(["mine.cs", "shared.cs", "theirs.cs"]),
            () => notes.ShouldHaveSingleItem().ShouldBe("note: --since main: no commit in common with the current branch was found (a shallow clone has none; fetch the history with 'git fetch --unshallow'). Comparing with main as it is, so files that only changed there count too."));
        await Should.NotThrowAsync(() => GitChanges.SinceAsync(_cli.Root, "main", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("nowhere")]
    [InlineData("--output=x")]
    public async Task A_ref_that_is_not_there_is_named(string gitRef)
    {
        TwoBranches();

        (await Should.ThrowAsync<InvalidOperationException>(() => GitChanges.SinceAsync(_cli.Root, gitRef, TestContext.Current.CancellationToken)))
            .Message.ShouldBe($"'{gitRef}' is no branch, tag or commit here");
    }
}
