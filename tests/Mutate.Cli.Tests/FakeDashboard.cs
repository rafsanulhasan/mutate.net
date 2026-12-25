using System.Collections.Concurrent;
using MutateNet.Core;

namespace MutateNet.Cli.Tests;

/// <summary>A dashboard that keeps what a live run sends.</summary>
internal sealed class FakeDashboard : ILiveConnection
{
    private int _calls;

    public ConcurrentQueue<object> Sent { get; } = [];

    public (string, string, string)? Connected { get; private set; }

    /// <summary>The failure of a call, by its number from 0.</summary>
    public Func<int, Exception?> Fail { get; set; } = _ => null;

    public TaskCompletionSource Failed { get; } = new();

    public bool Hangs { get; set; }

    public bool Disposed { get; private set; }

    public bool IsConnected { get; private set; }

    public FakeDashboard Connect(string dashboard, string apiKey, LiveTransport transport)
    {
        Connected = (dashboard, apiKey, transport.ToString());
        return this;
    }

    public Task ConnectAsync(CancellationToken cancellationToken)
    {
        IsConnected = true;
        return Hangs ? Task.Delay(Timeout.Infinite, cancellationToken) : Task.CompletedTask;
    }

    public Task SendAsync(string method, object message, CancellationToken cancellationToken)
    {
        if (Fail(_calls++) is { } failure)
        {
            IsConnected = false;
            Failed.TrySetResult();
            throw failure;
        }

        Assert.Equal(message switch { LiveRunStart => LiveRun.Start, LiveRunUpdate => LiveRun.Update, _ => LiveRun.End }, method);
        Sent.Enqueue(message);
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}

/// <summary>For uploads, which these tests are not about.</summary>
internal sealed class NoNetwork : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => throw new HttpRequestException("no network");
}
