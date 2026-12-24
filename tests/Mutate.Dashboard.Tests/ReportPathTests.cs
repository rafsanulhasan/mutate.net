namespace MutateNet.Dashboard.Tests;

public sealed class ReportPathTests
{
    [Theory]
    [InlineData("github.com/acme/app/main", "github.com/acme/app", "main")]
    [InlineData("github.com/acme/app/feature/login", "github.com/acme/app", "feature/login")]
    [InlineData("github.com%2Facme%2Fapp/feature%2Flogin", "github.com/acme/app", "feature/login")]
    [InlineData("gitlab.com%2Fgroup%2Fsub%2Fapp/v1.2.0", "gitlab.com/group/sub/app", "v1.2.0")]
    [InlineData("local/main", "local", "main")]
    [InlineData("local/release/2026", "local", "release/2026")]
    public void Parses_project_and_version(string raw, string project, string version)
    {
        Assert.True(ReportPath.TryParse(raw, out ReportPath path));
        Assert.Equal(project, path.Project);
        Assert.Equal(version, path.Version);
    }

    [Theory]
    [InlineData("a.b/c/d", "a.b", "c/d")]
    [InlineData("a.b/c", "a.b", "c")]
    [InlineData("a.b%2Fc/d/e/f", "a.b/c", "d/e/f")]
    [InlineData("a/b/c/d", "a", "b/c/d")]
    public void Only_a_host_with_an_owner_and_a_repository_is_a_project_of_three_parts(string raw, string project, string version)
    {
        Assert.True(ReportPath.TryParse(raw, out ReportPath path));
        Assert.Equal(new ReportPath(project, version), path);
    }

    [Fact]
    public void Names_have_one_to_512_characters_and_no_control_characters()
    {
        Assert.False(ReportPath.IsValidName(""));
        Assert.True(ReportPath.IsValidName("a"));
        Assert.True(ReportPath.IsValidName(new string('a', 512)));
        Assert.False(ReportPath.IsValidName(new string('a', 513)));
        Assert.False(ReportPath.IsValidName("a\nb"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("only")]
    [InlineData("a/%0A")]
    public void Rejects_incomplete_paths(string raw) => Assert.False(ReportPath.TryParse(raw, out _));

    [Theory]
    [InlineData("github.com/acme/app", "feature/login", "/api/badges/github.com/acme/app/feature/login")]
    [InlineData("local", "main", "/api/badges/local/main")]
    [InlineData("gitlab.com/group/sub/app", "main", "/api/badges/gitlab.com%2Fgroup%2Fsub%2Fapp/main")]
    public void Readable_badge_links_parse_back(string project, string version, string href)
    {
        Assert.Equal(href, "/" + Links.ReadableBadge(project, version));
        Assert.True(ReportPath.TryParse(href["/api/badges/".Length..], out ReportPath path));
        Assert.Equal(new ReportPath(project, version), path);
    }

    [Fact]
    public void Hashed_and_plain_keys_both_validate()
    {
        var keys = new ApiKeyValidator(new DashboardOptions
        {
            ApiKeys = ["plain", ApiKeyValidator.HashForConfig("hashed")],
        });
        Assert.True(keys.IsValid("any", "plain"));
        Assert.True(keys.IsValid("any", "hashed"));
        Assert.False(keys.IsValid("any", "sha256:" + "0"));
        Assert.False(keys.IsValid("any", null));
    }
}
