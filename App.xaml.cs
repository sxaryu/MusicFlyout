using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using MusicFlyout.Models;
using MusicFlyout.Services;
using Forms = System.Windows.Forms;

namespace MusicFlyout;

public partial class App : Application
{
    private const string MutexName = @"Local\MusicFlyout_SingleInstance_Mutex";
    private const string PipeName = "MusicFlyout_ShowPipe";

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const int SW_RESTORE = 9;

    private Mutex? _instanceMutex;
    private CancellationTokenSource? _pipeCts;

    private AppSettings? _settings;
    private MediaService? _mediaService;
    private AudioService? _audioService;
    private InputHookService? _inputHook;
    private FlyoutWindow? _flyoutWindow;
    private LockPopupWindow? _lockPopupWindow;
    private MainWindow? _mainWindow;
    private Forms.NotifyIcon? _trayIcon;
    private Icon? _generatedIcon;

    private static void LogError(string msg)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MusicFlyout");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "error.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {msg}{Environment.NewLine}");
        }
        catch { }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        bool isSilent = AutostartService.IsSilentArg(e.Args);

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            LogError($"AppDomain UnhandledException: {args.ExceptionObject}");
        };

        _instanceMutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            if (TrySignalExistingInstance(showWindow: !isSilent))
            {
                Shutdown();
                return;
            }

            // Если старый процесс завис и не ответил по пайпу — перезапускаем чисто
            KillOtherInstances();
            _instanceMutex.Dispose();
            _instanceMutex = new Mutex(true, MutexName, out _);
        }

        base.OnStartup(e);

        _pipeCts = new CancellationTokenSource();
        StartPipeServer(_pipeCts.Token);

        DispatcherUnhandledException += (_, args) =>
        {
            LogError($"DispatcherUnhandledException: {args.Exception}");
            MessageBox.Show($"Ошибка приложения:\n{args.Exception.Message}", "MusicFlyout",
                MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        try
        {
            _settings = AppSettings.Load();

            _mediaService = new MediaService(_settings);
            _audioService = new AudioService();
            _inputHook = new InputHookService(_settings, Dispatcher, () => _mediaService.HasActiveSession);
            _flyoutWindow = new FlyoutWindow(_mediaService, _audioService, _settings);
            _lockPopupWindow = new LockPopupWindow(_settings);
            _mainWindow = new MainWindow(_settings, _mediaService, _audioService, _inputHook, _flyoutWindow);
            MainWindow = _mainWindow;

            _mediaService.TrackChanged += (_, _) =>
            {
                if (_settings.ShowOnTrackChange)
                {
                    Dispatcher.BeginInvoke(() => _flyoutWindow.ShowFlyout());
                }
            };

            _mediaService.StateChanged += (_, _) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (_flyoutWindow.IsVisible)
                    {
                        _flyoutWindow.RefreshContent();
                    }
                });
            };

            _audioService.VolumeChanged += (_, _) =>
            {
                if (_settings.SuppressWindowsOsd)
                {
                    OsdSuppressor.HideIfEnabled(true);
                }
                if (_settings.ShowOnVolumeChange)
                {
                    Dispatcher.BeginInvoke(() => _flyoutWindow.ShowFlyout());
                }
            };

            _inputHook.MediaActionTriggered += async (_, action) =>
            {
                switch (action)
                {
                    case MediaAction.Previous:
                        await _mediaService.PreviousAsync();
                        _flyoutWindow.ShowFlyout();
                        break;
                    case MediaAction.PlayPause:
                        await _mediaService.PlayPauseAsync();
                        _flyoutWindow.ShowFlyout();
                        break;
                    case MediaAction.Next:
                        await _mediaService.NextAsync();
                        _flyoutWindow.ShowFlyout();
                        break;
                    case MediaAction.VolumeUp:
                        _audioService.StepVolume(2);
                        _flyoutWindow.ShowFlyout();
                        break;
                    case MediaAction.VolumeDown:
                        _audioService.StepVolume(-2);
                        _flyoutWindow.ShowFlyout();
                        break;
                    case MediaAction.VolumeMute:
                        _audioService.ToggleMute();
                        _flyoutWindow.ShowFlyout();
                        break;
                    case MediaAction.VolumeChanged:
                        OsdSuppressor.HideIfEnabled(_settings.SuppressWindowsOsd);
                        _flyoutWindow.ShowFlyout();
                        break;
                }
            };

            _inputHook.LockKeyToggled += (_, args) =>
            {
                if (_settings.ShowLockPopups)
                {
                    _lockPopupWindow.ShowLockState(args.KeyName, args.IsEnabled);
                }
            };

            SetupTrayIcon();
            _inputHook.Install();
            _ = Task.Run(() => OsdSuppressor.HideIfEnabled(_settings.SuppressWindowsOsd));

            if (_settings.IsPinned)
            {
                _flyoutWindow.ShowFlyout();
            }

            if (!_settings.StartMinimized && !isSilent)
            {
                ShowMainWindow();
            }
        }
        catch (Exception ex)
        {
            LogError($"OnStartup exception: {ex}");
            if (!isSilent)
            {
                MessageBox.Show($"Ошибка запуска:\n{ex.Message}", "MusicFlyout", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            Shutdown();
        }
    }

    private static bool TrySignalExistingInstance(bool showWindow)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(500);
            using var writer = new StreamWriter(client);
            writer.WriteLine(showWindow ? "SHOW" : "PING");
            writer.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void KillOtherInstances()
    {
        var currentPid = Environment.ProcessId;
        foreach (var proc in Process.GetProcessesByName("MusicFlyout"))
        {
            if (proc.Id != currentPid)
            {
                try { proc.Kill(); proc.WaitForExit(1000); } catch { }
            }
        }
    }

    private void StartPipeServer(CancellationToken token)
    {
        var thread = new Thread(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(token);
                    using var reader = new StreamReader(server);
                    var cmd = await reader.ReadLineAsync(token);
                    if (cmd == "SHOW")
                    {
                        _ = Dispatcher.BeginInvoke(ShowMainWindow);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(200, CancellationToken.None);
                }
            }
        })
        {
            IsBackground = true,
            Name = "MusicFlyout_PipeServer"
        };
        thread.Start();
    }

    private void SetupTrayIcon()
    {
        _generatedIcon = LoadTrayIcon();
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Открыть MusicFlyout", null, (_, _) => ShowMainWindow());
        menu.Items.Add("Показать флайаут", null, (_, _) => _flyoutWindow?.ShowFlyout());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => ExitApplication());

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = _generatedIcon,
            Text = "MusicFlyout — Yandex Music Mod",
            Visible = true,
            ContextMenuStrip = menu
        };

        _trayIcon.DoubleClick += (_, _) => ShowMainWindow();
    }

    private void ShowMainWindow()
    {
        if (_mainWindow == null) return;
        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }
        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }

        // Гарантированный вывод поверх всех окон даже при вызове из фонового процесса
        _mainWindow.Topmost = true;
        _mainWindow.Topmost = false;
        var hwnd = new WindowInteropHelper(_mainWindow).Handle;
        if (hwnd != IntPtr.Zero)
        {
            ShowWindow(hwnd, SW_RESTORE);
            SetForegroundWindow(hwnd);
        }
        _mainWindow.Activate();
        _mainWindow.Focus();
    }

    private void ExitApplication()
    {
        OsdSuppressor.SetSystemOsdVisible(true);
        _pipeCts?.Cancel();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _generatedIcon?.Dispose();
        _inputHook?.Dispose();
        _audioService?.Dispose();
        _mediaService?.Dispose();
        _mainWindow?.ForceClose();
        Shutdown();
    }

    private static Icon LoadTrayIcon()
    {
        var info = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
        if (info != null)
        {
            using var stream = info.Stream;
            return new Icon(stream, Forms.SystemInformation.SmallIconSize);
        }

        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        using var brush = new SolidBrush(Color.White);
        g.FillEllipse(brush, 8, 8, 16, 16);
        return Icon.FromHandle(bmp.GetHicon());
    }

    protected override void OnExit(ExitEventArgs e)
    {
        OsdSuppressor.SetSystemOsdVisible(true);
        _pipeCts?.Cancel();
        _pipeCts?.Dispose();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _inputHook?.Dispose();
        _audioService?.Dispose();
        _mediaService?.Dispose();
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
