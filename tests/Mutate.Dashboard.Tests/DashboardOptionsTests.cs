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
    public void A_configuration_is_needed() => Assert.Equal("configuration", Assert.Throws<ArgumentNullException>(() => DashboardOptions.From(null!)).ParamName);
}
