using System.Text;
using System.Text.Json;
using EzWin.Host.Auth;
using EzWin.Host.Plugins;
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

        var stateDir = authOptions.Value.StateDirectory;
        if (string.IsNullOrWhiteSpace(stateDir))
        {
            var dataDir = pluginOptions.Value.DataDirectory;
            stateDir = string.IsNullOrWhiteSpace(dataDir)
                ? Path.Combine(Directory.GetCurrentDirectory(), "data", "state")
                : Path.Combine(dataDir, "state");
        }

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
            if (loaded != null && !string.IsNullOrWhiteSpace(loaded.ServerId))
            {
                _identity = loaded;
                _logger.LogInformation("Loaded server identity: {ServerId} ({DisplayName})", _identity.ServerId, _identity.DisplayName);
                return true;
            }

            _logger.LogWarning("Server identity file was invalid or incomplete. Regenerating new identity.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to parse server identity file at '{FilePath}'. Regenerating new identity.", _identityFilePath);
        }

        return false;
    }

    private void SaveAtomic(ServerIdentity identity)
    {
        var dir = Path.GetDirectoryName(_identityFilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(identity, new JsonSerializerOptions { WriteIndented = true });
        var tempFile = _identityFilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            File.WriteAllText(tempFile, json, Encoding.UTF8);

            for (int i = 0; i < 10; i++)
            {
                try
                {
                    if (File.Exists(_identityFilePath))
                    {
                        File.Copy(tempFile, _identityFilePath, overwrite: true);
                    }
                    else
                    {
                        File.Move(tempFile, _identityFilePath);
                    }
                    return;
                }
                catch (Exception) when (i < 9)
                {
                    Thread.Sleep(25);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to persist identity file. Attempting to reload if created by concurrent process.");
            if (TryLoadExisting())
            {
                return;
            }
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                try { File.Delete(tempFile); } catch { }
            }
        }
    }
}
