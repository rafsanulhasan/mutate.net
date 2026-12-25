using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace MutateNet.Dashboard;

/// <summary>What the pages need when they run in the browser.</summary>
internal static class PageServices
{
    /// <summary>Adds the dashboard's API at <paramref name="address"/>, the news over SignalR and the key a person types.</summary>
    public static IServiceCollection AddPages(this IServiceCollection services, Uri address) => services
        .AddScoped(s => new HttpClient(new SignInHandler(s.GetRequiredService<NavigationManager>()) { InnerHandler = new HttpClientHandler() }) { BaseAddress = address })
        .AddScoped<IDashboardData, HttpDashboardData>()
        .AddScoped<ILiveFeed, HubLiveFeed>()
        .AddScoped<AdminKey>();
}
