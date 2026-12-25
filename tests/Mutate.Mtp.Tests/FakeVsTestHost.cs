using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MutateNet.Testing;

namespace MutateNet.Mtp.Tests;

/// <summary>
/// The other end of VSTest's protocol, in this process: it connects back as testhost does and answers what it is asked.
/// The process that goes with it only waits.
/// </summary>
internal sealed class FakeVsTestHost : IAsyncDisposable
{
    private readonly FakeCommand _program;
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-testhost-").FullName;
    private TcpClient? _client;
    private readonly TaskCompletionSource[] _errors = [.. Enumerable.Range(0, 5).Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously))];
    private Task _serving = Task.CompletedTask;

    public FakeVsTestHost(FakeAnswer? process = null, params string[] adapters)
    {
        _program = new FakeCommand(process ?? new FakeAnswer { DelayMilliseconds = 60_000 });
        foreach (string adapter in adapters.Length > 0 ? adapters : ["b.TestAdapter.dll", "A.testadapter.dll", "other.dll"])
        {
            File.WriteAllText(Path.Combine(_root, adapter), "");
        }

        Page = ControlPage.Create(Path.Combine(_root, "host.ctl"), 3);
    }

    public string Folder => _root;

    public string Application => Path.Combine(_root, "Shop.Tests.dll");

    public ControlPage Page { get; }

    public ConcurrentDictionary<string, JsonElement> TestCases { get; } = new(StringComparer.Ordinal);

    /// <summary>What it was sent, as text.</summary>
    public ConcurrentQueue<string> Received { get; } = [];

    /// <summary>False when it never connects back.</summary>
    public bool Connects { get; set; } = true;

    /// <summary>Answers a message, by its type and payload, with whole messages; null closes the connection.</summary>
    public Func<string, JsonElement, IEnumerable<string>?> Answers { get; set; } = (_, _) => [];

    /// <summary>Its answer to the version, sent before everything else; null closes the connection.</summary>
    public string[]? Version { get; set; } = ["""{"MessageType":"ProtocolVersion","Payload":7}"""];

    /// <summary>True when the process stays although it is asked to end.</summary>
    public bool StaysOn { get; set; }

    public Process? Process { get; private set; }

    /// <summary>The process as the host got it.</summary>
    public Process? Launched { get; private set; }

    /// <summary>True when the process had ended before it was asked to.</summary>
    public bool EndedFirst { get; private set; }

    /// <summary>Completes when the connection is closed.</summary>
    public Task Serving => _serving;

    /// <summary>Completes once the process has written so many lines to stderr, and the host has read those before the last.</summary>
    public Task ErrorLines(int count) => _errors[count].Task;

    public Task<VsTestHost> StartAsync(CancellationToken cancellationToken, TimeSpan? connectionTimeout = null, RunSettings? settings = null) =>
        VsTestHost.StartAsync(Application, Page, TestCases, settings, Launch, connectionTimeout ?? TimeSpan.FromMinutes(1), cancellationToken);

    /// <summary>True when the process has ended by now, or does so soon.</summary>
    public bool HasEnded() => Process!.WaitForExit(30_000);

    /// <summary>Starts the process alone, without the other end of the protocol.</summary>
    public Process StartProgram() =>
        Process.Start(new ProcessStartInfo(_program.FilePath) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!;

    private Process Launch(int port)
    {
        Process started = StartProgram();
        Launched = started;
        int lines = 0;
        started.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null && ++lines < _errors.Length)
            {
                _errors[lines].TrySetResult();
            }
        };
        // Of its own, since the host disposes the other.
        Process = Process.GetProcessById(started.Id);
        if (Connects)
        {
            _serving = Task.Run(() => ServeAsync(port));
        }

        return started;
    }

    private async Task ServeAsync(int port)
    {
        _client = new TcpClient();
        try
        {
            await _client.ConnectAsync(IPAddress.Loopback, port);
            NetworkStream stream = _client.GetStream();
            while (await ReadAsync(stream) is { } text)
            {
                Received.Enqueue(text);
                using JsonDocument message = JsonDocument.Parse(text);
                string type = message.RootElement.GetProperty("MessageType").GetString()!;
                if (type == "TestSession.Terminate")
                {
                    EndedFirst = Process!.WaitForExit(StaysOn ? 1000 : 0);
                    if (!StaysOn)
                    {
                        Process.Kill();
                    }

                    continue;
                }

                IEnumerable<string>? answers = type == "ProtocolVersion" ? Version : Answers(type, message.RootElement.GetProperty("Payload"));
                if (answers is null)
                {
                    // Closes the connection first, so the host sees what was sent before that.
                    _client.Dispose();
                    Process!.Kill();
                    break;
                }

                foreach (string answer in answers)
                {
                    await SendAsync(answer);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            // The host is gone.
        }

        _client.Dispose();
    }

    public async Task SendAsync(string text)
    {
        using var frame = new MemoryStream();
        using (var writer = new BinaryWriter(frame))
        {
            writer.Write(text);
        }

        await SendBytesAsync(frame.ToArray());
    }

    public async Task SendBytesAsync(byte[] bytes) => await _client!.GetStream().WriteAsync(bytes);

    private static async Task<string?> ReadAsync(NetworkStream stream)
    {
        int length = 0;
        byte[] one = new byte[1];
        for (int shift = 0; ; shift += 7)
        {
            if (await stream.ReadAsync(one) == 0)
            {
                return null;
            }

            length |= (one[0] & 0x7F) << shift;
            if (one[0] < 0x80)
            {
                break;
            }
        }

        byte[] body = new byte[length];
        await stream.ReadExactlyAsync(body);
        return Encoding.UTF8.GetString(body);
    }

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        await _serving;
        if (Process is { } process)
        {
            process.Kill();
            process.Dispose();
        }

        Page.Dispose();
        _program.Dispose();
        TestSandbox.TryDeleteDirectory(_root);
    }
}
