namespace EzWin.Host.Identity;

public interface IServerIdentityStore
{
    ServerIdentity Identity { get; }
}
