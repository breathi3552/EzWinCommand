namespace EzWin.Host.Resources;

public record ResourceItem(byte[] Content, string ContentType);

public interface IResourceStore
{
    string Register(byte[] content, string contentType);
    bool TryGet(string hash, out ResourceItem? item);
}
