namespace MutateNet.Core.Tests;

/// <summary>The one name a repository gets, however its address is written.</summary>
public sealed class GitRemoteTests
{
    [Theory]
    [InlineData("git@github.com:owner/repo.git", "github.com/owner/repo")]
    [InlineData("  github.com:owner/repo/  ", "github.com/owner/repo")]
    [InlineData("a@b@git.example.com:team/shop", "git.example.com/team/shop")]
    [InlineData("git@host:owner/repo:v2.git", "host/owner/repo:v2")]
    [InlineData("https://user@github.com/owner/repo", "github.com/owner/repo")]
    [InlineData("https://user:secret@github.com:8443/owner/my%20repo.GIT/", "github.com/owner/my repo")]
    [InlineData("ssh://git@github.com:22/owner/repo.git", "github.com/owner/repo")]
    [InlineData("https://github.com/.github/profile", "github.com/.github/profile")]
    [InlineData("https://github.com/", null)]
    [InlineData("git@github.com:.git", null)]
    [InlineData("file:///srv/repo.git", null)] // no host
    [InlineData(":owner/repo", null)]
    [InlineData("../repo", null)]
    [InlineData("", null)]
    public void A_repository_has_one_name(string remote, string? expected) => GitRemote.Normalize(remote).ShouldBe(expected);

    [Fact]
    public void An_address_is_needed() => Should.Throw<ArgumentNullException>(() => GitRemote.Normalize(null!)).ParamName.ShouldBe("remote");
}
