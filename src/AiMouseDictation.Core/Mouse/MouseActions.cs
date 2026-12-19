using AiMouseDictation.Core.Engines;
using AiMouseDictation.Core.Storage;
using AiMouseDictation.Core.Input;
using AiMouseDictation.Core.Sessions;

namespace AiMouseDictation.Core.Mouse;

/// <summary>Turns button events into actions. HID double delivery is dropped (same button +
/// gesture within 80 ms, as Jot does) and double clicks are detected here, because the M108L
/// firmware reports a double click as two ordinary clicks 290–450 ms apart.</summary>
public sealed class MouseActionRouter(Func<MouseKey, MouseGesture, MouseAction> resolve, Action<MouseKey, MouseAction, MouseGesture> perform)
{
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromMilliseconds(80);

    private readonly object _gate = new();
    private readonly Dictionary<(MouseKey, MouseGesture), DateTimeOffset> _last = [];
    private readonly Dictionary<MouseKey, (System.Threading.Timer Timer, MouseAction Action, DateTimeOffset First)> _pendingClicks = [];

    /// <summary>Window in which a second click of the same button counts as a double click.</summary>
    public int DoubleClickMs { get; set; } = 500;

    /// <summary>Button Checker mode: buttons are only reported, nothing is performed.</summary>
    public bool TestMode { get; set; }

    /// <summary>Every button event, including in test mode (for the checker and the packet monitor).</summary>
    public event Action<ButtonEvent>? AnyButton;

    public void OnButton(ButtonEvent ev)
    {
        AnyButton?.Invoke(ev);
        if (TestMode)
            return;
        var now = ev.Time == default ? DateTimeOffset.Now : ev.Time;
        lock (_gate)
        {
            if (_last.TryGetValue((ev.Key, ev.Gesture), out var last) && now - last < DuplicateWindow)
                return;
            _last[(ev.Key, ev.Gesture)] = now;
            switch (ev.Gesture)
            {
                case MouseGesture.Click:
                    if (resolve(ev.Key, MouseGesture.DoubleClick) == MouseAction.Disabled)
                    {
                        // Nothing is assigned to a double click of this button: a click need not wait for a second one
                        // (two quick clicks used to vanish as a "double click" that had no action).
                        QueuePerform(ev.Key, resolve(ev.Key, MouseGesture.Click), MouseGesture.Click);
                        break;
                    }
                    if (_pendingClicks.TryGetValue(ev.Key, out var pending) && now - pending.First <= TimeSpan.FromMilliseconds(DoubleClickMs))
                    {
                        pending.Timer.Dispose();
                        _pendingClicks.Remove(ev.Key);
                        QueuePerform(ev.Key, resolve(ev.Key, MouseGesture.DoubleClick), MouseGesture.DoubleClick);
                        return;
                    }
                    var action = resolve(ev.Key, MouseGesture.Click);
                    if (action == MouseAction.Disabled && resolve(ev.Key, MouseGesture.DoubleClick) == MouseAction.Disabled)
                        return;
                    var timer = new System.Threading.Timer(_ =>
                    {
                        (MouseAction, MouseKey) fire;
                        lock (_gate)
                        {
                            if (!_pendingClicks.TryGetValue(ev.Key, out var waiting))
                                return;
                            waiting.Timer.Dispose();
                            _pendingClicks.Remove(ev.Key);
                            fire = (waiting.Action, ev.Key);
                        }
                        if (fire.Item1 != MouseAction.Disabled)
                            perform(fire.Item2, fire.Item1, MouseGesture.Click);
                    }, null, DoubleClickMs, Timeout.Infinite);
                    _pendingClicks[ev.Key] = (timer, action, now);
                    break;
                case MouseGesture.DoubleClick:
                    if (_pendingClicks.Remove(ev.Key, out var waitingClick))
                        waitingClick.Timer.Dispose();
                    QueuePerform(ev.Key, resolve(ev.Key, MouseGesture.DoubleClick), MouseGesture.DoubleClick);
                    break;
                case MouseGesture.HoldDown:
                    // A click followed by a hold of the same button: run the click action first, in order.
                    if (_pendingClicks.Remove(ev.Key, out var early))
                    {
                        early.Timer.Dispose();
                        QueuePerform(ev.Key, early.Action, MouseGesture.Click);
                    }
                    QueuePerform(ev.Key, resolve(ev.Key, MouseGesture.HoldDown), MouseGesture.HoldDown);
                    break;
                case MouseGesture.HoldUp:
                    QueuePerform(ev.Key, resolve(ev.Key, MouseGesture.HoldUp), MouseGesture.HoldUp);
                    break;
            }
        }
    }

    /// <summary>Performs outside the lock, on the thread pool: button handling never blocks the HID reader.</summary>
    private void QueuePerform(MouseKey key, MouseAction action, MouseGesture gesture)
    {
        if (action == MouseAction.Disabled)
            return;
        AppLog.Info($"action {key} · {gesture} -> {action}");
        _ = Task.Run(() =>
        {
            try
            {
                perform(key, action, gesture);
            }
            catch (Exception e)
            {
                AppLog.Error($"button action {key} {gesture} {action}", e);
            }
        });
    }

    public int PendingClicks
    {
        get
        {
            lock (_gate)
                return _pendingClicks.Count;
        }
    }
}

/// <summary>Executes mouse actions against the coordinator, keyboard and clipboard (Jot's routing rules).</summary>
public sealed class MouseActionHandler(DictationCoordinator coordinator, IInsertionCoordinator insertion, Action? quickPaste = null, Action? screenshot = null)
{
    public void Handle(MouseKey key, MouseAction action, MouseGesture gesture)
    {
        switch (gesture)
        {
            case MouseGesture.HoldDown:
                switch (action)
                {
                    case MouseAction.QuickPaste:
                        quickPaste?.Invoke();
                        break;
                    case MouseAction.DictateHold or MouseAction.ToggleHandsFree:
                        coordinator.Handle(HotkeyIntent.Begin);
                        break;
                    case MouseAction.DictateRussian:
                        coordinator.Handle(HotkeyIntent.Begin, new SessionLanguage("ru"));
                        break;
                    case MouseAction.DictateEnglish:
                        coordinator.Handle(HotkeyIntent.Begin, new SessionLanguage("en"));
                        break;
                    case MouseAction.PressEnter or MouseAction.PasteLast or MouseAction.CopySelection or MouseAction.Screenshot:
                        Fire(action);           // as in Jot: these fire on hold start only
                        break;
                    case MouseAction.Cancel:
                        coordinator.Handle(HotkeyIntent.Cancel);
                        break;
                }
                break;
            case MouseGesture.HoldUp:
                if (action.IsDictation())
                    coordinator.Handle(HotkeyIntent.Finalize);
                break;
            case MouseGesture.Click:
            case MouseGesture.DoubleClick:
                // A click on any dictation action toggles hands-free dictation (Jot: even "hold to dictate").
                if (action.IsDictation())
                    coordinator.ToggleHandsFree(action switch
                    {
                        MouseAction.DictateRussian => new SessionLanguage("ru"),
                        MouseAction.DictateEnglish => new SessionLanguage("en"),
                        _ => null,
                    });
                else
                    Fire(action);
                break;
        }
    }

    private void Fire(MouseAction action)
    {
        switch (action)
        {
            case MouseAction.PressEnter:
                insertion.PressEnter();
                break;
            case MouseAction.PasteLast:
                _ = coordinator.PasteLastAsync();
                break;
            case MouseAction.CopySelection:
                insertion.PressCopy();
                break;
            case MouseAction.Screenshot:
                screenshot?.Invoke();
                break;
            case MouseAction.QuickPaste:
                quickPaste?.Invoke();
                break;
            case MouseAction.Cancel:
                coordinator.Handle(HotkeyIntent.Cancel);
                break;
        }
    }
}
