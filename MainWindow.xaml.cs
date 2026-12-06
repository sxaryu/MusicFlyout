using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using MusicFlyout.Models;
using MusicFlyout.Services;
using Wpf.Ui.Controls;

namespace MusicFlyout;

public partial class MainWindow : FluentWindow
{
    private const int WM_APPCOMMAND = 0x0319;
    private const int HSHELL_APPCOMMAND = 12;

    private readonly AppSettings _settings;
    private readonly MediaService _mediaService;
    private readonly AudioService _audioService;
    private readonly InputHookService _inputHook;
    private readonly FlyoutWindow _flyoutWindow;
    private readonly DispatcherTimer _timelineTimer;

    private uint _shellHookMsgId;
    private bool _isExiting;
    private bool _isInitializingUi = true;
    private bool _isUpdatingVolumeSlider;
    private bool _isMainSeeking;

    public MainWindow(
        AppSettings settings,
        MediaService mediaService,
        AudioService audioService,
        InputHookService inputHook,
        FlyoutWindow flyoutWindow)
    {
        InitializeComponent();
        _settings = settings;
        _mediaService = mediaService;
        _audioService = audioService;
        _inputHook = inputHook;
        _flyoutWindow = flyoutWindow;

        LoadSettingsToUi();
        RefreshMediaUi();
        RefreshVolumeUi();
        RefreshSessionsList();

        _mediaService.StateChanged += (_, _) => Dispatcher.BeginInvoke(RefreshMediaUi);
        _mediaService.SessionsUpdated += (_, _) => Dispatcher.BeginInvoke(RefreshSessionsList);
        _mediaService.LogMessage += (_, msg) => Dispatcher.BeginInvoke(() => AppendLog(msg));
        _audioService.VolumeChanged += (_, _) => Dispatcher.BeginInvoke(RefreshVolumeUi);
        _inputHook.KeyObserved += (_, keyLog) => AppendLog(keyLog.ToString());
        _inputHook.HookDiagnostic += (_, msg) => AppendLog(msg);
        _flyoutWindow.PositionCustomized += (_, _) => Dispatcher.BeginInvoke(SyncPositionComboBox);

        _timelineTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _timelineTimer.Tick += (_, _) => UpdateMainTimeline();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                LoadSettingsToUi();
                RefreshVolumeUi();
                _timelineTimer.Start();
            }
            else
            {
                _timelineTimer.Stop();
            }
            UpdateKeyLoggingState();
        };

        SourceInitialized += MainWindow_SourceInitialized;
        _isInitializingUi = false;
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var source = HwndSource.FromHwnd(hwnd);
        source?.AddHook(WndProc);

        _shellHookMsgId = WindowHelper.RegisterWindowMessage("SHELLHOOK");
        WindowHelper.RegisterShellHookWindow(hwnd);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_APPCOMMAND)
        {
            int cmd = (int)((lParam.ToInt64() >> 16) & 0xFFF);
            _inputHook.NotifyAppCommand(cmd);
        }
        else if (_shellHookMsgId != 0 && msg == (int)_shellHookMsgId && wParam.ToInt32() == HSHELL_APPCOMMAND)
        {
            int cmd = (int)((lParam.ToInt64() >> 16) & 0xFFF);
            _inputHook.NotifyAppCommand(cmd);
        }
        return IntPtr.Zero;
    }

    public void ForceClose()
    {
        _isExiting = true;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            WindowHelper.DeregisterShellHookWindow(hwnd);
        }
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_isExiting)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    private void LoadSettingsToUi()
    {
        bool prevInit = _isInitializingUi;
        _isInitializingUi = true;

        SyncPositionComboBox();

        DurationSlider.Value = _settings.DurationSeconds;
        DurationLabel.Text = $"{_settings.DurationSeconds:0.0} сек";

        OpacitySlider.Value = _settings.BackgroundOpacity;
        OpacityLabel.Text = $"{Math.Round(_settings.BackgroundOpacity * 100)}%";

        ShowOnTrackToggle.IsChecked = _settings.ShowOnTrackChange;
        ShowOnVolumeToggle.IsChecked = _settings.ShowOnVolumeChange;
        ShowLockPopupsToggle.IsChecked = _settings.ShowLockPopups;
        StartMinimizedToggle.IsChecked = _settings.StartMinimized;
        bool autostartEnabled = AutostartService.IsEnabled();
        AutostartToggle.IsChecked = autostartEnabled;
        if (autostartEnabled)
        {
            _settings.AutostartSilent = AutostartService.IsSilentEnabled();
        }
        AutostartSilentToggle.IsChecked = _settings.AutostartSilent;
        AutostartSilentToggle.IsEnabled = autostartEnabled;
        SuppressOsdToggle.IsChecked = _settings.SuppressWindowsOsd;
        CoverAccentToggle.IsChecked = _settings.UseCoverAccentColor;
        PinFlyoutToggle.IsChecked = _settings.IsPinned;

        InterceptMediaToggle.IsChecked = _settings.InterceptMediaKeys;
        SuppressRoutingToggle.IsChecked = _settings.SuppressSystemMediaRouting;
        EnableCustomHotkeysToggle.IsChecked = _settings.EnableCustomHotkeys;

        UpdateBindButtonsText();
        _isInitializingUi = prevInit;
    }

    private void SyncPositionComboBox()
    {
        bool prevInit = _isInitializingUi;
        _isInitializingUi = true;
        foreach (ComboBoxItem item in PositionComboBox.Items)
        {
            if (item.Tag?.ToString() == _settings.Position.ToString())
            {
                PositionComboBox.SelectedItem = item;
                break;
            }
        }
        _isInitializingUi = prevInit;
    }

    private void UpdateBindButtonsText()
    {
        BindPrevBtn.Content = InputHookService.FormatBinding(_settings.PrevHotkeyVk, _settings.PrevHotkeyModifiers);
        BindPlayPauseBtn.Content = InputHookService.FormatBinding(_settings.PlayPauseHotkeyVk, _settings.PlayPauseHotkeyModifiers);
        BindNextBtn.Content = InputHookService.FormatBinding(_settings.NextHotkeyVk, _settings.NextHotkeyModifiers);
    }

    private void RefreshMediaUi()
    {
        MainSourceText.Text = _mediaService.SourceApp;
        MainTitleText.Text = _mediaService.Title;
        MainArtistText.Text = _mediaService.Artist;
        MainCoverImage.Source = _mediaService.Thumbnail;
        MainPlayPauseBtn.Icon = new SymbolIcon(_mediaService.IsPlaying ? SymbolRegular.Pause20 : SymbolRegular.Play20);
        UpdateMainTimeline();
    }

    private void UpdateMainTimeline()
    {
        if (!_mediaService.IsTimelineSupported)
        {
            MainTimelineRow.Visibility = Visibility.Collapsed;
            return;
        }

        MainTimelineRow.Visibility = Visibility.Visible;
        var total = _mediaService.EndTime;
        var current = _mediaService.GetCurrentPosition();
        MainTotalTimeText.Text = FormatTime(total);

        if (!_isMainSeeking)
        {
            MainTimelineSlider.Maximum = Math.Max(1, total.TotalSeconds);
            MainTimelineSlider.Value = Math.Clamp(current.TotalSeconds, 0, MainTimelineSlider.Maximum);
            MainCurrentTimeText.Text = FormatTime(current);
        }
    }

    private static string FormatTime(TimeSpan t)
    {
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:D2}:{t.Seconds:D2}"
            : $"{(int)t.TotalMinutes}:{t.Seconds:D2}";
    }

    private void MainTimelineSlider_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _isMainSeeking = true;
    }

    private async void MainTimelineSlider_PreviewMouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _isMainSeeking = false;
        var target = TimeSpan.FromSeconds(MainTimelineSlider.Value);
        MainCurrentTimeText.Text = FormatTime(target);
        await _mediaService.SeekAsync(target);
    }

    private void RefreshVolumeUi()
    {
        _isUpdatingVolumeSlider = true;
        MainVolumeSlider.Value = _audioService.VolumePercent;
        MainVolumeText.Text = _audioService.IsMuted ? "Mute" : $"{_audioService.VolumePercent}%";
        MuteBtn.Icon = new SymbolIcon(_audioService.IsMuted || _audioService.VolumePercent == 0
            ? SymbolRegular.SpeakerMute20
            : SymbolRegular.Speaker220);
        _isUpdatingVolumeSlider = false;
    }

    private void RefreshSessionsList()
    {
        _isInitializingUi = true;
        SessionComboBox.Items.Clear();

        SessionComboBox.Items.Add(new ComboBoxItem
        {
            Content = "Умный автовыбор (играющий плеер, приоритет Яндекс)",
            Tag = "smart"
        });
        SessionComboBox.Items.Add(new ComboBoxItem
        {
            Content = "Любая активная сессия Windows",
            Tag = "__auto__"
        });
        SessionComboBox.Items.Add(new ComboBoxItem
        {
            Content = "Только Яндекс Музыка",
            Tag = "yandex"
        });

        var sessions = _mediaService.GetSessionsSnapshot();
        foreach (var s in sessions)
        {
            SessionComboBox.Items.Add(new ComboBoxItem
            {
                Content = s.DisplayName,
                Tag = s.Id
            });
        }

        ComboBoxItem? toSelect = null;
        foreach (ComboBoxItem item in SessionComboBox.Items)
        {
            if (string.Equals(item.Tag?.ToString(), _settings.PreferredSessionFilter, StringComparison.OrdinalIgnoreCase))
            {
                toSelect = item;
                break;
            }
        }
        SessionComboBox.SelectedItem = toSelect ?? SessionComboBox.Items[0];
        _isInitializingUi = false;
    }

    private void AppendLog(string text)
    {
        if (DebugLogBox.LineCount > 120)
        {
            DebugLogBox.Clear();
        }
        DebugLogBox.AppendText(text + Environment.NewLine);
        DebugLogBox.ScrollToEnd();
    }

    private void SwitchTab(int index)
    {
        OverviewPanel.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        FlyoutPanel.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        KeysPanel.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;

        NavOverviewBtn.Appearance = index == 0 ? ControlAppearance.Primary : ControlAppearance.Transparent;
        NavFlyoutBtn.Appearance = index == 1 ? ControlAppearance.Primary : ControlAppearance.Transparent;
        NavKeysBtn.Appearance = index == 2 ? ControlAppearance.Primary : ControlAppearance.Transparent;
        UpdateKeyLoggingState();
    }

    private void UpdateKeyLoggingState()
    {
        _inputHook.EnableKeyLogging = IsVisible && KeysPanel.Visibility == Visibility.Visible;
    }

    private void NavOverview_Click(object sender, RoutedEventArgs e) => SwitchTab(0);
    private void NavFlyout_Click(object sender, RoutedEventArgs e) => SwitchTab(1);
    private void NavKeys_Click(object sender, RoutedEventArgs e) => SwitchTab(2);

    private void TestFlyout_Click(object sender, RoutedEventArgs e) => _flyoutWindow.ShowFlyout();
    private void MinimizeToTray_Click(object sender, RoutedEventArgs e) => Hide();

    private async void Prev_Click(object sender, RoutedEventArgs e) => await _mediaService.PreviousAsync();
    private async void PlayPause_Click(object sender, RoutedEventArgs e) => await _mediaService.PlayPauseAsync();
    private async void Next_Click(object sender, RoutedEventArgs e) => await _mediaService.NextAsync();
    private async void RefreshSessions_Click(object sender, RoutedEventArgs e)
    {
        await _mediaService.RefreshCurrentSessionAsync();
        RefreshSessionsList();
    }

    private void SessionComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializingUi || SessionComboBox.SelectedItem is not ComboBoxItem item) return;
        _settings.PreferredSessionFilter = item.Tag?.ToString() ?? "yandex";
        _settings.Save();
        _ = _mediaService.RefreshCurrentSessionAsync();
    }

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        _audioService.ToggleMute();
        RefreshVolumeUi();
    }

    private void MainVolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingVolumeSlider || _isInitializingUi) return;
        _audioService.SetVolume((int)Math.Round(e.NewValue));
        MainVolumeText.Text = $"{_audioService.VolumePercent}%";
    }

    private void PositionComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializingUi || PositionComboBox.SelectedItem is not ComboBoxItem item) return;
        if (Enum.TryParse<FlyoutPosition>(item.Tag?.ToString(), out var pos))
        {
            _settings.Position = pos;
            _settings.Save();
        }
    }

    private void DurationSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializingUi) return;
        _settings.DurationSeconds = e.NewValue;
        DurationLabel.Text = $"{e.NewValue:0.0} сек";
        _settings.Save();
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializingUi) return;
        _settings.BackgroundOpacity = e.NewValue;
        OpacityLabel.Text = $"{Math.Round(e.NewValue * 100)}%";
        _settings.Save();
    }

    private void SettingsToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializingUi) return;
        _settings.ShowOnTrackChange = ShowOnTrackToggle.IsChecked == true;
        _settings.ShowOnVolumeChange = ShowOnVolumeToggle.IsChecked == true;
        _settings.ShowLockPopups = ShowLockPopupsToggle.IsChecked == true;
        _settings.StartMinimized = StartMinimizedToggle.IsChecked == true;
        _settings.SuppressWindowsOsd = SuppressOsdToggle.IsChecked == true;
        _settings.UseCoverAccentColor = CoverAccentToggle.IsChecked == true;
        _settings.IsPinned = PinFlyoutToggle.IsChecked == true;
        _settings.InterceptMediaKeys = InterceptMediaToggle.IsChecked == true;
        _settings.SuppressSystemMediaRouting = SuppressRoutingToggle.IsChecked == true;
        _settings.EnableCustomHotkeys = EnableCustomHotkeysToggle.IsChecked == true;
        _settings.Save();

        OsdSuppressor.SetSystemOsdVisible(!_settings.SuppressWindowsOsd);
        if (_flyoutWindow.IsVisible)
        {
            _flyoutWindow.RefreshContent();
        }
    }

    private void AutostartToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializingUi) return;
        bool enabled = AutostartToggle.IsChecked == true;
        bool silent = AutostartSilentToggle.IsChecked == true;
        AutostartSilentToggle.IsEnabled = enabled;
        _settings.AutostartSilent = silent;
        _settings.Save();
        AutostartService.SetEnabled(enabled, silent);
    }

    private void BindPrev_Click(object sender, RoutedEventArgs e)
    {
        BindPrevBtn.Content = "Нажмите клавишу...";
        _inputHook.BeginKeyCapture((vk, mods) =>
        {
            _settings.PrevHotkeyVk = vk;
            _settings.PrevHotkeyModifiers = mods;
            _settings.Save();
            UpdateBindButtonsText();
        });
    }

    private void BindPlayPause_Click(object sender, RoutedEventArgs e)
    {
        BindPlayPauseBtn.Content = "Нажмите клавишу...";
        _inputHook.BeginKeyCapture((vk, mods) =>
        {
            _settings.PlayPauseHotkeyVk = vk;
            _settings.PlayPauseHotkeyModifiers = mods;
            _settings.Save();
            UpdateBindButtonsText();
        });
    }

    private void BindNext_Click(object sender, RoutedEventArgs e)
    {
        BindNextBtn.Content = "Нажмите клавишу...";
        _inputHook.BeginKeyCapture((vk, mods) =>
        {
            _settings.NextHotkeyVk = vk;
            _settings.NextHotkeyModifiers = mods;
            _settings.Save();
            UpdateBindButtonsText();
        });
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e) => DebugLogBox.Clear();
}
