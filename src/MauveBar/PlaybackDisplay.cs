using System;

namespace MauveBar;

// A small presentation-only state machine. Windows SMTC remains the command authority.
// The real selected-process audio signal is a fallback when a provider reports Paused
// while it is actually outputting music. A pending toggle is displayed temporarily,
// never written back to SMTC as if it were a confirmed playback state.
internal sealed class PlaybackDisplay
{
    private long _audibleUntil = -1, _intentUntil = -1;
    private bool _intent;
    public void Reset() { _audibleUntil = _intentUntil = -1; }
    public void ToggleIntent(bool desired, long now)
    {
        _intent = desired;
        _intentUntil = now + 1200;
        if (!desired) _audibleUntil = -1;
    }

    public bool Resolve(bool reportedPlaying, bool hasSession, bool actualSignal, bool commandRejected, long now)
    {
        if (!hasSession) { Reset(); return false; }
        if (actualSignal) _audibleUntil = now + 850;
        if (commandRejected) _intentUntil = -1;
        if (_intentUntil >= 0 && now < _intentUntil) return _intent;
        _intentUntil = -1;
        return reportedPlaying || (_audibleUntil >= 0 && now < _audibleUntil);
    }
}
