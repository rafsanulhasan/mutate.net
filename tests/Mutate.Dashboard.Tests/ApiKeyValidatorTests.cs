namespace MutateNet.Dashboard.Tests;

public sealed class ApiKeyValidatorTests
{
    [Fact]
    public void A_dashboard_has_keys_when_there_is_a_global_or_a_project_one()
    {
        Assert.False(new ApiKeyValidator(new DashboardOptions()).HasKeys);
        Assert.True(new ApiKeyValidator(new DashboardOptions { ApiKeys = ["a"] }).HasKeys);
        Assert.True(new ApiKeyValidator(new DashboardOptions { ProjectApiKeys = [new("p", "a")] }).HasKeys);
    }

    [Fact]
    public void A_project_can_have_several_keys_and_its_name_ignores_case()
    {
        var keys = new ApiKeyValidator(new DashboardOptions { ProjectApiKeys = [new("app", "one"), new("App", "two")] });

        Assert.True(keys.IsValid("app", "one"));
        Assert.True(keys.IsValid("APP", "two"));
        Assert.False(keys.IsValid("other", "one"));
    }

    [Fact]
    public void A_key_configured_twice_is_valid()
    {
        var keys = new ApiKeyValidator(new DashboardOptions { ApiKeys = ["a", ApiKeyValidator.HashForConfig("a")] });

        Assert.True(keys.IsValid("p", "a"));
    }

    [Fact]
    public void No_key_is_never_valid_even_when_an_empty_one_is_configured()
    {
        var keys = new ApiKeyValidator(new DashboardOptions { ApiKeys = [""] });

        Assert.False(keys.IsValid("p", ""));
        Assert.False(keys.IsValid("p", null));
    }

    [Fact]
    public void A_hash_of_the_wrong_length_is_refused_at_the_start()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new ApiKeyValidator(new DashboardOptions { ApiKeys = ["sha256:abcd"] }));

        Assert.Equal("A configured 'sha256:' API key must be 64 hex digits.", error.Message);
    }

    [Fact]
    public void Options_are_needed() => Assert.Equal("options", Assert.Throws<ArgumentNullException>(() => new ApiKeyValidator(null!)).ParamName);
}
