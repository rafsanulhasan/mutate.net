using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.SignalR;

namespace MutateNet.Dashboard;

/// <summary>
/// Who may read the dashboard, once <see cref="DashboardOptions.ReadKeys"/> are set: a browser that signed in with a key, which
/// a cookie remembers, and a program that sends the key with each request.
/// </summary>
internal sealed class ReadAccess(ApiKeyValidator keys)
{
    /// <summary>The authorization policy of all reading.</summary>
    public const string ReadPolicy = "read";

    /// <summary>The authorization policy to connect to the live hub and to send runs to it.</summary>
    public const string HubPolicy = "live hub";

    /// <summary>The claim with the fingerprint of the key that somebody signed in with.</summary>
    public const string KeyClaim = "key";

    /// <summary>True when a request may read.</summary>
    public bool MayRead(HttpContext? context) =>
        !keys.ReadingNeedsKey || IsSignedIn(context) || keys.IsReader(context?.Request.Headers[DashboardApp.ApiKeyHeader]);

    /// <summary>True when a request comes from a browser that signed in, and that had to.</summary>
    public bool IsSignedIn(HttpContext? context) => keys.ReadingNeedsKey && context?.User.Identity?.IsAuthenticated == true;

    /// <summary>
    /// True when a request may connect to the live hub: to read, or with any key, since a run's key need not be one that may
    /// read. The hub then checks what it calls, and tells the run what is wrong with its key.
    /// </summary>
    public bool MayConnect(HttpContext? context) => MayRead(context) || context?.Request.Headers.ContainsKey(DashboardApp.ApiKeyHeader) == true;
}

/// <summary>Sets up signing in and the check of every request.</summary>
internal static class ReadAccessSetup
{
    public static void AddReadAccess(this IServiceCollection services, ApiKeyValidator keys)
    {
        var access = new ReadAccess(keys);
        services.AddSingleton(access);
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
        {
            o.Cookie.Name = "mutate-dashboard";
            // Lax, so that a link to a report in a chat or a mail opens it.
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.ExpireTimeSpan = TimeSpan.FromDays(14);
            o.Events.OnRedirectToLogin = AskAsync;
            o.Events.OnValidatePrincipal = context =>
            {
                if (!keys.IsReaderFingerprint(context.Principal?.FindFirstValue(ReadAccess.KeyClaim)))
                {
                    context.RejectPrincipal();
                }

                return Task.CompletedTask;
            };
        });
        AuthorizationPolicy read = new AuthorizationPolicyBuilder().RequireAssertion(c => access.MayRead(Request(c.Resource))).Build();
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(read)
            .AddPolicy(ReadAccess.ReadPolicy, read)
            .AddPolicy(ReadAccess.HubPolicy, p => p.RequireAssertion(c => access.MayConnect(Request(c.Resource))));
    }

    // Of a request or, on a hub, of the connection that calls a method.
    private static HttpContext? Request(object? resource) => resource switch
    {
        HttpContext request => request,
        HubInvocationContext call => call.Context.GetHttpContext(),
        _ => null,
    };

    /// <summary>The sign-in page and what its form and the sign-out button send. Plain HTML that needs no script.</summary>
    public static void MapSignIn(this WebApplication app)
    {
        app.MapGet("/sign-in", (HttpContext context, ReadAccess access) =>
        {
            string? returnTo = context.Request.Query["return"];
            return access.MayRead(context) ? GoTo(returnTo) : Page(returnTo, wrong: false);
        }).AllowAnonymous();

        app.MapPost("/sign-in", async (HttpContext context, ReadAccess access, ApiKeyValidator keys) =>
        {
            IFormCollection? form = context.Request.HasFormContentType ? await context.Request.ReadFormAsync(context.RequestAborted) : null;
            string? returnTo = form?["return"];
            string? key = form?["key"].ToString().Trim();
            if (!keys.ReadingNeedsKey)
            {
                return GoTo(returnTo);
            }

            if (FromElsewhere(context.Request) || !keys.IsReader(key))
            {
                return Page(returnTo, wrong: true);
            }

            var identity = new ClaimsIdentity([new Claim(ReadAccess.KeyClaim, ApiKeyValidator.Fingerprint(key!))], CookieAuthenticationDefaults.AuthenticationScheme);
            await context.SignInAsync(new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = true });
            return GoTo(returnTo);
        }).AllowAnonymous();

        app.MapPost("/sign-out", async (HttpContext context) =>
        {
            if (!FromElsewhere(context.Request))
            {
                await context.SignOutAsync();
            }

            return GoTo(null);
        }).AllowAnonymous();
    }

    // A browser that opens a page is sent to the sign-in page. Everything else, such as a page's own requests, is told.
    private static Task AskAsync(RedirectContext<CookieAuthenticationOptions> context)
    {
        HttpRequest request = context.Request;
        if (HttpMethods.IsGet(request.Method) && request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.Redirect($"{request.PathBase}/{Links.SignIn($"{request.PathBase}{request.Path}{request.QueryString}")}");
            return Task.CompletedTask;
        }

        context.Response.Headers.WWWAuthenticate = SignInHandler.Challenge;
        return DashboardApp.Error(StatusCodes.Status401Unauthorized, $"Reading this dashboard needs a key: send it in the {DashboardApp.ApiKeyHeader} header, or sign in at {request.PathBase}/sign-in.")
            .ExecuteAsync(context.HttpContext);
    }

    // Another site's form; browsers say so wherever they trust the connection.
    private static bool FromElsewhere(HttpRequest request) => request.Headers["Sec-Fetch-Site"] == "cross-site";

    private static IResult GoTo(string? returnTo) =>
        Results.LocalRedirect(RedirectHttpResult.IsLocalUrl(returnTo) ? returnTo! : "~/");

    private static RazorComponentResult<Components.SignInPage> Page(string? returnTo, bool wrong) =>
        new(new Dictionary<string, object?> { [nameof(Components.SignInPage.Return)] = returnTo, [nameof(Components.SignInPage.Wrong)] = wrong })
        {
            StatusCode = wrong ? StatusCodes.Status401Unauthorized : StatusCodes.Status200OK,
        };
}
