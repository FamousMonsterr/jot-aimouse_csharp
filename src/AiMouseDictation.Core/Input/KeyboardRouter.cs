using AiMouseDictation.Core.Mouse;
using AiMouseDictation.Core.Sessions;
using AiMouseDictation.Core.Storage;

namespace AiMouseDictation.Core.Input;

/// <summary>
/// A key that went down, and what became of it — told to the page that shows the buttons (the card «Проверка кнопок»): the key;
/// whether a program sent it (the on-screen keyboard of Windows does); the button it is, if it is one; whether the program in
/// front gets it (not when the keystroke is swallowed); and whether the buttons are only told of now (the test of the page).
/// </summary>
public sealed record KeySeen(ushort Vk, bool Injected, KeyboardButton? Button, bool Swallowed, bool Test);

/// <summary>
/// What becomes of a key of the keyboard (the low-level hook asks it about every key). The buttons of the keyboard — any
/// key, or a key with modifiers held; Print Screen among them — do their work and are swallowed, so the key does nothing
/// else (Print Screen takes no picture). The button «Dictation (hold)» goes through the hotkey grammar (hold to talk, Space
/// locks, Esc cancels); every other work is done once, on the press — as a click of the mouse does it: hands-free dictation
/// turns on by one press and off by the next. Every other key passes on to the program in front. Pure logic: the modifiers
/// held come from outside, so it can be checked.
/// </summary>
public sealed class KeyboardRouter(
    HotkeyProcessor processor,
    Func<IReadOnlyList<KeyboardButton>> buttons,
    Func<ushort> heldModifiers,
    Action<KeyboardButton> perform,
    Func<DictationState> sessionState,
    Action<DictationState> cancelSession)
{
    /// <summary>Set while a page waits for the key of a new button: the next key pressed is given to it — the key and the
    /// modifiers held with it (Esc alone: nothing chosen) — and swallowed, so the program in front does not get it and Print
    /// Screen takes no picture. A modifier pressed alone and let go is the key («Правый Ctrl»). The third word says whether a
    /// program sent the key (the on-screen keyboard of Windows): such a key is tapped, not held.</summary>
    public Func<ushort, ushort, bool, bool>? Captured
    {
        get => _captured;
        set
        {
            _captured = value;
            _captureModifiers.Clear();                // a new wait begins with no modifier remembered
        }
    }

    /// <summary>True while the page tests its buttons: a button swallows its key all the same — Print Screen takes no picture —
    /// and is not done; nothing begins.</summary>
    public bool TestMode { get; set; }

    /// <summary>Every key that went down (a key repeating while it is held is told once) and what became of it.</summary>
    public event Action<KeySeen>? Seen;

    private Func<ushort, ushort, bool, bool>? _captured;
    private readonly HashSet<ushort> _held = [];            // buttons pressed whose release is still to come
    private readonly List<ushort> _captureModifiers = [];   // modifiers pressed since the page began to wait
    private ushort _pressed;                                // the key of the dictation button held now
    private ushort _lastDown;                               // the key that went down last and is not up yet

    /// <summary>A key went down or up. True when the keystroke is swallowed (it never reaches the program in front).
    /// <paramref name="injected"/>: a program sent the key, not a keyboard.</summary>
    public bool OnKey(bool isUp, ushort vk, bool injected = false)
    {
        if (Captured is { } capture)
            return Capture(isUp, vk, injected, capture);
        if (isUp)
        {
            if (vk == _lastDown)
                _lastDown = 0;
            if (_held.Remove(vk))
                return true;
            if (vk == _pressed)
            {
                _pressed = 0;
                return processor.KeyUp();
            }
            return false;
        }
        // The key repeats while it is held: nothing begins a second time.
        if (_held.Contains(vk) || vk == _pressed)
            return true;
        var repeat = vk == _lastDown;
        _lastDown = vk;
        // The key itself is not held with itself: «Правый Ctrl» is the button, not Ctrl + Right Ctrl.
        var held = Keys.IsModifier(vk) ? (ushort)(heldModifiers() & ~KeyTrigger.BitOf(vk)) : heldModifiers();
        var button = Match(vk, held);
        if (button is null || button.Action == MouseAction.Disabled)
        {
            bool swallowed;
            if (_pressed != 0 || processor.CurrentPhase != HotkeyProcessor.Phase.Idle)
                swallowed = processor.KeyDown(false, vk == HotkeyKeys.Space, vk == HotkeyKeys.Escape);   // Space locks, Esc cancels, another key aborts the accidental chord
            else
            {
                swallowed = false;
                if (vk == HotkeyKeys.Escape)
                {
                    // Esc cancels a session started from the mouse or the UI, as in Jot.
                    var state = sessionState();
                    if (state.Kind is DictationStateKind.Warming or DictationStateKind.Recording)
                        cancelSession(state);
                }
            }
            if (!repeat)
                Seen?.Invoke(new KeySeen(vk, injected, null, swallowed, false));
            return swallowed;
        }
        if (TestMode)
        {
            // Told of and swallowed; its release is swallowed too; nothing is done.
            _held.Add(vk);
            Seen?.Invoke(new KeySeen(vk, injected, button, true, true));
            return true;
        }
        if (button.Action == MouseAction.DictateHold)
        {
            if (_pressed != 0)
            {
                // Another key while the key of dictation is held: the grammar of another key.
                var chord = processor.KeyDown(false, false, false);
                if (!repeat)
                    Seen?.Invoke(new KeySeen(vk, injected, null, chord, false));
                return chord;
            }
            _pressed = vk;
            var down = processor.KeyDown(true, false, false);
            Seen?.Invoke(new KeySeen(vk, injected, button, down, false));
            return down;
        }
        _held.Add(vk);
        perform(button);
        Seen?.Invoke(new KeySeen(vk, injected, button, true, false));
        return true;
    }

    private KeyboardButton? Match(ushort vk, ushort held)
    {
        foreach (var button in buttons())
            if (KeyTrigger.Matches(button.Keys, vk, held))
                return button;
        return null;
    }

    private bool Capture(bool isUp, ushort vk, bool injected, Func<ushort, ushort, bool, bool> capture)
    {
        if (isUp)
        {
            // Every key that went down on the page's watch comes up without reaching the program in front.
            _held.Remove(vk);
            if (_captureModifiers.Remove(vk) && _captureModifiers.Count == 0)
            {
                Captured = null;
                capture(vk, 0, injected);
            }
            return true;
        }
        _held.Add(vk);
        if (Keys.IsModifier(vk))
        {
            _captureModifiers.Add(vk);
            return true;
        }
        var modifiers = KeyTrigger.ModifiersOf(_captureModifiers);
        _captureModifiers.Clear();
        Captured = null;
        capture(vk, modifiers, injected);
        return true;
    }

    /// <summary>The page that waited for a key is gone: nothing more is caught.</summary>
    public void ForgetCapture() => Captured = null;
}
