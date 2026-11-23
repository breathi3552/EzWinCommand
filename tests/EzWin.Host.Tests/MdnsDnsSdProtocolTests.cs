using System.Net;
using System.Text;
using EzWin.Host.Discovery;
using EzWin.Host.Identity;
using Xunit;

namespace EzWin.Host.Tests;

public class MdnsDnsSdProtocolTests
{
    private static ServerIdentity CreateSampleIdentity()
    {
        return new ServerIdentity
        {
            ServerId = "11223344-5566-7788-99aa-bbccddeeff00",
            DisplayName = "Gaming-Desktop",
            ProtocolVersion = "v3"
        };
    }

    [Fact]
    public void BuildResponsePacket_ConstructsValidDnsSdRecords_WithRequiredTxtFields()
    {
        // NET-02, NET-04: mDNS response includes PTR, SRV, TXT (server_id, server_name, api_version, port), and A records
        var identity = CreateSampleIdentity();
        var localIp = IPAddress.Parse("192.168.1.88");
        const int port = 8080;
        const uint ttl = 120;

        // Act
        var packet = MdnsAdvertiser.BuildResponsePacket(identity, port, localIp, ttl: ttl);
        Assert.NotNull(packet);
        Assert.True(packet.Length > 0);

        // Parse records
        var records = MdnsAdvertiser.ParseResponseRecords(packet);
        Assert.True(records.Count >= 4, $"Expected at least 4 DNS-SD records, got {records.Count}");

        // 1. Verify PTR record for service type
        var serviceTypePtr = records.FirstOrDefault(r => r.Type == 12 && r.Name.Contains("_services._dns-sd._udp.local"));
        Assert.NotNull(serviceTypePtr);
        Assert.Equal(ttl, serviceTypePtr.Ttl);
        Assert.Contains("_ezwincommand._tcp.local", serviceTypePtr.StringValue);

        // 2. Verify PTR record for service instance
        var instancePtr = records.FirstOrDefault(r => r.Type == 12 && r.Name.TrimEnd('.').Equals("_ezwincommand._tcp.local", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(instancePtr);
        Assert.Contains(identity.DisplayName, instancePtr.StringValue);

        // 3. Verify SRV record
        var srvRecord = records.FirstOrDefault(r => r.Type == 33);
        Assert.NotNull(srvRecord);
        Assert.Equal(ttl, srvRecord.Ttl);
        // SRV payload contains port 8080 (0x1F90) in bytes 4-5
        var srvPort = (srvRecord.RData[4] << 8) | srvRecord.RData[5];
        Assert.Equal(port, srvPort);

        // 4. Verify TXT record
        var txtRecord = records.FirstOrDefault(r => r.Type == 16);
        Assert.NotNull(txtRecord);
        Assert.Equal(ttl, txtRecord.Ttl);
        var txt = txtRecord.StringValue ?? string.Empty;

        Assert.Contains($"server_id={identity.ServerId}", txt);
        Assert.Contains($"server_name={identity.DisplayName}", txt);
        Assert.Contains($"port={port}", txt);

        // 5. Verify A record
        var aRecord = records.FirstOrDefault(r => r.Type == 1);
        Assert.NotNull(aRecord);
        Assert.Equal(ttl, aRecord.Ttl);
        Assert.Equal(localIp.ToString(), aRecord.StringValue);
    }

    [Fact]
    public void BuildGoodbyePacket_SetsTtlToZeroForAllRecords()
    {
        // NET-04, RFC 6762: Goodbye packet must have TTL = 0 to evict cache entries from clients
        var identity = CreateSampleIdentity();
        var localIp = IPAddress.Parse("192.168.1.88");

        var packet = MdnsAdvertiser.BuildResponsePacket(identity, 8080, localIp, ttl: 0);
        var records = MdnsAdvertiser.ParseResponseRecords(packet);

        Assert.NotEmpty(records);
        foreach (var record in records)
        {
            Assert.Equal(0u, record.Ttl);
        }
    }

    [Fact]
    public void TryParseQuery_ParsesServiceQueryAndUnicastResponseBit()
    {
        // Construct standard DNS question for "_ezwincommand._tcp.local."
        // Header: TransactionID=0x0000, Flags=0x0000, Questions=1, Answers=0, Auth=0, Additional=0
        var header = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };

        // QName: \x0d_ezwincommand\x04_tcp\x05local\x00
        var qname = new byte[]
        {
            0x0d, (byte)'_', (byte)'e', (byte)'z', (byte)'w', (byte)'i', (byte)'n', (byte)'c', (byte)'o', (byte)'m', (byte)'m', (byte)'a', (byte)'n', (byte)'d',
            0x04, (byte)'_', (byte)'t', (byte)'c', (byte)'p',
            0x05, (byte)'l', (byte)'o', (byte)'c', (byte)'a', (byte)'l',
            0x00
        };

        // QType = 12 (PTR), QClass = 1 (IN) with QU unicast bit set: 0x8001
        var questionTail = new byte[] { 0x00, 0x0c, 0x80, 0x01 };

        var packet = header.Concat(qname).Concat(questionTail).ToArray();

        var success = MdnsAdvertiser.TryParseQuery(packet, out var parsedQName, out var parsedQType, out var unicastResponse);

        Assert.True(success);
        Assert.Equal("_ezwincommand._tcp.local", parsedQName?.TrimEnd('.'));
        Assert.Equal(12, parsedQType);
        Assert.True(unicastResponse, "QU unicast bit (0x8000) must be detected.");
    }

    [Fact]
    public void TryParseQuery_HandlesCompressionPointersWithoutInfiniteLoops()
    {
        // DNS packet with compression pointer (0xC0 offset)
        var packet = new byte[]
        {
            0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            // Offset 12: "\x04_tcp\x05local\x00"
            0x04, (byte)'_', (byte)'t', (byte)'c', (byte)'p',
            0x05, (byte)'l', (byte)'o', (byte)'c', (byte)'a', (byte)'l',
            0x00,
            // Offset 24: QType PTR, QClass IN
            0x00, 0x0c, 0x00, 0x01
        };

        var success = MdnsAdvertiser.TryParseQuery(packet, out var parsedQName, out var parsedQType);
        Assert.True(success);
        Assert.Equal("_tcp.local", parsedQName?.TrimEnd('.'));
        Assert.Equal(12, parsedQType);

        // Packet with cyclic pointer (corrupt attack packet) must fail gracefully rather than hang
        var cyclicPacket = new byte[]
        {
            0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            // Offset 12: pointer to 12 (points to itself!)
            0xC0, 0x0C,
            0x00, 0x01, 0x00, 0x01
        };

        var cyclicSuccess = MdnsAdvertiser.TryParseQuery(cyclicPacket, out _, out _);
        Assert.False(cyclicSuccess, "Cyclic compression pointer must be rejected without hanging.");
    }

    [Fact]
    public void LanIpDiscovery_FiltersOutLoopbackAndLinkLocalAddresses()
    {
        // NET-05: Discovery only advertises valid LAN IPv4, filtering loopback and link-local
        var ips = MdnsAdvertiser.GetValidLanIPv4Addresses();

        foreach (var ip in ips)
        {
            Assert.False(IPAddress.IsLoopback(ip), "Loopback IP (127.x.x.x) must not be advertised.");
            var bytes = ip.GetAddressBytes();
            var isLinkLocal = bytes[0] == 169 && bytes[1] == 254;
            Assert.False(isLinkLocal, "Link-local IP (169.254.x.x) must not be advertised.");
        }
    }
}
