using System.Net;
using Microsoft.AspNetCore.Components;

namespace MutateNet.Dashboard;

/// <summary>Opens the sign-in page when the dashboard no longer knows who a page in the browser belongs to.</summary>
internal sealed class SignInHandler(NavigationManager navigation) : DelegatingHandler
{
    /// <summary>
    /// What the dashboard answers with 401 when reading needs a sign-in. A wrong key for a change is a 401 without it,
    /// which the page itself shows.
    /// </summary>
    public const string Challenge = "ApiKey";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized && response.Headers.WwwAuthenticate.Any(h => h.Scheme == Challenge))
        {
            response.Dispose();
            navigation.NavigateTo(Links.SignIn(new Uri(navigation.Uri).PathAndQuery), forceLoad: true);
            // The browser leaves the page now: no answer, so that it does not show an error on its way out.
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        }

        return response;
    }
}
