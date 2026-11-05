using EzWin.Plugin.ApplicationLauncher;
using EzWin.PluginAbstractions.Ui;
using Xunit;

namespace EzWin.Plugins.Tests;

public class ApplicationLauncherPluginContractTests
{
    [Fact]
    public void Describe_ReturnsValidDescriptor_WithExpectedCommandsAndUi()
    {
        var plugin = new ApplicationLauncherPlugin();
        var descriptor = plugin.Describe();

        Assert.NotNull(descriptor);
        Assert.NotNull(descriptor.ConfigSchema);
        Assert.Contains("entries", descriptor.ConfigSchema);
        Assert.NotNull(descriptor.Commands);
        Assert.Equal(3, descriptor.Commands.Count);

        var launchCmd = Assert.Single(descriptor.Commands, c => c.Id == "launch_app");
        Assert.NotNull(launchCmd.Title);
        Assert.NotNull(launchCmd.ParametersSchema);
        Assert.DoesNotContain("executablePath", launchCmd.ParametersSchema);
        Assert.Contains("entryId", launchCmd.ParametersSchema);

        var uriCmd = Assert.Single(descriptor.Commands, c => c.Id == "open_uri");
        Assert.NotNull(uriCmd.Title);
        Assert.NotNull(uriCmd.ParametersSchema);
        Assert.Contains("uri", uriCmd.ParametersSchema);

        var termCmd = Assert.Single(descriptor.Commands, c => c.Id == "terminate_process");
        Assert.NotNull(termCmd.Title);
        Assert.NotNull(termCmd.ParametersSchema);
        Assert.Contains("processName", termCmd.ParametersSchema);

        Assert.NotNull(descriptor.Ui);
        Assert.NotNull(descriptor.Ui.Root);
        Assert.IsType<ColumnNode>(descriptor.Ui.Root);
    }
}
