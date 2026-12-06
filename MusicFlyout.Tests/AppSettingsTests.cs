using System.Text.Json;
using MusicFlyout.Models;
using Xunit;

namespace MusicFlyout.Tests;

public sealed class AppSettingsTests
{
    [Fact]
    public void Defaults_HaveExpectedAutostartAndSilentValues()
    {
        var settings = new AppSettings();
        Assert.False(settings.StartMinimized);
        Assert.True(settings.AutostartSilent);
        Assert.True(settings.InterceptMediaKeys);
        Assert.Equal(FlyoutPosition.BottomRight, settings.Position);
    }

    [Fact]
    public void Serialization_RoundTripsAutostartSilent()
    {
        var original = new AppSettings
        {
            AutostartSilent = false,
            StartMinimized = true,
            DurationSeconds = 5.0,
            Position = FlyoutPosition.TopLeft
        };

        var json = JsonSerializer.Serialize(original);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);

        Assert.NotNull(restored);
        Assert.False(restored!.AutostartSilent);
        Assert.True(restored.StartMinimized);
        Assert.Equal(5.0, restored.DurationSeconds);
        Assert.Equal(FlyoutPosition.TopLeft, restored.Position);
    }
}
