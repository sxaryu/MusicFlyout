using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MusicFlyout.Models;
using MusicFlyout.Services;

namespace MusicFlyout;

public partial class LockPopupWindow : Window
{
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _hideTimer;
    private bool _isClosingHide;

    public LockPopupWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            HideAnimated();
        };

        SourceInitialized += (_, _) => WindowHelper.MakeNonActivatingOverlay(this);
    }

    public void ShowLockState(string keyName, bool isEnabled)
    {
        KeyLabel.Text = keyName;
        CardBackgroundBrush.Opacity = Math.Clamp(_settings.BackgroundOpacity, 0.35, 1.0);

        if (isEnabled)
        {
            StateText.Text = "ВКЛ";
            var onColor = Color.FromRgb(0x4A, 0xDE, 0x80);
            StateDot.Fill = new SolidColorBrush(onColor);
            StateText.Foreground = new SolidColorBrush(onColor);
            StateBadge.Background = new SolidColorBrush(Color.FromArgb(0x28, 0x4A, 0xDE, 0x80));
        }
        else
        {
            StateText.Text = "ВЫКЛ";
            var offColor = Color.FromRgb(0xA1, 0xA1, 0xAA);
            StateDot.Fill = new SolidColorBrush(offColor);
            StateText.Foreground = new SolidColorBrush(offColor);
            StateBadge.Background = new SolidColorBrush(Color.FromArgb(0x28, 0xA1, 0xA1, 0xAA));
        }

        _isClosingHide = false;

        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }

        UpdateLayout();
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Left + (workArea.Width - ActualWidth) / 2;
        Top = workArea.Bottom - ActualHeight - 16;

        var fadeIn = new DoubleAnimation(Opacity, 1.0, TimeSpan.FromMilliseconds(120))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        BeginAnimation(OpacityProperty, fadeIn);

        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private void HideAnimated()
    {
        if (!IsVisible || _isClosingHide) return;
        _isClosingHide = true;

        var fadeOut = new DoubleAnimation(Opacity, 0.0, TimeSpan.FromMilliseconds(160))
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
}
