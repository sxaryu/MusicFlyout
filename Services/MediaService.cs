using System.IO;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using MusicFlyout.Models;

namespace MusicFlyout.Services;

public sealed class SessionInfo
{
    public string Id { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public bool IsPlaying { get; init; }
}

public sealed class MediaService : IDisposable
{
    private sealed class TrackedSession
    {
        public GlobalSystemMediaTransportControlsSession Session { get; }
        public string Id { get; }

        public TrackedSession(GlobalSystemMediaTransportControlsSession session)
        {
            Session = session;
            Id = session.SourceAppUserModelId ?? "Unknown";
        }
    }

    private readonly AppSettings _settings;
    private readonly object _sync = new();
    private readonly List<TrackedSession> _tracked = new();

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _targetSession;
    private string _lastTrackSignature = "";
    private bool _disposed;

    public string Title { get; private set; } = "Нет активного трека";
    public string Artist { get; private set; } = "Запустите плеер или откройте медиа в браузере";
    public string SourceApp { get; private set; } = "Нет сессии";
    public BitmapImage? Thumbnail { get; private set; }
    public bool IsPlaying { get; private set; }
    public TimeSpan Position { get; private set; }
    public TimeSpan EndTime { get; private set; }
    public DateTimeOffset TimelineUpdatedAt { get; private set; } = DateTimeOffset.UtcNow;
    public bool IsTimelineSupported => EndTime > TimeSpan.Zero;
    public bool HasActiveSession => _targetSession != null;

    public event EventHandler? StateChanged;
    public event EventHandler? TrackChanged;
    public event EventHandler? SessionsUpdated;
    public event EventHandler<string>? LogMessage;

    public MediaService(AppSettings settings)
    {
        _settings = settings;
        _ = Task.Run(InitManagerAsync);
    }

    private async Task InitManagerAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().ConfigureAwait(false);
            if (_disposed) return;

            _manager.SessionsChanged += Manager_SessionsChanged;
            _manager.CurrentSessionChanged += Manager_CurrentSessionChanged;

            SyncSessions();
            await RefreshCurrentSessionAsync(triggerTrackEvent: false).ConfigureAwait(false);
            SessionsUpdated?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            LogMessage?.Invoke(this, $"Ошибка инициализации WinRT SMTC: {ex.Message}");
        }
    }

    private void Manager_SessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
    {
        SyncSessions();
        _ = RefreshAfterDelayAsync(triggerTrackEvent: true);
    }

    private void Manager_CurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        SyncSessions();
        _ = RefreshAfterDelayAsync(triggerTrackEvent: false);
    }

    private async Task RefreshAfterDelayAsync(bool triggerTrackEvent)
    {
        await Task.Delay(120).ConfigureAwait(false);
        if (_disposed) return;
        await RefreshCurrentSessionAsync(triggerTrackEvent).ConfigureAwait(false);
        SessionsUpdated?.Invoke(this, EventArgs.Empty);
    }

    private void SyncSessions()
    {
        if (_manager == null || _disposed) return;

        IReadOnlyList<GlobalSystemMediaTransportControlsSession> current;
        try
        {
            current = _manager.GetSessions();
        }
        catch
        {
            return;
        }

        lock (_sync)
        {
            // Удаляем исчезнувшие сессии
            for (int i = _tracked.Count - 1; i >= 0; i--)
            {
                var tracked = _tracked[i];
                if (!current.Any(c => ReferenceEquals(c, tracked.Session)))
                {
                    DetachEvents(tracked.Session);
                    _tracked.RemoveAt(i);
                }
            }

            // Добавляем новые живые сессии
            foreach (var session in current)
            {
                if (!_tracked.Any(t => ReferenceEquals(t.Session, session)))
                {
                    var tracked = new TrackedSession(session);
                    AttachEvents(session);
                    _tracked.Add(tracked);
                    LogMessage?.Invoke(this, $"Обнаружена сессия: {tracked.Id}");
                }
            }
        }
    }

    private void AttachEvents(GlobalSystemMediaTransportControlsSession session)
    {
        session.MediaPropertiesChanged += Session_MediaPropertiesChanged;
        session.PlaybackInfoChanged += Session_PlaybackInfoChanged;
        session.TimelinePropertiesChanged += Session_TimelinePropertiesChanged;
    }

    private void DetachEvents(GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            session.MediaPropertiesChanged -= Session_MediaPropertiesChanged;
            session.PlaybackInfoChanged -= Session_PlaybackInfoChanged;
            session.TimelinePropertiesChanged -= Session_TimelinePropertiesChanged;
        }
        catch { }
    }

    private void Session_PlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
    {
        var prev = _targetSession;
        SelectTargetSession();

        if (!ReferenceEquals(_targetSession, prev))
        {
            _ = RefreshCurrentSessionAsync(triggerTrackEvent: true);
            SessionsUpdated?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (!ReferenceEquals(sender, _targetSession)) return;

        try
        {
            var info = sender.GetPlaybackInfo();
            IsPlaying = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        }
        catch { }

        StateChanged?.Invoke(this, EventArgs.Empty);
        SessionsUpdated?.Invoke(this, EventArgs.Empty);
    }

    private void Session_TimelinePropertiesChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args)
    {
        if (!ReferenceEquals(sender, _targetSession)) return;
        try
        {
            var timeline = sender.GetTimelineProperties();
            ApplyTimeline(timeline);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        catch { }
    }

    private async void Session_MediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
    {
        var prev = _targetSession;
        SelectTargetSession();
        if (!ReferenceEquals(sender, _targetSession)) return;

        if (!ReferenceEquals(_targetSession, prev))
        {
            SessionsUpdated?.Invoke(this, EventArgs.Empty);
        }

        await LoadAndApplySessionAsync(sender, triggerTrackEvent: true);
    }

    public async Task RefreshCurrentSessionAsync(bool triggerTrackEvent = false)
    {
        SyncSessions();
        SelectTargetSession();

        var session = _targetSession;
        if (session == null)
        {
            Title = "Нет активного трека";
            Artist = "Запустите плеер или откройте медиа в браузере";
            SourceApp = "Нет сессии";
            Thumbnail = null;
            IsPlaying = false;
            Position = TimeSpan.Zero;
            EndTime = TimeSpan.Zero;
            StateChanged?.Invoke(this, EventArgs.Empty);
            SessionsUpdated?.Invoke(this, EventArgs.Empty);
            return;
        }

        await LoadAndApplySessionAsync(session, triggerTrackEvent);
    }

    private async Task LoadAndApplySessionAsync(GlobalSystemMediaTransportControlsSession session, bool triggerTrackEvent)
    {
        try
        {
            var info = session.GetPlaybackInfo();
            IsPlaying = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            var timeline = session.GetTimelineProperties();
            ApplyTimeline(timeline);

            var props = await session.TryGetMediaPropertiesAsync().AsTask().ConfigureAwait(false);
            if (props == null) return;

            var id = session.SourceAppUserModelId ?? "Unknown";
            var newTitle = string.IsNullOrWhiteSpace(props.Title) ? "Без названия" : props.Title;
            var newArtist = props.Artist ?? "";
            var signature = $"{id}|{newTitle}|{newArtist}";

            Title = newTitle;
            Artist = newArtist;
            SourceApp = FormatSourceName(id);

            if (props.Thumbnail != null)
            {
                try
                {
                    using var stream = await props.Thumbnail.OpenReadAsync().AsTask().ConfigureAwait(false);
                    using var netStream = stream.AsStreamForRead();
                    using var ms = new MemoryStream();
                    await netStream.CopyToAsync(ms).ConfigureAwait(false);
                    ms.Position = 0;

                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth = 192;
                    bitmap.StreamSource = ms;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    Thumbnail = bitmap;
                }
                catch
                {
                    Thumbnail = null;
                }
            }
            else
            {
                Thumbnail = null;
            }

            StateChanged?.Invoke(this, EventArgs.Empty);

            if (triggerTrackEvent && signature != _lastTrackSignature)
            {
                _lastTrackSignature = signature;
                LogMessage?.Invoke(this, $"Трек: {Artist} — {Title} [{id}]");
                TrackChanged?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                _lastTrackSignature = signature;
            }
        }
        catch (Exception ex)
        {
            LogMessage?.Invoke(this, $"Ошибка чтения SMTC: {ex.Message}");
            // Если сессия умерла в момент чтения — пересканируем
            SyncSessions();
        }
    }

    private static bool IsSessionPlaying(GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            return session.GetPlaybackInfo().PlaybackStatus ==
                   GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsYandexMusicSession(string id)
    {
        return id.Contains("ru.yandex.desktop.music", StringComparison.OrdinalIgnoreCase)
               || id.Contains("YandexMusic", StringComparison.OrdinalIgnoreCase)
               || id.Contains("Яндекс Музыка", StringComparison.OrdinalIgnoreCase);
    }

    public void SelectTargetSession()
    {
        if (_manager == null)
        {
            _targetSession = null;
            return;
        }

        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions;
        GlobalSystemMediaTransportControlsSession? focused = null;
        try
        {
            sessions = _manager.GetSessions();
            focused = _manager.GetCurrentSession();
        }
        catch
        {
            _targetSession = null;
            return;
        }

        var filter = _settings.PreferredSessionFilter?.Trim() ?? "smart";
        GlobalSystemMediaTransportControlsSession? chosen = null;

        if (string.Equals(filter, "smart", StringComparison.OrdinalIgnoreCase))
        {
            chosen = sessions.FirstOrDefault(s => IsYandexMusicSession(s.SourceAppUserModelId ?? "") && IsSessionPlaying(s))
                     ?? sessions.FirstOrDefault(IsSessionPlaying)
                     ?? sessions.FirstOrDefault(s => IsYandexMusicSession(s.SourceAppUserModelId ?? ""))
                     ?? focused
                     ?? sessions.FirstOrDefault();
        }
        else if (string.Equals(filter, "__auto__", StringComparison.OrdinalIgnoreCase))
        {
            chosen = sessions.FirstOrDefault(IsSessionPlaying)
                     ?? focused
                     ?? sessions.FirstOrDefault();
        }
        else if (!string.IsNullOrEmpty(filter))
        {
            chosen = sessions.FirstOrDefault(s =>
                (s.SourceAppUserModelId ?? "").Contains(filter, StringComparison.OrdinalIgnoreCase));

            if (chosen == null && filter.Equals("yandex", StringComparison.OrdinalIgnoreCase))
            {
                chosen = sessions.FirstOrDefault(s => IsYandexMusicSession(s.SourceAppUserModelId ?? ""));
            }

            chosen ??= sessions.FirstOrDefault(IsSessionPlaying) ?? focused ?? sessions.FirstOrDefault();
        }

        if (!ReferenceEquals(_targetSession, chosen))
        {
            _targetSession = chosen;
            if (chosen != null)
            {
                LogMessage?.Invoke(this, $"Активная сессия: {chosen.SourceAppUserModelId}");
            }
        }

        if (_targetSession != null)
        {
            try
            {
                var info = _targetSession.GetPlaybackInfo();
                IsPlaying = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                SourceApp = FormatSourceName(_targetSession.SourceAppUserModelId ?? "");
            }
            catch
            {
                _targetSession = null;
            }
        }
    }

    public List<SessionInfo> GetSessionsSnapshot()
    {
        if (_manager == null) return new List<SessionInfo>();
        try
        {
            return _manager.GetSessions()
                .Select(s =>
                {
                    var id = s.SourceAppUserModelId ?? "Unknown";
                    bool playing = IsSessionPlaying(s);
                    return new SessionInfo
                    {
                        Id = id,
                        DisplayName = $"{FormatSourceName(id)} ({id}){(playing ? " [Играет]" : "")}",
                        IsPlaying = playing
                    };
                })
                .ToList();
        }
        catch
        {
            return new List<SessionInfo>();
        }
    }

    private void ApplyTimeline(GlobalSystemMediaTransportControlsSessionTimelineProperties timeline)
    {
        Position = timeline.Position < TimeSpan.Zero ? TimeSpan.Zero : timeline.Position;
        EndTime = timeline.EndTime < TimeSpan.Zero ? TimeSpan.Zero : timeline.EndTime;
        TimelineUpdatedAt = timeline.LastUpdatedTime.Year >= 2000
            ? timeline.LastUpdatedTime
            : DateTimeOffset.UtcNow;
    }

    public TimeSpan GetCurrentPosition()
    {
        if (EndTime <= TimeSpan.Zero) return TimeSpan.Zero;
        if (!IsPlaying) return Position > EndTime ? EndTime : Position;

        var elapsed = DateTimeOffset.UtcNow - TimelineUpdatedAt;
        if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
        var current = Position + elapsed;
        return current > EndTime ? EndTime : current;
    }

    public async Task SeekAsync(TimeSpan target)
    {
        SelectTargetSession();
        var session = _targetSession;
        if (session == null || EndTime <= TimeSpan.Zero) return;

        var clamped = target < TimeSpan.Zero ? TimeSpan.Zero : (target > EndTime ? EndTime : target);
        try
        {
            var ok = await session.TryChangePlaybackPositionAsync(clamped.Ticks);
            Position = clamped;
            TimelineUpdatedAt = DateTimeOffset.UtcNow;
            LogMessage?.Invoke(this, $"Seek -> {clamped:mm\\:ss} (ok={ok})");
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            LogMessage?.Invoke(this, $"Seek ошибка: {ex.Message}");
        }
    }

    public async Task PlayPauseAsync()
    {
        SelectTargetSession();
        var session = _targetSession;
        if (session == null)
        {
            LogMessage?.Invoke(this, "Play/Pause: нет активной SMTC-сессии");
            return;
        }

        try
        {
            var ok = await session.TryTogglePlayPauseAsync();
            LogMessage?.Invoke(this, $"Play/Pause -> {session.SourceAppUserModelId} (ok={ok})");
        }
        catch (Exception ex)
        {
            LogMessage?.Invoke(this, $"Play/Pause ошибка: {ex.Message}");
            await RefreshCurrentSessionAsync();
        }
    }

    public async Task NextAsync()
    {
        SelectTargetSession();
        var session = _targetSession;
        if (session == null)
        {
            LogMessage?.Invoke(this, "Next: нет активной SMTC-сессии");
            return;
        }

        try
        {
            var info = session.GetPlaybackInfo();
            if (!info.Controls.IsNextEnabled)
            {
                LogMessage?.Invoke(this, $"Next: {session.SourceAppUserModelId} сообщает IsNextEnabled=False");
            }
            var ok = await session.TrySkipNextAsync();
            LogMessage?.Invoke(this, $"Next -> {session.SourceAppUserModelId} (ok={ok})");
        }
        catch (Exception ex)
        {
            LogMessage?.Invoke(this, $"Next ошибка: {ex.Message}");
            await RefreshCurrentSessionAsync();
        }
    }

    public async Task PreviousAsync()
    {
        SelectTargetSession();
        var session = _targetSession;
        if (session == null)
        {
            LogMessage?.Invoke(this, "Previous: нет активной SMTC-сессии");
            return;
        }

        try
        {
            var info = session.GetPlaybackInfo();
            if (!info.Controls.IsPreviousEnabled)
            {
                LogMessage?.Invoke(this, $"Previous: {session.SourceAppUserModelId} сообщает IsPreviousEnabled=False");
            }
            var ok = await session.TrySkipPreviousAsync();
            LogMessage?.Invoke(this, $"Previous -> {session.SourceAppUserModelId} (ok={ok})");
        }
        catch (Exception ex)
        {
            LogMessage?.Invoke(this, $"Previous ошибка: {ex.Message}");
            await RefreshCurrentSessionAsync();
        }
    }

    internal static string FormatSourceName(string id)
    {
        if (IsYandexMusicSession(id))
        {
            return id.Contains("mod", StringComparison.OrdinalIgnoreCase)
                ? "Яндекс Музыка (Mod)"
                : "Яндекс Музыка";
        }
        if (id.Contains("chrome", StringComparison.OrdinalIgnoreCase)) return "Google Chrome";
        if (id.Contains("msedge", StringComparison.OrdinalIgnoreCase)) return "Microsoft Edge";
        if (id.Contains("firefox", StringComparison.OrdinalIgnoreCase)) return "Firefox";
        if (id.Contains("opera", StringComparison.OrdinalIgnoreCase)) return "Opera";
        if (id.Contains("browser", StringComparison.OrdinalIgnoreCase) || id.Contains("yandex", StringComparison.OrdinalIgnoreCase))
            return "Яндекс Браузер";
        if (id.Contains("spotify", StringComparison.OrdinalIgnoreCase)) return "Spotify";
        if (id.Contains("telegram", StringComparison.OrdinalIgnoreCase)) return "Telegram";
        return id;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_manager != null)
        {
            try
            {
                _manager.SessionsChanged -= Manager_SessionsChanged;
                _manager.CurrentSessionChanged -= Manager_CurrentSessionChanged;
            }
            catch { }
        }

        lock (_sync)
        {
            foreach (var tracked in _tracked)
            {
                DetachEvents(tracked.Session);
            }
            _tracked.Clear();
        }
    }
}
