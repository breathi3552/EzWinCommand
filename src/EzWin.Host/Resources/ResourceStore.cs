using System.Security.Cryptography;

namespace EzWin.Host.Resources;

public class ResourceStore : IResourceStore
{
    private sealed record CacheEntry(string Hash, ResourceItem Item)
    {
        public long ByteSize => Item.Content.LongLength;
    }

    private const int MaxEntries = 32;
    private const long MaxTotalBytes = 16 * 1024 * 1024;
    private const int MaxItemBytes = 5 * 1024 * 1024;
    private readonly object _lock = new();

    private readonly Dictionary<string, LinkedListNode<CacheEntry>> _lookup = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<CacheEntry> _lruList = new();
    private long _currentTotalBytes;

    public string Register(byte[] content, string contentType)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (string.IsNullOrWhiteSpace(contentType))
        {
            contentType = "application/octet-stream";
        }

        var hash = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        if (content.LongLength > MaxItemBytes)
        {
            return hash;
        }

        lock (_lock)
        {
            if (_lookup.TryGetValue(hash, out var existingNode))
            {
                _lruList.Remove(existingNode);
                _lruList.AddFirst(existingNode);
                return hash;
            }

            var entry = new CacheEntry(hash, new ResourceItem((byte[])content.Clone(), contentType));
            while (_lruList.Last is { } oldest &&
                   (_lookup.Count >= MaxEntries || _currentTotalBytes + entry.ByteSize > MaxTotalBytes))
            {
                _lruList.RemoveLast();
                _lookup.Remove(oldest.Value.Hash);
                _currentTotalBytes -= oldest.Value.ByteSize;
            }

            _lookup.Add(hash, _lruList.AddFirst(entry));
            _currentTotalBytes += entry.ByteSize;
        }

        return hash;
    }

    public bool TryGet(string hash, out ResourceItem? item)
    {
        if (string.IsNullOrWhiteSpace(hash))
        {
            item = null;
            return false;
        }

        lock (_lock)
        {
            if (_lookup.TryGetValue(hash, out var node))
            {
                _lruList.Remove(node);
                _lruList.AddFirst(node);

                item = node.Value.Item;
                return true;
            }

            item = null;
            return false;
        }
    }
}
