using System.Text;
using EzWin.Host.Auth;
using EzWin.Host.Devices;
using EzWin.Host.Identity;
using EzWin.Host.Plugins;
using EzWin.Host.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace EzWin.Host.Tests;

public class HostStoragePathsAndAtomicFileWriterTests : IDisposable
{
    private readonly string _tempTestDir;

    public HostStoragePathsAndAtomicFileWriterTests()
    {
        _tempTestDir = Path.Combine(Path.GetTempPath(), "EzWin_Storage_Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempTestDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempTestDir))
        {
            try { Directory.Delete(_tempTestDir, true); } catch { }
        }
    }

    [Fact]
    public void HostStoragePaths_ResolveDataDirectory_Default_ReturnsLocalAppDataEzWinCommandData()
    {
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EzWinCommand", "data");
        
        Assert.Equal(expected, HostStoragePaths.ResolveDataDirectory(null));
        Assert.Equal(expected, HostStoragePaths.ResolveDataDirectory(new PluginOptions()));
        Assert.Equal(expected, HostStoragePaths.ResolveDataDirectory(new PluginOptions { DataDirectory = "" }));
    }

    [Fact]
    public void HostStoragePaths_ResolveDataDirectory_Custom_ReturnsConfiguredPath()
    {
        var custom = Path.Combine(_tempTestDir, "custom_data");
        var resolved = HostStoragePaths.ResolveDataDirectory(new PluginOptions { DataDirectory = custom });
        Assert.Equal(custom, resolved);
    }

    [Fact]
    public void HostStoragePaths_ResolvePluginsDirectory_Default_ReturnsLocalAppDataEzWinCommandPlugins()
    {
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EzWinCommand", "plugins");

        Assert.Equal(expected, HostStoragePaths.ResolvePluginsDirectory(null));
        Assert.Equal(expected, HostStoragePaths.ResolvePluginsDirectory(new PluginOptions()));
        Assert.Equal(expected, HostStoragePaths.ResolvePluginsDirectory(new PluginOptions { Directory = "" }));
    }

    [Fact]
    public void HostStoragePaths_ResolvePluginsDirectory_Custom_ReturnsConfiguredPath()
    {
        var custom = Path.Combine(_tempTestDir, "custom_plugins");
        var resolved = HostStoragePaths.ResolvePluginsDirectory(new PluginOptions { Directory = custom });
        Assert.Equal(custom, resolved);
    }

    [Fact]
    public void HostStoragePaths_ResolveBundledPluginsDirectory_WhenConfigured_ReturnsConfiguredPath()
    {
        var customBundled = Path.Combine(_tempTestDir, "custom_bundled");
        var resolved = HostStoragePaths.ResolveBundledPluginsDirectory(new PluginOptions { BundledDirectory = customBundled });
        Assert.Equal(customBundled, resolved);
    }

    [Fact]
    public void HostStoragePaths_ResolveBundledPluginsDirectory_WhenDefault_ReturnsValidDirectory()
    {
        var resolved = HostStoragePaths.ResolveBundledPluginsDirectory(null);
        Assert.False(string.IsNullOrWhiteSpace(resolved));
        Assert.EndsWith("bundled-plugins", resolved, StringComparison.OrdinalIgnoreCase);
    }


    [Fact]
    public void HostStoragePaths_ResolveConfigDirectory_ReturnsSubdirOfDataDirectory()
    {
        var customData = Path.Combine(_tempTestDir, "custom_data");
        var resolved = HostStoragePaths.ResolveConfigDirectory(new PluginOptions { DataDirectory = customData });
        Assert.Equal(Path.Combine(customData, "config"), resolved);

        var defaultResolved = HostStoragePaths.ResolveConfigDirectory(null);
        var expectedDefault = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EzWinCommand", "data", "config");
        Assert.Equal(expectedDefault, defaultResolved);
    }

    [Fact]
    public void HostStoragePaths_ResolveStateDirectory_WhenBothEmpty_FallsBackToLocalAppDataState()
    {
        var expectedDefaultState = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EzWinCommand", "data", "state");

        var resolved1 = HostStoragePaths.ResolveStateDirectory(null, null);
        var resolved2 = HostStoragePaths.ResolveStateDirectory(new AuthOptions(), new PluginOptions());
        var resolved3 = HostStoragePaths.ResolveStateDirectory(new AuthOptions { StateDirectory = "" }, new PluginOptions { DataDirectory = "" });

        Assert.Equal(expectedDefaultState, resolved1);
        Assert.Equal(expectedDefaultState, resolved2);
        Assert.Equal(expectedDefaultState, resolved3);

        // Crucial requirement: Must NOT fall back to Directory.GetCurrentDirectory()
        Assert.DoesNotContain(Directory.GetCurrentDirectory(), resolved1, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HostStoragePaths_ResolveStateDirectory_WhenDataDirectoryConfigured_FallsBackToDataState()
    {
        var customData = Path.Combine(_tempTestDir, "my_data");
        var resolved = HostStoragePaths.ResolveStateDirectory(new AuthOptions(), new PluginOptions { DataDirectory = customData });
        Assert.Equal(Path.Combine(customData, "state"), resolved);
    }

    [Fact]
    public void HostStoragePaths_ResolveStateDirectory_WhenStateDirectoryConfigured_ReturnsConfigured()
    {
        var customState = Path.Combine(_tempTestDir, "my_explicit_state");
        var resolved = HostStoragePaths.ResolveStateDirectory(new AuthOptions { StateDirectory = customState }, new PluginOptions { DataDirectory = "other" });
        Assert.Equal(customState, resolved);
    }

    [Fact]
    public void PathConsistency_DeviceStore_And_ServerIdentityStore_DefaultStateMatchesPluginManagerDataState()
    {
        var authOptions = Options.Create(new AuthOptions());
        var pluginOptions = Options.Create(new PluginOptions());

        var expectedDataDir = HostStoragePaths.ResolveDataDirectory(pluginOptions.Value);
        var expectedStateDir = HostStoragePaths.ResolveStateDirectory(authOptions.Value, pluginOptions.Value);

        Assert.Equal(Path.Combine(expectedDataDir, "state"), expectedStateDir);
        Assert.StartsWith(expectedDataDir, expectedStateDir, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AtomicFileWriter_WriteAllText_CreatesDirectoryAndWritesFile()
    {
        var targetFile = Path.Combine(_tempTestDir, "nested", "subfolder", "test.txt");
        const string expectedContent = "Hello Atomic World! \u4e2d\u6587\u6d4b\u8bd5";

        AtomicFileWriter.WriteAllText(targetFile, expectedContent);

        Assert.True(File.Exists(targetFile));
        var actual = File.ReadAllText(targetFile, Encoding.UTF8);
        Assert.Equal(expectedContent, actual);
    }

    [Fact]
    public void AtomicFileWriter_WriteAllText_OverwritesExistingFileAtomically()
    {
        var targetFile = Path.Combine(_tempTestDir, "overwrite_test.json");
        AtomicFileWriter.WriteAllText(targetFile, "{\"initial\": 1}");
        Assert.Equal("{\"initial\": 1}", File.ReadAllText(targetFile));

        AtomicFileWriter.WriteAllText(targetFile, "{\"updated\": 2}");
        Assert.Equal("{\"updated\": 2}", File.ReadAllText(targetFile));
    }

    [Fact]
    public void AtomicFileWriter_WriteAllText_ThrowsOnInvalidArguments()
    {
        Assert.Throws<ArgumentException>(() => AtomicFileWriter.WriteAllText("", "content"));
        Assert.Throws<ArgumentNullException>(() => AtomicFileWriter.WriteAllText(Path.Combine(_tempTestDir, "a.txt"), null!));
    }
}
