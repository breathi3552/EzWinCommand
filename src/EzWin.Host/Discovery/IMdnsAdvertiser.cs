using Microsoft.Extensions.Hosting;

namespace EzWin.Host.Discovery;

public interface IMdnsAdvertiser : IHostedService
{
    bool IsAdvertising { get; }
    IReadOnlyList<string> AdvertisedAddresses { get; }
}
