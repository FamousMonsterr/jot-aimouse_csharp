using System.Runtime.InteropServices;
using AiMouseDictation.Core.Input;
using AiMouseDictation.Core.Mouse;
using AiMouseDictation.Core.Platform;
using AiMouseDictation.Core.Sessions;
using AiMouseDictation.Core.Storage;

namespace AiMouseDictation.App.Platform;

/// <summary>
/// The keys of OTHER programs come to the router (0.1.28), told of and not done. The on-screen keyboard of Windows (osk.exe)
/// injects its keys with SendInput and no tag of ours; until 0.1.28 the hook let every injected key pass, so the Print Screen
/// of the user on it was never seen and took its picture. A copy of the program — a throwaway data folder, the hook of the
/// keyboard answering only while this runs, in the mode «tell of, do not act» the whole time (a copy like this never does a
/// key) — gets keystrokes of F22, F23 and F24, keys no keyboard has and the only buttons of the copy: F24 the way osk.exe
/// sends it (it must come to the router, as a button, swallowed: Windows must not see it down); F24 with our tag (our own: it
/// must never come); F23, the button «Dictation (hold)», after a change of the settings (the mode must not fall, nothing may
/// begin); and F22, which is no button (it must pass on: the user types on the on-screen keyboard with such keys). Nothing is
/// sent unless the mode holds right then. The report goes to the file; the copy ends by itself.
/// </summary>
internal static class KeyboardProbe
{
    private const ushort F24 = 0x87;
    private const ushort F23 = 0x86;
    private const ushort F22 = 0x85;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    /// <summary>Does Windows count the key as held now? A keystroke the hook swallows never gets that far.</summary>
    private static bool IsDown(ushort vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    public static async Task<string> Run(AppContext ctx, KeyboardHook hook)
    {
        var lines = new List<string>();
        var failed = 0;
        void Check(bool held, string what, string detail = "")
        {
            if (!held)
                failed++;
            lines.Add((held ? "ok   " : "FAIL ") + what + (held || detail.Length == 0 ? "" : " — " + detail));
        }
        string Finish()
        {
            lines.Insert(0, $"keyboard probe: {lines.Count(line => line.StartsWith("ok"))} held, {failed} failed");
            return string.Join("\n", lines);
        }
        string State() => ctx.Coordinator.State.Kind.ToString();
        if (!hook.IsInstalled)
        {
            Check(false, "the copy installed the hook of the keyboard");
            return Finish();
        }
        var seen = new List<KeySeen>();
        void OnSeen(KeySeen key)
        {
            lock (seen)
                if (key.Vk is F24 or F23 or F22)     // the keys of the user, if they type while this runs, are not looked at
                    seen.Add(key);
        }
        string Seen()
        {
            lock (seen)
                return string.Join(" | ", seen.Select(k => $"{k.Vk:X2} injected={k.Injected} button={k.Button?.Keys ?? "-"}:{k.Button?.Action} swallowed={k.Swallowed} test={k.Test}"));
        }
        void ClearSeen()
        {
            lock (seen)
                seen.Clear();
        }

        // The buttons are written while the hook is still passive. The box «Проверять кнопки здесь» is left off on purpose: a
        // copy like this keeps the mode «tell of, do not act» whatever its settings say. The first form of this probe wrote the
        // settings in the middle of it, with the box off: the mode fell, a real dictation of the copy began, and its pill stood
        // on the user's screen for a moment (2026-12-19).
        ctx.Settings.Update(s =>
        {
            s.KeyboardButtons =
            [
                new KeyboardButton { Keys = KeyTrigger.Format(F24, 0), Action = MouseAction.Cancel },
                new KeyboardButton { Keys = KeyTrigger.Format(F23, 0), Action = MouseAction.DictateHold },
            ];
            s.ButtonTestMode = false;
        }, save: false, nameof(AppSettings.KeyboardButtons));
        await Task.Delay(300);                      // the program answers the change of the settings in its own turn

        var wasPassive = hook.Passive;
        hook.Seen += OnSeen;
        try
        {
            // Nothing is sent unless the mode holds right then: a key of dictation let through would begin a real dictation of
            // the copy — the microphone of the user, the window in front of the user.
            if (!hook.TestMode)
            {
                Check(false, "with the box of the page off, the copy is in the mode «tell of, do not act» — nothing was sent");
                return Finish();
            }
            hook.Passive = false;                   // only from here to the end: the hook of the copy answers for about three seconds

            // 1. A key the way the on-screen keyboard of Windows sends it: no tag of ours.
            KeyboardInput.SendUntagged(F24, false);
            await Task.Delay(300);                  // the hook answers when this thread takes messages again
            var f24Down = IsDown(F24);
            KeyboardInput.SendUntagged(F24, true);
            await Task.Delay(300);
            Check(seen.Count == 1 && seen[0] is { Injected: true, Swallowed: true, Test: true, Button: { Keys: "f24" } }
                    && !f24Down && ctx.Coordinator.State.Kind == DictationStateKind.Idle,
                "a key sent the way the on-screen keyboard of Windows sends it (no tag of ours) comes to the router as a button and is swallowed: Windows does not see it down, nothing is done",
                Seen() + $" | F24 down for Windows: {f24Down} | {State()}");

            // 2. A keystroke of the program's own, with its tag: it must never come to the router.
            ClearSeen();
            KeyboardInput.SendCombo([F24]);
            await Task.Delay(400);
            Check(seen.Count == 0, "a keystroke of the program's own — with its tag — never comes to the router (the keys of the program are no buttons)", Seen());

            // 3. The settings change while the hook answers — the page does so too: the mode must not fall.
            ctx.Settings.Update(s => s.ButtonTestMode = false, save: false, nameof(AppSettings.ButtonTestMode));
            await Task.Delay(300);                  // the program answers the change in its own turn
            ClearSeen();
            if (!hook.TestMode)
            {
                Check(false, "a change of the settings while the hook answers does not switch the mode off — nothing was sent");
            }
            else
            {
                KeyboardInput.SendUntagged(F23, false);
                await Task.Delay(300);
                KeyboardInput.SendUntagged(F23, true);
                await Task.Delay(300);
                Check(seen.Count == 1 && seen[0] is { Injected: true, Swallowed: true, Test: true, Button: { Keys: "f23", Action: MouseAction.DictateHold } }
                        && ctx.Coordinator.State.Kind == DictationStateKind.Idle,
                    "after a change of the settings, a key of dictation sent by a program is told of and swallowed, and no dictation begins", Seen() + " | " + State());
            }

            // 4. A key that is no button, sent by a program: the user types on the on-screen keyboard with such keys.
            ClearSeen();
            KeyboardInput.SendUntagged(F22, false);
            await Task.Delay(300);
            var f22Down = IsDown(F22);
            KeyboardInput.SendUntagged(F22, true);
            await Task.Delay(300);
            var f22Up = !IsDown(F22);
            Check(seen.Count == 1 && seen[0] is { Injected: true, Button: null, Swallowed: false, Test: false } && f22Down && f22Up,
                "a key that is no button, sent by a program, passes on: Windows sees it go down and up — the on-screen keyboard keeps typing in the window in front",
                Seen() + $" | F22 down for Windows: {f22Down}, up again: {f22Up}");
        }
        finally
        {
            hook.Passive = wasPassive;
            hook.Seen -= OnSeen;
        }
        return Finish();
    }
}
