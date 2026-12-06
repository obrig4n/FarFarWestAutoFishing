internal enum FishingAction
{
    None,
    Cast,
    Hook,
    Track,
    Collect,
    Escaped,
    Timeout
}

internal readonly record struct FishingStep(FishingAction Action, FishRing? Ring = null, Pixel? Cursor = null);

internal sealed class FishingCycle
{
    public const double MINIMUM_SOUND_MATCH = 0.73;
    private const double SOUND_WITHOUT_SPLASH = 0.92;
    private const long CAST_SETTLE = 1100;
    private const long CAST_RETRY_DELAY = 3500;
    private const long HOOK_RETRY_DELAY = 700;
    private const long READY_TIMEOUT = 10000;
    private const long BITE_TIMEOUT = 60000;
    private const long REEL_TIMEOUT = 18000;
    private const long SIGNAL_TOLERANCE = 260;
    private const long CATCH_TO_COLLECT_DELAY = 1000;
    private const long COLLECT_TO_CAST_DELAY = 1000;
    private const long COLLECT_RETRY_INTERVAL = 1250;
    private const int COLLECT_MAX_ATTEMPTS = 3;
    private const long ESCAPE_TO_CAST_DELAY = 1000;
    private const long COLLECT_CLEAR_TIME = 220;
    private const long CATCH_PROMPT_GRACE = 170;
    private const long INITIAL_CAST_DELAY = 400;
    private const long LOST_RING_RECAST_DELAY = 2100;
    private const long REEL_OVERLAY_EXIT_CONFIRMATION = 65;
    private const long WIDE_CURSOR_INTERVAL = 55;
    private readonly Vision _vision = new();
    private FishingAction _phase;
    private long _enteredAt;
    private long _splashAt;
    private FishRing? _ring;
    private Pixel? _cursor;
    private long _ringAt;
    private long _ringMissingUntil;
    private long _nextWideCursorSearch;
    private long? _reelOverlayMissingAt;
    private bool _reelEnded;
    private long? _caughtAt;
    private long _lastCaughtAt;
    private long? _collectClearedAt;
    private long _lastCollectClickAt;
    private int _collectAttempts;
    private int _promptFrames;
    private FishingAction _pendingPrompt;

    public FishingCycle(long milliseconds)
    {
        _phase = FishingAction.None;
        _enteredAt = milliseconds;
        _splashAt = long.MinValue / 2;
    }

    public FishingStep Advance(ReadOnlySpan<byte> pixels, long milliseconds, SoundEvent? audio, Func<FishingAction, bool>? tryClick = null)
    {
        long elapsed = milliseconds - _enteredAt;

        switch (_phase)
        {
            case FishingAction.None:
                if (_vision.IsCaught(pixels))
                {
                    return TryCollect(milliseconds, tryClick);
                }

                if (IsBetweenCatchFrames(milliseconds))
                {
                    return default;
                }

                if (ConfirmPrompt(_vision.IsReady(pixels)) && CanClick(tryClick, FishingAction.Cast))
                {
                    return Cast(milliseconds);
                }

                if (elapsed < INITIAL_CAST_DELAY)
                {
                    return default;
                }

                if (_vision.IsReelingOverlay(pixels) && _vision.FindRing(pixels, null) is FishRing activeRing)
                {
                    Transition(FishingAction.Hook, milliseconds);
                    return Track(pixels, activeRing, milliseconds);
                }

                if (CanClick(tryClick, FishingAction.Cast))
                {
                    return Cast(milliseconds);
                }

                return elapsed > READY_TIMEOUT ? new FishingStep(FishingAction.Timeout) : default;

            case FishingAction.Collect:
                if (_vision.IsCaught(pixels))
                {
                    _collectClearedAt = null;
                    if (_collectAttempts < COLLECT_MAX_ATTEMPTS && milliseconds - _lastCollectClickAt >= COLLECT_RETRY_INTERVAL
                        && ConfirmPrompt(FishingAction.Collect) && CanClick(tryClick, FishingAction.Collect))
                    {
                        _collectAttempts++;
                        _lastCollectClickAt = milliseconds;
                        return new FishingStep(FishingAction.Collect);
                    }

                    return elapsed > READY_TIMEOUT ? new FishingStep(FishingAction.Timeout) : default;
                }

                _promptFrames = 0;
                _collectClearedAt ??= milliseconds;
                if (milliseconds - _lastCollectClickAt >= COLLECT_TO_CAST_DELAY && milliseconds - _collectClearedAt.Value >= COLLECT_CLEAR_TIME
                    && CanClick(tryClick, FishingAction.Cast))
                {
                    return Cast(milliseconds);
                }

                return elapsed > READY_TIMEOUT ? new FishingStep(FishingAction.Timeout) : default;

            case FishingAction.Cast:
                if (elapsed < CAST_SETTLE)
                {
                    return default;
                }

                if (elapsed >= CAST_RETRY_DELAY && ConfirmPrompt(_vision.IsReady(pixels)) && CanClick(tryClick, FishingAction.Cast))
                {
                    return Cast(milliseconds);
                }

                if (_vision.HasSplash(pixels, milliseconds))
                {
                    _splashAt = milliseconds;
                }

                if (audio is not null && audio.At >= _enteredAt + CAST_SETTLE && milliseconds - audio.At <= SIGNAL_TOLERANCE
                    && (audio.Score >= SOUND_WITHOUT_SPLASH || Math.Abs(audio.At - _splashAt) <= SIGNAL_TOLERANCE)
                    && CanClick(tryClick, FishingAction.Hook))
                {
                    return Transition(FishingAction.Hook, milliseconds);
                }

                return elapsed > BITE_TIMEOUT ? new FishingStep(FishingAction.Timeout) : default;

            case FishingAction.Escaped:
                if (elapsed >= ESCAPE_TO_CAST_DELAY && CanClick(tryClick, FishingAction.Cast))
                {
                    return Cast(milliseconds);
                }

                return elapsed > READY_TIMEOUT ? new FishingStep(FishingAction.Timeout) : default;

            case FishingAction.Hook:
                if (_vision.IsCaught(pixels))
                {
                    return TryCollect(milliseconds, tryClick);
                }

                if (IsBetweenCatchFrames(milliseconds))
                {
                    return default;
                }

                if (_vision.IsEscaped(pixels))
                {
                    return ConfirmPrompt(FishingAction.Escaped)
                        ? Transition(FishingAction.Escaped, milliseconds)
                        : default;
                }
                if (elapsed >= HOOK_RETRY_DELAY && _vision.IsReady(pixels))
                {
                    if (ConfirmPrompt(FishingAction.Cast) && CanClick(tryClick, FishingAction.Cast))
                    {
                        return Cast(milliseconds);
                    }
                }
                else
                {
                    _promptFrames = 0;
                }

                if (elapsed > REEL_TIMEOUT)
                {
                    return new FishingStep(FishingAction.Timeout);
                }

                if (CanTrackReel(pixels, milliseconds) && _vision.FindRing(pixels, _ring) is FishRing ring)
                {
                    return Track(pixels, ring, milliseconds);
                }

                if (_ring.HasValue && milliseconds - _ringAt >= LOST_RING_RECAST_DELAY
                    && milliseconds >= _ringMissingUntil && CanClick(tryClick, FishingAction.Cast))
                {
                    return Cast(milliseconds);
                }

                return default;

            default:
                return default;
        }
    }

    private FishingStep TryCollect(long milliseconds, Func<FishingAction, bool>? tryClick)
    {
        _ringMissingUntil = milliseconds + LOST_RING_RECAST_DELAY;
        _caughtAt ??= milliseconds;
        _lastCaughtAt = milliseconds;
        if (ConfirmPrompt(FishingAction.Collect))
        {
            _reelEnded = true;
            if (milliseconds - _caughtAt.Value >= CATCH_TO_COLLECT_DELAY && CanClick(tryClick, FishingAction.Collect))
            {
                _caughtAt = null;
                _collectClearedAt = null;
                _lastCollectClickAt = milliseconds;
                _collectAttempts = 1;
                return Transition(FishingAction.Collect, milliseconds);
            }
        }

        return milliseconds - _enteredAt > REEL_TIMEOUT ? new FishingStep(FishingAction.Timeout) : default;
    }

    private bool CanTrackReel(ReadOnlySpan<byte> pixels, long milliseconds)
    {
        if (_reelEnded)
        {
            return false;
        }

        if (_vision.IsReelingOverlay(pixels))
        {
            _reelOverlayMissingAt = null;
            return true;
        }

        if (_ring.HasValue)
        {
            _reelOverlayMissingAt ??= milliseconds;
            _reelEnded = milliseconds - _reelOverlayMissingAt.Value >= REEL_OVERLAY_EXIT_CONFIRMATION;
        }

        return false;
    }

    private bool IsBetweenCatchFrames(long milliseconds)
    {
        if (_caughtAt.HasValue && milliseconds - _lastCaughtAt <= CATCH_PROMPT_GRACE)
        {
            return true;
        }

        _caughtAt = null;
        return false;
    }

    private FishingStep Track(ReadOnlySpan<byte> pixels, FishRing ring, long milliseconds)
    {
        _ring = ring;
        _ringAt = milliseconds;
        Pixel? pointer = _vision.FindCursor(pixels, _cursor ?? ring.Center, 95);

        if (pointer is null && milliseconds >= _nextWideCursorSearch)
        {
            _nextWideCursorSearch = milliseconds + WIDE_CURSOR_INTERVAL;
            pointer = _vision.FindCursor(pixels, _cursor ?? ring.Center, Vision.WIDTH);
        }

        _cursor = pointer ?? _cursor;
        return new FishingStep(FishingAction.Track, ring, pointer);
    }

    private static bool CanClick(Func<FishingAction, bool>? tryClick, FishingAction action)
    {
        return tryClick?.Invoke(action) ?? true;
    }

    private FishingStep Cast(long milliseconds)
    {
        _vision.ResetSplash();
        _splashAt = long.MinValue / 2;
        _ring = null;
        _cursor = null;
        _ringAt = 0;
        _ringMissingUntil = 0;
        _nextWideCursorSearch = 0;
        _reelOverlayMissingAt = null;
        _reelEnded = false;
        _caughtAt = null;
        _collectAttempts = 0;
        return Transition(FishingAction.Cast, milliseconds);
    }

    private bool ConfirmPrompt(bool detected)
    {
        _promptFrames = detected ? _promptFrames + 1 : 0;
        return _promptFrames >= 2;
    }

    private bool ConfirmPrompt(FishingAction action)
    {
        if (_pendingPrompt != action)
        {
            _promptFrames = 0;
            _pendingPrompt = action;
        }

        return ConfirmPrompt(true);
    }

    private FishingStep Transition(FishingAction action, long milliseconds)
    {
        _phase = action;
        _enteredAt = milliseconds;
        _promptFrames = 0;
        return new FishingStep(action);
    }
}
