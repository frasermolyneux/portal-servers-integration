using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using XtremeIdiots.Portal.Integrations.Servers.Api.V1.Clients;

namespace XtremeIdiots.Portal.Integrations.Servers.Api.IntegrationTests.V1;

[Trait("Category", "Integration")]
public class Quake3QueryClientHostnameIntegrationTests
{
    [Fact]
    public async Task GetServerStatus_WithLoopbackHostname_ReturnsServerInfo()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var endpoint = (IPEndPoint)server.Client.LocalEndPoint!;
        var receiveAndRespond = Task.Run(async () =>
        {
            var request = await server.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(10));
            byte[] response =
            [
                0xFF, 0xFF, 0xFF, 0xFF,
                .. Encoding.ASCII.GetBytes("statusResponse\n\\sv_hostname\\Loopback Server\n")
            ];

            await server.SendAsync(response, request.RemoteEndPoint);
        });

        var client = new Quake3QueryClient(NullLogger.Instance);
        client.Configure("127.0.0.1", endpoint.Port);

        var statusTask = Task.Run(() => client.GetServerStatus()).WaitAsync(TimeSpan.FromSeconds(10));
        await Task.WhenAll(receiveAndRespond, statusTask);
        var status = await statusTask;

        Assert.Equal("Loopback Server", status.ServerName);
    }

    [Fact]
    public async Task GetServerStatus_WhenLoopbackServerDoesNotRespond_PropagatesSocketException()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var endpoint = (IPEndPoint)server.Client.LocalEndPoint!;
        var receiveRequest = server.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(10));

        var client = new Quake3QueryClient(NullLogger.Instance);
        client.Configure("127.0.0.1", endpoint.Port);

        var query = Task.Run(() => client.GetServerStatus()).WaitAsync(TimeSpan.FromSeconds(10));
        await receiveRequest;

        await Assert.ThrowsAsync<SocketException>(async () => await query);
    }
}
