using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Veloce.Core.Models;

namespace Veloce.Core.Services;

public class TimelineManager
{
    private readonly List<TimeRange> _segments = new();
    private readonly Stack<List<TimeRange>> _undoStack = new();

    public IReadOnlyList<TimeRange> Segments => _segments;
    public TimeSpan MarkerA { get; private set; } = TimeSpan.Zero;
    public TimeSpan MarkerB { get; private set; } = TimeSpan.Zero;
    public TimeSpan TotalOriginalDuration { get; private set; } = TimeSpan.Zero;
    public TimeSpan RemainingDuration => TimeSpan.FromTicks(_segments.Sum(s => s.Duration.Ticks));
    public bool CanUndo => _undoStack.Count > 0;

    /// <summary>True when the user has marked [A] and/or B] since the last cut / clear.</summary>
    public bool HasActiveSelection { get; private set; }

    /// <summary>Total number of cut operations performed (head, middle or tail cuts).</summary>
    public int CutCount => _undoStack.Count;

    /// <summary>Number of internal seams (joins between non-contiguous source segments).</summary>
    public int SeamCount => Math.Max(0, _segments.Count - 1);

    public TimeSpan SelectionStart => MarkerA < MarkerB ? MarkerA : MarkerB;
    public TimeSpan SelectionEnd => MarkerA > MarkerB ? MarkerA : MarkerB;

    public void LoadVideo(TimeSpan totalDuration)
    {
        TotalOriginalDuration = totalDuration;
        _segments.Clear();
        _undoStack.Clear();
        HasActiveSelection = false;
        MarkerA = TimeSpan.Zero;
        MarkerB = TimeSpan.Zero;

        if (totalDuration > TimeSpan.Zero)
        {
            _segments.Add(new TimeRange(TimeSpan.Zero, totalDuration));
        }
    }

    /// <summary>
    /// Sets [A]. Without an active selection, selects [t → end] so that A + Delete trims the tail.
    /// </summary>
    public void SetMarkerA(TimeSpan virtualTime)
    {
        var t = Clamp(virtualTime, TimeSpan.Zero, RemainingDuration);
        if (!HasActiveSelection)
        {
            MarkerB = RemainingDuration;
            HasActiveSelection = true;
        }
        MarkerA = t;
    }

    /// <summary>
    /// Sets B]. Without an active selection, selects [0 → t] so that B + Delete trims the head.
    /// </summary>
    public void SetMarkerB(TimeSpan virtualTime)
    {
        var t = Clamp(virtualTime, TimeSpan.Zero, RemainingDuration);
        if (!HasActiveSelection)
        {
            MarkerA = TimeSpan.Zero;
            HasActiveSelection = true;
        }
        MarkerB = t;
    }

    public void ClearSelection()
    {
        HasActiveSelection = false;
        MarkerA = TimeSpan.Zero;
        MarkerB = TimeSpan.Zero;
    }

    /// <summary>Virtual-time positions where two non-contiguous source segments are joined.</summary>
    public IReadOnlyList<TimeSpan> GetVirtualSeamPoints()
    {
        var seams = new List<TimeSpan>();
        var acc = TimeSpan.Zero;
        for (int i = 0; i < _segments.Count - 1; i++)
        {
            acc += _segments[i].Duration;
            seams.Add(acc);
        }
        return seams;
    }

    public bool DeleteSelection() => DeleteSelection(out _);

    /// <summary>
    /// Removes the active [A, B] selection and joins the remaining parts.
    /// <paramref name="cutPoint"/> is the virtual time where the playhead should land (the seam).
    /// </summary>
    public bool DeleteSelection(out TimeSpan cutPoint)
    {
        cutPoint = TimeSpan.Zero;
        if (_segments.Count == 0 || !HasActiveSelection) return false;

        var selStart = SelectionStart;
        var selEnd = SelectionEnd;

        if (selEnd <= selStart) return false;

        // Reject deleting the entire timeline
        if (selStart == TimeSpan.Zero && selEnd >= RemainingDuration)
        {
            return false;
        }

        var newSegments = new List<TimeRange>();
        var curVirtualStart = TimeSpan.Zero;

        foreach (var seg in _segments)
        {
            var curVirtualEnd = curVirtualStart + seg.Duration;

            // Check if selection overlaps this segment's virtual span
            if (selEnd <= curVirtualStart || selStart >= curVirtualEnd)
            {
                // No overlap, retain segment completely
                newSegments.Add(seg);
            }
            else
            {
                // Prefix: portion before selStart
                if (selStart > curVirtualStart)
                {
                    var prefixDuration = selStart - curVirtualStart;
                    newSegments.Add(new TimeRange(seg.Start, seg.Start + prefixDuration));
                }

                // Suffix: portion after selEnd
                if (selEnd < curVirtualEnd)
                {
                    var suffixOffset = selEnd - curVirtualStart;
                    newSegments.Add(new TimeRange(seg.Start + suffixOffset, seg.End));
                }
            }

            curVirtualStart = curVirtualEnd;
        }

        var filtered = newSegments.Where(s => s.Duration > TimeSpan.FromMilliseconds(50)).ToList();
        if (filtered.Count == 0)
        {
            return false;
        }

        // Save snapshot for undo
        _undoStack.Push(new List<TimeRange>(_segments));

        _segments.Clear();
        _segments.AddRange(filtered);

        ClearSelection();
        var remaining = RemainingDuration;
        cutPoint = selStart > remaining ? remaining : selStart;
        return true;
    }

    public bool Undo()
    {
        if (_undoStack.Count == 0) return false;

        _segments.Clear();
        _segments.AddRange(_undoStack.Pop());

        ClearSelection();
        return true;
    }

    public TimeSpan VirtualToSourceTime(TimeSpan virtualTime)
    {
        var clamped = Clamp(virtualTime, TimeSpan.Zero, RemainingDuration);
        var curVirtualStart = TimeSpan.Zero;

        foreach (var seg in _segments)
        {
            var curVirtualEnd = curVirtualStart + seg.Duration;
            if (clamped <= curVirtualEnd)
            {
                var offsetInSeg = clamped - curVirtualStart;
                return seg.Start + offsetInSeg;
            }
            curVirtualStart = curVirtualEnd;
        }

        return _segments.Count > 0 ? _segments.Last().End : TimeSpan.Zero;
    }

    public string BuildMpvEdlUri(string videoFilePath)
    {
        if (_segments.Count == 0) return videoFilePath;

        var sb = new StringBuilder();
        sb.Append("edl://!no_chapters;");

        int byteCount = Encoding.UTF8.GetByteCount(videoFilePath);

        for (int i = 0; i < _segments.Count; i++)
        {
            if (i > 0) sb.Append(';');
            var seg = _segments[i];
            var startSec = seg.Start.TotalSeconds.ToString("F6", CultureInfo.InvariantCulture);
            var lenSec = seg.Duration.TotalSeconds.ToString("F6", CultureInfo.InvariantCulture);
            sb.Append($"%{byteCount}%{videoFilePath},start={startSec},length={lenSec}");
        }

        return sb.ToString();
    }

    private static TimeSpan Clamp(TimeSpan val, TimeSpan min, TimeSpan max)
    {
        if (val < min) return min;
        if (val > max) return max;
        return val;
    }
}
