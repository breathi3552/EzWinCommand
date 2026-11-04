using EzWin.Plugin.AudioDevice;
using EzWin.PluginAbstractions.Ui;
using Xunit;

namespace EzWin.Plugins.Tests;

public class AudioDevicePluginContractTests
{
    [Fact]
    public void Describe_ReturnsValidDescriptor_WithExpectedCommandsAndUiTree()
    {
        var plugin = new AudioDevicePlugin();
        var descriptor = plugin.Describe();

        Assert.NotNull(descriptor);
        Assert.NotNull(descriptor.Commands);
        Assert.Equal(3, descriptor.Commands.Count);

        // Verify commands exist
        var setVolumeCmd = Assert.Single(descriptor.Commands, c => c.Id == "set_volume");
        var setDefaultOutputCmd = Assert.Single(descriptor.Commands, c => c.Id == "set_default_output");
        var setDefaultInputCmd = Assert.Single(descriptor.Commands, c => c.Id == "set_default_input");

        Assert.False(string.IsNullOrWhiteSpace(setVolumeCmd.Title));
        Assert.False(string.IsNullOrWhiteSpace(setDefaultOutputCmd.Title));
        Assert.False(string.IsNullOrWhiteSpace(setDefaultInputCmd.Title));

        // Verify UI Tree structure
        Assert.NotNull(descriptor.Ui);
        Assert.NotNull(descriptor.Ui.Root);

        var root = Assert.IsType<ColumnNode>(descriptor.Ui.Root);
        Assert.Equal(3, root.Children.Count);

        // 1 SliderNode
        var slider = Assert.IsType<SliderNode>(root.Children[0]);
        Assert.Equal("$state.volume", slider.Value);
        Assert.Equal("set_volume", slider.Command);
        Assert.Equal(0, slider.Min);
        Assert.Equal(100, slider.Max);
        Assert.Equal(1, slider.Step);
        Assert.Equal("%", slider.Unit);

        // 2 SelectNodes
        var outputSelect = Assert.IsType<SelectNode>(root.Children[1]);
        Assert.Equal("$state.defaultOutputId", outputSelect.Value);
        Assert.Equal("$state.outputDevices", outputSelect.OptionsBinding);
        Assert.Equal("set_default_output", outputSelect.Command);

        var inputSelect = Assert.IsType<SelectNode>(root.Children[2]);
        Assert.Equal("$state.defaultInputId", inputSelect.Value);
        Assert.Equal("$state.inputDevices", inputSelect.OptionsBinding);
        Assert.Equal("set_default_input", inputSelect.Command);
    }
}
