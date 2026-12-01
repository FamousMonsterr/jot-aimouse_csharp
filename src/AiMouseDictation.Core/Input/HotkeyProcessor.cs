using System.Runtime.InteropServices;
using AiMouseDictation.Core.Sessions;

namespace AiMouseDictation.Core.Input;

/// <summary>Keyboard hotkey grammar, ported from Jot's HotkeyProcessor: hold to talk, double tap
/// to lock, Space while holding locks, Esc cancels, another key right after the start aborts the
/// accidental chord. Pure logic: the clock and the timer are injected so it can be checked.</summary>
public sealed class HotkeyProcessor(Func<DateTimeOffset> now, Action<Action, TimeSpan> schedule, Func<bool> doubleTapLock)
{
    public const double HoldThresholdSeconds = 0.30;
    public const double DoubleTapWindowSeconds = 0.50;
    public const double InterruptionWindowSeconds = 1.0;

    public enum Phase { Idle, Pressed, PendingSecondTap, Locked }

    private Phase _phase;
    private DateTimeOffset _pressedAt;
    private DateTimeOffset _sessionStartedAt;
    private bool _swallowNextUp;
    private Action? _cancelTimer;

    public Phase CurrentPhase => _phase;
    public event Action<HotkeyIntent>? Intent;

    /// <summary>Key down. Returns true when the keystroke must be swallowed.</summary>
    public bool KeyDown(bool isHotkey, bool isSpace, bool isEsc)
    {
        switch (_phase)
        {
            case Phase.Idle:
                if (!isHotkey)
                    return false;
                _phase = Phase.Pressed;
                _pressedAt = now();
                _sessionStartedAt = _pressedAt;
                Emit(HotkeyIntent.Begin);
                return true;
            case Phase.Pressed:
                if (isSpace)
                {
                    _phase = Phase.Locked;
                    Emit(HotkeyIntent.LockIn);
                    return true;                    // the Space keystroke is consumed
                }
                if (isEsc)
                {
                    _phase = Phase.Idle;
                    Emit(HotkeyIntent.Cancel);
                    _swallowNextUp = false;
                    return true;
                }
                if (now() - _sessionStartedAt < TimeSpan.FromSeconds(InterruptionWindowSeconds))
                    Emit(HotkeyIntent.AbortAccidental);
                return false;                       // other keys pass through to the app
            case Phase.PendingSecondTap:
                if (isHotkey)
                {
                    _cancelTimer?.Invoke();
                    _cancelTimer = null;
                    _phase = Phase.Locked;
                    Emit(HotkeyIntent.LockIn);
                    return true;
                }
                if (isEsc)
                {
                    ToIdle();
                    Emit(HotkeyIntent.Cancel);
                    return true;
                }
                var accidental = now() - _sessionStartedAt < TimeSpan.FromSeconds(InterruptionWindowSeconds);
                ToIdle();
                Emit(accidental ? HotkeyIntent.AbortAccidental : HotkeyIntent.Cancel);
                return false;
            case Phase.Locked:
                if (isHotkey)
                {
                    _phase = Phase.Idle;
                    _swallowNextUp = true;           // the following key-up is swallowed
                    Emit(HotkeyIntent.Finalize);
                    return true;
                }
                return false;                       // other keys, Space and the second tap are ignored while locked
        }
        return false;
    }

    /// <summary>Key up of the hotkey. Returns true when the keystroke must be swallowed.</summary>
    public bool KeyUp()
    {
        if (_swallowNextUp)
        {
            _swallowNextUp = false;
            return true;
        }
        if (_phase != Phase.Pressed)
            return false;
        var held = now() - _pressedAt;
        if (held >= TimeSpan.FromSeconds(HoldThresholdSeconds))
        {
            _phase = Phase.Idle;
            Emit(HotkeyIntent.Finalize);
            return true;
        }
        if (doubleTapLock())
        {
            _phase = Phase.PendingSecondTap;
            var timeout = TimeSpan.FromSeconds(DoubleTapWindowSeconds) - held;
            _cancelTimer = ScheduleTapTimeout(timeout);
            return true;
        }
        _phase = Phase.Idle;
        Emit(HotkeyIntent.ShortTapHint);
        return true;
    }

    private Action? ScheduleTapTimeout(TimeSpan delay)
    {
        var cancelled = false;
        schedule(() =>
        {
            if (cancelled)
                return;
            if (_phase != Phase.PendingSecondTap)
                return;
            _phase = Phase.Idle;
            _cancelTimer = null;
            Emit(HotkeyIntent.ShortTapHint);
        }, delay <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(1) : delay);
        return () => cancelled = true;
    }

    private void ToIdle()
    {
        _cancelTimer?.Invoke();
        _cancelTimer = null;
        _phase = Phase.Idle;
    }

    /// <summary>Forgets the grammar (the coordinator refused the begin, or the session ended elsewhere).</summary>
    public void Reset()
    {
        if (_phase == Phase.Locked)
            return;                                 // a locked session is finalized by the next press
        ToIdle();
    }

    private void Emit(HotkeyIntent intent) => Intent?.Invoke(intent);
}

/// <summary>Keys the dictation hotkey can be bound to (fn is invisible to Windows).</summary>
public static class HotkeyKeys
{
    public static ushort VirtualKey(Storage.HotkeyKey key) => key switch
    {
        Storage.HotkeyKey.RightCtrl => 0xA3,
        Storage.HotkeyKey.RightAlt => 0xA5,
        Storage.HotkeyKey.CapsLock => 0x14,
        Storage.HotkeyKey.ScrollLock => 0x91,
        Storage.HotkeyKey.F8 => 0x77,
        Storage.HotkeyKey.F9 => 0x78,
        Storage.HotkeyKey.Pause => 0x13,
        _ => 0,
    };

    public const ushort Space = 0x20, Escape = 0x1B;
}
