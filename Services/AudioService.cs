using NAudio.CoreAudioApi;

namespace MusicFlyout.Services;

public sealed class AudioService : IDisposable
{
    private readonly object _sync = new();
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _device;
    private bool _disposed;

    public int VolumePercent { get; private set; }
    public bool IsMuted { get; private set; }

    public event EventHandler? VolumeChanged;

    public AudioService()
    {
        _ = Task.Run(InitDevice);
    }

    private void InitDevice()
    {
        try
        {
            var enumerator = new MMDeviceEnumerator();
            var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

            lock (_sync)
            {
                if (_disposed)
                {
                    device?.Dispose();
                    enumerator.Dispose();
                    return;
                }

                _enumerator = enumerator;
                _device = device;
                if (_device != null)
                {
                    ReadCurrentLocked();
                    _device.AudioEndpointVolume.OnVolumeNotification += OnVolumeNotification;
                }
            }
        }
        catch
        {
            // No active audio output device
        }
    }

    private void ReadCurrentLocked()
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
        lock (_sync)
        {
            if (_device == null || _disposed) return;
            var clamped = Math.Clamp(percent, 0, 100);
            _device.AudioEndpointVolume.MasterVolumeLevelScalar = clamped / 100f;
            VolumePercent = clamped;
        }
    }

    public void StepVolume(int deltaPercent)
    {
        lock (_sync)
        {
            if (_device == null || _disposed) return;
            ReadCurrentLocked();
            if (deltaPercent > 0 && IsMuted)
            {
                _device.AudioEndpointVolume.Mute = false;
                IsMuted = false;
            }
            int next = Math.Clamp(VolumePercent + deltaPercent, 0, 100);
            _device.AudioEndpointVolume.MasterVolumeLevelScalar = next / 100f;
            VolumePercent = next;
        }
    }

    public void ToggleMute()
    {
        lock (_sync)
        {
            if (_device == null || _disposed) return;
            _device.AudioEndpointVolume.Mute = !_device.AudioEndpointVolume.Mute;
            IsMuted = _device.AudioEndpointVolume.Mute;
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            if (_device != null)
            {
                _device.AudioEndpointVolume.OnVolumeNotification -= OnVolumeNotification;
                _device.Dispose();
                _device = null;
            }
            _enumerator?.Dispose();
            _enumerator = null;
        }
    }
}
