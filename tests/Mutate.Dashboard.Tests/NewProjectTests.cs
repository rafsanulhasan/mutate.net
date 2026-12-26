namespace MutateNet.Dashboard.Tests;

/// <summary>What may be added as a project, and what each part of it may be.</summary>
public sealed class NewProjectTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);
    private static readonly string s_temp = Path.TrimEndingDirectorySeparator(Path.GetTempPath());

    private static NewProject Repository(string address, string? branch = null, string? directory = null, string? arguments = null, string? name = null) => new(name, null, address, branch, directory, arguments);

    [Theory]
    [InlineData("https://github.com/acme/app.git", "github.com/acme/app")]
    [InlineData("https://gitlab.com/group/sub/app", "gitlab.com/group/sub/app")]
    [InlineData("git@bitbucket.org:acme/app.git", "bitbucket.org/acme/app")]
    [InlineData("ssh://git@git.acme.example:2222/app.git", "git.acme.example/app")]
    [InlineData("http://10.0.0.5:3000/team/app.git", "10.0.0.5/team/app")]
    public void A_repository_on_any_host_is_named_as_uploads_from_CI_name_it(string address, string name)
    {
        (ProjectSource? source, string? problem) = Repository($" {address} ", " release/1 ", "\\src\\App\\", " --il all ").ToSource([], s_now);

        Assert.Null(problem);
        Assert.Equal(new ProjectSource(name, ProjectKind.Repository, address, "release/1", "src/App", "--il all", s_now), source);
        Assert.Equal("mine", Repository(address, name: " mine/ ").ToSource([], s_now).Source!.Project);
    }

    [Theory]
    [InlineData("ext::sh -c id")]
    [InlineData("ext::id")]
    [InlineData("--upload-pack=id")]
    [InlineData("file:///etc")]
    [InlineData("git://host/app")]
    [InlineData("/srv/app.git")]
    [InlineData("C:\\app")]
    [InlineData("host/a:b")]
    [InlineData("host:")]
    [InlineData("git@-oProxyCommand=id:app")]
    [InlineData("ssh://-oProxyCommand=id/app")]
    [InlineData("https://host")]
    [InlineData("https://host/a b")]
    [InlineData("app")]
    public void Other_addresses_are_refused(string address) =>
        Assert.StartsWith("Give the address that git clone takes", Repository(address).ToSource([], s_now).Problem, StringComparison.Ordinal);

    [Theory]
    [InlineData("https://user:token@github.com/a/b")]
    [InlineData("https://token@github.com/a/b")]
    [InlineData("ssh://git:secret@host/a")]
    public void Secrets_do_not_belong_in_the_address(string address) =>
        Assert.StartsWith("Leave the user name, password or token out", Repository(address).ToSource([], s_now).Problem, StringComparison.Ordinal);

    [Theory]
    [InlineData("-x")]
    [InlineData("a..b")]
    [InlineData("a b")]
    [InlineData("a*")]
    [InlineData("a:b")]
    [InlineData("/a")]
    [InlineData("a/")]
    [InlineData("a//b")]
    [InlineData("a@{1}")]
    public void A_branch_must_be_one(string branch) =>
        Assert.Equal($"'{branch}' is not a branch or tag name.", Repository("https://h/a", branch).ToSource([], s_now).Problem);

    [Theory]
    [InlineData("../other")]
    [InlineData("a/../../b")]
    [InlineData("a\\..\\b")]
    public void The_folder_inside_stays_inside(string directory) =>
        Assert.Contains("relative path", Repository("https://h/a", directory: directory).ToSource([], s_now).Problem, StringComparison.Ordinal);

    [Theory]
    [InlineData("--output x", "The dashboard sets --output itself: leave it out of the run arguments.")]
    [InlineData("--il all --reporter=html", "The dashboard sets --reporter=html itself: leave it out of the run arguments.")]
    [InlineData("--mutate \"a", "The run arguments have a quote that is not closed.")]
    public void Some_arguments_are_the_dashboards(string arguments, string problem) =>
        Assert.Equal(problem, Repository("https://h/a", arguments: arguments).ToSource([], s_now).Problem);

    [Fact]
    public void It_is_a_folder_or_a_repository()
    {
        const string problem = "Give a folder or a repository, one of the two.";
        Assert.Equal(problem, new NewProject("a", " ", null, null, null, null).ToSource([], s_now).Problem);
        Assert.Equal(problem, new NewProject("a", s_temp, "https://h/a", null, null, null).ToSource([], s_now).Problem);
    }

    [Fact]
    public void A_folder_must_exist_where_the_settings_allow_it()
    {
        static NewProject Folder(string path, string? branch = null) => new(null, path, null, branch, null, null);

        (ProjectSource? source, _) = Folder(s_temp + Path.DirectorySeparatorChar).ToSource([], s_now);
        Assert.Equal((s_temp, Path.GetFileName(s_temp), ProjectKind.Folder), (source!.Location, source.Project, source.Kind));
        Assert.NotNull(Folder(s_temp).ToSource([s_temp], s_now).Source);
        Assert.Contains("allow folders in", Folder(s_temp).ToSource([Path.Combine(s_temp, "x")], s_now).Problem, StringComparison.Ordinal);
        Assert.Contains("allow folders in", Folder(Path.Combine(s_temp, "x", "..", "y")).ToSource([Path.Combine(s_temp, "x")], s_now).Problem, StringComparison.Ordinal);
        Assert.Contains("has no folder", Folder(Path.Combine(s_temp, Guid.NewGuid().ToString())).ToSource([], s_now).Problem, StringComparison.Ordinal);
        Assert.Contains("full path", Folder("src").ToSource([], s_now).Problem, StringComparison.Ordinal);
        Assert.Contains("no branch", Folder(s_temp, "main").ToSource([], s_now).Problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", new string[0])]
    [InlineData("  a  \"b c\"d \"\" ", new[] { "a", "b cd", "" })]
    [InlineData("\"", null)]
    public void Arguments_are_split_at_spaces_outside_quotes(string line, string[]? expected) => Assert.Equal(expected, CommandArguments.Split(line));

    [Theory]
    [InlineData("-ohost:app")]
    [InlineData("C:a:b")]
    [InlineData(":app")]
    public void Options_and_drives_are_no_addresses(string address) => GitAddress.Problem(address).ShouldNotBeNull();

    [Fact]
    public void Addresses_and_branches_have_a_longest_length()
    {
        const string Host = "git@host:";

        Assert.Multiple(
            () => GitAddress.Problem(Host.PadRight(2048, 'a')).ShouldBeNull(),
            () => GitAddress.Problem(Host.PadRight(2049, 'a')).ShouldNotBeNull(),
            () => GitAddress.Problem(Host + "app-").ShouldBeNull(),
            () => GitAddress.IsBranch("").ShouldBeFalse(),
            () => GitAddress.IsBranch(new string('b', 255)).ShouldBeTrue(),
            () => GitAddress.IsBranch(new string('b', 256)).ShouldBeFalse());
    }

    [Theory]
    [InlineData("-o x --reporter html", "-o")]
    [InlineData("-r html", "-r")]
    public void The_first_argument_that_is_the_dashboards_is_named(string arguments, string named) =>
        Repository("https://h/a", arguments: arguments).ToSource([], s_now).Problem.ShouldBe($"The dashboard sets {named} itself: leave it out of the run arguments.");

    [Fact]
    public void What_is_not_given_is_empty()
    {
        ProjectSource? source = Repository("https://h/a").ToSource([], s_now).Source;

        source.ShouldBe(new ProjectSource("h/a", ProjectKind.Repository, "https://h/a", "", "", "", s_now));
    }

    [Theory]
    [InlineData("https://host/.git", null)]
    [InlineData("https://host/a", 513)]
    public void A_project_needs_a_name(string address, int? length) =>
        Repository(address, name: length is { } n ? new string('n', n) : null).ToSource([], s_now).Problem.ShouldBe("Give the project a name of at most 512 characters.");

    [Fact]
    public void A_folder_has_no_control_characters_and_may_be_in_any_of_the_allowed_ones()
    {
        static NewProject Folder(string path) => new(null, path, null, null, null, null);
        string one = Path.Combine(s_temp, "one"), two = Path.Combine(s_temp, "two");

        Assert.Multiple(
            () => Folder(Path.Combine(s_temp, "a\u0001b")).ToSource([], s_now).Problem.ShouldBe("Give the folder's full path on the dashboard's machine."),
            () => Folder(s_temp).ToSource([one, s_temp], s_now).Problem.ShouldBeNull(),
            () => Folder(s_temp).ToSource([one, two], s_now).Problem.ShouldBe($"The dashboard's settings allow folders in {one}, {two} only."));
    }
}
