using System.Net;
using System.Net.Sockets;

namespace Genie.Api.Data;

// The target is fixed. Never accept a destination from a client.
public sealed class TeamAccess(IConfiguration config, ILogger<TeamAccess> log) : BackgroundService
{
    public static bool ValidAddress(string value) =>
        IPAddress.TryParse(value, out var ip) && ip.GetAddressBytes() is [100, >= 64 and <= 127, _, _];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var host = IPAddress.Parse(config["Team:Host"]!);
        var peer = config["Team:DbPeer"]!;
        if (!ValidAddress(peer)) throw new InvalidOperationException("Invalid database peer");
        var listener = new TcpListener(host, 15432);
        listener.Start();
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stoppingToken);
                var address = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
                if (address.ToString() == peer || address.Equals(host))
                    _ = Relay(client, stoppingToken);
                else client.Dispose();
            }
        }
        finally { listener.Stop(); }
    }

    private async Task Relay(TcpClient client, CancellationToken stop)
    {
        using var incoming = client;
        using var postgres = new TcpClient();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop);
        try
        {
            await postgres.ConnectAsync(IPAddress.Loopback, 5432, lifetime.Token);
            var a = incoming.GetStream();
            var b = postgres.GetStream();
            var send = a.CopyToAsync(b, lifetime.Token);
            var receive = b.CopyToAsync(a, lifetime.Token);
            await Task.WhenAny(send, receive);
            lifetime.Cancel();
            await Task.WhenAll(send, receive);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or SocketException)
        {
            log.LogDebug(e, "Database relay disconnected");
        }
    }
}
