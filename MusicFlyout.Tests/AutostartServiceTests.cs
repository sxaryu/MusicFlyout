using MusicFlyout.Services;
using Xunit;

namespace MusicFlyout.Tests;

public sealed class AutostartServiceTests
{
    [Theory]
    [InlineData(new[] { "--silent" }, true)]
    [InlineData(new[] { "--SILENT" }, true)]
    [InlineData(new[] { "-silent" }, true)]
    [InlineData(new[] { "/silent" }, true)]
    [InlineData(new[] { "--foo", "--silent", "--bar" }, true)]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "--minimized" }, false)]
    [InlineData(new[] { "silent" }, false)]
    public void IsSilentArg_ParsesArgumentsCorrectly(string[] args, bool expected)
    {
        Assert.Equal(expected, AutostartService.IsSilentArg(args));
    }

    [Fact]
    public void BuildCommand_AppendsSilentFlag_WhenSilentTrue()
    {
        var cmd = AutostartService.BuildCommand(@"C:\Apps\MusicFlyout.exe", silent: true);
        Assert.Equal("\"C:\\Apps\\MusicFlyout.exe\" --silent", cmd);
        Assert.True(AutostartService.HasSilentFlag(cmd));
    }

    [Fact]
    public void BuildCommand_OmitsSilentFlag_WhenSilentFalse()
    {
        var cmd = AutostartService.BuildCommand(@"C:\Apps\MusicFlyout.exe", silent: false);
        Assert.Equal("\"C:\\Apps\\MusicFlyout.exe\"", cmd);
        Assert.False(AutostartService.HasSilentFlag(cmd));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("\"C:\\MusicFlyout.exe\" --silent", true)]
    [InlineData("\"C:\\MusicFlyout.exe\" --SILENT", true)]
    [InlineData("\"C:\\MusicFlyout.exe\"", false)]
    public void HasSilentFlag_DetectsFlag(string? command, bool expected)
    {
        Assert.Equal(expected, AutostartService.HasSilentFlag(command));
    }
}
