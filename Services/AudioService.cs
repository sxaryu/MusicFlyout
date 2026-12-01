using NAudio.CoreAudioApi;

namespace MusicFlyout.Services;

public sealed class AudioService : IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private MMDevice? _device;

    public int VolumePercent { get; private set; }
    public bool IsMuted { get; private set; }

    public event EventHandler? VolumeChanged;

    public AudioService()
    {
        try
        {
            _device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (_device != null)
            {
                ReadCurrent();
                _device.AudioEndpointVolume.OnVolumeNotification += OnVolumeNotification;
            }
        }
        catch
        {
            // No active audio output device
        }
    }

    private void ReadCurrent()
    {
        if (_device == null) return;
        VolumePercent = (int)Math.Round(_device.AudioEndpointVolume.MasterVolumeLevelScalar * 100);
        IsMuted = _device.AudioEndpointVolume.Mute;
    }

    private void OnVolumeNotification(AudioVolumeNotificationData data)
    {
        VolumePercent = (int)Math.Round(data.MasterVolume * 100);
        IsMuted = data.Muted;
        VolumeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetVolume(int percent)
    {
        if (_device == null) return;
        var clamped = Math.Clamp(percent, 0, 100);
        _device.AudioEndpointVolume.MasterVolumeLevelScalar = clamped / 100f;
        VolumePercent = clamped;
    }

    public void StepVolume(int deltaPercent)
    {
        if (_device == null) return;
        ReadCurrent();
        if (deltaPercent > 0 && IsMuted)
        {
            _device.AudioEndpointVolume.Mute = false;
            IsMuted = false;
        }
        int next = Math.Clamp(VolumePercent + deltaPercent, 0, 100);
        // Выравниваем к чётному шагу как в Windows при переходе, если не у границ
        SetVolume(next);
    }

    public void ToggleMute()
    {
        if (_device == null) return;
        _device.AudioEndpointVolume.Mute = !_device.AudioEndpointVolume.Mute;
        IsMuted = _device.AudioEndpointVolume.Mute;
    }

    public void Dispose()
    {
        if (_device != null)
        {
            _device.AudioEndpointVolume.OnVolumeNotification -= OnVolumeNotification;
            _device.Dispose();
        }
        _enumerator.Dispose();
    }
}
