using EzWin.Plugin.MediaPlayback;
using EzWin.PluginAbstractions.Ui;
using Xunit;

namespace EzWin.Plugins.Tests;

public class MediaPlaybackPluginContractTests
{
    [Fact]
    public void Describe_ReturnsValidDescriptor_WithExpectedCommandsAndUiTree()
    {
        var plugin = new MediaPlaybackPlugin();
        var descriptor = plugin.Describe();

        Assert.NotNull(descriptor);
        Assert.NotNull(descriptor.Commands);
        Assert.Equal(3, descriptor.Commands.Count);

        var playPauseCmd = Assert.Single(descriptor.Commands, c => c.Id == "play_pause");
        var prevCmd = Assert.Single(descriptor.Commands, c => c.Id == "previous");
        var nextCmd = Assert.Single(descriptor.Commands, c => c.Id == "next");

        Assert.False(string.IsNullOrWhiteSpace(playPauseCmd.Title));
        Assert.False(string.IsNullOrWhiteSpace(prevCmd.Title));
        Assert.False(string.IsNullOrWhiteSpace(nextCmd.Title));

        // Verify UI Tree structure
        Assert.NotNull(descriptor.Ui);
        Assert.NotNull(descriptor.Ui.Root);

        var root = Assert.IsType<ColumnNode>(descriptor.Ui.Root);
        Assert.Equal(2, root.Children.Count);

        // First row: Cover Image + (Title, Artist) Column
        var infoRow = Assert.IsType<RowNode>(root.Children[0]);
        Assert.Equal(2, infoRow.Children.Count);

        var imageNode = Assert.IsType<ImageNode>(infoRow.Children[0]);
        Assert.Equal("$state.coverHash", imageNode.Source);
        Assert.Equal("md", imageNode.Size);

        var textCol = Assert.IsType<ColumnNode>(infoRow.Children[1]);
        Assert.Equal(2, textCol.Children.Count);

        var titleNode = Assert.IsType<TextNode>(textCol.Children[0]);
        Assert.Equal("$state.title", titleNode.Value);
        Assert.Equal("title", titleNode.Variant);

        var artistNode = Assert.IsType<TextNode>(textCol.Children[1]);
        Assert.Equal("$state.artist", artistNode.Value);
        Assert.Equal("caption", artistNode.Variant);

        // Second row: Playback transport buttons
        var buttonRow = Assert.IsType<RowNode>(root.Children[1]);
        Assert.Equal("space-around", buttonRow.Justify);
        Assert.Equal(3, buttonRow.Children.Count);

        var prevBtn = Assert.IsType<ButtonNode>(buttonRow.Children[0]);
        Assert.Equal("skip-prev", prevBtn.Icon);
        Assert.Equal("previous", prevBtn.Command);

        var playPauseBtn = Assert.IsType<ButtonNode>(buttonRow.Children[1]);
        Assert.Equal("$state.playPauseIcon", playPauseBtn.Icon);
        Assert.Equal("play_pause", playPauseBtn.Command);
        Assert.Equal("primary", playPauseBtn.Variant);

        var nextBtn = Assert.IsType<ButtonNode>(buttonRow.Children[2]);
        Assert.Equal("skip-next", nextBtn.Icon);
        Assert.Equal("next", nextBtn.Command);
    }
}
