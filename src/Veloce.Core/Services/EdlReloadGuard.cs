using System;

namespace Veloce.Core.Services;

public enum GuardDecision
{
    /// <summary>Position is trustworthy: publish it to the UI.</summary>
    Accept,
    /// <summary>Position is stale (EDL still reloading): ignore this tick.</summary>
    Suppress,
    /// <summary>Safety timeout hit and the player is far from the target: re-issue the seek.</summary>
    TimeoutReseek
}

/// <summary>
/// Protects the UI clock while libmpv asynchronously reloads an <c>edl://</c> timeline.
/// Released by native events (PLAYBACK_RESTART) or by a time-pos that matches the seek target;
/// the timeout exists only as a safety fallback.
/// </summary>
public class EdlReloadGuard
{
    public const int MpvEventFileLoaded = 8;
    public const int MpvEventPlaybackRestart = 21;
    public const int DefaultTimeoutMs = 600;
    public static readonly TimeSpan PositionTolerance = TimeSpan.FromMilliseconds(300);

    private readonly TimeSpan _timeout;
    private DateTime _startedAtUtc;

    public EdlReloadGuard(int timeoutMs = DefaultTimeoutMs)
    {
        _timeout = TimeSpan.FromMilliseconds(timeoutMs);
    }

    public bool IsReloading { get; private set; }
    public bool FileLoaded { get; private set; }
    public TimeSpan Target { get; private set; }
    public bool NeedsReseekOnRelease { get; private set; }

    public void Begin(TimeSpan target, DateTime nowUtc)
    {
        IsReloading = true;
        FileLoaded = false;
        NeedsReseekOnRelease = false;
        Target = target < TimeSpan.Zero ? TimeSpan.Zero : target;
        _startedAtUtc = nowUtc;
    }

    public void Reset()
    {
        IsReloading = false;
        FileLoaded = false;
        NeedsReseekOnRelease = false;
        Target = TimeSpan.Zero;
        _startedAtUtc = default;
    }

    /// <summary>User sought while the EDL was still loading: aim at the new position instead.</summary>
    public void Retarget(TimeSpan target)
    {
        if (!IsReloading) return;
        Target = target < TimeSpan.Zero ? TimeSpan.Zero : target;
        NeedsReseekOnRelease = true;
    }

    public void OnMpvEvent(int eventId)
    {
        if (!IsReloading) return;

        if (eventId == MpvEventFileLoaded)
        {
            // The file is open, but time-pos may still be 0 until the start= seek lands.
            FileLoaded = true;
        }
        else if (eventId == MpvEventPlaybackRestart)
        {
            IsReloading = false;
        }
    }

    public GuardDecision Evaluate(TimeSpan position, DateTime nowUtc)
    {
        if (!IsReloading) return GuardDecision.Accept;

        if (position >= TimeSpan.Zero && (position - Target).Duration() <= PositionTolerance)
        {
            IsReloading = false;
            return GuardDecision.Accept;
        }

        if (nowUtc - _startedAtUtc > _timeout)
        {
            IsReloading = false;
            return GuardDecision.TimeoutReseek;
        }

        return GuardDecision.Suppress;
    }
}
