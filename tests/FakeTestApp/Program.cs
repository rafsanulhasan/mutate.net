using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using MutateNet.FakeTestApp;

// A test application that breaks off right after it connected back.
if (File.Exists(Path.Combine(AppContext.BaseDirectory, "hangs-up")))
{
    using var client = new TcpClient();
    await client.ConnectAsync(IPAddress.Loopback, int.Parse(args[Array.IndexOf(args, "--client-port") + 1], CultureInfo.InvariantCulture));
    client.Close();
    await Task.Delay(TimeSpan.FromMinutes(1));
    return 1;
}

// A program with a child, as dotnet has when it builds: the file "starts-child" names both once they run.
if (File.Exists(Path.Combine(AppContext.BaseDirectory, "starts-child")))
{
    if (args is not ["child"])
    {
        using Process child = Process.Start(Environment.ProcessPath!, ["child"]);
        string written = Path.Combine(AppContext.BaseDirectory, "written");
        await File.WriteAllTextAsync(written, string.Create(CultureInfo.InvariantCulture, $"{Environment.ProcessId} {child.Id}"));
        File.Move(written, Path.Combine(AppContext.BaseDirectory, "processes"));
    }

    await Task.Delay(TimeSpan.FromMinutes(1));
    return 1;
}

ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args);
builder.RegisterTestFramework(_ => new TestFrameworkCapabilities(), (_, _) => new ScriptedFramework());
using ITestApplication application = await builder.BuildAsync();
return await application.RunAsync();
