using System.Net.Sockets;
using System.Runtime.CompilerServices;
using Microsoft.Testing.Platform.ServerMode.Client;
using Microsoft.Testing.Platform.ServerMode.Client.Protocol.ServerMode;

namespace MutateNet.Mtp;

/// <summary>
/// Takes the wait for delayed ACKs out of the connection to a test host. A host writes each message as two small
/// packets, the header and the body, and holds the second back until the first is acknowledged (Nagle's algorithm).
/// Linux delays that ACK by 40 ms when it has nothing to send, so every run request took 40 ms more than its tests.
/// The host's end of the socket is not ours to change; acknowledging at once has the same effect.
/// </summary>
internal sealed class QuickAck
{
    // From linux/tcp.h: IPPROTO_TCP and TCP_QUICKACK.
    private const int Tcp = 6;
    private const int TcpQuickAck = 12;

    private readonly Socket? _socket;

    public QuickAck(MtpJsonRpcConnection connection) =>
        _socket = OperatingSystem.IsLinux() && Handler(connection) is TcpMessageHandler handler ? Client(handler).Client : null;

    /// <summary>
    /// Acknowledges the next packets at once. The kernel goes back to delaying on its own, so this is called for every
    /// request and again for every update that arrives.
    /// </summary>
    public void Arm()
    {
        try
        {
            _socket?.SetRawSocketOption(Tcp, TcpQuickAck, [1, 0, 0, 0]);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // Only speed is lost, or the host is gone, which the request reports.
        }
    }

    // The client keeps its socket to itself; its sources are compiled into this assembly.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_handler")]
    private static extern ref IMessageHandler Handler(MtpJsonRpcConnection connection);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_client")]
    private static extern ref TcpClient Client(TcpMessageHandler handler);
}
