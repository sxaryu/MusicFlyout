using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Threading;
using MusicFlyout.Models;

namespace MusicFlyout.Services;

public enum MediaAction
{
    Previous,
    PlayPause,
    Next,
    VolumeChanged,
    VolumeUp,
    VolumeDown,
    VolumeMute
}

public sealed class LockKeyEventArgs : EventArgs
{
    public string KeyName { get; init; } = "";
    public bool IsEnabled { get; init; }
}

public sealed class KeyEventLog
{
    public int VkCode { get; init; }
    public int ScanCode { get; init; }
    public int Modifiers { get; init; }
    public string KeyName { get; init; } = "";
    public string Source { get; init; } = "Keyboard";
    public DateTime Timestamp { get; init; } = DateTime.Now;

    public override string ToString()
    {
        var mod = InputHookService.FormatModifiers(Modifiers);
        var prefix = string.IsNullOrEmpty(mod) ? "" : $"{mod} + ";
        return $"[{Timestamp:HH:mm:ss}] {Source}: {prefix}{KeyName} (VK=0x{VkCode:X2}, Scan=0x{ScanCode:X2})";
    }
}

public sealed class InputHookService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;

    private const int VK_VOLUME_MUTE = 0xAD;
    private const int VK_VOLUME_DOWN = 0xAE;
    private const int VK_VOLUME_UP = 0xAF;
    private const int VK_MEDIA_NEXT_TRACK = 0xB0;
    private const int VK_MEDIA_PREV_TRACK = 0xB1;
    private const int VK_MEDIA_STOP = 0xB2;
    private const int VK_MEDIA_PLAY_PAUSE = 0xB3;

    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12; // Alt
    private const int VK_CAPITAL = 0x14; // CapsLock
    private const int VK_NUMLOCK = 0x90;
    private const int VK_SCROLL = 0x91;
    private const int VK_LSHIFT = 0xA0;
    private const int VK_RSHIFT = 0xA1;
    private const int VK_LCONTROL = 0xA2;
    private const int VK_RCONTROL = 0xA3;
    private const int VK_LMENU = 0xA4;
    private const int VK_RMENU = 0xA5;

    private readonly AppSettings _settings;
    private readonly Dispatcher _dispatcher;
    private readonly Func<bool> _hasActiveSession;
    private readonly LowLevelKeyboardProc _proc;
    private IntPtr _hookId = IntPtr.Zero;
    private Action<int, int>? _captureCallback;
    private long _lastMediaActionTick;
    private int _lastMediaVk;

    public bool IsHookInstalled => _hookId != IntPtr.Zero;

    public event EventHandler<MediaAction>? MediaActionTriggered;
    public event EventHandler<LockKeyEventArgs>? LockKeyToggled;
    public event EventHandler<KeyEventLog>? KeyObserved;
    public event EventHandler<string>? HookDiagnostic;

    public InputHookService(AppSettings settings, Dispatcher dispatcher, Func<bool> hasActiveSession)
    {
        _settings = settings;
        _dispatcher = dispatcher;
        _hasActiveSession = hasActiveSession;
        _proc = HookCallback;
    }

    public void Install()
    {
        if (_hookId != IntPtr.Zero) return;

        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        var hMod = curModule != null ? GetModuleHandle(curModule.ModuleName) : IntPtr.Zero;

        _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, hMod, 0);
        if (_hookId == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            HookDiagnostic?.Invoke(this, $"Ошибка установки WH_KEYBOARD_LL: Win32={err}");
        }
        else
        {
            HookDiagnostic?.Invoke(this, "Глобальный хук клавиатуры WH_KEYBOARD_LL активен");
        }
    }

    public void BeginKeyCapture(Action<int, int> onCaptured)
    {
        _captureCallback = onCaptured;
    }

    public void CancelKeyCapture()
    {
        _captureCallback = null;
    }

    public void NotifyAppCommand(int appCommand)
    {
        // WM_APPCOMMAND коды (11=Next, 12=Prev, 14=PlayPause, 8=Mute, 9=VolDown, 10=VolUp)
        var log = new KeyEventLog
        {
            VkCode = appCommand,
            ScanCode = 0,
            Modifiers = 0,
            KeyName = $"APPCOMMAND_{appCommand}",
            Source = "ShellHook"
        };
        _dispatcher.BeginInvoke(() => KeyObserved?.Invoke(this, log));

        switch (appCommand)
        {
            case 11:
                _dispatcher.BeginInvoke(() => MediaActionTriggered?.Invoke(this, MediaAction.Next));
                break;
            case 12:
                _dispatcher.BeginInvoke(() => MediaActionTriggered?.Invoke(this, MediaAction.Previous));
                break;
            case 14:
            case 46: // MEDIA_PLAY
            case 47: // MEDIA_PAUSE
                _dispatcher.BeginInvoke(() => MediaActionTriggered?.Invoke(this, MediaAction.PlayPause));
                break;
            case 8:
            case 9:
            case 10:
                _dispatcher.BeginInvoke(() => MediaActionTriggered?.Invoke(this, MediaAction.VolumeChanged));
                break;
        }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN))
        {
            var hookStruct = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            int vkCode = (int)hookStruct.vkCode;
            int scanCode = (int)hookStruct.scanCode;
            int modifiers = GetCurrentModifiers();

            // Режим захвата хоткея в настройках (игнорируем чистые клавиши-модификаторы)
            if (_captureCallback != null && !IsModifierKey(vkCode))
            {
                var cb = _captureCallback;
                _captureCallback = null;
                _dispatcher.BeginInvoke(() => cb(vkCode, modifiers));
                return (IntPtr)1;
            }

            var log = new KeyEventLog
            {
                VkCode = vkCode,
                ScanCode = scanCode,
                Modifiers = modifiers,
                KeyName = FormatKeyName(vkCode),
                Source = "WH_KEYBOARD_LL"
            };
            _dispatcher.BeginInvoke(() => KeyObserved?.Invoke(this, log));

            // 1. Стандартные медиа-клавиши (VK_MEDIA_*)
            if (_settings.InterceptMediaKeys)
            {
                bool shouldSuppress = _settings.SuppressSystemMediaRouting && _hasActiveSession();
                switch (vkCode)
                {
                    case VK_MEDIA_NEXT_TRACK:
                    case VK_MEDIA_PREV_TRACK:
                    case VK_MEDIA_PLAY_PAUSE:
                    case VK_MEDIA_STOP:
                    {
                        long now = Environment.TickCount64;
                        if (vkCode == _lastMediaVk && now - _lastMediaActionTick < 180)
                        {
                            if (shouldSuppress) return (IntPtr)1;
                            break;
                        }
                        _lastMediaVk = vkCode;
                        _lastMediaActionTick = now;

                        var action = vkCode == VK_MEDIA_NEXT_TRACK ? MediaAction.Next
                            : vkCode == VK_MEDIA_PREV_TRACK ? MediaAction.Previous
                            : MediaAction.PlayPause;

                        _dispatcher.BeginInvoke(() => MediaActionTriggered?.Invoke(this, action));
                        if (shouldSuppress) return (IntPtr)1;
                        break;
                    }
                    case VK_VOLUME_UP:
                        _dispatcher.BeginInvoke(() => MediaActionTriggered?.Invoke(this,
                            _settings.SuppressWindowsOsd ? MediaAction.VolumeUp : MediaAction.VolumeChanged));
                        if (_settings.SuppressWindowsOsd) return (IntPtr)1;
                        break;
                    case VK_VOLUME_DOWN:
                        _dispatcher.BeginInvoke(() => MediaActionTriggered?.Invoke(this,
                            _settings.SuppressWindowsOsd ? MediaAction.VolumeDown : MediaAction.VolumeChanged));
                        if (_settings.SuppressWindowsOsd) return (IntPtr)1;
                        break;
                    case VK_VOLUME_MUTE:
                        _dispatcher.BeginInvoke(() => MediaActionTriggered?.Invoke(this,
                            _settings.SuppressWindowsOsd ? MediaAction.VolumeMute : MediaAction.VolumeChanged));
                        if (_settings.SuppressWindowsOsd) return (IntPtr)1;
                        break;
                }
            }

            // 1.5 Lock-клавиши (Caps Lock, Num Lock, Scroll Lock)
            if (_settings.ShowLockPopups && vkCode is VK_CAPITAL or VK_NUMLOCK or VK_SCROLL)
            {
                // Не спамим при удержании клавиши (бит 30 в flags или быстрый повтор)
                int capturedVk = vkCode;
                _ = HandleLockKeyAsync(capturedVk);
            }

            // 2. Пользовательские / запасные хоткеи (если Fn не доходит или хочется свои клавиши)
            if (_settings.EnableCustomHotkeys)
            {
                if (vkCode == _settings.NextHotkeyVk && modifiers == _settings.NextHotkeyModifiers)
                {
                    _dispatcher.BeginInvoke(() => MediaActionTriggered?.Invoke(this, MediaAction.Next));
                    return (IntPtr)1;
                }
                if (vkCode == _settings.PrevHotkeyVk && modifiers == _settings.PrevHotkeyModifiers)
                {
                    _dispatcher.BeginInvoke(() => MediaActionTriggered?.Invoke(this, MediaAction.Previous));
                    return (IntPtr)1;
                }
                if (vkCode == _settings.PlayPauseHotkeyVk && modifiers == _settings.PlayPauseHotkeyModifiers)
                {
                    _dispatcher.BeginInvoke(() => MediaActionTriggered?.Invoke(this, MediaAction.PlayPause));
                    return (IntPtr)1;
                }
            }
        }

        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private static int GetCurrentModifiers()
    {
        int mods = 0;
        if ((GetAsyncKeyState(VK_MENU) & 0x8000) != 0 ||
            (GetAsyncKeyState(VK_LMENU) & 0x8000) != 0 ||
            (GetAsyncKeyState(VK_RMENU) & 0x8000) != 0) mods |= 0x0001; // Alt
        if ((GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0 ||
            (GetAsyncKeyState(VK_LCONTROL) & 0x8000) != 0 ||
            (GetAsyncKeyState(VK_RCONTROL) & 0x8000) != 0) mods |= 0x0002; // Ctrl
        if ((GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0 ||
            (GetAsyncKeyState(VK_LSHIFT) & 0x8000) != 0 ||
            (GetAsyncKeyState(VK_RSHIFT) & 0x8000) != 0) mods |= 0x0004; // Shift
        return mods;
    }

    private static bool IsModifierKey(int vkCode) => vkCode is
        VK_SHIFT or VK_CONTROL or VK_MENU or
        VK_LSHIFT or VK_RSHIFT or VK_LCONTROL or VK_RCONTROL or VK_LMENU or VK_RMENU;

    public static string FormatModifiers(int modifiers)
    {
        var parts = new List<string>();
        if ((modifiers & 0x0002) != 0) parts.Add("Ctrl");
        if ((modifiers & 0x0001) != 0) parts.Add("Alt");
        if ((modifiers & 0x0004) != 0) parts.Add("Shift");
        return string.Join(" + ", parts);
    }

    public static string FormatKeyName(int vkCode)
    {
        var key = KeyInterop.KeyFromVirtualKey(vkCode);
        return key != Key.None ? key.ToString() : $"0x{vkCode:X2}";
    }

    public static string FormatBinding(int vkCode, int modifiers)
    {
        var mod = FormatModifiers(modifiers);
        var key = FormatKeyName(vkCode);
        return string.IsNullOrEmpty(mod) ? key : $"{mod} + {key}";
    }

    public void Dispose()
    {
        if (_hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int vKey);

    private readonly Dictionary<int, bool> _lastLockState = new();

    private async Task HandleLockKeyAsync(int vkCode)
    {
        // Даём Windows 25 мс обновить toggle-состояние после прохождения WH_KEYBOARD_LL
        await Task.Delay(25);
        await _dispatcher.InvokeAsync(() =>
        {
            bool isOn = (GetKeyState(vkCode) & 1) != 0;
            if (_lastLockState.TryGetValue(vkCode, out bool prev) && prev == isOn)
            {
                return;
            }
            _lastLockState[vkCode] = isOn;

            string name = vkCode switch
            {
                VK_CAPITAL => "Caps Lock",
                VK_NUMLOCK => "Num Lock",
                VK_SCROLL => "Scroll Lock",
                _ => FormatKeyName(vkCode)
            };

            LockKeyToggled?.Invoke(this, new LockKeyEventArgs { KeyName = name, IsEnabled = isOn });
        });
    }
}
