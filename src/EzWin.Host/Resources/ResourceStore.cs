using System.Security.Cryptography;

namespace EzWin.Host.Resources;

public class ResourceStore : IResourceStore
{
    private class CacheEntry
    {
        public string Hash { get; set; } = string.Empty;
        public ResourceItem Item { get; set; } = null!;
        public long ByteSize => Item.Content.LongLength;
    }

    private readonly int _maxEntries;
    private readonly long _maxTotalBytes;
    private readonly object _lock = new();

    private readonly Dictionary<string, LinkedListNode<CacheEntry>> _lookup = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<CacheEntry> _lruList = new();
    private long _currentTotalBytes;

    public int MaxEntries => _maxEntries;
    public long MaxTotalBytes => _maxTotalBytes;
    public int Count { get { lock (_lock) return _lookup.Count; } }
    public long TotalBytes { get { lock (_lock) return _currentTotalBytes; } }

    public ResourceStore(int maxEntries = 32, long maxTotalBytes = 16 * 1024 * 1024)
    {
        _maxEntries = Math.Max(1, maxEntries);
        _maxTotalBytes = Math.Max(1, maxTotalBytes);
    }

    public string Register(byte[] content, string contentType)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (string.IsNullOrWhiteSpace(contentType))
        {
            contentType = "application/octet-stream";
        }

        var hash = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        var item = new ResourceItem(content, contentType);
        var entry = new CacheEntry { Hash = hash, Item = item };

        lock (_lock)
        {
            if (entry.ByteSize > _maxTotalBytes)
            {
                // Defect fix: single item exceeds maximum capacity; reject caching to protect memory limits and avoid evicting entire cache
                return hash;
            }

            if (_lookup.TryGetValue(hash, out var existingNode))
            {
                _currentTotalBytes -= existingNode.Value.ByteSize;
                existingNode.Value = entry;
                _currentTotalBytes += entry.ByteSize;
                _currentTotalBytes = Math.Max(0, _currentTotalBytes);

                _lruList.Remove(existingNode);
                _lruList.AddFirst(existingNode);
            }
            else
            {
                while (_lruList.Last != null &&
                       (_lookup.Count >= _maxEntries || _currentTotalBytes + entry.ByteSize > _maxTotalBytes))
                {
                    var oldest = _lruList.Last;
                    _lruList.RemoveLast();
                    _lookup.Remove(oldest.Value.Hash);
                    _currentTotalBytes -= oldest.Value.ByteSize;
                }

                _currentTotalBytes = Math.Max(0, _currentTotalBytes);

                var newNode = _lruList.AddFirst(entry);
                _lookup[hash] = newNode;
                _currentTotalBytes += entry.ByteSize;
            }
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
