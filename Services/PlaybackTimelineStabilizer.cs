namespace Mystral.Services;

internal sealed class PlaybackTimelineStabilizer
{
    private static readonly TimeSpan BackwardReconciliationTolerance = TimeSpan.FromMilliseconds(1250);
    private static readonly TimeSpan BackwardMovementMinimum = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan SeekConfirmationTolerance = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan SeekConfirmationGuard = TimeSpan.FromMilliseconds(650);
    private static readonly TimeSpan SeekProtectionWindow = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan SeekMovementBias = TimeSpan.FromMilliseconds(125);
    private static readonly TimeSpan StaleTimestampMovementThreshold = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan SmallForwardJitterDeadband = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan TrackCarryoverMinimumPosition = TimeSpan.FromSeconds(1);

    private string _mediaKey = string.Empty;
    private TimeSpan _anchorPosition;
    private TimeSpan _duration;
    private DateTimeOffset _anchorAt;
    private bool _isPlaying;
    private double _playbackRate = 1.0;
    private bool _hasAnchor;
    private TimelineObservation? _latestObservation;
    private PendingSeek? _pendingSeek;
    private TimelineObservation? _backwardCandidate;
    private TimelineObservation? _restartCandidate;
    private SourcePacket? _lastAcceptedSource;
    private SourcePacket? _lastObservedSource;
    private SourcePacket? _previousTrackSource;
    private SourcePacket? _carriedOverStaleSource;
    private bool _sourceTimestampIsStale;
    private DateTimeOffset? _resumedAt;

    public TimeSpan Duration => _hasAnchor ? _duration : TimeSpan.Zero;
    public bool LastObservationWasPlaybackRestart { get; private set; }
    public bool LastObservationCorrectedBackward { get; private set; }

    public static bool IsPlaybackRestart(
        TimeSpan previousPosition,
        TimeSpan currentPosition,
        TimeSpan duration)
    {
        if (duration < TimeSpan.FromSeconds(15))
        {
            return false;
        }

        previousPosition = Clamp(previousPosition, duration);
        currentPosition = Clamp(currentPosition, duration);
        var minimumRegression = TimeSpan.FromSeconds(Math.Max(10, duration.TotalSeconds * 0.5));

        return IsNearStart(currentPosition, duration)
            && IsNearEnd(previousPosition, duration)
            && previousPosition - currentPosition >= minimumRegression;
    }

    public TimeSpan Observe(
        string mediaKey,
        bool hasSession,
        TimeSpan position,
        TimeSpan duration,
        bool isPlaying,
        DateTimeOffset timelineUpdatedAt,
        bool hasReliableTimelineUpdatedAt,
        DateTimeOffset observedAt,
        double playbackRate = 1.0)
    {
        LastObservationWasPlaybackRestart = false;
        LastObservationCorrectedBackward = false;
        if (!hasSession || string.IsNullOrWhiteSpace(mediaKey))
        {
            Reset();
            return TimeSpan.Zero;
        }

        playbackRate = NormalizePlaybackRate(playbackRate);

        if (duration <= TimeSpan.Zero)
        {
            if (!_hasAnchor || !string.Equals(_mediaKey, mediaKey, StringComparison.Ordinal))
            {
                Reset();
                return TimeSpan.Zero;
            }

            var preservedPosition = GetPosition(observedAt);
            SetAnchor(mediaKey, preservedPosition, _duration, isPlaying, observedAt, playbackRate);
            return preservedPosition;
        }

        var rawPosition = Clamp(position, duration);
        var currentPacket = new SourcePacket(
            rawPosition,
            timelineUpdatedAt,
            hasReliableTimelineUpdatedAt,
            duration,
            playbackRate);

        if (!_hasAnchor || !string.Equals(_mediaKey, mediaKey, StringComparison.Ordinal))
        {
            if (_hasAnchor && _lastObservedSource is { } previousSource)
            {
                _previousTrackSource = previousSource;
            }

            _pendingSeek = null;
            _backwardCandidate = null;
            _restartCandidate = null;
            _sourceTimestampIsStale = false;
            _resumedAt = null;
            _carriedOverStaleSource = null;
            _lastAcceptedSource = null;
            _lastObservedSource = currentPacket;

            // GSMTC often publishes a new track's metadata before resetting its
            // timeline properties; ignore an exact carryover of the previous
            // track's position/timestamp and start cleanly at 0:00.
            if (_previousTrackSource is { HasReliableTimelineUpdatedAt: true } prevTrack
                && hasReliableTimelineUpdatedAt
                && timelineUpdatedAt == prevTrack.TimelineUpdatedAt
                && rawPosition == prevTrack.RawPosition
                && rawPosition > TrackCarryoverMinimumPosition)
            {
                _carriedOverStaleSource = currentPacket;
                SetAnchor(mediaKey, TimeSpan.Zero, duration, isPlaying, observedAt, playbackRate);
                _latestObservation = new TimelineObservation(
                    mediaKey,
                    TimeSpan.Zero,
                    TimeSpan.Zero,
                    duration,
                    isPlaying,
                    observedAt,
                    HasReliableTimelineUpdatedAt: false,
                    observedAt,
                    playbackRate,
                    SourceTimestampIsStale: false);
                return TimeSpan.Zero;
            }

            var initialProjected = ProjectSourcePosition(
                rawPosition,
                duration,
                isPlaying,
                timelineUpdatedAt,
                observedAt,
                playbackRate);
            _lastAcceptedSource = currentPacket;
            _latestObservation = new TimelineObservation(
                mediaKey,
                rawPosition,
                initialProjected,
                duration,
                isPlaying,
                timelineUpdatedAt,
                hasReliableTimelineUpdatedAt,
                observedAt,
                playbackRate,
                SourceTimestampIsStale: false);
            SetAnchor(mediaKey, initialProjected, duration, isPlaying, observedAt, playbackRate);
            return initialProjected;
        }

        var displayedPosition = GetPosition(observedAt);

        if (_carriedOverStaleSource is { } carried)
        {
            if (carried.RawPosition == rawPosition && carried.TimelineUpdatedAt == timelineUpdatedAt)
            {
                _lastObservedSource = currentPacket;
                SetAnchor(mediaKey, displayedPosition, duration, isPlaying, observedAt, playbackRate);
                return displayedPosition;
            }

            _carriedOverStaleSource = null;
        }

        // Detect providers (including Apple Music for Windows) that advance
        // timeline.Position while leaving LastUpdatedTime frozen. Projecting
        // elapsed time on top of an already-advancing Position causes 2x drift.
        var justDetectedStale = false;
        if (hasReliableTimelineUpdatedAt && _lastObservedSource is { HasReliableTimelineUpdatedAt: true } prevObs)
        {
            if (timelineUpdatedAt != prevObs.TimelineUpdatedAt)
            {
                _sourceTimestampIsStale = false;
            }
            else if (Distance(rawPosition, prevObs.RawPosition) >= StaleTimestampMovementThreshold)
            {
                justDetectedStale = !_sourceTimestampIsStale;
                _sourceTimestampIsStale = true;
            }
        }
        else if (!hasReliableTimelineUpdatedAt)
        {
            _sourceTimestampIsStale = false;
        }

        _lastObservedSource = currentPacket;

        var justPaused = _isPlaying && !isPlaying;
        var justResumed = !_isPlaying && isPlaying;
        if (justPaused)
        {
            _resumedAt = null;
        }
        else if (justResumed)
        {
            _resumedAt = observedAt;
        }

        TimeSpan projectedPosition;
        if (!isPlaying)
        {
            projectedPosition = rawPosition;
        }
        else if (_sourceTimestampIsStale || !hasReliableTimelineUpdatedAt)
        {
            projectedPosition = rawPosition;
        }
        else if (_resumedAt is { } resumedAt && timelineUpdatedAt < resumedAt)
        {
            // Never project dead paused time across a pause/resume boundary.
            projectedPosition = ProjectSourcePosition(
                rawPosition,
                duration,
                isPlaying: true,
                sourceUpdatedAt: resumedAt,
                observedAt: observedAt,
                playbackRate: playbackRate);
        }
        else
        {
            projectedPosition = ProjectSourcePosition(
                rawPosition,
                duration,
                isPlaying: true,
                sourceUpdatedAt: timelineUpdatedAt,
                observedAt: observedAt,
                playbackRate: playbackRate);
        }

        var effectiveReliableTimestamp = hasReliableTimelineUpdatedAt && !_sourceTimestampIsStale;
        var observation = new TimelineObservation(
            mediaKey,
            rawPosition,
            projectedPosition,
            duration,
            isPlaying,
            timelineUpdatedAt,
            effectiveReliableTimestamp,
            observedAt,
            playbackRate,
            _sourceTimestampIsStale);
        _latestObservation = observation;

        var sameSourceAsAccepted = _lastAcceptedSource is { } accepted
            && accepted.HasSamePositionAndTimestamp(rawPosition, timelineUpdatedAt, hasReliableTimelineUpdatedAt);

        // When GSMTC repeats the exact same unchanged timeline packet across a
        // poll, pause, or resume, keep our monotonic local clock instead of
        // snapping back to a stale paused position or injecting paused time.
        if (sameSourceAsAccepted
            && _pendingSeek is null
            && _backwardCandidate is null
            && _restartCandidate is null
            && !justDetectedStale)
        {
            SetAnchor(mediaKey, displayedPosition, duration, isPlaying, observedAt, playbackRate);
            return displayedPosition;
        }

        // If playback just resumed and the source still reports an older
        // pre-resume timestamp near the previous position, continue smoothly
        // from the paused display position until a post-resume update arrives.
        if (justResumed
            && _pendingSeek is null
            && _restartCandidate is null
            && hasReliableTimelineUpdatedAt
            && _lastAcceptedSource is { HasReliableTimelineUpdatedAt: true } priorAccepted
            && timelineUpdatedAt <= priorAccepted.TimelineUpdatedAt
            && Distance(rawPosition, priorAccepted.RawPosition) <= TimeSpan.FromMilliseconds(500))
        {
            SetAnchor(mediaKey, displayedPosition, duration, isPlaying: true, observedAt, playbackRate);
            return displayedPosition;
        }

        // Immediately reconcile when we just discovered LastUpdatedTime was
        // stale so earlier double-counted projection does not linger.
        if (justDetectedStale && _pendingSeek is null)
        {
            _backwardCandidate = null;
            _restartCandidate = null;
            if (projectedPosition < displayedPosition)
            {
                LastObservationCorrectedBackward = true;
            }

            _lastAcceptedSource = currentPacket;
            SetAnchor(mediaKey, projectedPosition, duration, isPlaying, observedAt, playbackRate);
            return projectedPosition;
        }

        if (_pendingSeek is null
            && IsPlaybackRestart(displayedPosition, projectedPosition, duration))
        {
            if (_restartCandidate is { } restartCandidate
                && IsCoherentRestartObservation(restartCandidate, observation))
            {
                LastObservationWasPlaybackRestart = true;
                LastObservationCorrectedBackward = true;
                _restartCandidate = null;
                _backwardCandidate = null;
                _lastAcceptedSource = currentPacket;
                SetAnchor(mediaKey, projectedPosition, duration, isPlaying, observedAt, playbackRate);
                return projectedPosition;
            }

            _restartCandidate = observation;
            _backwardCandidate = null;
            SetAnchor(mediaKey, displayedPosition, duration, isPlaying, observedAt, playbackRate);
            return displayedPosition;
        }

        _restartCandidate = null;
        if (_pendingSeek is { } pendingSeek)
        {
            var seekAge = observedAt - pendingSeek.StartedAt;
            var originalPosition = Advance(
                pendingSeek.OriginalPosition,
                pendingSeek.OriginalWasPlaying,
                seekAge,
                duration,
                pendingSeek.OriginalPlaybackRate);
            var targetDistance = Distance(projectedPosition, displayedPosition);
            var originalDistance = Distance(projectedPosition, originalPosition);
            var seekDistance = Distance(pendingSeek.TargetPosition, pendingSeek.OriginalPosition);
            var movedTowardTarget = seekDistance <= SeekMovementBias
                || targetDistance + SeekMovementBias < originalDistance;

            if (seekAge >= SeekConfirmationGuard
                && targetDistance <= SeekConfirmationTolerance
                && movedTowardTarget)
            {
                _pendingSeek = null;
                _backwardCandidate = null;
            }
            else if (seekAge <= SeekProtectionWindow)
            {
                SetAnchor(mediaKey, displayedPosition, duration, isPlaying, observedAt, playbackRate);
                return displayedPosition;
            }
            else
            {
                _pendingSeek = null;
            }
        }

        if (projectedPosition < displayedPosition && (_isPlaying || isPlaying))
        {
            if (_backwardCandidate is not { } candidate
                || !IsCoherentBackwardObservation(candidate, observation))
            {
                _backwardCandidate = observation;
                SetAnchor(mediaKey, displayedPosition, duration, isPlaying, observedAt, playbackRate);
                return displayedPosition;
            }

            _backwardCandidate = null;
            LastObservationCorrectedBackward = true;
        }
        else
        {
            _backwardCandidate = null;
            if (projectedPosition < displayedPosition)
            {
                LastObservationCorrectedBackward = true;
            }
        }

        // Ignore tiny sub-100ms forward IPC wobble while continuously playing
        // so karaoke sweep stays smooth while true drift still converges fast.
        if (_isPlaying
            && isPlaying
            && _pendingSeek is null
            && projectedPosition > displayedPosition
            && projectedPosition - displayedPosition <= SmallForwardJitterDeadband)
        {
            _lastAcceptedSource = currentPacket;
            SetAnchor(mediaKey, displayedPosition, duration, isPlaying: true, observedAt, playbackRate);
            return displayedPosition;
        }

        _lastAcceptedSource = currentPacket;
        SetAnchor(mediaKey, projectedPosition, duration, isPlaying, observedAt, playbackRate);
        return projectedPosition;
    }

    public TimeSpan BeginSeek(
        string mediaKey,
        TimeSpan targetPosition,
        TimeSpan duration,
        bool isPlaying,
        DateTimeOffset startedAt,
        double playbackRate = 1.0)
    {
        if (string.IsNullOrWhiteSpace(mediaKey) || duration <= TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        playbackRate = NormalizePlaybackRate(playbackRate);
        var originalPosition = _hasAnchor && string.Equals(_mediaKey, mediaKey, StringComparison.Ordinal)
            ? GetPosition(startedAt)
            : TimeSpan.Zero;
        var originalWasPlaying = _hasAnchor && _isPlaying;
        var originalRate = _hasAnchor ? _playbackRate : 1.0;
        targetPosition = Clamp(targetPosition, duration);

        SetAnchor(mediaKey, targetPosition, duration, isPlaying, startedAt, playbackRate);
        _backwardCandidate = null;
        _restartCandidate = null;
        _carriedOverStaleSource = null;
        _resumedAt = isPlaying ? startedAt : null;
        LastObservationWasPlaybackRestart = false;
        LastObservationCorrectedBackward = false;
        _pendingSeek = new PendingSeek(
            TargetPosition: targetPosition,
            OriginalPosition: originalPosition,
            OriginalWasPlaying: originalWasPlaying,
            OriginalPlaybackRate: originalRate,
            StartedAt: startedAt);
        return targetPosition;
    }

    public void RejectPendingSeek(DateTimeOffset rejectedAt)
    {
        if (_pendingSeek is null)
        {
            return;
        }

        _pendingSeek = null;
        _backwardCandidate = null;
        if (_latestObservation is not { } latest
            || !string.Equals(latest.MediaKey, _mediaKey, StringComparison.Ordinal))
        {
            return;
        }

        var elapsed = rejectedAt - latest.ObservedAt;
        var restoredPosition = Advance(
            latest.Position,
            latest.IsPlaying,
            elapsed,
            latest.Duration,
            latest.PlaybackRate);
        SetAnchor(latest.MediaKey, restoredPosition, latest.Duration, latest.IsPlaying, rejectedAt, latest.PlaybackRate);
    }

    public TimeSpan GetPosition(DateTimeOffset now)
    {
        if (!_hasAnchor)
        {
            return TimeSpan.Zero;
        }

        return Advance(_anchorPosition, _isPlaying, now - _anchorAt, _duration, _playbackRate);
    }

    public static TimeSpan ProjectSourcePosition(
        TimeSpan position,
        TimeSpan duration,
        bool isPlaying,
        DateTimeOffset sourceUpdatedAt,
        DateTimeOffset observedAt,
        double playbackRate = 1.0)
    {
        position = Clamp(position, duration);
        if (!isPlaying)
        {
            return position;
        }

        var anchorAt = ResolveSourceAnchorTimestamp(
            sourceUpdatedAt,
            observedAt,
            duration,
            out _);
        var elapsed = observedAt - anchorAt;
        if (elapsed <= TimeSpan.Zero)
        {
            return position;
        }

        return Advance(position, true, elapsed, duration, NormalizePlaybackRate(playbackRate));
    }

    public static DateTimeOffset ResolveSourceAnchorTimestamp(
        DateTimeOffset sourceUpdatedAt,
        DateTimeOffset observedAt,
        TimeSpan duration,
        out bool isReliable)
    {
        isReliable = false;
        if (sourceUpdatedAt == default)
        {
            return observedAt;
        }

        var age = observedAt - sourceUpdatedAt;
        var maximumCredibleAge = duration > TimeSpan.Zero
            ? duration + TimeSpan.FromMinutes(1)
            : TimeSpan.FromHours(12);
        if (age < TimeSpan.FromSeconds(-2) || age > maximumCredibleAge)
        {
            return observedAt;
        }

        isReliable = true;
        return age < TimeSpan.Zero ? observedAt : sourceUpdatedAt;
    }

    private void SetAnchor(
        string mediaKey,
        TimeSpan position,
        TimeSpan duration,
        bool isPlaying,
        DateTimeOffset anchorAt,
        double playbackRate)
    {
        _mediaKey = mediaKey;
        _anchorPosition = Clamp(position, duration);
        _duration = duration;
        _isPlaying = isPlaying;
        _playbackRate = playbackRate;
        _anchorAt = anchorAt;
        _hasAnchor = true;
    }

    private void Reset()
    {
        _mediaKey = string.Empty;
        _anchorPosition = TimeSpan.Zero;
        _duration = TimeSpan.Zero;
        _anchorAt = default;
        _isPlaying = false;
        _playbackRate = 1.0;
        _hasAnchor = false;
        _latestObservation = null;
        _pendingSeek = null;
        _backwardCandidate = null;
        _restartCandidate = null;
        _lastAcceptedSource = null;
        _lastObservedSource = null;
        _previousTrackSource = null;
        _carriedOverStaleSource = null;
        _sourceTimestampIsStale = false;
        _resumedAt = null;
        LastObservationWasPlaybackRestart = false;
        LastObservationCorrectedBackward = false;
    }

    private static double NormalizePlaybackRate(double playbackRate)
    {
        return double.IsFinite(playbackRate) && playbackRate is > 0.05 and <= 4.0
            ? playbackRate
            : 1.0;
    }

    private static TimeSpan Advance(
        TimeSpan position,
        bool isPlaying,
        TimeSpan elapsed,
        TimeSpan duration,
        double playbackRate = 1.0)
    {
        if (isPlaying && elapsed > TimeSpan.Zero)
        {
            var scaledTicks = Math.Abs(playbackRate - 1.0) < 0.0001
                ? elapsed.Ticks
                : (long)Math.Round(elapsed.Ticks * playbackRate);
            position += TimeSpan.FromTicks(scaledTicks);
        }

        return Clamp(position, duration);
    }

    private static TimeSpan Clamp(TimeSpan position, TimeSpan duration)
    {
        if (position < TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        return duration > TimeSpan.Zero && position > duration ? duration : position;
    }

    private static TimeSpan Distance(TimeSpan left, TimeSpan right)
    {
        return (left - right).Duration();
    }

    private static bool IsNearStart(TimeSpan position, TimeSpan duration)
    {
        var startWindow = TimeSpan.FromSeconds(Math.Clamp(duration.TotalSeconds * 0.05, 3, 10));
        return Clamp(position, duration) <= startWindow;
    }

    private static bool IsNearEnd(TimeSpan position, TimeSpan duration)
    {
        var endWindow = TimeSpan.FromSeconds(Math.Clamp(duration.TotalSeconds * 0.08, 5, 15));
        return Clamp(position, duration) >= duration - endWindow;
    }

    private static bool IsCoherentBackwardObservation(
        TimelineObservation candidate,
        TimelineObservation observation)
    {
        var hasReliableTimestampPair = candidate.HasReliableTimelineUpdatedAt
            && observation.HasReliableTimelineUpdatedAt
            && observation.TimelineUpdatedAt >= candidate.TimelineUpdatedAt;
        var hasStaleTimestampLivePositionPair = candidate.SourceTimestampIsStale
            && observation.SourceTimestampIsStale;

        if (!hasReliableTimestampPair && !hasStaleTimestampLivePositionPair)
        {
            return false;
        }

        var elapsed = observation.ObservedAt - candidate.ObservedAt;
        if (elapsed <= TimeSpan.Zero)
        {
            return false;
        }

        var expected = Advance(
            candidate.Position,
            candidate.IsPlaying,
            elapsed,
            observation.Duration,
            candidate.PlaybackRate);
        if (Distance(observation.Position, expected) > BackwardReconciliationTolerance)
        {
            return false;
        }

        var progressed = observation.Position - candidate.Position >= BackwardMovementMinimum;
        var sourceAdvanced = observation.TimelineUpdatedAt > candidate.TimelineUpdatedAt;
        var pausedConfirmation = !candidate.IsPlaying
            && !observation.IsPlaying
            && (sourceAdvanced
                || Distance(observation.RawPosition, candidate.RawPosition)
                    <= BackwardReconciliationTolerance);
        return progressed || pausedConfirmation;
    }

    private static bool IsCoherentRestartObservation(
        TimelineObservation candidate,
        TimelineObservation observation)
    {
        var elapsed = observation.ObservedAt - candidate.ObservedAt;
        if (elapsed <= TimeSpan.Zero || elapsed > TimeSpan.FromSeconds(10))
        {
            return false;
        }

        if (!IsNearStart(observation.Position, observation.Duration))
        {
            return false;
        }

        var expected = Advance(
            candidate.Position,
            candidate.IsPlaying,
            elapsed,
            observation.Duration,
            candidate.PlaybackRate);
        var followsPlayback = Distance(observation.Position, expected)
            <= BackwardReconciliationTolerance;
        var remainsAtStart = Distance(observation.RawPosition, candidate.RawPosition)
            <= BackwardReconciliationTolerance;
        return followsPlayback || remainsAtStart;
    }

    private sealed record SourcePacket(
        TimeSpan RawPosition,
        DateTimeOffset TimelineUpdatedAt,
        bool HasReliableTimelineUpdatedAt,
        TimeSpan Duration,
        double PlaybackRate)
    {
        public bool HasSamePositionAndTimestamp(
            TimeSpan rawPosition,
            DateTimeOffset timelineUpdatedAt,
            bool hasReliableTimelineUpdatedAt)
        {
            if (RawPosition != rawPosition || HasReliableTimelineUpdatedAt != hasReliableTimelineUpdatedAt)
            {
                return false;
            }

            return !hasReliableTimelineUpdatedAt || TimelineUpdatedAt == timelineUpdatedAt;
        }
    }

    private sealed record TimelineObservation(
        string MediaKey,
        TimeSpan RawPosition,
        TimeSpan Position,
        TimeSpan Duration,
        bool IsPlaying,
        DateTimeOffset TimelineUpdatedAt,
        bool HasReliableTimelineUpdatedAt,
        DateTimeOffset ObservedAt,
        double PlaybackRate,
        bool SourceTimestampIsStale);

    private sealed record PendingSeek(
        TimeSpan TargetPosition,
        TimeSpan OriginalPosition,
        bool OriginalWasPlaying,
        double OriginalPlaybackRate,
        DateTimeOffset StartedAt);
}
