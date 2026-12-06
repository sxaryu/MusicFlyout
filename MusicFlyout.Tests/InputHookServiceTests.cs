using System.Windows.Threading;
using MusicFlyout.Models;
using MusicFlyout.Services;
using Xunit;

namespace MusicFlyout.Tests;

public sealed class InputHookServiceTests
{
    [Theory]
    [InlineData(0x0000, "")]
    [InlineData(0x0001, "Alt")]
    [InlineData(0x0002, "Ctrl")]
    [InlineData(0x0003, "Ctrl + Alt")]
    [InlineData(0x0007, "Ctrl + Alt + Shift")]
    public void FormatModifiers_FormatsExpectedString(int mods, string expected)
    {
        Assert.Equal(expected, InputHookService.FormatModifiers(mods));
    }

    [Fact]
    public void FormatBinding_FormatsDefaultNextHotkey()
    {
        var settings = new AppSettings();
        var binding = InputHookService.FormatBinding(settings.NextHotkeyVk, settings.NextHotkeyModifiers);
        Assert.Equal("Ctrl + Alt + Right", binding);
    }

    [Fact]
    public void ShouldReadModifiers_SkipsRegularKeys_WhenIdle()
    {
        // Обычная клавиша 'A' (0x41) при выключенном логе и отсутствии захвата не должна дергать GetAsyncKeyState
        bool result = InputHookService.ShouldReadModifiers(
            vkCode: 0x41,
            hasCapture: false,
            enableLogging: false,
            enableCustomHotkeys: true,
            prevVk: 0x25,
            playPauseVk: 0x20,
            nextVk: 0x27);

        Assert.False(result);
    }

    [Theory]
    [InlineData(0x25, false, false, true, true)]  // Prev hotkey
    [InlineData(0x20, false, false, true, true)]  // PlayPause hotkey
    [InlineData(0x27, false, false, true, true)]  // Next hotkey
    [InlineData(0x25, false, false, false, false)] // Custom hotkeys disabled
    [InlineData(0x41, true, false, false, true)]  // Capture active
    [InlineData(0x41, false, true, false, true)]  // Key logging active
    public void ShouldReadModifiers_MatchesExpectedConditions(
        int vkCode, bool hasCapture, bool enableLogging, bool enableCustomHotkeys, bool expected)
    {
        bool result = InputHookService.ShouldReadModifiers(
            vkCode, hasCapture, enableLogging, enableCustomHotkeys, 0x25, 0x20, 0x27);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void InstallAndDispose_RunsHookOnDedicatedThreadAndCleansUp()
    {
        var settings = new AppSettings();
        using var service = new InputHookService(settings, Dispatcher.CurrentDispatcher, () => false);

        service.Install();
        Assert.True(service.IsHookInstalled);

        service.Dispose();
        Assert.False(service.IsHookInstalled);
    }
}
