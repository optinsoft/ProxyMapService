using System.Net;
using System.Net.Sockets;

namespace ProxyMapService.Proxy.DnsResolver
{
    public sealed class DirectUdpDnsTransport : IDnsTransport
    {
        public static DirectUdpDnsTransport Instance { get; } = new();

        public string TransportId => "direct";

        public async Task<byte[]> QueryRawAsync(byte[] dnsQueryPayload, IPAddress dnsServer, CancellationToken ct)
        {
            using var udp = new UdpClient(dnsServer.AddressFamily);
            var endpoint = new IPEndPoint(dnsServer, 53);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));

            for (int attempt = 0; attempt < 2; attempt++)
            {
                await udp.SendAsync(dnsQueryPayload, endpoint, timeoutCts.Token);

                var receiveTask = udp.ReceiveAsync(timeoutCts.Token).AsTask();
                var completed = await Task.WhenAny(receiveTask, Task.Delay(1500, timeoutCts.Token));
                if (completed == receiveTask)
                {
                    return (await receiveTask).Buffer;
                }
            }

            throw new TimeoutException($"The direct DNS server {dnsServer} did not respond.");
        }
    }
}
