using MusicFlyout.Services;
using Xunit;

namespace MusicFlyout.Tests;

public sealed class MediaServiceTests
{
    [Theory]
    [InlineData("ru.yandex.desktop.music.mod", "Яндекс Музыка (Mod)")]
    [InlineData("ru.yandex.desktop.music", "Яндекс Музыка")]
    [InlineData("chrome.exe", "Google Chrome")]
    [InlineData("msedge.exe", "Microsoft Edge")]
    [InlineData("firefox.exe", "Firefox")]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("Telegram.exe", "Telegram")]
    [InlineData("CustomPlayer", "CustomPlayer")]
    public void FormatSourceName_MapsKnownPlayers(string id, string expected)
    {
        Assert.Equal(expected, MediaService.FormatSourceName(id));
    }
}
