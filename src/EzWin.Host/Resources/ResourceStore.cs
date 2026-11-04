using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace EzWin.Host.Resources;

public class ResourceStore : IResourceStore
{
    private readonly ConcurrentDictionary<string, ResourceItem> _resources = new(StringComparer.OrdinalIgnoreCase);

    public string Register(byte[] content, string contentType)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (string.IsNullOrWhiteSpace(contentType))
        {
            contentType = "application/octet-stream";
        }

        var hash = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        _resources[hash] = new ResourceItem(content, contentType);
        return hash;
    }

    public bool TryGet(string hash, out ResourceItem? item)
    {
        if (string.IsNullOrWhiteSpace(hash))
        {
            item = null;
            return false;
        }

        return _resources.TryGetValue(hash, out item);
    }
}
