using EzWin.Plugin.OledScreenSaver;
using EzWin.PluginAbstractions.Ui;
using Xunit;

namespace EzWin.Plugins.Tests;

public class OledScreenSaverPluginContractTests
{
    [Fact]
    public void Describe_ReturnsValidDescriptor_WithExpectedCommandsAndUiTree()
    {
        var plugin = new OledScreenSaverPlugin();
        var descriptor = plugin.Describe();

        Assert.NotNull(descriptor);
        Assert.NotNull(descriptor.Commands);

        // Verify commands exist
        var startCmd = Assert.Single(descriptor.Commands, c => c.Id == "start_protection");
        Assert.False(string.IsNullOrWhiteSpace(startCmd.Title));
        Assert.False(string.IsNullOrWhiteSpace(startCmd.Description));

        var cancelCmd = Assert.Single(descriptor.Commands, c => c.Id == "cancel_protection");
        Assert.False(string.IsNullOrWhiteSpace(cancelCmd.Title));
        Assert.False(string.IsNullOrWhiteSpace(cancelCmd.Description));

        // Verify UI Tree structure
        Assert.NotNull(descriptor.Ui);
        Assert.NotNull(descriptor.Ui.Root);

        var root = Assert.IsType<ColumnNode>(descriptor.Ui.Root);
        Assert.True(root.Children.Count >= 3);

        // 1. RowNode with TextNode (badge variant binding $state.statusText)
        var row = Assert.IsType<RowNode>(root.Children[0]);
        var badgeText = Assert.Single(row.Children, n => n is TextNode t && t.Variant == "badge");
        var textNode = (TextNode)badgeText;
        Assert.Equal("$state.statusText", textNode.Value);

        // 2. ProgressNode showing remaining seconds
        var progress = Assert.IsType<ProgressNode>(root.Children[1]);
        Assert.Equal("$state.remainingSeconds", progress.Value);

        // 3. ButtonNode triggering start_protection
        var buttonRow = Assert.IsType<RowNode>(root.Children[2]);
        var startButton = Assert.Single(buttonRow.Children, n => n is ButtonNode b && b.Command == "start_protection");
        var btnNode = (ButtonNode)startButton;
        Assert.False(string.IsNullOrWhiteSpace(btnNode.Label));
    }
}
