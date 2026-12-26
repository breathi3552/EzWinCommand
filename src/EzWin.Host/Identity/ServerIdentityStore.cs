using System.Text;
using System.Text.Json;
using EzWin.Host.Auth;
using EzWin.Host.Plugins;
using EzWin.Host.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EzWin.Host.Identity;

public class ServerIdentityStore : IServerIdentityStore
{
    private static readonly object ProcessLock = new();
    private readonly ILogger<ServerIdentityStore> _logger;
    private readonly string _identityFilePath;
    private ServerIdentity _identity = null!;

    public ServerIdentityStore(
        IOptions<AuthOptions> authOptions,
        IOptions<PluginOptions> pluginOptions,
        ILogger<ServerIdentityStore> logger)
    {
        _logger = logger;

        var stateDir = HostStoragePaths.ResolveStateDirectory(authOptions.Value, pluginOptions.Value);
        _identityFilePath = Path.Combine(stateDir, authOptions.Value.ServerIdentityFileName);
        LoadOrInitialize();
    }

    public ServerIdentity Identity
    {
        get
        {
            lock (ProcessLock)
            {
                return _identity;
            }
        }
    }

    private void LoadOrInitialize()
    {
        lock (ProcessLock)
        {
            if (TryLoadExisting())
            {
                return;
            }

            // Create new identity
            _identity = new ServerIdentity
            {
                ServerId = Guid.NewGuid().ToString(),
                DisplayName = Environment.MachineName,
                ProtocolVersion = "v3"
            };

            SaveAtomic(_identity);
            _logger.LogInformation("Initialized and saved new server identity: {ServerId} ({DisplayName})", _identity.ServerId, _identity.DisplayName);
        }
    }

    private bool TryLoadExisting()
    {
        if (!File.Exists(_identityFilePath)) return false;

        try
        {
            var json = File.ReadAllText(_identityFilePath, Encoding.UTF8);
            var loaded = JsonSerializer.Deserialize<ServerIdentity>(json);
            if (loaded is { SchemaVersion: 1 } && Guid.TryParse(loaded.ServerId, out var id) &&
                id != Guid.Empty && !string.IsNullOrWhiteSpace(loaded.DisplayName))
            {
                loaded.ProtocolVersion = "v3";
                _identity = loaded;
                _logger.LogInformation("Loaded server identity: {ServerId} ({DisplayName})", _identity.ServerId, _identity.DisplayName);
                return true;
            }

            _logger.LogWarning("Server identity file was invalid or incomplete. Regenerating new identity.");
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Failed to parse server identity file at '{FilePath}'. Regenerating new identity.", _identityFilePath);
        }

        return false;
    }

    private void SaveAtomic(ServerIdentity identity)
    {
        try
        {
            var json = JsonSerializer.Serialize(identity, new JsonSerializerOptions { WriteIndented = true });
            AtomicFileWriter.WriteAllText(_identityFilePath, json);
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Failed to persist identity file. Attempting to reload if created by concurrent process.");
            if (TryLoadExisting())
            {
                return;
            }
            throw;
        }
    }
}
