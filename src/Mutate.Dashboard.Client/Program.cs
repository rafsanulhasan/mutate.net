using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using MutateNet.Dashboard;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.Services.AddPages(new Uri(builder.HostEnvironment.BaseAddress));
await builder.Build().RunAsync().ConfigureAwait(false);
