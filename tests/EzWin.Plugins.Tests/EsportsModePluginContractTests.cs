using EzWin.Plugin.EsportsMode;
using EzWin.PluginAbstractions.Ui;
using Xunit;

namespace EzWin.Plugins.Tests;

public class EsportsModePluginContractTests
{
    [Fact]
    public void Describe_ReturnsValidDescriptor_WithExpectedCommandsAndUi()
    {
        var plugin = new EsportsModePlugin();
        var descriptor = plugin.Describe();

        Assert.NotNull(descriptor);
        Assert.NotNull(descriptor.ConfigSchema);
        Assert.Contains("yyRoomId", descriptor.ConfigSchema);
        Assert.Contains("steamEntryId", descriptor.ConfigSchema);
        Assert.NotNull(descriptor.Commands);
        Assert.Equal(3, descriptor.Commands.Count);

        var enterCmd = Assert.Single(descriptor.Commands, c => c.Id == "enter_esports");
        Assert.NotNull(enterCmd.Title);

        var exitCmd = Assert.Single(descriptor.Commands, c => c.Id == "exit_esports");
        Assert.NotNull(exitCmd.Title);

        var updateCmd = Assert.Single(descriptor.Commands, c => c.Id == "update_settings");
        Assert.NotNull(updateCmd.Title);
        Assert.NotNull(updateCmd.ParametersSchema);
        Assert.Contains("steamEntryId", updateCmd.ParametersSchema);

        // UI Validation
        Assert.NotNull(descriptor.Ui);
        Assert.NotNull(descriptor.Ui.Root);
        var root = Assert.IsType<ColumnNode>(descriptor.Ui.Root);

        // 1. Top row buttons
        var row = Assert.IsType<RowNode>(root.Children[0]);
        var enterBtn = Assert.Single(row.Children, n => n is ButtonNode b && b.Command == "enter_esports");
        var exitBtn = Assert.Single(row.Children, n => n is ButtonNode b && b.Command == "exit_esports");
        Assert.NotNull(enterBtn);
        Assert.NotNull(exitBtn);

        // 2. Status text
        var text = Assert.IsType<TextNode>(root.Children[1]);
        Assert.Equal("$state.status", text.Value);

        // 3. Collapsible bottom section
        var section = Assert.IsType<SectionNode>(root.Children[2]);
        Assert.True(section.Collapsible);
        Assert.True(section.Collapsed);

        var roomInput = Assert.Single(section.Children, n => n is InputNode i && i.Field == "yyRoomId");
        Assert.NotNull(roomInput);

        var enterSelect = Assert.Single(section.Children, n => n is SelectNode s && s.Field == "enterAudioDevice");
        Assert.NotNull(enterSelect);

        var exitSelect = Assert.Single(section.Children, n => n is SelectNode s && s.Field == "exitAudioDevice");
        Assert.NotNull(exitSelect);

        var saveBtn = Assert.Single(section.Children, n => n is ButtonNode b && b.Command == "update_settings");
        Assert.NotNull(saveBtn);
    }
}
