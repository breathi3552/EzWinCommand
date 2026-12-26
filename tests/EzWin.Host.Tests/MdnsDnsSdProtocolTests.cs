using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace EzWin.Host.Tests;

public class MdnsDnsSdProtocolTests
{
    private static readonly IPAddress Group = IPAddress.Parse("224.0.0.251");
    private const int Port = 5353;
    private const string Service = "_ezwincommand._tcp.local.";

    [MulticastFact]
    public async Task MulticastAnnouncementAndGoodbyeIdentifyTheSameHttpHost()
    {
        using var listener = new UdpClient(AddressFamily.InterNetwork);
        listener.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        listener.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
        foreach (var address in Dns.GetHostAddresses(Dns.GetHostName()).Where(IsPrivateV4))
            listener.JoinMulticastGroup(Group, address);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var host = AdvertisedHost();
        JsonNode identity;
        try
        {
            using var client = host.CreateRemoteClient();
            identity = (await client.GetFromJsonAsync<JsonNode>("/api/v3/identity", deadline.Token))!;
            var records = await ReadAdvertisementAsync(listener, identity, deadline.Token);
            AssertAdvertisement(records, identity);
            Assert.All(records, record => Assert.True(record.Ttl > 0));
        }
        finally { host.Dispose(); }
        var goodbye = await ReadAdvertisementAsync(listener, identity, deadline.Token, goodbye: true);
        AssertAdvertisement(goodbye, identity);
        Assert.All(goodbye, record => Assert.Equal(0u, record.Ttl));
    }

    [MulticastFact]
    public async Task CompressedServiceQuestionReceivesUnicastAnswer()
    {
        using var host = AdvertisedHost();
        using var client = host.CreateRemoteClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var identity = (await client.GetFromJsonAsync<JsonNode>("/api/v3/identity", deadline.Token))!;
        var local = IPAddress.Parse(identity["addresses"]!.AsArray().First()!.GetValue<string>());
        using var querySocket = new UdpClient(new IPEndPoint(local, 0));
        querySocket.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
        var endpoint = new IPEndPoint(Group, Port);
        // The first question names an unsupported type; the second points to its service suffix at byte 21.
        var compressedQuestion = Convert.FromHexString("000000000002000000000000085F69676E6F7265640D5F657A77696E636F6D6D616E64045F746370056C6F63616C0000630001C015000C8001");
        await querySocket.SendAsync(compressedQuestion, endpoint, deadline.Token);

        var response = await ReadAdvertisementAsync(querySocket, identity, deadline.Token);
        AssertAdvertisement(response, identity);
        Assert.All(response, answer => Assert.True(answer.Ttl > 0));
    }

    private static TestHostFixture AdvertisedHost() => new(new Dictionary<string, string?> { ["Mdns:Enabled"] = "true" });

    private static async Task<List<Answer>> ReadAdvertisementAsync(UdpClient socket, JsonNode identity,
        CancellationToken cancellationToken, bool goodbye = false)
    {
        var marker = Encoding.UTF8.GetBytes("server_id=" + identity["serverId"]!.GetValue<string>());
        while (true)
        {
            var message = await socket.ReceiveAsync(cancellationToken);
            if (message.Buffer.AsSpan().IndexOf(marker) < 0) continue;
            var records = DecodeResponse(message.Buffer);
            if (!goodbye || records.Any(record => record.Ttl == 0)) return records;
        }
    }

    private static void AssertAdvertisement(List<Answer> records, JsonNode identity)
    {
        var announcement = Assert.Single(records, record => record.Type == 12 && record.Name == Service);
        var instance = ReadName(announcement.Data, 0, out _);
        Assert.EndsWith("." + Service, instance);
        var service = Assert.Single(records, record => record.Type == 33 && record.Name == instance);
        var target = ReadName(service.Data, 6, out _);
        var port = identity["port"]!.GetValue<int>();
        Assert.Equal(port, BinaryPrimitives.ReadUInt16BigEndian(service.Data.AsSpan(4)));
        var address = Assert.Single(records, record => record.Type == 1 && record.Name == target);
        var ip = new IPAddress(address.Data);
        Assert.True(IsPrivateV4(ip));
        Assert.Contains(identity["addresses"]!.AsArray(), item => item!.GetValue<string>() == ip.ToString());

        var txt = Assert.Single(records, record => record.Type == 16 && record.Name == instance);
        var entries = new List<string>();
        for (var index = 0; index < txt.Data.Length;)
        {
            var size = txt.Data[index++];
            entries.Add(Encoding.UTF8.GetString(txt.Data, index, size));
            index += size;
        }
        Assert.Contains("server_id=" + identity["serverId"]!.GetValue<string>(), entries);
        Assert.Contains("server_name=" + identity["displayName"]!.GetValue<string>(), entries);
        Assert.Contains("api_version=" + identity["protocolVersion"]!.GetValue<string>(), entries);
        Assert.Contains("port=" + port, entries);
    }

    private static bool IsPrivateV4(IPAddress address) => address.GetAddressBytes() is
        [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _];

    private static List<Answer> DecodeResponse(byte[] message)
    {
        Assert.Equal(0x8000, BinaryPrimitives.ReadUInt16BigEndian(message.AsSpan(2)) & 0x8000);
        var answers = BinaryPrimitives.ReadUInt16BigEndian(message.AsSpan(6));
        var offset = 12;
        var result = new List<Answer>();
        for (var i = 0; i < answers; i++)
        {
            var name = ReadName(message, offset, out offset);
            var type = BinaryPrimitives.ReadUInt16BigEndian(message.AsSpan(offset));
            var ttl = BinaryPrimitives.ReadUInt32BigEndian(message.AsSpan(offset + 4));
            var length = BinaryPrimitives.ReadUInt16BigEndian(message.AsSpan(offset + 8));
            offset += 10;
            result.Add(new Answer(name, type, ttl, message.AsSpan(offset, length).ToArray()));
            offset += length;
        }
        return result;
    }

    private static string ReadName(byte[] message, int offset, out int next)
    {
        var name = new StringBuilder();
        while (message[offset++] is var labelLength && labelLength > 0)
        {
            Assert.InRange(labelLength, 1, 63);
            name.Append(Encoding.UTF8.GetString(message, offset, labelLength)).Append('.');
            offset += labelLength;
        }
        next = offset;
        return name.ToString();
    }

    private sealed record Answer(string Name, ushort Type, uint Ttl, byte[] Data);

    private sealed class MulticastFactAttribute : FactAttribute
    {
        public MulticastFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("EZWIN_TEST_MULTICAST") != "1")
                Skip = "Set EZWIN_TEST_MULTICAST=1 on a host with LAN multicast and UDP 5353 available.";
        }
    }
}
