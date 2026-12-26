using Microsoft.Extensions.Configuration;

namespace MutateNet.Dashboard.Tests;

public sealed class DashboardOptionsTests
{
    private static DashboardOptions Read(params (string Key, string? Value)[] settings) =>
        DashboardOptions.From(new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(s => KeyValuePair.Create("Dashboard:" + s.Key, s.Value))).Build());

    [Fact]
    public void Without_settings_the_defaults_hold()
    {
        foreach (DashboardOptions options in new[] { new DashboardOptions(), Read(), Read(("Database", ""), ("ApiKeys", ""), ("Thresholds:High", "x"), ("Thresholds:Low", "x"), ("MaxReportBytes", "x")) })
        {
            Assert.Equal("data/dashboard.db", options.Database);
            Assert.Empty(options.ApiKeys);
            Assert.Empty(options.ProjectApiKeys);
            Assert.Equal((80, 60), (options.HighThreshold, options.LowThreshold));
            Assert.Equal(52_428_800, options.MaxReportBytes);
            Assert.Multiple(
                () => options.AdminKeys.ShouldBeEmpty(),
                () => options.ReadKeys.ShouldBeEmpty(),
                () => options.ProjectFolders.ShouldBeEmpty(),
                () => options.GitCredentials.ShouldBeEmpty(),
                () => (options.ProjectData, options.RunCommand, options.RunTimeout, options.CheckInterval).ShouldBe(("", "", TimeSpan.FromHours(2), TimeSpan.FromMinutes(15))));
        }
    }

    [Fact]
    public void Settings_replace_the_defaults()
    {
        DashboardOptions options = Read(("Database", "/x.db"), ("Thresholds:High", "90.5"), ("Thresholds:Low", "50"), ("MaxReportBytes", "1000"));

        Assert.Equal("/x.db", options.Database);
        Assert.Equal((90.5, 50), (options.HighThreshold, options.LowThreshold));
        Assert.Equal(1000, options.MaxReportBytes);
    }

    [Theory]
    [InlineData("30", 30)]
    [InlineData("50000", 43_200)]
    [InlineData("0", 120)]
    public void A_run_has_a_limit(string minutes, int expected) =>
        Read(("Runs:TimeoutMinutes", minutes)).RunTimeout.ShouldBe(TimeSpan.FromMinutes(expected));

    [Fact]
    public void Keys_are_a_list_or_one_value_with_commas_and_blank_ones_do_not_count()
    {
        Assert.Equal(["a", "b"], Read(("ApiKeys:0", " a "), ("ApiKeys:1", ""), ("ApiKeys:2", "  "), ("ApiKeys:3", "b"), ("ApiKeys:4:Nested", "c")).ApiKeys);
        Assert.Equal(["a", "b"], Read(("ApiKeys", "a, ,b,")).ApiKeys);
    }

    [Fact]
    public void Project_keys_need_a_project()
    {
        DashboardOptions options = Read(
            ("ProjectApiKeys:0:Project", " app "), ("ProjectApiKeys:0:Key", "one"), ("ProjectApiKeys:0:Keys:0", "two"), ("ProjectApiKeys:0:Keys:1", "three"),
            ("ProjectApiKeys:1:Key", "no project"),
            ("ProjectApiKeys:2:Project", ""), ("ProjectApiKeys:2:Key", "empty"),
            ("ProjectApiKeys:3:Project", "  "), ("ProjectApiKeys:3:Key", "blank"));

        Assert.Equal([new("app", "one"), new("app", "two"), new("app", "three")], options.ProjectApiKeys);
    }

    [Fact]
    public void Git_credentials_have_an_address_and_a_token()
    {
        DashboardOptions options = Read(
            ("Projects:GitCredentials:0:Url", " https://git.acme.example "), ("Projects:GitCredentials:0:Token", " secret "),
            ("Projects:GitCredentials:1:Url", "http://other.example/team"), ("Projects:GitCredentials:1:Token", "b"), ("Projects:GitCredentials:1:UserName", " me "));

        options.GitCredentials.ShouldBe([new("https://git.acme.example/", "x-token-auth", "secret"), new("http://other.example/team", "me", "b")]);
    }

    [Theory]
    [InlineData(null, "a", "Dashboard:Projects:GitCredentials:0 needs a Url and a Token.")]
    [InlineData("https://a", " ", "Dashboard:Projects:GitCredentials:0 needs a Url and a Token.")]
    [InlineData("git.example", "a", "Dashboard:Projects:GitCredentials:0:Url must be an http or https address without a user, such as https://github.com.")]
    [InlineData("ssh://git.example", "a", "Dashboard:Projects:GitCredentials:0:Url must be an http or https address without a user, such as https://github.com.")]
    [InlineData("https://me@git.example", "a", "Dashboard:Projects:GitCredentials:0:Url must be an http or https address without a user, such as https://github.com.")]
    public void Git_credentials_that_cannot_be_used_are_an_error(string? url, string token, string message) =>
        Should.Throw<InvalidOperationException>(() => Read(("Projects:GitCredentials:0:Url", url), ("Projects:GitCredentials:0:Token", token))).Message.ShouldBe(message);

    [Theory]
    [InlineData(null, 15.0)]
    [InlineData("30", 30.0)]
    [InlineData("0.01", 0.1)]
    [InlineData("0", null)]
    [InlineData("-1", null)]
    public void Added_projects_are_checked_every_so_many_minutes(string? minutes, double? expected) =>
        (Read(("Projects:CheckMinutes", minutes)).CheckInterval?.TotalMinutes).ShouldBe(expected);

    [Fact]
    public void A_configuration_is_needed() => Assert.Equal("configuration", Assert.Throws<ArgumentNullException>(() => DashboardOptions.From(null!)).ParamName);
}
