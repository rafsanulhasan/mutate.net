using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using MutateNet.Dashboard;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddScoped<IDashboardData, HttpDashboardData>();
builder.Services.AddScoped<ILiveFeed, HubLiveFeed>();
builder.Services.AddScoped<AdminKey>();
await builder.Build().RunAsync().ConfigureAwait(false);
