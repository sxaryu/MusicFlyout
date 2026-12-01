using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MusicFlyout.Models;
using MusicFlyout.Services;
using Wpf.Ui.Controls;

namespace MusicFlyout;

public partial class FlyoutWindow : Window
{
    private readonly MediaService _mediaService;
    private readonly AudioService _audioService;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _hideTimer;
    private readonly DispatcherTimer _timelineTimer;

    private bool _isClosingHide;
    private bool _isSeeking;
    private BitmapSource? _lastAccentThumbnail;

    public event EventHandler? PositionCustomized;

    public FlyoutWindow(MediaService mediaService, AudioService audioService, AppSettings settings)
    {
        InitializeComponent();
        _mediaService = mediaService;
        _audioService = audioService;
        _settings = settings;

        _hideTimer = new DispatcherTimer();
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            if (!_settings.IsPinned)
            {
                HideAnimated();
            }
        };

        _timelineTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _timelineTimer.Tick += (_, _) => UpdateTimelineUi();

        SourceInitialized += (_, _) => WindowHelper.MakeNonActivatingOverlay(this);
    }

    public void RefreshContent()
    {
        SourceText.Text = _mediaService.SourceApp;
        TitleText.Text = _mediaService.Title;
        ArtistText.Text = _mediaService.Artist;
        CoverImage.Source = _mediaService.Thumbnail;
        PlayPauseBtn.Icon = new SymbolIcon(_mediaService.IsPlaying ? SymbolRegular.Pause20 : SymbolRegular.Play20);

        UpdatePinButtonUi();
        UpdateAccentFromThumbnail();
        UpdateTimelineUi();

        VolumeBar.Value = _audioService.VolumePercent;
        VolumeText.Text = _audioService.IsMuted ? "Mute" : $"{_audioService.VolumePercent}%";
        VolumeIcon.Symbol = _audioService.IsMuted || _audioService.VolumePercent == 0
            ? SymbolRegular.SpeakerMute20
            : _audioService.VolumePercent < 40
                ? SymbolRegular.Speaker120
                : SymbolRegular.Speaker220;

        CardBackgroundBrush.Opacity = Math.Clamp(_settings.BackgroundOpacity, 0.35, 1.0);
    }

    private void UpdatePinButtonUi()
    {
        PinBtn.Icon = new SymbolIcon(_settings.IsPinned ? SymbolRegular.PinOff20 : SymbolRegular.Pin20);
        PinBtn.Appearance = _settings.IsPinned ? ControlAppearance.Primary : ControlAppearance.Transparent;
        PinBtn.ToolTip = _settings.IsPinned ? "Открепить" : "Закрепить на экране";
    }

    private void UpdateAccentFromThumbnail()
    {
        if (!_settings.UseCoverAccentColor || _mediaService.Thumbnail == null)
        {
            _lastAccentThumbnail = null;
            CardBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
            VolumeBar.Foreground = new SolidColorBrush(Color.FromRgb(0x60, 0xCD, 0xFF));
            return;
        }

        if (ReferenceEquals(_lastAccentThumbnail, _mediaService.Thumbnail)) return;
        _lastAccentThumbnail = _mediaService.Thumbnail;

        var accent = ExtractAccentColor(_mediaService.Thumbnail);
        if (accent.HasValue)
        {
            var c = accent.Value;
            CardBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(0xB0, c.R, c.G, c.B));
            VolumeBar.Foreground = new SolidColorBrush(c);
        }
    }

    private static Color? ExtractAccentColor(BitmapSource source)
    {
        try
        {
            var formatted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int width = formatted.PixelWidth;
            int height = formatted.PixelHeight;
            if (width <= 0 || height <= 0) return null;

            int stride = width * 4;
            var pixels = new byte[height * stride];
            formatted.CopyPixels(pixels, stride, 0);

            int stepX = Math.Max(1, width / 24);
            int stepY = Math.Max(1, height / 24);

            double bestScore = -1;
            byte bestR = 96, bestG = 205, bestB = 255;

            for (int y = 0; y < height; y += stepY)
            {
                int row = y * stride;
                for (int x = 0; x < width; x += stepX)
                {
                    int idx = row + x * 4;
                    byte b = pixels[idx];
                    byte g = pixels[idx + 1];
                    byte r = pixels[idx + 2];

                    int max = Math.Max(r, Math.Max(g, b));
                    int min = Math.Min(r, Math.Min(g, b));
                    if (max < 55 || min > 225) continue;

                    double sat = max == 0 ? 0 : (double)(max - min) / max;
                    double score = sat * max;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestR = r;
                        bestG = g;
                        bestB = b;
                    }
                }
            }

            return bestScore > 0 ? Color.FromRgb(bestR, bestG, bestB) : null;
        }
        catch
        {
            return null;
        }
    }

    private void UpdateTimelineUi()
    {
        if (!_mediaService.IsTimelineSupported)
        {
            TimelineRow.Visibility = Visibility.Collapsed;
            return;
        }

        TimelineRow.Visibility = Visibility.Visible;
        var total = _mediaService.EndTime;
        var current = _mediaService.GetCurrentPosition();

        TotalTimeText.Text = FormatTime(total);

        if (!_isSeeking)
        {
            TimelineSlider.Maximum = Math.Max(1, total.TotalSeconds);
            TimelineSlider.Value = Math.Clamp(current.TotalSeconds, 0, TimelineSlider.Maximum);
            CurrentTimeText.Text = FormatTime(current);
        }
    }

    private static string FormatTime(TimeSpan t)
    {
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:D2}:{t.Seconds:D2}"
            : $"{(int)t.TotalMinutes}:{t.Seconds:D2}";
    }

    public void ShowFlyout()
    {
        RefreshContent();

        _isClosingHide = false;
        _hideTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(_settings.DurationSeconds, 1.0, 15.0));

        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }

        UpdateLayout();
        ApplyPosition();

        _timelineTimer.Start();

        var fadeIn = new DoubleAnimation(Opacity, 1.0, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        BeginAnimation(OpacityProperty, fadeIn);

        _hideTimer.Stop();
        if (!_settings.IsPinned)
        {
            _hideTimer.Start();
        }
    }

    private void HideAnimated()
    {
        if (!IsVisible || _isClosingHide) return;
        _isClosingHide = true;
        _timelineTimer.Stop();

        var fadeOut = new DoubleAnimation(Opacity, 0.0, TimeSpan.FromMilliseconds(200))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fadeOut.Completed += (_, _) =>
        {
            if (_isClosingHide)
            {
                Hide();
                _isClosingHide = false;
            }
        };
        BeginAnimation(OpacityProperty, fadeOut);
    }

    private void ApplyPosition()
    {
        var workArea = SystemParameters.WorkArea;
        const double margin = 12;
        double actualH = ActualHeight > 0 ? ActualHeight : 176;

        if (_settings.Position == FlyoutPosition.Custom && _settings.CustomLeft >= 0 && _settings.CustomTop >= 0)
        {
            Left = Math.Clamp(_settings.CustomLeft, workArea.Left, Math.Max(workArea.Left, workArea.Right - Width));
            Top = Math.Clamp(_settings.CustomTop, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - actualH));
            return;
        }

        switch (_settings.Position)
        {
            case FlyoutPosition.TopLeft:
                Left = workArea.Left + margin;
                Top = workArea.Top + margin;
                break;
            case FlyoutPosition.TopCenter:
                Left = workArea.Left + (workArea.Width - Width) / 2;
                Top = workArea.Top + margin;
                break;
            case FlyoutPosition.TopRight:
                Left = workArea.Right - Width - margin;
                Top = workArea.Top + margin;
                break;
            case FlyoutPosition.BottomLeft:
                Left = workArea.Left + margin;
                Top = workArea.Bottom - actualH - margin;
                break;
            case FlyoutPosition.BottomCenter:
                Left = workArea.Left + (workArea.Width - Width) / 2;
                Top = workArea.Bottom - actualH - margin;
                break;
            case FlyoutPosition.BottomRight:
            default:
                Left = workArea.Right - Width - margin;
                Top = workArea.Bottom - actualH - margin;
                break;
        }
    }

    private void CardBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Не перехватываем клик по кнопкам и слайдеру
        if (IsInteractiveElement(e.OriginalSource as DependencyObject)) return;

        _hideTimer.Stop();
        try
        {
            DragMove();
            _settings.CustomLeft = Left;
            _settings.CustomTop = Top;
            _settings.Position = FlyoutPosition.Custom;
            _settings.Save();
            PositionCustomized?.Invoke(this, EventArgs.Empty);
        }
        catch { }

        if (!_settings.IsPinned && !IsMouseOver)
        {
            _hideTimer.Start();
        }
    }

    private static bool IsInteractiveElement(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is ButtonBase or Slider) return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    private void TimelineSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isSeeking = true;
        _hideTimer.Stop();
    }

    private async void TimelineSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _isSeeking = false;
        var target = TimeSpan.FromSeconds(TimelineSlider.Value);
        CurrentTimeText.Text = FormatTime(target);
        await _mediaService.SeekAsync(target);
    }

    private void PinBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.IsPinned = !_settings.IsPinned;
        _settings.Save();
        UpdatePinButtonUi();

        if (_settings.IsPinned)
        {
            _hideTimer.Stop();
        }
        else
        {
            _hideTimer.Start();
        }
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        _hideTimer.Stop();
        HideAnimated();
    }

    private void Window_MouseEnter(object sender, MouseEventArgs e)
    {
        _hideTimer.Stop();
        if (_isClosingHide)
        {
            _isClosingHide = false;
            BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(100)));
        }
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_settings.IsPinned) return;
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private async void Prev_Click(object sender, RoutedEventArgs e) => await _mediaService.PreviousAsync();
    private async void PlayPause_Click(object sender, RoutedEventArgs e) => await _mediaService.PlayPauseAsync();
    private async void Next_Click(object sender, RoutedEventArgs e) => await _mediaService.NextAsync();
}
