using System.IO;
using System.Text.Json;

namespace MusicFlyout.Models;

public enum FlyoutPosition
{
    BottomRight,
    TopRight,
    BottomCenter,
    TopCenter,
    BottomLeft,
    TopLeft,
    Custom
}

public sealed class AppSettings
{
    private static readonly string SettingsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "MusicFlyout");
    private static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");

    public FlyoutPosition Position { get; set; } = FlyoutPosition.BottomRight;
    public double CustomLeft { get; set; } = -1;
    public double CustomTop { get; set; } = -1;
    public bool IsPinned { get; set; } = false;
    public double DurationSeconds { get; set; } = 3.5;
    public double BackgroundOpacity { get; set; } = 0.90;
    public string PreferredSessionFilter { get; set; } = "smart";

    public bool ShowOnTrackChange { get; set; } = true;
    public bool ShowOnVolumeChange { get; set; } = true;
    public bool ShowLockPopups { get; set; } = true;
    public bool StartMinimized { get; set; } = false;
    public bool AutostartSilent { get; set; } = true;
    public bool SuppressWindowsOsd { get; set; } = true;
    public bool UseCoverAccentColor { get; set; } = true;

    public bool InterceptMediaKeys { get; set; } = true;
    public bool SuppressSystemMediaRouting { get; set; } = true;

    public bool EnableCustomHotkeys { get; set; } = true;
    // По умолчанию запасные хоткеи: Ctrl+Alt+Left / Space / Right (vkCode: 0x25, 0x20, 0x27, Modifiers: Ctrl+Alt)
    public int PrevHotkeyVk { get; set; } = 0x25; // Left
    public int PrevHotkeyModifiers { get; set; } = 0x0003; // Alt(1) + Ctrl(2)
    public int PlayPauseHotkeyVk { get; set; } = 0x20; // Space
    public int PlayPauseHotkeyModifiers { get; set; } = 0x0003;
    public int NextHotkeyVk { get; set; } = 0x27; // Right
    public int NextHotkeyModifiers { get; set; } = 0x0003;

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
        }
        catch
        {
            // Fallback to defaults if file is corrupted
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Ignore write errors
        }
    }
}
