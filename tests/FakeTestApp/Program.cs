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
    await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, "process"), Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
    using var client = new TcpClient();
    await client.ConnectAsync(IPAddress.Loopback, int.Parse(args[Array.IndexOf(args, "--client-port") + 1], CultureInfo.InvariantCulture));
    client.Close();
    await Task.Delay(TimeSpan.FromMinutes(1));
    return 1;
}

// VSTest's host, as far as its start and its end go.
if (File.Exists(Path.Combine(AppContext.BaseDirectory, "speaks-vstest")))
{
    using var client = new TcpClient();
    await client.ConnectAsync(IPAddress.Loopback, int.Parse(args[Array.IndexOf(args, "--port") + 1], CultureInfo.InvariantCulture));
    using var reader = new BinaryReader(client.GetStream());
    using var writer = new BinaryWriter(client.GetStream());
    while (!reader.ReadString().Contains("TestSession.Terminate", StringComparison.Ordinal))
    {
        writer.Write("""{"MessageType":"ProtocolVersion","Payload":7}""");
    }

    return 0;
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
int exitCode = await application.RunAsync();
// Only there when it was asked to end, not killed.
await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, "ended"), "");
return exitCode;
