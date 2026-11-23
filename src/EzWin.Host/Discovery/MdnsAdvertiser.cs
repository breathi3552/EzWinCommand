using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using EzWin.Host.Identity;
using Microsoft.Extensions.Options;

namespace EzWin.Host.Discovery;

public class MdnsAdvertiser : IMdnsAdvertiser, IHostedService
{
    public static readonly IPAddress MdnsMulticastIp = IPAddress.Parse("224.0.0.251");
    public const int MdnsPort = 5353;

    private static readonly string[] VirtualKeywords = new[]
    {
        "wsl", "hyper-v", "vethernet", "virtualbox", "virtual", "vmware",
        "clash", "meta", "mihomo", "tun", "tap", "wireguard", "tailscale",
        "zerotier", "docker", "host-only", "vpn"
    };

    private class InterfaceWorker : IDisposable
    {
        public IPAddress LocalIp { get; }
        public Socket Socket { get; }
        public CancellationTokenSource Cts { get; } = new();
        public Task? ReceiveTask { get; set; }

        public InterfaceWorker(IPAddress localIp, Socket socket)
        {
            LocalIp = localIp;
            Socket = socket;
        }

        public void Dispose()
        {
            try { Cts.Cancel(); } catch { }
            try { Socket.Dispose(); } catch { }
            try { Cts.Dispose(); } catch { }
        }
    }

    private readonly MdnsOptions _options;
    private readonly IServerIdentityStore _identityStore;
    private readonly ILogger<MdnsAdvertiser> _logger;

    private CancellationTokenSource? _cts;
    private Task? _broadcastLoopTask;
    private readonly List<InterfaceWorker> _workers = new();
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
                return _advertisedAddresses.ToList();
            }
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (IsAdvertising) return Task.CompletedTask;

        _cts = new CancellationTokenSource();
        var lanIps = GetValidLanIPv4Addresses();

        lock (_advertisedAddresses)
        {
            _advertisedAddresses.Clear();
        }

        foreach (var ip in lanIps)
        {
            try
            {
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                socket.Bind(new IPEndPoint(IPAddress.Any, MdnsPort));
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, ip.GetAddressBytes());
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(MdnsMulticastIp, ip));

                var worker = new InterfaceWorker(ip, socket);
                _workers.Add(worker);
                worker.ReceiveTask = Task.Run(() => RunReceiveLoopAsync(worker));

                lock (_advertisedAddresses)
                {
                    _advertisedAddresses.Add(ip.ToString());
                }

                _logger.LogInformation("mDNS bound to interface {Ip}:{Port} joining {Group}", ip, MdnsPort, MdnsMulticastIp);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to bind mDNS UDP 5353 on {Ip}. Degrading safely without inbound query listening on this interface.", ip);
            }
        }

        if (_advertisedAddresses.Count == 0 && lanIps.Count > 0)
        {
            lock (_advertisedAddresses)
            {
                _advertisedAddresses.AddRange(lanIps.Select(i => i.ToString()));
            }
        }

        IsAdvertising = true;
        _broadcastLoopTask = Task.Run(() => RunAdvertiserLoopAsync(_cts.Token));

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (!IsAdvertising) return;
        IsAdvertising = false;

        try
        {
            SendGoodbyePackets();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Exception while sending mDNS goodbye packets.");
        }

        if (_cts != null)
        {
            try { _cts.Cancel(); } catch { }
        }

        if (_broadcastLoopTask != null)
        {
            try { await _broadcastLoopTask; } catch { }
            _broadcastLoopTask = null;
        }

        List<InterfaceWorker> workersToDispose;
        lock (_workers)
        {
            workersToDispose = new List<InterfaceWorker>(_workers);
            _workers.Clear();
        }

        foreach (var worker in workersToDispose)
        {
            worker.Dispose();
        }

        _cts?.Dispose();
        _cts = null;
        _logger.LogInformation("mDNS advertiser stopped.");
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
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                if (!ni.SupportsMulticast) continue;

                var name = ni.Name.ToLowerInvariant();
                var desc = ni.Description.ToLowerInvariant();

                if (VirtualKeywords.Any(k => name.Contains(k) || desc.Contains(k)))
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

        // Safety fallback: if all were filtered out, fallback to non-loopback up IPv4 interfaces
        if (result.Count == 0)
        {
            try
            {
                var interfaces = NetworkInterface.GetAllNetworkInterfaces();
                foreach (var ni in interfaces)
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                    var ipProps = ni.GetIPProperties();
                    foreach (var unicast in ipProps.UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        var ip = unicast.Address;
                        if (IPAddress.IsLoopback(ip)) continue;
                        var bytes = ip.GetAddressBytes();
                        if (bytes[0] == 169 && bytes[1] == 254) continue;

                        result.Add(ip);
                    }
                }
            }
            catch { }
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

    private async Task RunReceiveLoopAsync(InterfaceWorker worker)
    {
        var buffer = new byte[4096];
        var remoteEp = (EndPoint)new IPEndPoint(IPAddress.Any, 0);

        while (!worker.Cts.Token.IsCancellationRequested)
        {
            try
            {
                var result = await worker.Socket.ReceiveFromAsync(buffer, SocketFlags.None, remoteEp);
                if (result.ReceivedBytes <= 0) continue;

                var packet = new byte[result.ReceivedBytes];
                Array.Copy(buffer, packet, result.ReceivedBytes);

                if (TryParseQueries(packet, out var questions))
                {
                    var identity = _identityStore.Identity;
                    var hostLabel = SanitizeHostLabel(identity.ServerId);
                    var instanceLabel = SanitizeInstanceLabel(identity.DisplayName);

                    var matchedQuestions = questions.Where(q => IsQueryMatch(q.QName, q.QType, instanceLabel, hostLabel)).ToList();
                    if (matchedQuestions.Count > 0)
                    {
                        var responseBytes = BuildResponsePacket(identity, _options.Port > 0 ? _options.Port : 8080, worker.LocalIp, ttl: 120);

                        // If any matching question requested unicast response (QU bit set), reply directly to the sender endpoint
                        var requestedUnicast = matchedQuestions.Any(q => q.UnicastResponse);
                        if (requestedUnicast && result.RemoteEndPoint is IPEndPoint senderIpEp && !IPAddress.Any.Equals(senderIpEp.Address))
                        {
                            try
                            {
                                worker.Socket.SendTo(responseBytes, senderIpEp);
                            }
                            catch (Exception ex)
                            {
                                _logger.LogDebug(ex, "Failed to send unicast mDNS response to {Sender}", senderIpEp);
                            }
                        }

                        // Always also send multicast announcement so other listeners discover us or in case unicast UDP was dropped
                        var multicastEp = new IPEndPoint(MdnsMulticastIp, MdnsPort);
                        worker.Socket.SendTo(responseBytes, multicastEp);
                    }
                }
            }
            catch (Exception) when (worker.Cts.Token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Error handling incoming mDNS query on {Ip}", worker.LocalIp);
            }
        }
    }

    private void BroadcastAnnouncement()
    {
        var identity = _identityStore.Identity;
        var port = _options.Port > 0 ? _options.Port : 8080;
        var endpoint = new IPEndPoint(MdnsMulticastIp, MdnsPort);

        if (_workers.Count > 0)
        {
            foreach (var worker in _workers)
            {
                try
                {
                    var payload = BuildResponsePacket(identity, port, worker.LocalIp, ttl: 120);
                    worker.Socket.SendTo(payload, endpoint);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Failed to send mDNS announcement from {Ip}", worker.LocalIp);
                }
            }
        }
        else
        {
            // Fallback broadcast using UdpClient
            using var client = new UdpClient();
            client.EnableBroadcast = true;
            client.MulticastLoopback = true;

            var localIps = GetValidLanIPv4Addresses();
            var targetIp = localIps.FirstOrDefault() ?? IPAddress.Loopback;
            var payload = BuildResponsePacket(identity, port, targetIp, ttl: 120);

            try
            {
                client.Send(payload, payload.Length, endpoint);
            }
            catch { }
        }
    }

    private void SendGoodbyePackets()
    {
        var identity = _identityStore.Identity;
        var port = _options.Port > 0 ? _options.Port : 8080;
        var endpoint = new IPEndPoint(MdnsMulticastIp, MdnsPort);

        if (_workers.Count > 0)
        {
            foreach (var worker in _workers)
            {
                try
                {
                    var payload = BuildResponsePacket(identity, port, worker.LocalIp, ttl: 0);
                    worker.Socket.SendTo(payload, endpoint);
                }
                catch { }
            }
        }
        else
        {
            using var client = new UdpClient();
            client.EnableBroadcast = true;
            var localIps = GetValidLanIPv4Addresses();
            var targetIp = localIps.FirstOrDefault() ?? IPAddress.Loopback;
            var payload = BuildResponsePacket(identity, port, targetIp, ttl: 0);
            try
            {
                client.Send(payload, payload.Length, endpoint);
            }
            catch { }
        }
    }

    public static byte[] TruncateUtf8ToMaxBytes(string text, int maxBytes)
    {
        if (string.IsNullOrEmpty(text) || maxBytes <= 0) return Array.Empty<byte>();
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length <= maxBytes) return bytes;

        // Truncate character by character so we never split a multi-byte UTF-8 character
        var charCount = text.Length;
        while (charCount > 0)
        {
            charCount--;
            var sub = text.Substring(0, charCount);
            var subBytes = Encoding.UTF8.GetBytes(sub);
            if (subBytes.Length <= maxBytes)
            {
                return subBytes;
            }
        }
        return Array.Empty<byte>();
    }

    public static string SanitizeInstanceLabel(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName)) return "EzWinCommand";
        var clean = displayName.Trim().Replace(".", "").Replace("\0", "");
        var bytes = TruncateUtf8ToMaxBytes(clean, 63);
        var result = Encoding.UTF8.GetString(bytes).Trim();
        return string.IsNullOrWhiteSpace(result) ? "EzWinCommand" : result;
    }

    public static string SanitizeHostLabel(string serverId)
    {
        if (string.IsNullOrWhiteSpace(serverId)) return "ezwin-host";
        var clean = new string(serverId.Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray()).ToLowerInvariant().Trim('-');
        if (clean.Length > 24) clean = clean.Substring(0, 24).Trim('-');
        return string.IsNullOrWhiteSpace(clean) ? "ezwin-host" : $"ezwin-{clean}";
    }

    public static byte[] BuildResponsePacket(ServerIdentity identity, int port, IPAddress ipAddress, uint ttl = 120)
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        // Header: Transaction ID = 0, Flags = 0x8400 (Authoritative Response)
        WriteUInt16(writer, 0);
        WriteUInt16(writer, 0x8400);
        // QDCOUNT = 0, ANCOUNT = 5, NSCOUNT = 0, ARCOUNT = 0
        WriteUInt16(writer, 0);
        WriteUInt16(writer, 5);
        WriteUInt16(writer, 0);
        WriteUInt16(writer, 0);

        var serviceDiscoveryName = "_services._dns-sd._udp.local.";
        var serviceTypeName = "_ezwincommand._tcp.local.";
        var instanceLabel = SanitizeInstanceLabel(identity.DisplayName);
        var instanceFullName = $"{instanceLabel}._ezwincommand._tcp.local.";
        var hostLabel = SanitizeHostLabel(identity.ServerId);
        var hostTargetName = $"{hostLabel}.local.";

        // Record 1: PTR: _services._dns-sd._udp.local. -> _ezwincommand._tcp.local.
        WriteDnsName(writer, serviceDiscoveryName);
        WriteUInt16(writer, 12); // PTR
        WriteUInt16(writer, 1);  // IN
        WriteUInt32(writer, ttl);
        using (var r1 = new MemoryStream())
        {
            using var w1 = new BinaryWriter(r1);
            WriteDnsName(w1, serviceTypeName);
            var b1 = r1.ToArray();
            WriteUInt16(writer, (ushort)b1.Length);
            writer.Write(b1);
        }

        // Record 2: PTR: _ezwincommand._tcp.local. -> <instance>._ezwincommand._tcp.local.
        WriteDnsName(writer, serviceTypeName);
        WriteUInt16(writer, 12); // PTR
        WriteUInt16(writer, 1);  // IN
        WriteUInt32(writer, ttl);
        using (var r2 = new MemoryStream())
        {
            using var w2 = new BinaryWriter(r2);
            WriteDnsName(w2, instanceFullName);
            var b2 = r2.ToArray();
            WriteUInt16(writer, (ushort)b2.Length);
            writer.Write(b2);
        }

        // Record 3: SRV: <instance>._ezwincommand._tcp.local. -> Priority 0, Weight 0, Port, Target <hostLabel>.local.
        WriteDnsName(writer, instanceFullName);
        WriteUInt16(writer, 33);     // SRV
        WriteUInt16(writer, 0x8001); // IN + CacheFlush
        WriteUInt32(writer, ttl);
        using (var r3 = new MemoryStream())
        {
            using var w3 = new BinaryWriter(r3);
            WriteUInt16(w3, 0); // Priority
            WriteUInt16(w3, 0); // Weight
            WriteUInt16(w3, (ushort)port); // Port
            WriteDnsName(w3, hostTargetName);
            var b3 = r3.ToArray();
            WriteUInt16(writer, (ushort)b3.Length);
            writer.Write(b3);
        }

        // Record 4: TXT: <instance>._ezwincommand._tcp.local. -> server_id=..., server_name=..., api_version=v1, port=...
        WriteDnsName(writer, instanceFullName);
        WriteUInt16(writer, 16);     // TXT
        WriteUInt16(writer, 0x8001); // IN + CacheFlush
        WriteUInt32(writer, ttl);
        var txtEntries = new List<string>
        {
            $"server_id={identity.ServerId}",
            $"server_name={identity.DisplayName}",
            "api_version=v1",
            $"port={port}"
        };
        using (var r4 = new MemoryStream())
        {
            foreach (var entry in txtEntries)
            {
                var entryBytes = Encoding.UTF8.GetBytes(entry);
                r4.WriteByte((byte)entryBytes.Length);
                r4.Write(entryBytes, 0, entryBytes.Length);
            }
            var b4 = r4.ToArray();
            WriteUInt16(writer, (ushort)b4.Length);
            writer.Write(b4);
        }

        // Record 5: A: <hostLabel>.local. -> IPv4
        WriteDnsName(writer, hostTargetName);
        WriteUInt16(writer, 1);      // A
        WriteUInt16(writer, 0x8001); // IN + CacheFlush
        WriteUInt32(writer, ttl);
        var ipBytes = ipAddress.GetAddressBytes();
        WriteUInt16(writer, (ushort)ipBytes.Length);
        writer.Write(ipBytes);

        return ms.ToArray();
    }

    public record DnsQueryQuestion(string QName, ushort QType, ushort QClass, bool UnicastResponse);

    public static bool TryParseQueries(byte[] packet, out List<DnsQueryQuestion> questions)
    {
        questions = new List<DnsQueryQuestion>();
        if (packet == null || packet.Length < 12) return false;

        var flags = (packet[2] << 8) | packet[3];
        var qr = (flags & 0x8000) != 0;
        if (qr) return false; // Response, not a query

        var qdcount = (packet[4] << 8) | packet[5];
        if (qdcount < 1) return false;

        var offset = 12;
        for (var i = 0; i < qdcount && offset < packet.Length; i++)
        {
            if (!TryReadDnsName(packet, ref offset, out var qname))
            {
                return false;
            }

            if (offset + 4 > packet.Length)
            {
                return false;
            }

            var qtype = (ushort)((packet[offset] << 8) | packet[offset + 1]);
            var rawQclass = (ushort)((packet[offset + 2] << 8) | packet[offset + 3]);
            offset += 4;

            var unicastResponse = (rawQclass & 0x8000) != 0;
            var qclass = (ushort)(rawQclass & 0x7FFF);

            questions.Add(new DnsQueryQuestion(qname, qtype, qclass, unicastResponse));
        }

        return questions.Count > 0;
    }

    public static bool TryParseQuery(byte[] packet, out string? qname, out ushort qtype)
    {
        return TryParseQuery(packet, out qname, out qtype, out _);
    }

    public static bool TryParseQuery(byte[] packet, out string? qname, out ushort qtype, out bool unicastResponse)
    {
        qname = null;
        qtype = 0;
        unicastResponse = false;

        if (TryParseQueries(packet, out var questions) && questions.Count > 0)
        {
            var first = questions[0];
            qname = first.QName;
            qtype = first.QType;
            unicastResponse = first.UnicastResponse;
            return true;
        }

        return false;
    }

    public static bool IsQueryMatch(string? qname, ushort qtype, string instanceLabel, string hostLabel)
    {
        if (string.IsNullOrWhiteSpace(qname)) return false;

        // Valid QTYPEs: PTR (12), SRV (33), TXT (16), A (1), ANY (255)
        if (qtype != 12 && qtype != 33 && qtype != 16 && qtype != 1 && qtype != 255)
        {
            return false;
        }

        var normalized = qname.Trim().TrimEnd('.').ToLowerInvariant();

        var targetDiscovery = "_services._dns-sd._udp.local";
        var targetService = "_ezwincommand._tcp.local";
        var targetInstance = $"{instanceLabel.Trim().Replace(".", "").ToLowerInvariant()}._ezwincommand._tcp.local";
        var targetHost = $"{hostLabel.Trim().ToLowerInvariant()}.local";

        return normalized == targetDiscovery ||
               normalized == targetService ||
               normalized == targetInstance ||
               normalized == targetHost;
    }

    public record ParsedDnsRecord(string Name, ushort Type, ushort Class, uint Ttl, byte[] RData, string? StringValue);

    public static List<ParsedDnsRecord> ParseResponseRecords(byte[] packet)
    {
        var records = new List<ParsedDnsRecord>();
        if (packet == null || packet.Length < 12) return records;

        var ancount = (packet[6] << 8) | packet[7];
        var offset = 12;

        for (var i = 0; i < ancount && offset < packet.Length; i++)
        {
            var name = ReadDnsName(packet, ref offset);
            if (offset + 10 > packet.Length) break;

            var type = (ushort)((packet[offset] << 8) | packet[offset + 1]);
            var cls = (ushort)((packet[offset + 2] << 8) | packet[offset + 3]);
            var ttl = (uint)((packet[offset + 4] << 24) | (packet[offset + 5] << 16) | (packet[offset + 6] << 8) | packet[offset + 7]);
            var rdlen = (ushort)((packet[offset + 8] << 8) | packet[offset + 9]);
            offset += 10;

            if (offset + rdlen > packet.Length) break;

            var rdata = new byte[rdlen];
            Array.Copy(packet, offset, rdata, 0, rdlen);

            string? strVal = null;
            if (type == 12) // PTR
            {
                var rOffset = offset;
                strVal = ReadDnsName(packet, ref rOffset);
            }
            else if (type == 1 && rdlen == 4) // A
            {
                strVal = new IPAddress(rdata).ToString();
            }
            else if (type == 16) // TXT
            {
                var txtList = new List<string>();
                var rPos = 0;
                while (rPos < rdata.Length)
                {
                    var sLen = rdata[rPos++];
                    if (rPos + sLen <= rdata.Length)
                    {
                        txtList.Add(Encoding.UTF8.GetString(rdata, rPos, sLen));
                        rPos += sLen;
                    }
                }
                strVal = string.Join(";", txtList);
            }
            else if (type == 33 && rdlen >= 6) // SRV
            {
                var srvPort = (rdata[4] << 8) | rdata[5];
                var rOffset = offset + 6;
                var target = ReadDnsName(packet, ref rOffset);
                strVal = $"port={srvPort};target={target}";
            }

            offset += rdlen;
            records.Add(new ParsedDnsRecord(name, type, cls, ttl, rdata, strVal));
        }

        return records;
    }

    public static bool TryReadDnsName(byte[] packet, ref int offset, out string name)
    {
        name = string.Empty;
        if (packet == null || offset < 0 || offset >= packet.Length) return false;

        var parts = new List<string>();
        var currentOffset = offset;
        var jumped = false;
        var jumps = 0;
        const int maxJumps = 16;
        var nextOffset = -1;

        while (currentOffset < packet.Length)
        {
            var len = packet[currentOffset++];
            if (len == 0)
            {
                break;
            }

            if ((len & 0xC0) == 0xC0)
            {
                if (currentOffset >= packet.Length) return false;
                var b2 = packet[currentOffset++];
                var ptr = ((len & 0x3F) << 8) | b2;

                if (!jumped)
                {
                    nextOffset = currentOffset;
                    jumped = true;
                }

                if (++jumps > maxJumps) return false; // Loop protection against circular pointers
                if (ptr >= packet.Length) return false; // Pointer target out of bounds
                currentOffset = ptr;
                continue;
            }

            // Normal label: RFC 1035 specifies label length cannot exceed 63 bytes
            if (len > 63 || currentOffset + len > packet.Length) return false;
            parts.Add(Encoding.UTF8.GetString(packet, currentOffset, len));
            currentOffset += len;
        }

        offset = jumped ? nextOffset : currentOffset;
        name = string.Join(".", parts) + ".";
        return true;
    }

    private static string ReadDnsName(byte[] packet, ref int offset)
    {
        if (TryReadDnsName(packet, ref offset, out var name))
        {
            return name;
        }
        return string.Empty;
    }

    private static void WriteUInt16(BinaryWriter writer, ushort val)
    {
        writer.Write((byte)(val >> 8));
        writer.Write((byte)(val & 0xFF));
    }

    private static void WriteUInt32(BinaryWriter writer, uint val)
    {
        writer.Write((byte)((val >> 24) & 0xFF));
        writer.Write((byte)((val >> 16) & 0xFF));
        writer.Write((byte)((val >> 8) & 0xFF));
        writer.Write((byte)(val & 0xFF));
    }

    public static void WriteDnsName(BinaryWriter writer, string name)
    {
        var trimmed = name.Trim().TrimEnd('.');
        if (string.IsNullOrEmpty(trimmed))
        {
            writer.Write((byte)0);
            return;
        }

        var parts = trimmed.Split('.');
        foreach (var part in parts)
        {
            if (string.IsNullOrEmpty(part)) continue;
            var bytes = TruncateUtf8ToMaxBytes(part, 63);
            if (bytes.Length == 0) continue;
            writer.Write((byte)bytes.Length);
            writer.Write(bytes);
        }
        writer.Write((byte)0);
    }
}
