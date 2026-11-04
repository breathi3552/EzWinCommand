using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using EzWin.Host.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EzWin.Host.Discovery;

public class MdnsAdvertiser : IMdnsAdvertiser
{
    private static readonly IPAddress MdnsMulticastIp = IPAddress.Parse("224.0.0.251");
    private const int MdnsPort = 5353;

    private readonly MdnsOptions _options;
    private readonly IServerIdentityStore _identityStore;
    private readonly ILogger<MdnsAdvertiser> _logger;

    private CancellationTokenSource? _cts;
    private Task? _backgroundTask;
    private readonly List<string> _advertisedAddresses = new();

    public MdnsAdvertiser(
        IOptions<MdnsOptions> options,
        IServerIdentityStore identityStore,
        ILogger<MdnsAdvertiser> logger)
    {
        _options = options.Value;
        _identityStore = identityStore;
        _logger = logger;
    }

    public bool IsAdvertising { get; private set; }

    public IReadOnlyList<string> AdvertisedAddresses
    {
        get
        {
            lock (_advertisedAddresses)
            {
                return _advertisedAddresses.ToArray();
            }
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("mDNS advertiser is disabled by configuration.");
            return Task.CompletedTask;
        }

        try
        {
            var addresses = GetValidLanIPv4Addresses();
            if (addresses.Count == 0)
            {
                _logger.LogWarning("No valid LAN IPv4 addresses found for mDNS broadcast. Degraded to manual connection.");
                IsAdvertising = false;
                return Task.CompletedTask;
            }

            lock (_advertisedAddresses)
            {
                _advertisedAddresses.Clear();
                _advertisedAddresses.AddRange(addresses.Select(a => a.ToString()));
            }

            _cts = new CancellationTokenSource();
            _backgroundTask = RunAdvertiserLoopAsync(_cts.Token);
            IsAdvertising = true;
            _logger.LogInformation("mDNS advertiser started on {Addresses} for service {Service}",
                string.Join(", ", _advertisedAddresses), _options.ServiceType);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to start mDNS advertiser. Degraded gracefully without crashing host.");
            IsAdvertising = false;
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts != null)
        {
            try
            {
                cts.Cancel();
            }
            catch { }

            var bg = _backgroundTask;
            if (bg != null)
            {
                try
                {
                    await bg.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken);
                }
                catch
                {
                    // Ignore on shutdown
                }
            }

            try
            {
                cts.Dispose();
            }
            catch { }
        }

        IsAdvertising = false;
    }

    public static List<IPAddress> GetValidLanIPv4Addresses()
    {
        var result = new List<IPAddress>();

        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces();
            foreach (var ni in interfaces)
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                var name = ni.Name.ToLowerInvariant();
                var desc = ni.Description.ToLowerInvariant();

                // Filter out common virtual/VPN adapters
                if (name.Contains("vethernet") || desc.Contains("hyper-v") ||
                    name.Contains("virtual") || desc.Contains("virtual") ||
                    name.Contains("docker") || desc.Contains("docker") ||
                    name.Contains("wsl") || desc.Contains("wsl") ||
                    name.Contains("tap") || desc.Contains("tap") ||
                    name.Contains("vpn") || desc.Contains("vpn") ||
                    name.Contains("vmware") || desc.Contains("vmware") ||
                    name.Contains("host-only") || desc.Contains("host-only"))
                {
                    continue;
                }

                var ipProps = ni.GetIPProperties();
                foreach (var unicast in ipProps.UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork) continue;

                    var ip = unicast.Address;
                    if (IPAddress.IsLoopback(ip)) continue;

                    var bytes = ip.GetAddressBytes();
                    // Exclude APIPA (169.254.x.x)
                    if (bytes[0] == 169 && bytes[1] == 254) continue;

                    result.Add(ip);
                }
            }
        }
        catch
        {
            // Fallback empty if querying network interfaces throws
        }

        return result;
    }

    private async Task RunAdvertiserLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                BroadcastAnnouncement();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Exception while sending mDNS multicast announcement.");
            }

            try
            {
                var delay = Math.Max(5, _options.IntervalSeconds);
                await Task.Delay(TimeSpan.FromSeconds(delay), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void BroadcastAnnouncement()
    {
        var identity = _identityStore.Identity;
        using var client = new UdpClient();
        client.EnableBroadcast = true;
        client.MulticastLoopback = true;

        var endpoint = new IPEndPoint(MdnsMulticastIp, MdnsPort);
        var payload = BuildMdnsPacket(identity, _options.Port);

        try
        {
            client.Send(payload, payload.Length, endpoint);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to send mDNS packet to {Endpoint}", endpoint);
        }
    }

    private byte[] BuildMdnsPacket(ServerIdentity identity, int port)
    {
        // Simple mDNS DNS response packet structure
        // Header: ID=0, Flags=0x8400 (Standard response, authoritative), QD=0, AN=1, NS=0, AR=0
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        // Transaction ID = 0
        writer.Write((ushort)0);
        // Flags: 0x8400 (Authoritative response, no error)
        writer.Write((byte)0x84);
        writer.Write((byte)0x00);
        // Questions: 0
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);
        // Answers: 1
        writer.Write((byte)0x00);
        writer.Write((byte)0x01);
        // Authority: 0
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);
        // Additional: 0
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);

        // Name: _ezwincommand._tcp.local
        WriteDnsName(writer, "_ezwincommand._tcp.local");

        // Type: TXT (16)
        writer.Write((byte)0x00);
        writer.Write((byte)0x10);

        // Class: IN (1) + CacheFlush (0x8000)
        writer.Write((byte)0x80);
        writer.Write((byte)0x01);

        // TTL: 120s
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);
        writer.Write((byte)0x00);
        writer.Write((byte)0x78);

        // TXT Data: serverId=..., displayName=..., port=..., v=3
        var txtData = new List<string>
        {
            $"id={identity.ServerId}",
            $"name={identity.DisplayName}",
            $"port={port}",
            "v=3"
        };

        using var dataMs = new MemoryStream();
        foreach (var entry in txtData)
        {
            var bytes = Encoding.UTF8.GetBytes(entry);
            dataMs.WriteByte((byte)bytes.Length);
            dataMs.Write(bytes, 0, bytes.Length);
        }

        var dataBytes = dataMs.ToArray();
        // RDLENGTH
        writer.Write((byte)(dataBytes.Length >> 8));
        writer.Write((byte)(dataBytes.Length & 0xFF));
        // RDATA
        writer.Write(dataBytes);

        return ms.ToArray();
    }

    private static void WriteDnsName(BinaryWriter writer, string name)
    {
        var parts = name.Split('.');
        foreach (var part in parts)
        {
            if (string.IsNullOrEmpty(part)) continue;
            var bytes = Encoding.UTF8.GetBytes(part);
            writer.Write((byte)bytes.Length);
            writer.Write(bytes);
        }
        writer.Write((byte)0);
    }
}
