using Microsoft.Win32;

namespace MusicFlyout.Services;

public static class AutostartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "MusicFlyout";
    public const string SilentArg = "--silent";

    public static bool IsSilentArg(string[] args)
    {
        foreach (var arg in args)
        {
            if (string.Equals(arg, SilentArg, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(arg, "-silent", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(arg, "/silent", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public static bool IsEnabled()
    {
        return !string.IsNullOrWhiteSpace(GetCommand());
    }

    public static bool IsSilentEnabled()
    {
        return HasSilentFlag(GetCommand());
    }

    internal static bool HasSilentFlag(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return false;
        return command.Contains(SilentArg, StringComparison.OrdinalIgnoreCase);
    }

    internal static string BuildCommand(string exePath, bool silent)
    {
        return silent ? $"\"{exePath}\" {SilentArg}" : $"\"{exePath}\"";
    }

    private static string? GetCommand()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(AppName) as string;
        }
        catch
        {
            return null;
        }
    }

    public static void SetEnabled(bool enabled, bool silent = false)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key == null) return;

            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(AppName, BuildCommand(exePath, silent));
                }
            }
            else
            {
                key.DeleteValue(AppName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Ignore registry access errors
        }
    }
}
