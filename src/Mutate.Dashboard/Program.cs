using MutateNet.Dashboard;

// 'mutate-dashboard hash-key <key>' prints the sha256 form of a key, to put in configuration instead of the key.
if (args is ["hash-key", var key])
{
    Console.WriteLine(ApiKeyValidator.HashForConfig(key));
    return 0;
}

// 'mutate-dashboard --health-check' asks a running dashboard on this machine for /health: the container health
// check, since the ASP.NET Core image has no curl.
if (args is ["--health-check"])
{
    string port = (Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS") ?? "8080").Split(';', ',')[0].Trim();
    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
    try
    {
        using HttpResponseMessage response = await client.GetAsync(new Uri($"http://127.0.0.1:{port}/health")).ConfigureAwait(false);
        return response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
    {
        return 1;
    }
}

// 'mutate-dashboard service install' and friends: run it in the background, started with the machine.
if (args is ["service", .. var serviceArgs])
{
    return ServiceCommand.Run(serviceArgs, Console.Out, Console.Error);
}

try
{
    WebApplication app = await DashboardApp.BuildAsync(DashboardApp.CreateBuilder(args)).ConfigureAwait(false);
    await app.RunAsync().ConfigureAwait(false);
    return 0;
}
catch (Exception ex)
{
    // A port in use, unreadable settings: say so and exit. Left unhandled, Windows' crash reporting would keep the
    // failed process alive for seconds, with its files locked and its service still "running".
    ServiceCommand.ReportFailure(ex);
    return 1;
}
