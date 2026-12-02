using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Veloce.App.Interop;

public interface IVideoPlayerService : IDisposable
{
    event Action<TimeSpan>? PositionChanged;
    event Action<TimeSpan>? MediaOpened;

    TimeSpan CurrentPosition { get; }
    TimeSpan Duration { get; }
    bool IsPlaying { get; }
    double VideoFps { get; }
    bool IsMpvActive { get; }

    void Initialize(MediaElement mediaElement, IntPtr hwndHost);
    void Open(string filePath, double fps = 60.0);
    void Play();
    void Pause();
    void PlayPause();
    void Seek(TimeSpan position, bool exact = true);
    void StepFrame(int delta);
    void StepKeyframe(int delta);
    void SeekRelative(double seconds);
    TimeSpan QueryExactPosition();
    void ApplyEdl(string edlUri, TimeSpan startPosition = default);
}

public class MpvVideoPlayerService : IVideoPlayerService
{
    private MediaElement? _mediaElement;
    private IntPtr _mpvHandle = IntPtr.Zero;
    private DispatcherTimer? _pollTimer;
    private bool _isMpvActive = false;
    private readonly Veloce.Core.Services.EdlReloadGuard _edlGuard = new();

    public event Action<TimeSpan>? PositionChanged;
    public event Action<TimeSpan>? MediaOpened;

    public TimeSpan CurrentPosition { get; private set; } = TimeSpan.Zero;
    public TimeSpan Duration { get; private set; } = TimeSpan.Zero;
    public bool IsPlaying { get; private set; } = false;
    public double VideoFps { get; private set; } = 60.0;
    public bool IsMpvActive => _isMpvActive;

    public void Initialize(MediaElement mediaElement, IntPtr hwndHost)
    {
        _mediaElement = mediaElement;

        if (LibMpvInterop.IsMpvAvailable() && hwndHost != IntPtr.Zero)
        {
            try
            {
                _mpvHandle = LibMpvInterop.mpv_create();
                if (_mpvHandle != IntPtr.Zero)
                {
                    LibMpvInterop.mpv_set_option_string(_mpvHandle, "wid", hwndHost.ToInt64().ToString(CultureInfo.InvariantCulture));
                    LibMpvInterop.mpv_set_option_string(_mpvHandle, "vo", "gpu");
                    LibMpvInterop.mpv_set_option_string(_mpvHandle, "gpu-api", "d3d11");
                    LibMpvInterop.mpv_set_option_string(_mpvHandle, "hwdec", "auto");
                    LibMpvInterop.mpv_set_option_string(_mpvHandle, "keep-open", "yes");
                    LibMpvInterop.mpv_set_option_string(_mpvHandle, "hr-seek", "yes");
                    LibMpvInterop.mpv_set_option_string(_mpvHandle, "hr-seek-framedrop", "yes");
                    int initResult = LibMpvInterop.mpv_initialize(_mpvHandle);
                    if (initResult >= 0)
                    {
                        _isMpvActive = true;
                    }
                    else
                    {
                        CleanupFailedMpvHandle();
                    }
                }
            }
            catch
            {
                CleanupFailedMpvHandle();
            }
        }

        // Setup polling timer for position synchronization
        _pollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(33) // ~30 FPS sync
        };
        _pollTimer.Tick += OnPollTick;
        _pollTimer.Start();

        // Wire media element fallback
        if (!_isMpvActive && _mediaElement != null)
        {
            _mediaElement.Visibility = System.Windows.Visibility.Visible;
            _mediaElement.LoadedBehavior = MediaState.Manual;
            _mediaElement.UnloadedBehavior = MediaState.Manual;
            _mediaElement.MediaOpened += (_, _) =>
            {
                if (_mediaElement.NaturalDuration.HasTimeSpan)
                {
                    Duration = _mediaElement.NaturalDuration.TimeSpan;
                    MediaOpened?.Invoke(Duration);
                }
            };
        }
    }

    private void CleanupFailedMpvHandle()
    {
        if (_mpvHandle != IntPtr.Zero)
        {
            try
            {
                LibMpvInterop.mpv_terminate_destroy(_mpvHandle);
            }
            catch
            {
                // Ignore cleanup errors
            }
            _mpvHandle = IntPtr.Zero;
        }
        _isMpvActive = false;
    }

    public void Open(string filePath, double fps = 60.0)
    {
        VideoFps = fps > 0 ? fps : 60.0;
        Duration = TimeSpan.Zero;
        CurrentPosition = TimeSpan.Zero;
        _edlGuard.Reset();

        if (_isMpvActive && _mpvHandle != IntPtr.Zero)
        {
            try
            {
                LibMpvInterop.MpvCommand(_mpvHandle, "loadfile", filePath);
                LibMpvInterop.mpv_set_property_string(_mpvHandle, "pause", "yes");
                IsPlaying = false;
            }
            catch
            {
                // Fallback
            }
        }
        else if (_mediaElement != null)
        {
            try
            {
                _mediaElement.Source = new Uri(filePath, UriKind.Absolute);
                _mediaElement.Play();
                _mediaElement.Pause();
                IsPlaying = false;
            }
            catch
            {
                // Fallback
            }
        }
    }

    public void Play()
    {
        IsPlaying = true;
        if (_isMpvActive && _mpvHandle != IntPtr.Zero)
        {
            try
            {
                LibMpvInterop.mpv_set_property_string(_mpvHandle, "pause", "no");
            }
            catch
            {
                // Fallback
            }
        }
        else
        {
            _mediaElement?.Play();
        }
    }

    public void Pause()
    {
        IsPlaying = false;
        if (_isMpvActive && _mpvHandle != IntPtr.Zero)
        {
            try
            {
                LibMpvInterop.mpv_set_property_string(_mpvHandle, "pause", "yes");
            }
            catch
            {
                // Fallback
            }
        }
        else
        {
            _mediaElement?.Pause();
        }
    }

    public void PlayPause()
    {
        if (IsPlaying) Pause();
        else Play();
    }

    public void Seek(TimeSpan position, bool exact = true)
    {
        var clamped = position < TimeSpan.Zero ? TimeSpan.Zero : position;
        CurrentPosition = clamped;

        // A seek issued while the EDL is still loading may be dropped by mpv: re-aim the guard
        _edlGuard.Retarget(clamped);

        if (_isMpvActive && _mpvHandle != IntPtr.Zero)
        {
            try
            {
                var secStr = clamped.TotalSeconds.ToString("F6", CultureInfo.InvariantCulture);
                var seekMode = exact ? "absolute+exact" : "absolute+keyframes";
                LibMpvInterop.MpvCommand(_mpvHandle, "seek", secStr, seekMode);
            }
            catch
            {
                // Fallback
            }
        }
        else if (_mediaElement != null)
        {
            try
            {
                _mediaElement.Position = clamped;
            }
            catch
            {
                // Fallback
            }
        }

        PositionChanged?.Invoke(CurrentPosition);
    }

    public void StepKeyframe(int delta)
    {
        if (IsPlaying) Pause();

        if (_isMpvActive && _mpvHandle != IntPtr.Zero)
        {
            try
            {
                string sec = delta > 0 ? "1" : "-1";
                LibMpvInterop.MpvCommand(_mpvHandle, "seek", sec, "relative+keyframes");
            }
            catch
            {
                // Fallback
            }
        }
        else
        {
            Seek(CurrentPosition + TimeSpan.FromSeconds(delta * 2));
        }
    }

    public void SeekRelative(double seconds)
    {
        if (_isMpvActive && _mpvHandle != IntPtr.Zero)
        {
            try
            {
                var secStr = seconds.ToString("F6", CultureInfo.InvariantCulture);
                LibMpvInterop.MpvCommand(_mpvHandle, "seek", secStr, "relative+exact");
            }
            catch
            {
                // Fallback
            }
        }
        else
        {
            Seek(CurrentPosition + TimeSpan.FromSeconds(seconds));
        }
    }

    public TimeSpan QueryExactPosition()
    {
        if (_isMpvActive && _mpvHandle != IntPtr.Zero)
        {
            try
            {
                var posPtr = LibMpvInterop.mpv_get_property_string(_mpvHandle, "time-pos");
                if (posPtr != IntPtr.Zero)
                {
                    var str = Marshal.PtrToStringUTF8(posPtr);
                    LibMpvInterop.mpv_free(posPtr);
                    if (double.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out var sec))
                    {
                        CurrentPosition = TimeSpan.FromSeconds(sec);
                    }
                }
            }
            catch
            {
                // Ignore
            }
        }
        return CurrentPosition;
    }

    public void StepFrame(int delta)
    {
        if (IsPlaying) Pause();

        if (_isMpvActive && _mpvHandle != IntPtr.Zero)
        {
            try
            {
                string cmd = delta > 0 ? "frame-step" : "frame-back-step";
                LibMpvInterop.MpvCommand(_mpvHandle, cmd);
            }
            catch
            {
                // Fallback
            }
        }
        else
        {
            double frameTimeMs = 1000.0 / (VideoFps > 0 ? VideoFps : 60.0);
            Seek(CurrentPosition + TimeSpan.FromMilliseconds(delta * frameTimeMs));
        }
    }

    public void ApplyEdl(string edlUri, TimeSpan startPosition = default)
    {
        Duration = TimeSpan.Zero;
        CurrentPosition = startPosition;

        if (_isMpvActive && _mpvHandle != IntPtr.Zero)
        {
            try
            {
                bool wasPlaying = IsPlaying;
                var startSec = startPosition.TotalSeconds.ToString("F6", CultureInfo.InvariantCulture);
                var pauseOpt = wasPlaying ? "no" : "yes";

                // Arm the guard BEFORE loadfile so no stale 0.0s tick can slip through
                _edlGuard.Begin(startPosition, DateTime.UtcNow);
                LibMpvInterop.MpvCommand(_mpvHandle, "loadfile", edlUri, "replace", "0", $"start={startSec}");
                LibMpvInterop.mpv_set_property_string(_mpvHandle, "pause", pauseOpt);
                IsPlaying = wasPlaying;
            }
            catch
            {
                // Fallback
            }
        }
        else if (_mediaElement != null)
        {
            Seek(startPosition);
        }

        PositionChanged?.Invoke(CurrentPosition);
    }

    private void DrainMpvEvents()
    {
        // mpv_wait_event must only be called from one thread: the UI dispatcher (this timer)
        for (int i = 0; i < 64; i++)
        {
            var evPtr = LibMpvInterop.mpv_wait_event(_mpvHandle, 0);
            int id = LibMpvInterop.ReadEventId(evPtr);
            if (id == 0) break; // MPV_EVENT_NONE

            bool wasReloading = _edlGuard.IsReloading;
            bool reseek = _edlGuard.NeedsReseekOnRelease;
            _edlGuard.OnMpvEvent(id);

            if (wasReloading && !_edlGuard.IsReloading && reseek)
            {
                // User sought while loading: make sure that seek actually lands
                SendSeekCommand(_edlGuard.Target);
            }
        }
    }

    private void SendSeekCommand(TimeSpan target)
    {
        try
        {
            var secStr = target.TotalSeconds.ToString("F6", CultureInfo.InvariantCulture);
            LibMpvInterop.MpvCommand(_mpvHandle, "seek", secStr, "absolute+exact");
        }
        catch
        {
            // Ignore
        }
    }

    private void SyncPauseStateFromMpv()
    {
        var pausePtr = LibMpvInterop.mpv_get_property_string(_mpvHandle, "pause");
        if (pausePtr != IntPtr.Zero)
        {
            try
            {
                var pauseStr = Marshal.PtrToStringUTF8(pausePtr);
                if (string.Equals(pauseStr, "yes", StringComparison.Ordinal))
                {
                    IsPlaying = false;
                }
                else if (string.Equals(pauseStr, "no", StringComparison.Ordinal))
                {
                    IsPlaying = true;
                }
            }
            finally
            {
                LibMpvInterop.mpv_free(pausePtr);
            }
        }
    }

    private void OnPollTick(object? sender, EventArgs e)
    {
        if (_isMpvActive && _mpvHandle != IntPtr.Zero)
        {
            try
            {
                DrainMpvEvents();
                SyncPauseStateFromMpv();

                var posPtr = LibMpvInterop.mpv_get_property_string(_mpvHandle, "time-pos");
                if (posPtr != IntPtr.Zero)
                {
                    var str = Marshal.PtrToStringUTF8(posPtr);
                    LibMpvInterop.mpv_free(posPtr);
                    if (double.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out var sec))
                    {
                        var parsed = TimeSpan.FromSeconds(sec);
                        var target = _edlGuard.Target;
                        var decision = _edlGuard.Evaluate(parsed, DateTime.UtcNow);

                        if (decision == Veloce.Core.Services.GuardDecision.Suppress)
                        {
                            // Stale clock while the EDL reloads: keep the last good position
                            return;
                        }

                        if (decision == Veloce.Core.Services.GuardDecision.TimeoutReseek)
                        {
                            SendSeekCommand(target);
                            CurrentPosition = target;
                            PositionChanged?.Invoke(CurrentPosition);
                            return;
                        }

                        if (Math.Abs((parsed - CurrentPosition).TotalMilliseconds) >= 1.0)
                        {
                            CurrentPosition = parsed;
                            PositionChanged?.Invoke(CurrentPosition);
                        }
                    }
                }
                else if (_edlGuard.IsReloading)
                {
                    // time-pos unavailable while loading: only let the safety timeout progress
                    if (_edlGuard.Evaluate(TimeSpan.FromSeconds(-1), DateTime.UtcNow) == Veloce.Core.Services.GuardDecision.TimeoutReseek)
                    {
                        SendSeekCommand(_edlGuard.Target);
                    }
                    return;
                }

                var durPtr = LibMpvInterop.mpv_get_property_string(_mpvHandle, "duration");
                if (durPtr != IntPtr.Zero)
                {
                    var str = Marshal.PtrToStringUTF8(durPtr);
                    LibMpvInterop.mpv_free(durPtr);
                    if (double.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out var sec))
                    {
                        var dur = TimeSpan.FromSeconds(sec);
                        if (dur != Duration)
                        {
                            Duration = dur;
                            MediaOpened?.Invoke(Duration);
                        }
                    }
                }
            }
            catch
            {
                // Ignore polling errors
            }
        }
        else if (_mediaElement != null && IsPlaying)
        {
            try
            {
                CurrentPosition = _mediaElement.Position;
                PositionChanged?.Invoke(CurrentPosition);
            }
            catch
            {
                // Ignore
            }
        }
    }

    public void Dispose()
    {
        if (_pollTimer != null)
        {
            _pollTimer.Stop();
            _pollTimer.Tick -= OnPollTick;
            _pollTimer = null;
        }
        if (_mediaElement != null)
        {
            try
            {
                _mediaElement.Stop();
                _mediaElement.Close();
            }
            catch { }
        }
        if (_isMpvActive && _mpvHandle != IntPtr.Zero)
        {
            try
            {
                LibMpvInterop.mpv_terminate_destroy(_mpvHandle);
            }
            catch
            {
                // Ignore cleanup errors
            }
            _mpvHandle = IntPtr.Zero;
            _isMpvActive = false;
        }
    }
}
