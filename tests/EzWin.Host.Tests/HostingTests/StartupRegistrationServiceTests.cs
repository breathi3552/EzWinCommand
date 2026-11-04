using EzWin.Host.Hosting;
using Xunit;

namespace EzWin.Host.Tests.HostingTests;

public class StartupRegistrationServiceTests
{
    private class InMemoryRegistryAccessor : IRegistryAccessor
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string? GetValue(string subKey, string valueName)
        {
            return Values.TryGetValue($"{subKey}:{valueName}", out var val) ? val : null;
        }

        public void SetValue(string subKey, string valueName, string value)
        {
            Values[$"{subKey}:{valueName}"] = value;
        }

        public void DeleteValue(string subKey, string valueName)
        {
            Values.Remove($"{subKey}:{valueName}");
        }

        public bool ValueExists(string subKey, string valueName)
        {
            return Values.ContainsKey($"{subKey}:{valueName}");
        }
    }

    [Fact]
    public void GetStatus_ReturnsDisabled_WhenRegistryValueNotPresent()
    {
        var registry = new InMemoryRegistryAccessor();
        var service = new StartupRegistrationService(registry);

        var status = service.GetStatus();

        Assert.False(status.IsEnabled);
        Assert.Null(status.ExecutablePath);
    }

    [Fact]
    public void EnableStartup_SetsRegistryValue_AndReturnsEnabled()
    {
        var registry = new InMemoryRegistryAccessor();
        var service = new StartupRegistrationService(registry);
        var expectedPath = @"C:\Program Files\EzWinCommand\EzWin.Host.exe";

        var status = service.SetStartup(true, expectedPath);

        Assert.True(status.IsEnabled);
        Assert.Contains("EzWin.Host.exe", status.ExecutablePath);
        Assert.True(registry.ValueExists(StartupRegistrationService.RunSubKey, StartupRegistrationService.DefaultValueName));
    }

    [Fact]
    public void DisableStartup_RemovesRegistryValue_AndCleansLegacyNames()
    {
        var registry = new InMemoryRegistryAccessor();
        registry.SetValue(StartupRegistrationService.RunSubKey, StartupRegistrationService.DefaultValueName, @"C:\path\EzWin.Host.exe");
        registry.SetValue(StartupRegistrationService.RunSubKey, "EzWinCommandHost", @"C:\old\EzWinCommandHost.exe");
        registry.SetValue(StartupRegistrationService.RunSubKey, "EzWinCommand-server", @"C:\old\server.exe");

        var service = new StartupRegistrationService(registry);

        var status = service.SetStartup(false);

        Assert.False(status.IsEnabled);
        Assert.False(registry.ValueExists(StartupRegistrationService.RunSubKey, StartupRegistrationService.DefaultValueName));
        Assert.False(registry.ValueExists(StartupRegistrationService.RunSubKey, "EzWinCommandHost"));
        Assert.False(registry.ValueExists(StartupRegistrationService.RunSubKey, "EzWinCommand-server"));
    }
}
