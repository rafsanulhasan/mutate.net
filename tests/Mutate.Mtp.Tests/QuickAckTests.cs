using System.Net;
using System.Net.Sockets;
using Microsoft.Testing.Platform.ServerMode.Client;

namespace MutateNet.Mtp.Tests;

public sealed class QuickAckTests
{
    private const int Tcp = 6;
    private const int TcpQuickAck = 12;

    [Fact]
    public void Arming_turns_delayed_acknowledgements_off_on_Linux()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        client.Connect((IPEndPoint)listener.LocalEndpoint);
        using Socket other = listener.AcceptSocket();
        using MtpJsonRpcConnection connection = MtpServerConnector.CreateConnection(client, MtpServerConnector.CreateFormatter(), NullMtpClientLogger.Instance);
        var ack = new QuickAck(connection);
        if (!OperatingSystem.IsLinux())
        {
            ack.Arm();
            return;
        }

        client.Client.SetRawSocketOption(Tcp, TcpQuickAck, [0, 0, 0, 0]);
        Assert.Equal(0, Option(client.Client));

        ack.Arm();

        Assert.Equal(1, Option(client.Client));
        client.Dispose();
        // Only speed is lost.
        ack.Arm();
    }

    private static int Option(Socket socket)
    {
        byte[] value = new byte[4];
        socket.GetRawSocketOption(Tcp, TcpQuickAck, value);
        return BitConverter.ToInt32(value);
    }
}
