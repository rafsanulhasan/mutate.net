namespace MutateNet.Dashboard.Tests;

/// <summary>The addresses the pages link to, and a score's words.</summary>
public sealed class LinksTests
{
    [Theory]
    [InlineData("a.b/c/d", "main", "api/badges/a.b/c/d/main")]
    [InlineData("a.b//d", "main", "api/badges/a.b%2F%2Fd/main")]
    [InlineData("a.b/c/d", "x//y", "api/badges/a.b%2Fc%2Fd/x%2F%2Fy")]
    [InlineData("a.b/c/d", "x/", "api/badges/a.b%2Fc%2Fd/x%2F")]
    public void A_badge_is_readable_only_when_it_parses_back(string project, string version, string address) =>
        Links.ReadableBadge(project, version).ShouldBe(address);

    [Fact]
    public void Nothing_has_no_address() => Assert.Multiple(
        () => Should.Throw<ArgumentNullException>(() => Links.ReadableBadge(null!, "main")).ParamName.ShouldBe("project"),
        () => Should.Throw<ArgumentNullException>(() => Links.ReadableBadge("app", null!)).ParamName.ShouldBe("version"),
        () => Should.Throw<ArgumentNullException>(() => Links.Rest(null!, "reports/")).ParamName.ShouldBe("relativeAddress"),
        () => Should.Throw<ArgumentNullException>(() => Links.Rest("reports/app", null!)).ParamName.ShouldBe("prefix"));

    [Fact]
    public void An_empty_module_is_none() => Assert.Multiple(
        () => Links.Json("a", "b", "").ShouldBe("api/reports/a/b"),
        () => Links.Json("a", "b", "m").ShouldBe("api/reports/a/b?module=m"));

    [Theory]
    [InlineData(null, "unknown")]
    [InlineData(100.0, "good")]
    [InlineData(80.0, "good")]
    [InlineData(79.9, "fair")]
    [InlineData(60.0, "fair")]
    [InlineData(59.9, "poor")]
    public void A_score_has_a_level(double? score, string level) => Badge.Level(score, 80, 60).ShouldBe(level);
}
