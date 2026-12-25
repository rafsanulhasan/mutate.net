using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Shop.Pages.Tests;

/// <summary>The pages over HTTP, each test with a shop of its own. Some things are left unchecked on purpose, to have survivors.</summary>
public sealed partial class PageTests : IDisposable
{
    private readonly WebApplicationFactory<Program> _shop = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseEnvironment("Testing"));
    private readonly HttpClient _client;

    public PageTests() => _client = _shop.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _client.Dispose();
        _shop.Dispose();
    }

    [Fact]
    public async Task The_list_shows_what_is_not_hidden()
    {
        string html = await _client.GetStringAsync("/", Token);

        Assert.Contains("<title>Products - Shop</title>", html, StringComparison.Ordinal);
        Assert.Contains("<a href=\"/Edit/1\">Tea</a>", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"price low\">4 EUR</span>", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"price high\">12 EUR</span>", html, StringComparison.Ordinal);
        Assert.Contains("Salt &amp; &lt;b&gt;pepper&lt;/b&gt;", html, StringComparison.Ordinal);
        Assert.Contains("<footer>From 4 EUR</footer>", html, StringComparison.Ordinal);
        Assert.Contains("const count = 2;", html, StringComparison.Ordinal);
        Assert.Contains("<hr>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret", html, StringComparison.Ordinal);
        Assert.DoesNotContain("role=\"status\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_product_is_saved_and_the_list_says_so()
    {
        HttpResponseMessage saved = await PostAsync("/Edit/1", "Green tea", "5");

        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        Assert.Equal("/?saved=1", saved.Headers.Location?.OriginalString);
        string html = await _client.GetStringAsync("/", Token);
        Assert.Contains("Saved Green tea", html, StringComparison.Ordinal);
        Assert.Contains("5 EUR", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_form_with_mistakes_comes_back_with_what_was_typed()
    {
        HttpResponseMessage answer = await PostAsync("/Edit/1", "Green tea", "0");

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        string html = await answer.Content.ReadAsStringAsync(Token);
        Assert.Contains("value=\"Green tea\"", html, StringComparison.Ordinal);
        Assert.Contains("must be between 1 and 1000", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/Edit/3")]
    [InlineData("/Edit/9")]
    public async Task What_is_not_on_sale_is_not_found(string address) =>
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(address, Token)).StatusCode);

    private async Task<HttpResponseMessage> PostAsync(string address, string name, string price)
    {
        string form = await _client.GetStringAsync(address, Token);
        Assert.Contains($"action=\"{address}\"", form, StringComparison.Ordinal);
        string token = AntiforgeryToken().Match(form).Groups[1].Value;
        return await _client.PostAsync(
            address,
            new FormUrlEncodedContent(new Dictionary<string, string> { ["Input.Name"] = name, ["Input.Price"] = price, ["__RequestVerificationToken"] = token }),
            Token);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();
}
