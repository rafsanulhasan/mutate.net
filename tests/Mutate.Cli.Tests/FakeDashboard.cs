using System.Collections.Concurrent;
using MutateNet.Core;

namespace MutateNet.Cli.Tests;

/// <summary>A mocked connection to a dashboard, which keeps what a live run sends.</summary>
internal sealed class FakeDashboard
{
    private int _calls;
    private bool _connected;

    public FakeDashboard()
    {
        Connection.IsConnected.Returns(_ => _connected);
        Connection.ConnectAsync(Arg.Any<CancellationToken>()).Returns(call =>
        {
            _connected = true;
            return Hangs ? Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>()) : Task.CompletedTask;
        });
        Connection.SendAsync(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<CancellationToken>()).Returns(call => Send(call.Arg<string>(), call.ArgAt<object>(1)));
    }

    public ILiveConnection Connection { get; } = Substitute.For<ILiveConnection>();

    public ConcurrentQueue<object> Sent { get; } = [];

    public (string, string, string)? Connected { get; private set; }

    /// <summary>The failure of a call, by its number from 0.</summary>
    public Func<int, Exception?> Fail { get; set; } = _ => null;

    public TaskCompletionSource Failed { get; } = new();

    public bool Hangs { get; set; }

    /// <summary>Whether the connection is there before anyone asks for it.</summary>
    public bool IsConnected { set => _connected = value; }

    /// <summary>Waits for something that was sent.</summary>
    public async Task<object> GetAsync(Func<object, bool> wanted)
    {
        for (int i = 0; i < 1000; i++)
        {
            if (Sent.FirstOrDefault(wanted) is { } message)
            {
                return message;
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException("The dashboard did not get it. It got: " + string.Join('\n', Sent));
    }

    public ILiveConnection Connect(string dashboard, string apiKey, LiveTransport transport)
    {
        Connected = (dashboard, apiKey, transport.ToString());
        return Connection;
    }

    private Task Send(string method, object message)
    {
        if (Fail(_calls++) is { } failure)
        {
            _connected = false;
            Failed.TrySetResult();
            throw failure;
        }

        method.ShouldBe(message switch { LiveRunStart => LiveRun.Start, LiveRunUpdate => LiveRun.Update, _ => LiveRun.End });
        Sent.Enqueue(message);
        return Task.CompletedTask;
    }
}

/// <summary>For uploads, which these tests are not about.</summary>
internal sealed class NoNetwork : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => throw new HttpRequestException("no network");
}
