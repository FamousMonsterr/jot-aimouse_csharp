using System.IO.Compression;
using System.IO.Pipes;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Diagnostics;
using System.Globalization;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AiMouseDictation.Core;
using AiMouseDictation.Core.Audio;
using AiMouseDictation.Core.Dictionary;
using AiMouseDictation.Core.Engines;
using AiMouseDictation.Core.Engines.Local;
using AiMouseDictation.Core.Engines.MicLink;
using AiMouseDictation.Core.Formatting;
using AiMouseDictation.Core.Hid;
using AiMouseDictation.Core.History;
using AiMouseDictation.Core.Input;
using AiMouseDictation.Core.Localization;
using AiMouseDictation.Core.Mouse;
using AiMouseDictation.Core.Pill;
using AiMouseDictation.Core.Platform;
using AiMouseDictation.Core.Sessions;
using AiMouseDictation.Core.Storage;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AiMouseDictation.Checks;

/// <summary>Console checks for the Core library: unit checks, a WAV replay through the real cloud,
/// and a hands-free probe on the real mouse. Usage: Checks [unit|wav <file> [--coordinator]|handsfree <sec>|dongle]</summary>
public static partial class Program
{
    private static int _failed, _passed;

    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var mode = args.Length > 0 ? args[0] : "unit";
        switch (mode)
        {
            case "driver":
                return DriverPackageCheck();
            case "vmic":
                return await VirtualMicAsync(args.Length > 1 ? int.Parse(args[1]) : 3);
            case "wav":
                return await ReplayWavAsync(args.Length > 1 ? args[1] : "", coordinator: args.Contains("--coordinator"));
            case "wav-parts":
                return await ReplayPartsAsync(args.Length > 1 ? args[1] : "",
                    args.Length > 2 && double.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var partsTail) ? partsTail : 0,
                    args.Contains("late"));
            case "local":
                return await LocalAsync(args[1], args[2], args[3], args[4], args.Skip(5).ToArray());
            case "tinyasr-unit":
                await TinyAsrUnitAsync();
                Console.WriteLine($"tinyasr unit: {_passed} passed, {_failed} failed");
                return _failed == 0 ? 0 : 1;
            case "tinyasr":
                return await TinyAsrAsync(args.Length > 1 ? args[1] : null);
            case "wav-cloud":
                return await CloudTraceAsync(args.Length > 1 ? args[1] : "",
                    args.Length > 2 && int.TryParse(args[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var runs) ? runs : 1,
                    args.Length > 3 && double.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var tailSilence) ? tailSilence : 0);
            case "handsfree":
                return await HandsFreeAsync(args.Length > 1 ? int.Parse(args[1]) : 4);
            case "dongle":
                return Dongle();
            case "hidpin":
                return await HidPinAsync();
            case "iopin":
                IoPin(demo: true);
                return IoPin(demo: false) ? 0 : 1;
            case "mic":
                return await MicrophoneAsync(args.Length > 1 ? int.Parse(args[1]) : 2);
            case "update-check":
                return await UpdateCheckAsync();
            case "update-download":
                return await UpdateDownloadAsync(args.Length > 1 ? args[1] : Path.GetTempPath());
            case "ping":
                return await PingAsync();
            case "lat":
                return await LatencyAsync(args.Length > 1 ? int.Parse(args[1]) : 60, args);
            case "insert":
                return await InsertAsync(args.Length > 1 ? args[1] : "Проверка посимвольного ввода 42");
            case "strings":
                return StringsCheck() ? 0 : 1;
            case "paste":
                return await PasteAsync(live: false);
            case "paste-live":
                return await PasteAsync(live: true);
            case "clipboard-watch":
                return ClipboardWatch(args.Length > 1 && int.TryParse(args[1], out var watchMs) ? watchMs : 3000);
            case "fullscreen":
                return await FullScreenAsync();
            case "pill-fullscreen":
                return await PillFullScreenAsync(args[1], args[2]);
            case "focus-restore":
                return await FocusRestoreAsync(args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "AiMouseDictation.exe"));
            case "pill-blind":
                return await PillBlindAsync(args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "AiMouseDictation.exe"));
            case "blind-live":
                return await BlindLiveAsync(args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "AiMouseDictation.exe"));
            case "blind-paste":
                return await BlindPasteAsync(args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "AiMouseDictation.exe"));
            case "creds":
                return CredentialCheck();
            case "clipboard-bitmap":
                return await ClipboardBitmapAsync();
            case "clipboard-put-bitmap":
                return PutBitmap(args.Length > 1 ? int.Parse(args[1]) : 8);
            case "pill-pop":
                return await PillPopAsync(args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "AiMouseDictation.exe"));
            case "pill-window":
                return await PillWindowAsync(args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "AiMouseDictation.exe"));
            case "pill-frames":
                return await PillFramesAsync(args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "AiMouseDictation.exe"),
                    args.Length > 2 ? args[2] : Path.Combine(Path.GetTempPath(), "aimouse-pill-frames"));
            case "pill-hint":
                return await PillHintAsync(args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "AiMouseDictation.exe"));
            case "local-flow":
                return await LocalFlowAsync(args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "AiMouseDictation.exe"));
            case "buttons-page":
                return await ButtonsPageAsync(args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "AiMouseDictation.exe"));
            case "keyboard":
                return await KeyboardProbeAsync(args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "AiMouseDictation.exe"));
            case "miclink-langs":
                return await MicLinkLanguagesAsync(args.Length > 1 ? args[1] : "", args.Length > 2 ? args[2].Split(',') : ["EN_US"]);
            default:
                if (args.Contains("en"))
                    _forcedLanguage = "en";                      // `unit en`: everything in English, as the CI sees it
                await UnitAsync();
                Check(IoPin(demo: false), "overlapped read: the report arrives in the buffer after the GC moved memory");
                Check(SingleInstanceCheck(), "single instance: a second copy is refused while the first holds the mutex");
                Check(StringsCheck(), "strings: every Russian text of the sources has its English, with the same holes, and nothing Russian is left outside Text");
                Check(VirtualMicUnit(), "virtual microphone: cables by name, key combinations, the audio ring, the settings");
                Check(PackageUnit(), "virtual microphone: the VB-CABLE package is the original one the program knows");
                Check(LeadingSpaceUnit(), "leading space: a space in front of dictated text only when the caret stands after other words");
                Check(BlindPasteUnit(), "paste without a check: all sixteen combinations of the four facts — only one allows it");
                Check(BlindPasteInsertionUnit(), "paste without a check: the insertion, the keystroke and the clipboard replaced by its own");
                Check(FullScreenUnit(), "full screen: only a frameless window over a whole monitor is full screen");
                Check(PillSpringUnit(), "pill spring: the sizes of the pill stay inside their range on late frames");
                Check(CredentialCheck() == 0, "credentials: a key is written to the Credential Manager, read back and deleted (a record of the check's own name)");
                Console.WriteLine($"unit checks: {_passed} passed, {_failed} failed" + (_forcedLanguage is null ? "" : " — in English"));
                return _failed == 0 ? 0 : 1;
        }
    }

    /// <summary>The «mouse as a microphone» parts that need no device: cables are found by their names, key
    /// combinations are read, the audio ring keeps its order and never overflows, the settings have their defaults.</summary>
    private static bool VirtualMicUnit()
    {
        var ok = true;
        void C(bool condition, string name)
        {
            if (!condition) ok = false;
            Check(condition, name);
        }
        AudioEndpoint E(string id, string name) => new(id, name);
        var render = new[]
        {
            E("r1", "Динамики (Steam Streaming Microphone)"), E("r2", "Динамики (Steam Streaming Speakers)"),
            E("r3", "4 - HISENSE (2- AMD High Definition Audio Device)"), E("r4", "CABLE Input (VB-Audio Virtual Cable)"),
            E("r5", "VB-CABLE A Input (VB-Audio Virtual Cable A)"),
        };
        var capture = new[]
        {
            E("c1", "Микрофон (Steam Streaming Microphone)"), E("c2", "CABLE Output (VB-Audio Virtual Cable)"),
            E("c3", "VB-CABLE A Output (VB-Audio Virtual Cable A)"), E("c4", "Микрофон (Realtek(R) Audio)"),
        };
        var cables = AudioEndpoints.Pair(render, capture);
        C(cables.Count == 3 && cables[0] is { Kind: VirtualCable.VbCable, Render.Id: "r4", Capture.Id: "c2" }, "cable: VB-CABLE is found by its names and comes first");
        C(cables.Count == 3 && cables[1] is { Kind: "VB-CABLE A", Render.Id: "r5", Capture.Id: "c3" }, "cable: a second VB cable pairs with its own output");
        C(cables.Count == 3 && cables[2] is { Kind: VirtualCable.SteamCable, Render.Id: "r1", Capture.Id: "c1" }, "cable: Steam Streaming Microphone pairs the render and the capture endpoint of one name");
        C(AudioEndpoints.Pair(render, [capture[0]]).Single().Kind == VirtualCable.SteamCable, "cable: an output without its input is no cable");
        C(AudioEndpoints.Pair([E("x", "Динамики (Realtek(R) Audio)")], [E("y", "Микрофон (Realtek(R) Audio)")]).Count == 0, "cable: ordinary devices are no cables");

        C(KeyCombo.Parse("ctrl+shift+m") is [0x11, 0x10, 0x4D], "keys: ctrl+shift+m");
        C(KeyCombo.Parse("Win + D") is [0x5B, 0x44] && KeyCombo.Parse("Alt+F4") is [0x12, 0x73] && KeyCombo.Parse("f5") is [0x74], "keys: Win + D, Alt+F4, f5");
        C(KeyCombo.Parse("ctrl") is null && KeyCombo.Parse("ctrl+banana") is null && KeyCombo.Parse("") is null && KeyCombo.Parse("a+b+c+d+e+f") is null, "keys: a modifier alone, an unknown word, nothing and more than five keys are refused");
        C(KeyCombo.Describe("ctrl+shift+m") == "Ctrl + Shift + M" && KeyCombo.Describe("banana") == "banana", "keys: described");

        // 0.1.27: the key of a button of the keyboard (any key; Print Screen among them)
        C(KeyTrigger.Parse("printscreen") is (0x2C, 0) && KeyTrigger.Parse("prtscn") is (0x2C, 0) && KeyTrigger.Parse("Print Screen") is null, "button key: printscreen (one word), not «Print Screen»");
        C(KeyTrigger.Parse("rctrl") is (0xA3, 0) && KeyTrigger.Parse("ctrl") is null && KeyTrigger.Parse("ctrl+alt") is null && KeyTrigger.Parse("win") is null, "button key: the right Ctrl alone is a button; only modifiers are no button");
        C(KeyTrigger.Parse("ctrl+alt+p") is (0x50, 6) && KeyTrigger.Parse("alt+ctrl+printscreen") is (0x2C, 6) && KeyTrigger.Parse("Ctrl + Shift + F9") is (0x78, 3), "button key: a key with modifiers, in any order and with any spaces");
        C(KeyTrigger.Parse("ctrl+ctrl+p") is null && KeyTrigger.Parse("p+q") is null && KeyTrigger.Parse("ctrl+rctrl") is null && KeyTrigger.Parse("") is null && KeyTrigger.Parse("banana") is null,
            "button key: a modifier twice, two keys, a side modifier with another modifier, nothing and an unknown word are refused");
        var roundTrip = true;
        var everyKey = Keys.All.Select(k => k.Vk).Concat(Enumerable.Range(0x41, 26).Select(v => (ushort)v)).Concat(Enumerable.Range(0x70, 24).Select(v => (ushort)v));
        foreach (var key in everyKey.Where(k => !Keys.IsChordModifier(k)))
        {
            for (ushort modifiers = 0; modifiers < 16; modifiers++)
            {
                if (Keys.IsModifier(key) && modifiers != 0)
                    continue;                          // a side modifier is a button alone
                roundTrip &= KeyTrigger.Parse(KeyTrigger.Format(key, modifiers)) is { } back && back.Key == key && back.Modifiers == modifiers;
            }
        }
        C(roundTrip, "button key: every key with every set of modifiers survives being written and read");
        C(KeyTrigger.Describe("printscreen") == "Print Screen" && KeyTrigger.Describe("ctrl+alt+p") == "Ctrl + Alt + P" && KeyTrigger.Describe("banana") == "banana"
          && KeyTrigger.Describe("left") == Text.T("Стрелка влево") && KeyTrigger.Describe("space") == Text.T("Пробел") && KeyTrigger.Describe("rctrl") == Text.T("Правый Ctrl")
          && KeyTrigger.Describe("ctrl+rctrl") == "ctrl+rctrl", "button key: named as it reads, in the language of the interface");
        C(KeyTrigger.Matches("printscreen", 0x2C, 0) && !KeyTrigger.Matches("printscreen", 0x2C, KeyTrigger.Ctrl) && !KeyTrigger.Matches("ctrl+p", 0x50, 0)
          && KeyTrigger.Matches("ctrl+p", 0x50, KeyTrigger.Ctrl) && !KeyTrigger.Matches("printscreen", 0x2D, 0) && !KeyTrigger.Matches("", 0x2C, 0), "button key: a key matches with exactly its modifiers held");
        C(KeyCombo.Parse("ctrl+;") is [0x11, 0xBA] && KeyCombo.Describe("ctrl+printscreen") == "Ctrl + Print Screen" && KeyCombo.Parse("ctrl+=") is [0x11, 0xBB], "keys: signs and Print Screen in a combination too");
        C(KeyTrigger.Format(0x50, KeyTrigger.Ctrl | KeyTrigger.Alt) == "ctrl+alt+p" && KeyTrigger.Format(0x2C, 0) == "printscreen" && KeyTrigger.Format(0x31, 0) == "1"
          && KeyTrigger.Format(0xA3, 0) == "rctrl" && KeyTrigger.Format(0x2C, KeyTrigger.Ctrl) == "ctrl+printscreen", "button key: kept in small letters, the modifiers in a fixed order (ctrl, alt, shift, win)");

        // a macro of the list of commands
        var macro = Macro.Parse("# a comment\r\nctrl+shift+m\r\n\r\nsleep 500\r\ntext: Привет\r\nopen notepad\r\nenter\r\n");
        C(macro.Problem is null && macro.Steps.Count == 5 && macro.Steps[0] is { Kind: MacroStepKind.Keys, Keys: [0x11, 0x10, 0x4D] } && macro.Steps[1] is { Kind: MacroStepKind.Pause, Milliseconds: 500 }
          && macro.Steps[2] is { Kind: MacroStepKind.Text, Text: "Привет" } && macro.Steps[3] is { Kind: MacroStepKind.Open, Text: "notepad" } && macro.Steps[4] is { Kind: MacroStepKind.Keys, Keys: [0x0D] },
            "macro: read step by step (keys, a pause, text, a program, Enter; comments and empty lines left out)");
        var bad = Macro.Parse("ctrl+shift+m\nbanana\n");
        C(bad.Steps is null && bad.Problem == "line" && bad.BadLine == 2 && Macro.Parse("sleep 70000").Problem == "line" && Macro.Parse("sleep soon").Problem == "line"
          && Macro.Parse("text").Problem == "line" && Macro.Parse("open ").Problem == "line" && Macro.Parse("").Steps is { Count: 0 }, "macro: a line that is not understood names its number; nothing is a macro without steps");
        C(Macro.Parse(string.Join("\n", Enumerable.Repeat("enter", Macro.MaxSteps + 1))).Problem == "many" && Macro.Parse(string.Join("\n", Enumerable.Repeat("enter", Macro.MaxSteps))).Steps is { Count: Macro.MaxSteps },
            "macro: more than fifty steps are refused, fifty are taken");
        var calls = new List<string>();
        var steps = new MacroStep[]
        {
            new(MacroStepKind.Keys, Keys: [0x11, 0x43]), new(MacroStepKind.Pause, Milliseconds: 100), new(MacroStepKind.Text, Text: "hi"), new(MacroStepKind.Open, Text: "x"),
        };
        var ran = Macro.RunAsync(steps, keys => { calls.Add("keys " + string.Join(",", keys)); return true; }, text => { calls.Add("text " + text); return true; },
            value => calls.Add("open " + value), ms => { calls.Add("pause " + ms); return Task.CompletedTask; }).GetAwaiter().GetResult();
        C(ran && string.Join(" | ", calls) == "keys 17,67 | pause 60 | pause 100 | text hi | pause 60 | open x | pause 60", "macro: the steps run one after another, with a pause after the keys, the text and the program");
        calls.Clear();
        ran = Macro.RunAsync(steps, keys => { calls.Add("keys"); return false; }, text => { calls.Add("text"); return true; }, value => calls.Add("open"), ms => { calls.Add("pause"); return Task.CompletedTask; }).GetAwaiter().GetResult();
        C(!ran && string.Join(" | ", calls) == "keys", "macro: a keystroke that could not be sent stops the macro, the steps after it do not run");

        // the grid of squares of the quick menu
        var standard = TileGrid.Place(Enumerable.Repeat((2, 1), 8).ToArray());
        C(standard.Count == 8 && standard.Select(p => (p.Column, p.Row, p.Width, p.Height)).SequenceEqual(new (int, int, int, int)[] { (0, 0, 2, 1), (2, 0, 2, 1), (4, 0, 2, 1), (6, 0, 2, 1), (0, 1, 2, 1), (2, 1, 2, 1), (4, 1, 2, 1), (6, 1, 2, 1) }),
            "grid: eight standard cells, four in a row");
        var around = TileGrid.Place([(2, 1), (4, 2), (2, 1), (2, 1), (2, 1)]);
        C(around.Count == 5 && around[1] == new TileGrid.Placement(2, 0, 4, 2) && around[2] == new TileGrid.Placement(6, 0, 2, 1) && around[3] == new TileGrid.Placement(0, 1, 2, 1) && around[4] == new TileGrid.Placement(6, 1, 2, 1),
            "grid: the cells after a big one take the free squares around it, in order");
        var clamped = TileGrid.Place([(9, 5), (0, 0), (1, 1)]);
        C(clamped.Count == 3 && clamped[0] == new TileGrid.Placement(0, 0, 8, 3) && clamped[1] == new TileGrid.Placement(0, 3, 1, 1) && clamped[2] == new TileGrid.Placement(1, 3, 1, 1), "grid: a size out of the bounds comes back into them (8x3 at most, 1x1 at least)");
        C(TileGrid.SizeOf(1) == 62 && TileGrid.SizeOf(2) == 132 && TileGrid.SizeOf(8) == 552 && TileGrid.Place([]).Count == 0 && TileGrid.Place(Enumerable.Repeat((1, 1), 60).ToArray()).Count == TileGrid.MaxCells,
            "grid: the sizes in the units of the menu; nothing and more than the menu holds");

        // the router of the keyboard: the buttons act and are swallowed, every other key passes
        {
            var clock = DateTimeOffset.UnixEpoch;
            var intents = new List<HotkeyIntent>();
            var grammar = new HotkeyProcessor(() => clock, (_, _) => { }, () => false);
            grammar.Intent += intents.Add;
            var buttons = new List<KeyboardButton>
            {
                new() { Keys = "printscreen", Action = MouseAction.DictateHold },
                new() { Keys = "f9", Action = MouseAction.PasteLast },
                new() { Keys = "ctrl+alt+p", Action = MouseAction.Command },
                new() { Keys = "x", Action = MouseAction.Disabled },
                new() { Keys = "rctrl", Action = MouseAction.DictateRussian },
            };
            ushort held = 0;
            var performed = new List<string>();
            var state = new DictationState(DictationStateKind.Idle);
            var cancels = 0;
            var router = new KeyboardRouter(grammar, () => buttons, () => held, b => performed.Add(b.Keys), () => state, _ => cancels++);
            C(router.OnKey(false, 0x2C) && intents.SequenceEqual([HotkeyIntent.Begin]), "keyboard: Print Screen is a button of dictation and is swallowed");
            C(router.OnKey(false, 0x2C) && intents.Count == 1, "keyboard: the key repeating while it is held begins nothing a second time");
            clock += TimeSpan.FromSeconds(1);
            C(router.OnKey(true, 0x2C) && intents.SequenceEqual([HotkeyIntent.Begin, HotkeyIntent.Finalize]), "keyboard: Print Screen let go — the dictation is finished");
            intents.Clear();
            C(router.OnKey(false, 0x78) && performed.SequenceEqual(["f9"]), "keyboard: a button of another work does it when the key goes down");
            C(router.OnKey(false, 0x78) && router.OnKey(true, 0x78) && performed.Count == 1, "keyboard: the repeat and the release of that key change nothing and are swallowed");
            C(!router.OnKey(false, 0x50) && performed.Count == 1, "keyboard: P without its modifiers is no button and passes on");
            held = KeyTrigger.Ctrl | KeyTrigger.Alt;
            C(router.OnKey(false, 0x50) && performed.SequenceEqual(["f9", "ctrl+alt+p"]) && router.OnKey(true, 0x50), "keyboard: Ctrl + Alt + P is the button and is swallowed with its release");
            held = 0;
            C(!router.OnKey(false, 0x58), "keyboard: a button set to «nothing» passes on");
            held = KeyTrigger.Ctrl;                          // the system may already count the key itself as held
            C(router.OnKey(false, 0xA3) && performed.SequenceEqual(["f9", "ctrl+alt+p", "rctrl"]) && router.OnKey(true, 0xA3), "keyboard: the right Ctrl alone is a button — with the work of another language it is done once, on the press, with or without the system counting it as held");
            intents.Clear();
            held = 0;
            C(!router.OnKey(false, 0x1B) && cancels == 0, "keyboard: Esc with no dictation cancels nothing and passes on");
            state = new DictationState(DictationStateKind.Recording);
            C(!router.OnKey(false, 0x1B) && cancels == 1, "keyboard: Esc cancels a dictation begun with the mouse and passes on");
            state = new DictationState(DictationStateKind.Idle);
            C(router.OnKey(false, 0x2C), "keyboard: Print Screen held again");
            C(router.OnKey(false, 0x20) && grammar.CurrentPhase == HotkeyProcessor.Phase.Locked, "keyboard: Space while the key is held locks the hands-free mode");
            C(!router.OnKey(true, 0x2C), "keyboard: the key let go while locked passes its release on");
            C(router.OnKey(false, 0x2C) && intents[^1] == HotkeyIntent.Finalize && router.OnKey(true, 0x2C), "keyboard: the key pressed once more ends the locked dictation");
            // the page waits for a key: the next key is given to it and swallowed — Print Screen takes no picture
            (ushort, ushort)? got = null;
            router.Captured = (vk, modifiers, _) => { got = (vk, modifiers); return true; };
            C(router.OnKey(false, 0x2C) && got == (0x2C, 0) && router.Captured is null && router.OnKey(true, 0x2C), "keyboard: a page waiting for a key gets Print Screen; the screen is not taken");
            intents.Clear();
            got = null;
            router.Captured = (vk, modifiers, _) => { got = (vk, modifiers); return true; };
            C(router.OnKey(false, 0xA2) && got is null && router.OnKey(false, 0x50) && got == (0x50, KeyTrigger.Ctrl) && router.Captured is null, "keyboard: a page waiting gets the key with the modifiers pressed since");
            C(router.OnKey(true, 0xA2) && intents.Count == 0 && performed.Count == 3, "keyboard: the modifier let go after the key was taken comes up without reaching the program and is nobody's button");
            got = null;
            router.Captured = (vk, modifiers, _) => { got = (vk, modifiers); return true; };
            C(router.OnKey(false, 0xA3) && got is null && router.OnKey(true, 0xA3) && got == (0xA3, 0) && router.Captured is null, "keyboard: a modifier pressed alone and let go is the key the page gets");
            got = null;
            router.Captured = (vk, modifiers, _) => { got = (vk, modifiers); return true; };
            router.OnKey(false, 0xA2);                       // Ctrl pressed on the watch, and the page stops waiting before any key
            got = null;
            router.Captured = (vk, modifiers, _) => { got = (vk, modifiers); return true; };
            C(router.OnKey(false, 0x50) && got == (0x50, 0), "keyboard: a new wait does not remember the modifiers of the one before");
            C(router.OnKey(true, 0x50) && router.OnKey(true, 0xA2), "keyboard: what went down on the watch of a page comes up without reaching the program");
            C(intents.Count == 0, "keyboard: nothing was begun while a page waited");

        // a key a program sent (the on-screen keyboard of Windows), the mode «tell of, do not act» of the page, and what the page is told
        router.Captured = null;
        var told = new List<KeySeen>();
        router.Seen += told.Add;
        performed.Clear();
        told.Clear();
        C(router.OnKey(false, 0x78, injected: true) && performed.SequenceEqual(["f9"]) && router.OnKey(true, 0x78, true), "keyboard: a key a program sent (the on-screen keyboard) is a key like any other — the button is done");
        router.TestMode = true;
        C(router.OnKey(false, 0x2C, injected: true) && performed.Count == 1 && grammar.CurrentPhase == HotkeyProcessor.Phase.Idle && router.OnKey(true, 0x2C, true), "keyboard: while the page tests the buttons, a key of dictation is swallowed and begins nothing");
        router.TestMode = false;
        C(told.Count == 2 && told[0] is { Injected: true, Button: { Keys: "f9" }, Swallowed: true, Test: false } && told[1] is { Injected: true, Button: { Keys: "printscreen" }, Swallowed: true, Test: true },
            "keyboard: the page is told of every key that went down — the key, who sent it, the button and whether it is swallowed");
        told.Clear();
        C(!router.OnKey(false, 0x51) && told is [{ Injected: false, Button: null, Swallowed: false, Test: false }] && !router.OnKey(false, 0x51) && told.Count == 1, "keyboard: a key that is no button is told of too — once, though it repeats — and passes on");
        told.Clear();
        router.TestMode = true;
        C(!router.OnKey(false, 0x77, injected: true) && !performed.Contains("f8") && !router.OnKey(true, 0x77, true) && told is [{ Injected: true, Button: null, Swallowed: false, Test: false }], "keyboard: a key that is no button passes on while the page tests the buttons too — the page keeps its fields");
        router.TestMode = false;
        router.Seen -= told.Add;
        }

        // what a button of the menu is named by, and that «Своя команда» is no dictation
        C(SettingsStore.Slot(MouseKey.Primary, MouseGesture.HoldDown) == "PrimaryHold" && SettingsStore.Slot(MouseKey.Secondary, MouseGesture.DoubleClick) == "SecondaryDoubleClick"
          && SettingsStore.Slot(MouseKey.Primary, MouseGesture.HoldUp) == "PrimaryHold" && SettingsStore.Slot(MouseKey.Keyboard, MouseGesture.Click) == "", "buttons: every button of the mouse has its name in the table of commands");
        C(!MouseAction.Command.IsDictation() && QuickCommandKind.Macro.Description() == "Макрос — шаги по строкам", "buttons: «Своя команда» is no dictation; the macro is a kind of command");
        var twoCommands = new List<QuickCommand> { new() { Id = "a", Kind = QuickCommandKind.Keys, Value = "ctrl+m" }, new() { Id = "b", Kind = QuickCommandKind.Open, Label = "Блокнот" } };
        C(QuickCells.Candidates(twoCommands).Count == 10 && QuickCells.Candidates(twoCommands)[7].Item == QuickCells.Screenshot && QuickCells.Candidates(twoCommands)[8].Item == "cmd:a" && QuickCells.Candidates(twoCommands)[9].Name == "Блокнот"
          && QuickCells.CommandName(twoCommands[0]) == Text.T("Нажать клавиши"), "menu: the standard cells and the commands of the list are what a cell can do");
        C(QuickCells.CellName(new QuickCell { Item = "cmd:a" }, twoCommands) == Text.T("Нажать клавиши") && QuickCells.CellName(new QuickCell { Item = "cmd:b" }, twoCommands) == "Блокнот"
          && QuickCells.CellName(new QuickCell { Item = QuickCells.History }, twoCommands) == Text.T("История") && QuickCells.CellName(new QuickCell { Item = QuickCells.History, Label = "Журнал" }, twoCommands) == "Журнал"
          && QuickCells.CellName(new QuickCell { Item = "cmd:gone" }, twoCommands) == Text.T("Своя команда"), "menu: a cell is named by its own name, else by what it does");

        // the settings of 0.1.26 and before: one hot key and one own cell, no lists
        var oldFile = Path.Combine(Path.GetTempPath(), "aimouse-checks-settings-old-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(oldFile, """{"keyboardHotkeyEnabled":true,"hotkeyKey":3,"customCommand":{"kind":1,"label":"Мой текст","value":"Привет"},"buttons":{"secondaryClick":5}}""");
        var upgraded = new SettingsStore(oldFile);
        C(upgraded.Value.KeyboardButtons is [{ Keys: "scrolllock", Action: MouseAction.DictateHold }] && upgraded.Value.Commands is [{ Id: "custom", Kind: QuickCommandKind.Text, Label: "Мой текст", Value: "Привет" }]
          && upgraded.Value.MenuCells is { Count: 8 } && upgraded.Value.MenuCells[7].Item == "cmd:custom" && upgraded.Value.MenuCells[0].Item == QuickCells.MouseMic && upgraded.Value.MenuCells[0].Width == 2
          && upgraded.Value.MenuCells[0].Height == 1 && upgraded.Value.Buttons.SecondaryClick == MouseAction.PressEnter,
            "settings: the hot key, the own cell and the buttons of the old versions become the lists");
        upgraded.Save();
        var upgradedAgain = new SettingsStore(oldFile);
        C(upgradedAgain.Value.MenuCells is { Count: 8 } && upgradedAgain.Value.Commands is { Count: 1 } && upgradedAgain.Value.Commands[0].Id == "custom" && upgradedAgain.Value.KeyboardButtons is { Count: 1 },
            "settings: the lists are kept as they are — not made a second time");
        upgradedAgain.Value.MenuCells!.Clear();
        upgradedAgain.Save();
        C(new SettingsStore(oldFile).Value.MenuCells is { Count: 0 } && new SettingsStore(oldFile).Value.Commands is { Count: 1 }, "settings: a menu emptied by the user stays empty");
        File.Delete(oldFile);
        File.WriteAllText(oldFile, """{"hotkeyKey":2}""");
        C(new SettingsStore(oldFile).Value.KeyboardButtons is { Count: 0 } && new SettingsStore(oldFile).Value.MenuCells is { Count: 7 } && new SettingsStore(oldFile).Value.Commands is { Count: 0 },
            "settings: the old versions with no hot key and no own cell get the seven standard cells and empty lists");

        // the screenshot (0.1.29): a work of its own, a cell the menu can be given, and the click on the pill that stays a click
        C(Enum.GetValues<MouseAction>() is { Length: var workCount } && workCount > 1 && Enum.GetValues<MouseAction>()[^1] == MouseAction.Screenshot && !MouseAction.Screenshot.IsDictation()
          && QuickCells.ItemName(QuickCells.Screenshot) == Text.T("Снимок экрана")
          && QuickCells.Candidates([]).Skip(QuickCells.Standard.Length).First() == (QuickCells.Screenshot, Text.T("Снимок экрана"))
          && !QuickCells.StandardCells().Any(c => c.Item == QuickCells.Screenshot),
            "quick menu: Screenshot is a cell that can be added and is not in the menu at first; the work is the last of the list and no dictation");
        var shots = 0;
        var shotsHandler = new AiMouseDictation.Core.Mouse.MouseActionHandler(coordinator: null!, insertion: null!, quickPaste: null, screenshot: () => shots++);
        shotsHandler.Handle(MouseKey.Primary, MouseAction.Screenshot, MouseGesture.Click);
        shotsHandler.Handle(MouseKey.Secondary, MouseAction.Screenshot, MouseGesture.HoldDown);
        shotsHandler.Handle(MouseKey.Secondary, MouseAction.Screenshot, MouseGesture.HoldUp);
        C(shots == 2, "screenshot: done on a click and on the start of a hold, not on the end of it");
        C(!AiMouseDictation.Core.Pill.PillClick.Moved(5, 2, 3, 3, 4, 4) && !AiMouseDictation.Core.Pill.PillClick.Moved(17, 0, 3, 3, 4, 4)
          && AiMouseDictation.Core.Pill.PillClick.Moved(18, 0, 3, 3, 4, 4) && !AiMouseDictation.Core.Pill.PillClick.Moved(5, 0, 1, 1, 4, 4)
          && AiMouseDictation.Core.Pill.PillClick.Moved(6, 0, 1, 1, 4, 4) && AiMouseDictation.Core.Pill.PillClick.Moved(0, -19, 3, 3, 4, 4),
            "pill: a press stays a click while the pointer keeps within 6 DIPs — counted in the pixels of the screen, whatever the scale (at 300 % three of four presses of the user on Stop were taken for a drag)");
        C(AiMouseDictation.Core.Storage.ProbeCopy.IsQuiet(["app.exe", "--shots", "--buttons-probe", "out.txt"]) && AiMouseDictation.Core.Storage.ProbeCopy.IsQuiet(["app.exe", "--demo-quickmenu"])
          && !AiMouseDictation.Core.Storage.ProbeCopy.IsQuiet(["app.exe"]),
            "probe copy: a copy of the checks or of the pictures shows no error box; the working copy shows one");
        File.Delete(oldFile);
        var listFile = Path.Combine(Path.GetTempPath(), "aimouse-checks-settings-lists-" + Guid.NewGuid().ToString("N") + ".json");
        var listStore = new SettingsStore(listFile);
        listStore.Value.KeyboardButtons = [new KeyboardButton { Keys = "ctrl+alt+p", Action = MouseAction.Command, CommandId = "c1" }];
        listStore.Value.Commands = [new QuickCommand { Id = "c1", Kind = QuickCommandKind.Macro, Value = "enter\nsleep 100" }];
        listStore.Value.MenuCells = [new QuickCell { Item = "cmd:c1", Width = 4, Height = 2, Label = "Свой" }];
        listStore.Value.ButtonCommands["PrimaryHold"] = "c1";
        listStore.Save();
        var listBack = new SettingsStore(listFile).Value;
        C(listBack.KeyboardButtons is [{ Keys: "ctrl+alt+p", Action: MouseAction.Command, CommandId: "c1" }] && listBack.Commands is [{ Id: "c1", Kind: QuickCommandKind.Macro, Value: "enter\nsleep 100" }]
          && listBack.MenuCells is [{ Item: "cmd:c1", Width: 4, Height: 2, Label: "Свой" }] && listBack.ButtonCommands.TryGetValue("PrimaryHold", out var ofHold) && ofHold == "c1",
            "settings: the buttons of the keyboard, the commands, the cells and the table of commands round trip");
        File.Delete(listFile);

        var ring = new PcmRing(8);
        C(ring.Write([1, 2, 3, 4]) == 0 && ring.Count == 4, "ring: written");
        Span<byte> seen = stackalloc byte[16];
        C(ring.Read(seen[..3]) == 3 && seen[0] == 1 && seen[1] == 2 && seen[2] == 3 && ring.Count == 1, "ring: a partial read keeps the order");
        C(ring.Write([5, 6, 7, 8, 9, 10, 11, 12, 13]) == 1 && ring.Count == 8, "ring: more than fits drops the oldest and keeps the newest");
        C(ring.Read(seen) == 8 && seen[..8].SequenceEqual(new byte[] { 6, 7, 8, 9, 10, 11, 12, 13 }) && ring.Count == 0, "ring: what is left comes out in order");
        for (var round = 0; round < 6; round++)
        {
            Span<byte> data = stackalloc byte[6];
            for (var i = 0; i < 6; i++) data[i] = (byte)(round * 6 + i + 1);
            ring.Write(data);
            var got = ring.Read(seen[..6]);
            if (got != 6 || !seen[..6].SequenceEqual(data))
            {
                C(false, "ring: writes and reads across the end of the buffer keep the order");
                break;
            }
            if (round == 5)
                C(true, "ring: writes and reads across the end of the buffer keep the order");
        }

        var settings = new AppSettings { CustomCommand = new QuickCommand { Kind = QuickCommandKind.Keys, Label = "Тест", Value = "ctrl+alt+t" } };
        var file = Path.Combine(Path.GetTempPath(), "aimouse-checks-settings-" + Guid.NewGuid().ToString("N") + ".json");
        var store = new SettingsStore(file);
        store.Value.CustomCommand = settings.CustomCommand;
        store.Save();
        var reloaded = new SettingsStore(file);
        C(reloaded.Value.CustomCommand is { Kind: QuickCommandKind.Keys, Label: "Тест", Value: "ctrl+alt+t" } && !store.Value.MouseMicForApps && store.Value.MouseMicForAppsDefault && store.Value.MouseMicForAppsPauseIdle && store.Value.MouseMicPreviousCapture is null, "settings: the custom command round trip, the microphone for apps off by default (experimental)");
        File.Delete(file);
        return ok;
    }

    /// <summary>A file of the repository this build was made from (the folder with AiMouseDictation.slnx), or null.</summary>
    private static string? RepoFile(string relative)
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "AiMouseDictation.slnx")))
            root = Path.GetDirectoryName(root);
        var path = root is null ? null : Path.Combine(root, relative);
        return path is not null && File.Exists(path) ? path : null;
    }

    /// <summary>The package of the virtual microphone as it lies in the repository must be the one the program knows:
    /// the SHA-256 written in the program is the hash of the zip (a mistyped constant made the installation button
    /// do nothing in 0.1.13), the INF names the service the program looks for, the setup is inside.</summary>
    private static bool PackageUnit()
    {
        var ok = true;
        void C(bool condition, string name)
        {
            if (!condition) ok = false;
            Check(condition, name);
        }
        var path = RepoFile(Path.Combine("third_party", "VBCABLE", VirtualMicPackage.Package));
        if (path is null)
        {
            C(false, "package: third_party/VBCABLE with the VB-CABLE zip is found next to the sources");
            return ok;
        }
        var written = VirtualMicPackage.PackageSha256;
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        C(written.Length == 64 && hash.Equals(written, StringComparison.OrdinalIgnoreCase), "package: the SHA-256 written in the program is the hash of the VB-CABLE zip of the repository");
        using (var zip = ZipFile.OpenRead(path))
        {
            var setup = zip.GetEntry(VirtualMicPackage.Setup);
            C(setup is { Length: > 100_000 }, "package: the setup of the vendor is inside the zip");
            var inf = zip.GetEntry(VirtualMicPackage.Inf);
            C(inf is not null, "package: the INF of the x64 driver is inside the zip");
            if (inf is not null)
            {
                using var text = inf.Open();
                C(VirtualMicPackage.ServiceOfInf(text) == VirtualMicPackage.Service, "package: the driver service the program looks for is the one the INF names");
            }
        }
        return ok;
    }

    /// <summary>The package of the virtual microphone prepared for real, the way the program does it before an
    /// installation: unpacked into a throwaway folder, the hash and the author's signature checked; a damaged copy
    /// is refused. Nothing is installed. Usage: Checks driver</summary>
    private static int DriverPackageCheck()
    {
        var path = RepoFile(Path.Combine("third_party", "VBCABLE", VirtualMicPackage.Package));
        if (path is null)
        {
            Console.WriteLine("third_party/VBCABLE is not found next to the sources");
            return 2;
        }
        var root = Path.Combine(Path.GetTempPath(), "aimouse-checks-driver-" + Guid.NewGuid().ToString("N")[..8]);
        var ok = true;
        try
        {
            Directory.CreateDirectory(root);
            using (var source = File.OpenRead(path))
                VirtualMicPackage.Prepare(root, source);
            var setup = Path.Combine(VirtualMicPackage.Folder(root), VirtualMicPackage.Setup);
            ok &= File.Exists(setup);
            Console.WriteLine($"package: {path}");
            Console.WriteLine($"sha256: {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))}");
            Console.WriteLine($"setup: {setup} ({new FileInfo(setup).Length} bytes); files in the folder: {Directory.GetFiles(VirtualMicPackage.Folder(root)).Length}");
            var signed = VirtualMicPackage.SignedByAuthor(setup, out var subject);
            Console.WriteLine($"signature: {(signed ? "the author's" : "NOT the author's")} — {subject}");
            ok &= signed;
            using (var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(setup)))
            {
                using var chain = new X509Chain();
                var trusted = chain.Build(certificate);
                Console.WriteLine($"certificate: issued by {certificate.Issuer}; valid {certificate.NotBefore:yyyy-MM-dd} — {certificate.NotAfter:yyyy-MM-dd}; thumbprint {certificate.Thumbprint}");
                // Information only: this chain is built today without the signature's timestamp; Windows itself counts
                // the timestamp (`Get-AuthenticodeSignature` says whether the signature is valid).
                Console.WriteLine($"the signer's certificate alone chains to a trusted root today: {trusted}{(trusted ? "" : " (" + string.Join(", ", chain.ChainStatus.Select(c => c.StatusInformation.Trim())) + ")")}");
            }
            // The prepared folder is used as it is: only the signature is looked at again.
            VirtualMicPackage.Prepare(root);
            Console.WriteLine("second preparation: the folder is ready, the signature is checked again — ok");

            // A damaged package (one byte of the zip changed) must be refused and leave nothing behind.
            var bytes = File.ReadAllBytes(path);
            bytes[bytes.Length / 2] ^= 0x5A;
            using var damaged = new MemoryStream(bytes);
            var fresh = root + "-fresh";                        // a folder where nothing was prepared yet
            var refused = false;
            try { VirtualMicPackage.Prepare(fresh, damaged); }
            catch (InvalidDataException e) { refused = true; Console.WriteLine("damaged package: refused — " + e.Message); }
            var leftBehind = File.Exists(Path.Combine(fresh, "driver", VirtualMicPackage.Package)) || Directory.Exists(VirtualMicPackage.Folder(fresh));
            Console.WriteLine($"damaged package leaves no zip behind: {!leftBehind}");
            ok &= refused && !leftBehind;
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
        Console.WriteLine(ok ? "driver package: ok" : "driver package: FAILED");
        return ok ? 0 : 1;
    }

    /// <summary>The real path of the «mouse as a microphone» mode without a mouse: a tone (on, off, on) goes through
    /// <see cref="CableWriter"/> into the virtual cable of this computer, pushed in frames of 114 samples as the mouse
    /// does, and a recorder listens on the microphone of the cable. Usage: Checks vmic [seconds of one tone].</summary>
    private static async Task<int> VirtualMicAsync(int toneSeconds)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.WriteLine("Windows only");
            return 2;
        }
        var cable = AudioEndpoints.FindCable();
        if (cable is null)
        {
            Console.WriteLine("no virtual cable on this computer (VB-CABLE is not installed, Steam's is not there)");
            return 2;
        }
        Console.WriteLine($"cable: {cable.Kind}; play into «{cable.Render.Name}», record from «{cable.MicrophoneName}»");
        using var enumerator = new MMDeviceEnumerator();
        using var microphone = enumerator.GetDevice(cable.Capture.Id);
        using var capture = new WasapiCapture(microphone);
        var recorded = new MemoryStream();
        capture.DataAvailable += (_, e) => recorded.Write(e.Buffer, 0, e.BytesRecorded);
        capture.StartRecording();
        await Task.Delay(400);
        using var writer = new CableWriter(cable.Render.Id);
        string? failure = null;
        writer.Failed += message => failure = message;
        var started = Stopwatch.StartNew();
        writer.Start();
        var phase = 0.0;
        long total = 0;
        var length = Math.Max(2, toneSeconds);
        // a 440 Hz tone for `length` seconds, silence for one second, the tone again — pushed as the mouse delivers
        // two frames of 114 samples every seventh of a hundred milliseconds
        while (total < 16000L * (2 * length + 1) + 1600)
        {
            for (var frame = 0; frame < 2; frame++)
            {
                var samples = new short[114];
                for (var i = 0; i < samples.Length; i++)
                {
                    var t = total / 16000.0;
                    var on = t < length || (t >= length + 1 && t < 2 * length + 1);
                    samples[i] = (short)((on ? Math.Sin(2 * Math.PI * phase) * 0.5 : 0) * 32767);
                    phase += 440.0 / 16000.0;
                    if (phase >= 1) phase -= 1;
                    total++;
                }
                writer.Push(samples);
            }
            var wait = total / 16000.0 - started.Elapsed.TotalSeconds;
            if (wait > 0)
                await Task.Delay(TimeSpan.FromMilliseconds(wait));
        }
        await Task.Delay(500);
        capture.StopRecording();
        await Task.Delay(300);
        var wrote = writer.FramesWritten;
        var underruns = writer.Underruns;
        var dropped = writer.DroppedBytes;
        writer.Stop();
        Console.WriteLine($"writer: {wrote} frames ({wrote / 16000.0:0.00} s) in {started.Elapsed.TotalSeconds:0.00} s, underruns {underruns}, dropped {dropped} B, failure: {failure ?? "none"}");
        Console.WriteLine($"recorder: {capture.WaveFormat}");
        var format = capture.WaveFormat;
        var bytes = recorded.ToArray();
        var frameSize = Math.Max(1, format.Channels * format.BitsPerSample / 8);
        var window = 50;          // milliseconds per loudness value
        var windowBytes = (int)((long)format.SampleRate * window / 1000 * frameSize);
        var loudness = new List<double>();
        for (var at = 0; at + windowBytes <= bytes.Length; at += windowBytes)
        {
            double sum = 0;
            var count = 0;
            for (var i = at; i < at + windowBytes; i += frameSize)
            {
                var v = format.Encoding == WaveFormatEncoding.IeeeFloat ? BitConverter.ToSingle(bytes, i) : BitConverter.ToInt16(bytes, i) / 32768.0;
                sum += v * v;
                count++;
            }
            loudness.Add(Math.Sqrt(sum / Math.Max(1, count)));
        }
        var loud = loudness.Select((rms, i) => rms > 0.05 ? i : -1).Where(i => i >= 0).ToList();
        if (loud.Count == 0)
        {
            Console.WriteLine($"FAIL nothing came out of the microphone of the cable (peak loudness {loudness.DefaultIfEmpty(0).Max():F4})");
            return 1;
        }
        var first = loud[0];
        var last = loud[^1];
        var quietInside = Enumerable.Range(first, last - first + 1).Count(i => loudness[i] <= 0.05);
        var loudWindows = loud.Count;
        Console.WriteLine($"microphone of the cable: loud from {first * window} ms to {last * window} ms, {loudWindows} loud windows of {loudness.Count}, {quietInside} quiet windows inside (the pause)");
        var expectedLoud = (int)Math.Round(2.0 * length * 1000 / window);
        var ok = failure is null && quietInside >= (int)(800 / window) && Math.Abs(loudWindows - expectedLoud) <= 12 && loudness.Max() is > 0.2 and < 0.8;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} vmic: tone, a second of silence, tone again come out of «{cable.MicrophoneName}»");
        return ok ? 0 : 1;
    }

    private static void Check(bool ok, string name)
    {
        if (ok) _passed++; else _failed++;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}");
    }

    // ---------------------------------------------------------------- unit

    /// <summary>The language the unit checks are made to run in ("en" by `unit en`); null — as in Windows.</summary>
    private static string? _forcedLanguage;

    private static async Task UnitAsync()
    {
        if (_forcedLanguage is { } forced)
            Text.Initialize(forced);
        var fin = "Сегодня я встал рано, потому что у меня было много дел. Сначала я сделал зарядку и позавтракал, Потом проверил и ответил на несколько писем. После обеда. Я поехал в магазин за продуктами и купил хлеб, молоко, овощи, вечером, мы с друзьями гуляли в парке разговаривали о работе и планах на выходные. Когда я вернулся домой. Я поужинал прочитал книгу. И лёг спать довольно поздно утром следующего дня мне.";
        var last = "Рано вставать. Я решил, что в выходные обязательно высплюсь, как следует.";
        string A(params string[] parts) => TranscriptAssembly.Assemble(parts);
        Check(A(fin, last) == fin + " " + last, "assembly: pause split FIN + LAST");
        Check(A(last) == last, "assembly: only LAST");
        Check(A("") == "", "assembly: nothing");
        Check(A("проверка распознавание русский", "проверка распознавание русской речи через микрофон мыши") == "проверка распознавание русской речи через микрофон мыши", "assembly: draft then final");
        Check(A(fin, fin) == fin, "assembly: LAST repeats FIN");
        Check(A("Сегодня я встал рано", fin + " " + last) == fin + " " + last, "assembly: LAST is the whole text");
        Check(A("Первый кусок речи.", "Второй кусок.", "Хвост фразы") == "Первый кусок речи. Второй кусок. Хвост фразы", "assembly: three parts");
        Check(A("Первый кусок речи.", "Второй куск", "Второй кусок речи целиком.") == "Первый кусок речи. Второй кусок речи целиком.", "assembly: draft of part 2");
        Check(A("Да.", "Даже не знаю, что сказать") == "Да. Даже не знаю, что сказать", "assembly: short remark stays");
        Check(A("Да.", "Да, я согласен с этим") == "Да, я согласен с этим", "assembly: short remark continued");
        Check(A("Привет мир", "Привет, мир!") == "Привет, мир!", "assembly: punctuation/case draft");

        // the end of a stream to the MicLink cloud
        var silentCloud = new TaskCompletionSource().Task;                 // a reader that never completes: the cloud says nothing more
        var grace = TimeSpan.FromMilliseconds(250);
        var waited = await MicLinkFinish.WaitAsync(silentCloud, () => true, TimeSpan.FromSeconds(3), grace, CancellationToken.None);
        Check(waited >= grace && waited < TimeSpan.FromMilliseconds(1300), $"miclink finish: nothing left to finalize and a silent cloud — the grace, not the deadline ({waited.TotalMilliseconds:0} ms)");
        waited = await MicLinkFinish.WaitAsync(silentCloud, () => false, TimeSpan.FromMilliseconds(450), grace, CancellationToken.None);
        Check(waited >= TimeSpan.FromMilliseconds(450) && waited < TimeSpan.FromMilliseconds(1200), $"miclink finish: words still waiting and a silent cloud — the whole deadline ({waited.TotalMilliseconds:0} ms)");
        waited = await MicLinkFinish.WaitAsync(Task.Delay(80), () => false, TimeSpan.FromSeconds(3), grace, CancellationToken.None);
        // The delay starts a moment before the wait is measured, so the measured wait may be a fraction of a millisecond under 80
        // (the build server failed on that hair on 2026-12-18): the lower bound leaves that room. The point is «at once, not the deadline».
        Check(waited >= TimeSpan.FromMilliseconds(60) && waited < TimeSpan.FromMilliseconds(900), $"miclink finish: the final message ends the wait at once ({waited.TotalMilliseconds:0} ms)");
        var settledLater = false;
        _ = Task.Delay(150).ContinueWith(_ => settledLater = true, CancellationToken.None);
        waited = await MicLinkFinish.WaitAsync(silentCloud, () => settledLater, TimeSpan.FromSeconds(3), grace, CancellationToken.None);
        Check(waited >= TimeSpan.FromMilliseconds(400) && waited < TimeSpan.FromMilliseconds(1500), $"miclink finish: the last words become a finished part during the wait ({waited.TotalMilliseconds:0} ms)");
        const string piece = "Кот, который называется речи.";
        Check(MicLinkFinish.Compose([], "", "привет мир", true, cloudQuiet: true) == ("привет мир", true), "miclink finish: no final message — the guess goes in instead of losing the words");
        Check(MicLinkFinish.Compose([piece], "", "Ну актуальность", true, cloudQuiet: true) == (piece + " Ну актуальность", true), "miclink finish: no final message — the guess follows the finished parts");
        Check(MicLinkFinish.Compose([piece], "", "", false, cloudQuiet: true) == (piece, false), "miclink finish: finished parts only, nothing is added");
        Check(MicLinkFinish.Compose([piece], "Языка.", "Язык", true, cloudQuiet: true) == (piece + " Языка.", false), "miclink finish: the final message wins over the guess");
        Check(MicLinkFinish.Compose([], "Целая фраза.", "Целая фраз", true, cloudQuiet: true) == ("Целая фраза.", false), "miclink finish: the final message of a single piece");
        Check(MicLinkFinish.Compose([], "", "половина фразы", true, cloudQuiet: false) == ("", false), "miclink finish: a broken stream is not completed from the guess (the recording goes to the retry queue)");
        Check(MicLinkFinish.Compose([], "", "", false, cloudQuiet: true) == ("", false), "miclink finish: nothing is nothing");
        Check(!MicLinkFinish.Settled(0, false) && !MicLinkFinish.Settled(0, true) && !MicLinkFinish.Settled(2, true) && MicLinkFinish.Settled(2, false), "miclink finish: settled means a finished part and no guess after it");

        // the first moment of a dictation (0.1.23): when the program asks to wait and from when the seconds count
        {
            var t0 = new DateTimeOffset(2026, 12, 9, 19, 31, 47, TimeSpan.Zero);
            var wait = new SoundWait();
            Check(!wait.Waiting(t0) && !wait.Waiting(t0 + TimeSpan.FromHours(1)) && wait.Elapsed(t0) == 0, "sound wait: nothing pressed — nothing is waited for and no seconds run");
            wait.Pressed(t0);
            Check(!wait.Waiting(t0) && !wait.Waiting(t0 + SoundWait.Grace - TimeSpan.FromTicks(1)) && wait.Waiting(t0 + SoundWait.Grace),
                $"sound wait: asked to wait only once the grace after the press is over ({SoundWait.Grace.TotalMilliseconds:0} ms)");
            Check(!wait.Waiting(t0 + TimeSpan.FromSeconds(-1)), "sound wait: no waiting before the press, whatever the clock");
            Check(wait.Latency == TimeSpan.Zero && wait.Elapsed(t0 + TimeSpan.FromSeconds(5)) == 0, "sound wait: neither latency nor seconds before the sound");
            Check(wait.Sound(t0 + TimeSpan.FromMilliseconds(1350)) && !wait.Sound(t0 + TimeSpan.FromMilliseconds(1400)), "sound wait: the first sound frame counts, the ones after it do not");
            Check(!wait.Waiting(t0 + TimeSpan.FromMilliseconds(1351)) && !wait.Waiting(t0 + TimeSpan.FromHours(1)), "sound wait: no more waiting once the sound has come");
            Check(wait.Latency == TimeSpan.FromMilliseconds(1350), $"sound wait: the latency runs from the press to the first sound ({wait.Latency.TotalMilliseconds:0} ms)");
            Check(wait.Elapsed(t0 + TimeSpan.FromSeconds(4)) == 2.65, $"sound wait: the seconds count from the sound, not from the press ({wait.Elapsed(t0 + TimeSpan.FromSeconds(4)):0.00})");
            wait.Pressed(t0 + TimeSpan.FromSeconds(60));
            Check(wait.Waiting(t0 + TimeSpan.FromSeconds(60) + SoundWait.Grace) && wait.Latency == TimeSpan.Zero && wait.Elapsed(t0 + TimeSpan.FromSeconds(61)) == 0,
                "sound wait: a new press waits for a new first sound and counts from the beginning");
        }
        try { await MicLinkStartAsync(); }
        // A stand-in of the cloud that closed badly used to end the whole unit process (2026-12-19: twice in a day,
        // «connection closed»): a check that fails is a line, not the end of the list.
        catch (Exception e) { Check(false, $"miclink start: the check stopped — {e.GetType().Name}: {e.Message}"); }

        // the local engine (0.1.24): what needs no model
        LocalAudioUnit();
        LocalPcmBufferUnit();
        LocalEngineWordsUnit();
        ModelWaitUnit();
        await QueuedReasonAsync();
        await LocalTooSlowAsync();
        await LocalModelStoreAsync();
        await TinyAsrUnitAsync();

        // state machine
        DictationState? R(DictationState s, SessionEvent e) => DictationStateMachine.Reduce(s, e);
        Check(R(DictationState.Idle, SessionEvent.HotkeyBegin) == DictationState.Warming, "state: idle + begin -> warming");
        Check(R(DictationState.Warming, SessionEvent.EngineStarted) == DictationState.Recording(false), "state: warming + started -> recording");
        Check(R(DictationState.Recording(false), SessionEvent.LockIn) == DictationState.Recording(true), "state: lock in");
        Check(R(DictationState.Recording(true), SessionEvent.LockIn) is null, "state: lock twice ignored");
        Check(R(DictationState.Recording(false), SessionEvent.Finalize) == DictationState.Finalizing, "state: finalize");
        Check(R(DictationState.Warming, SessionEvent.Finalize) == DictationState.Finalizing, "state: finalize during warming");
        Check(R(DictationState.Finalizing, SessionEvent.SilenceOnly) == DictationState.DoneWith(Outcome.Silent), "state: silence");
        Check(R(DictationState.Finalizing, SessionEvent.AudioFinalized) == DictationState.Transcribing, "state: audio finalized");
        Check(R(DictationState.Transcribing, SessionEvent.TranscriptReady) == DictationState.Inserting, "state: transcript ready");
        Check(R(DictationState.Inserting, SessionEvent.Inserted) == DictationState.DoneWith(Outcome.Inserted), "state: inserted");
        Check(R(DictationState.Inserting, SessionEvent.Cancel) is null, "state: cancel ignored while inserting");
        Check(R(DictationState.Warming, SessionEvent.Cancel) == DictationState.Cancelled, "state: cancel warming");
        Check(DictationState.Idle is { IsActive: false, IsTerminal: false, IsInFlight: false }, "state: idle flags");
        Check(DictationState.Finalizing is { IsActive: true, IsInFlight: true }, "state: finalizing flags");

        // protocol
        Check(MouseProtocol.TryClassify(0x37, DateTimeOffset.Now, out var b) && b is { Key: MouseKey.Primary, Gesture: MouseGesture.HoldDown }, "protocol: 0x37 voice hold down");
        Check(MouseProtocol.TryClassify(0x33, DateTimeOffset.Now, out b) && b is { Key: MouseKey.Primary, Gesture: MouseGesture.Click }, "protocol: 0x33 voice click");
        Check(MouseProtocol.TryClassify(0x31, DateTimeOffset.Now, out b) && b is { Key: MouseKey.Secondary, Gesture: MouseGesture.HoldDown }, "protocol: 0x31 search hold down");
        Check(MouseProtocol.TryClassify(0x35, DateTimeOffset.Now, out b) && b is { Key: MouseKey.Secondary, Gesture: MouseGesture.Click }, "protocol: 0x35 search click");
        Check(!MouseProtocol.TryClassify(0x69, DateTimeOffset.Now, out _), "protocol: status frame is not a button");
        var cmd = MouseProtocol.BuildCommand(MouseProtocol.CmdOpenMic, 33);
        Check(cmd.Length == 33 && cmd[0] == 0xA6 && cmd[1] == 0x03 && cmd[2] == 0x4D && cmd[3] == 0x62 && cmd[4] == 0x4C && cmd[5..].All(x => x == 0), "protocol: command frame");
        Span<byte> status = stackalloc byte[64];
        status[0] = 0xA6; status[1] = 0x08; status[2] = 0x4D; status[3] = 0x69; status[4] = 0; status[5] = 0x57; status[6] = 0x04; status[7] = 0; status[8] = 0x04; status[9] = 0x4C;
        Check(MouseProtocol.TryGetStatus(status, out var b5, out _, out _) && b5 == 0x57, "protocol: status frame parsed");
        Check(MouseProtocol.TransportFor(0x70AC) == MouseTransport.Dongle && MouseProtocol.TransportFor(0x71AC) == MouseTransport.Bluetooth, "protocol: transports");
        var audio = new byte[64];
        audio[0] = 0xA5; audio[1] = 0x3E; audio[2] = 0x41; audio[3] = 0x80; audio[4] = 0x25; audio[5] = 0xFF; audio[6] = 0x00;
        Check(MouseProtocol.ClassifyFrame(audio) == MouseProtocol.FrameKind.Audio, "frames: 0xA5 audio report is forwarded as audio (regression: it was dropped)");
        Check(MouseProtocol.ClassifyFrame(status) == MouseProtocol.FrameKind.Status, "frames: status frame");
        var ack = new byte[64]; ack[0] = 0xA6; ack[1] = 0x03; ack[2] = 0x4D; ack[3] = 0x62; ack[4] = 0x4C;
        Check(MouseProtocol.ClassifyFrame(ack) == MouseProtocol.FrameKind.Ack, "frames: command echo is an ack");
        var hold = new byte[64]; hold[0] = 0xA6; hold[1] = 0x03; hold[2] = 0x4D; hold[3] = 0x37; hold[4] = 0x4C;
        Check(MouseProtocol.ClassifyFrame(hold) == MouseProtocol.FrameKind.Button, "frames: 0x37 is a button event");
        var battery = new byte[64]; battery[0] = 0xA6; battery[1] = 0x03; battery[2] = 0x4D; battery[3] = 0x6A; battery[4] = 0x4C;
        Check(MouseProtocol.ClassifyFrame(battery) == MouseProtocol.FrameKind.IgnoredControl, "frames: battery/DPI ack is ignored");
        Check(MouseProtocol.ClassifyFrame(new byte[64]) == MouseProtocol.FrameKind.Noise, "frames: empty report is noise");

        // ADPCM round trip
        var samples = new short[114];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = (short)(8000 * Math.Sin(2 * Math.PI * 440 * i / 16000.0));
        var encoded = EncodeFrame(samples);
        var frame = new byte[64];
        frame[0] = 0xA5; frame[1] = 0x3E; frame[2] = 0x41; frame[3] = 0x80; frame[4] = 0;
        encoded.AsSpan().CopyTo(frame.AsSpan(7));
        var decoded = new short[114];
        var n = AdpcmDecoder.DecodeAudioFrame(frame, decoded);
        double num = 0, da = 0, db = 0;
        for (var i = 0; i < n; i++) { num += (double)decoded[i] * samples[i]; da += (double)decoded[i] * decoded[i]; db += (double)samples[i] * samples[i]; }
        Check(n == 114 && num / Math.Sqrt(da * db) > 0.95, $"adpcm: encode/decode correlation {num / Math.Sqrt(da * db):0.000}");

        // audio math
        Check(Math.Abs(AudioMath.LevelFromRms(1.0 / 11) - 1.0) < 1e-6, "audio: curve saturates at rms 1/11");
        var l = AudioMath.LevelFromRms(0.00117);
        Check(l is > 0.05f and < 0.07f, $"audio: level 0.06 near -58 dBFS ({l:0.000})");
        Check(AudioMath.Decimate2(new short[] { 10, 20, 30, 40 }).SequenceEqual(new short[] { 15, 35 }), "audio: decimate");
        var noise = new NoiseFloorEstimator();
        for (var i = 0; i < 20; i++) noise.Ingest(0.05f);
        noise.Ingest(0.9f);
        Check(noise.FloorDb is not null && noise.MeasuredSNR > 20, $"noise: floor after 8 samples (SNR {noise.MeasuredSNR:0.0})");

        // streaming resampler: 44.1 kHz sine fed in 441-sample chunks must come out continuous at 16 kHz
        {
            var resampler = new LinearResampler();
            var chunk = new float[441];
            var output = new List<short>();
            for (var part = 0; part < 100; part++)
            {
                for (var i = 0; i < chunk.Length; i++)
                {
                    var t = part * 441 + i;
                    chunk[i] = (float)Math.Sin(2 * Math.PI * 440 * t / 44100.0);
                }
                output.AddRange(resampler.Resample(chunk, 44100, 16000));
            }
            var expected = 441 * 100 * 16000 / 44100;          // 1 s of audio
            var inTolerance = output.Count >= expected - 4 && output.Count <= expected + 4;
            double best = double.MaxValue;
            for (var shift = -3; shift <= 3; shift++)
            {
                double error = 0;
                for (var i = 4; i < output.Count - 4; i++)
                {
                    var ideal = Math.Sin(2 * Math.PI * 440 * (i + shift) / 16000.0) * 32767;
                    error += Math.Abs(output[i] - ideal);
                }
                best = Math.Min(best, error / Math.Max(1, output.Count - 8));
            }
            Check(inTolerance && best < 1500, $"resampler: {output.Count} samples (expected {expected}), best mean error {best:0.0}");
        }

        // settings round trip
        var dir = Path.Combine(Path.GetTempPath(), "aimouse-checks-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var paths = new AppPaths(dir);
        var store = new SettingsStore(paths.SettingsFile);
        store.Update(s => { s.MicLinkLanguage = "EN_US"; s.Buttons.SecondaryClick = MouseAction.PasteLast; s.DoubleClickMs = 333; });
        var store2 = new SettingsStore(paths.SettingsFile);
        Check(store2.Value.MicLinkLanguage == "EN_US" && store2.Value.Buttons.SecondaryClick == MouseAction.PasteLast && store2.Value.DoubleClickMs == 333 && store2.Value.Buttons.PrimaryClick == MouseAction.ToggleHandsFree, "settings: round trip + defaults");
        Check(new ButtonBindings().Resolve(MouseKey.Primary, MouseGesture.Click) == MouseAction.ToggleHandsFree && new ButtonBindings().Resolve(MouseKey.Secondary, MouseGesture.Click) == MouseAction.Disabled, "bindings: defaults (search button click does nothing)");
        Check(new ButtonBindings().Resolve(MouseKey.Secondary, MouseGesture.HoldDown) == MouseAction.QuickPaste && new ButtonBindings().Resolve(MouseKey.Secondary, MouseGesture.HoldUp) == MouseAction.QuickPaste, "bindings: holding the search button opens the quick menu");

        // history
        var history = new HistoryStore(paths);
        var meta = new SessionMeta { StartedAt = DateTimeOffset.Now, Status = SessionStatus.Inserted, RawTranscript = "проверка истории", CleanedTranscript = "проверка истории" };
        history.Upsert(meta);
        var meta2 = new SessionMeta { StartedAt = DateTimeOffset.Now.AddSeconds(-1), Status = SessionStatus.Silent, AudioDurationSeconds = 1 };
        history.Upsert(meta2);
        var reloaded = new HistoryStore(paths);
        var rows = reloaded.Query();
        Check(rows.Count == 1 && rows[0].RawTranscript == "проверка истории", "history: persisted, silent rows hidden");
        Check(reloaded.Query("истории").Count == 1 && reloaded.Query("нет").Count == 0, "history: search");
        Check(reloaded.Stats() is { TotalWords: 2, Dictations: 1 }, "history: stats");
        reloaded.Discard(meta.Id);
        Check(reloaded.Query().Count == 0 && !Directory.Exists(Path.Combine(paths.Recordings, Path.GetFileName(meta.Folder) ?? "")), "history: discard removes folder");
        try { Directory.Delete(dir, true); } catch { }

        // router: double click detection and duplicate delivery
        var performed = new List<(MouseKey, MouseAction, MouseGesture)>();
        var bindings = new ButtonBindings();
        var router = new MouseActionRouter(bindings.Resolve, (k, a, g) => { lock (performed) performed.Add((k, a, g)); }) { DoubleClickMs = 300 };
        var now = DateTimeOffset.Now;
        router.OnButton(new ButtonEvent(MouseKey.Primary, MouseGesture.Click, 0x33, now));
        router.OnButton(new ButtonEvent(MouseKey.Primary, MouseGesture.Click, 0x33, now + TimeSpan.FromMilliseconds(20)));   // HID double delivery
        Thread.Sleep(450);
        lock (performed) Check(performed.Count == 1 && performed[0] == (MouseKey.Primary, MouseAction.ToggleHandsFree, MouseGesture.Click), "router: duplicate click within 80 ms dropped, single click fires once");

        // keyboard hotkey grammar (fake clock, fired timer)
        {
            var clock = DateTimeOffset.UnixEpoch;
            var pendingTimers = new List<(Action Fire, TimeSpan Delay)>();
            var doubleTap = false;
            var intents = new List<HotkeyIntent>();
            var grammar = new HotkeyProcessor(() => clock, (fire, delay) => pendingTimers.Add((fire, delay)), () => doubleTap);
            grammar.Intent += intents.Add;
            grammar.KeyDown(isHotkey: true, isSpace: false, isEsc: false);
            clock += TimeSpan.FromSeconds(1);
            var swallow = grammar.KeyUp();
            Check(swallow && intents.SequenceEqual([HotkeyIntent.Begin, HotkeyIntent.Finalize]), "hotkey: hold 1 s -> begin, finalize");
            intents.Clear();
            grammar.KeyDown(true, false, false);
            clock += TimeSpan.FromMilliseconds(100);
            swallow = grammar.KeyUp();
            Check(swallow && intents.SequenceEqual([HotkeyIntent.Begin, HotkeyIntent.ShortTapHint]), "hotkey: short tap without double-tap -> hint");
            intents.Clear();
            doubleTap = true;
            grammar.KeyDown(true, false, false);
            clock += TimeSpan.FromMilliseconds(100);
            grammar.KeyUp();
            var fired = pendingTimers[^1];
            Check(grammar.CurrentPhase == HotkeyProcessor.Phase.PendingSecondTap && fired.Delay <= TimeSpan.FromSeconds(0.5), "hotkey: short tap waits for a second tap");
            clock += TimeSpan.FromMilliseconds(300);
            swallow = grammar.KeyDown(true, false, false);
            Check(swallow && grammar.CurrentPhase == HotkeyProcessor.Phase.Locked && intents[^1] == HotkeyIntent.LockIn, "hotkey: second tap within 0.5 s locks");
            intents.Clear();
            swallow = grammar.KeyDown(true, false, false);
            Check(swallow && intents.SequenceEqual([HotkeyIntent.Finalize]) && grammar.KeyUp(), "hotkey: press while locked finalizes and the key-up is swallowed");
            intents.Clear();
            grammar.KeyDown(true, false, false);
            clock += TimeSpan.FromMilliseconds(50);
            swallow = grammar.KeyDown(false, isSpace: true, isEsc: false);
            Check(swallow && grammar.CurrentPhase == HotkeyProcessor.Phase.Locked && intents[^1] == HotkeyIntent.LockIn, "hotkey: Space while holding locks");
            intents.Clear();
            swallow = grammar.KeyDown(true, false, false);
            Check(swallow && intents.SequenceEqual([HotkeyIntent.Finalize]), "hotkey: locked session ends on next press");
            intents.Clear();
            grammar.KeyDown(true, false, false);
            clock += TimeSpan.FromMilliseconds(200);
            swallow = grammar.KeyDown(false, false, true);
            Check(swallow && intents[^1] == HotkeyIntent.Cancel && grammar.CurrentPhase == HotkeyProcessor.Phase.Idle, "hotkey: Esc cancels");
            intents.Clear();
            grammar.KeyDown(true, false, false);
            clock += TimeSpan.FromMilliseconds(200);
            swallow = grammar.KeyDown(false, false, false);          // another key within 1 s of the start
            Check(!swallow && intents[^1] == HotkeyIntent.AbortAccidental, "hotkey: another key soon after the start aborts the accidental chord and passes through");
            Check(HotkeyKeys.VirtualKey(AiMouseDictation.Core.Storage.HotkeyKey.RightCtrl) == 0xA3 && HotkeyKeys.VirtualKey(AiMouseDictation.Core.Storage.HotkeyKey.F8) == 0x77, "hotkey: virtual key map");
        }
        lock (performed) performed.Clear();
        now = DateTimeOffset.Now;
        router.OnButton(new ButtonEvent(MouseKey.Primary, MouseGesture.Click, 0x33, now));
        router.OnButton(new ButtonEvent(MouseKey.Primary, MouseGesture.Click, 0x33, now + TimeSpan.FromMilliseconds(290)));
        Thread.Sleep(450);
        lock (performed) Check(performed.Count == 1 && performed[0] == (MouseKey.Primary, MouseAction.PressEnter, MouseGesture.DoubleClick), "router: two clicks 290 ms apart = double click");
        lock (performed) performed.Clear();
        router.OnButton(new ButtonEvent(MouseKey.Primary, MouseGesture.HoldDown, 0x37, DateTimeOffset.Now));
        router.OnButton(new ButtonEvent(MouseKey.Primary, MouseGesture.HoldUp, 0x38, DateTimeOffset.Now.AddMilliseconds(2000)));
        Thread.Sleep(100);
        lock (performed) Check(performed.Count == 2 && performed[0] == (MouseKey.Primary, MouseAction.DictateHold, MouseGesture.HoldDown) && performed[1] == (MouseKey.Primary, MouseAction.DictateHold, MouseGesture.HoldUp), "router: hold down/up");
        lock (performed) performed.Clear();
        router.OnButton(new ButtonEvent(MouseKey.Secondary, MouseGesture.Click, 0x35, DateTimeOffset.Now));
        Thread.Sleep(450);
        lock (performed) Check(performed.Count == 0, "router: disabled button does nothing");
        router.TestMode = true;
        var seen = 0;
        router.AnyButton += _ => seen++;
        router.OnButton(new ButtonEvent(MouseKey.Secondary, MouseGesture.Click, 0x35, DateTimeOffset.Now));
        Check(seen == 1, "router: test mode still reports buttons");

        // formatting pipeline
        var rules = new List<ReplacementEngine.Rule> { new("Котлин", "Kotlin"), new("андроид", "Android") };
        Check(ReplacementEngine.Apply(rules, "напиши на котлин под андроид") == "напиши на Kotlin под Android", "replacement: lowercase");
        Check(ReplacementEngine.Apply(rules, "Андроид и КОТЛИН") == "Android и Kotlin", "replacement: right unchanged when either side has capitals (Jot rule)");
        var lowerRules = new List<ReplacementEngine.Rule> { new("милинк", "miclink") };
        Check(ReplacementEngine.Apply(lowerRules, "Милинк и МИЛИНК") == "Miclink и MICLINK", "replacement: case propagation (capital, all caps)");
        Check(ReplacementEngine.Apply(rules, "андроиды и подкотлин") == "андроиды и подкотлин", "replacement: word boundaries only");
        Check(ReplacementEngine.Apply([new("а б", "X"), new("а", "Y")], "а б а") == "X Y", "replacement: longest wrong form first");
        Check(ValidationGate.StripArtifacts("```\nCLEAN: \"Привет\"\n```") == "Привет", "gate: strip artifacts");
        Check(ValidationGate.Validate("давай созвонимся в два часа", "Давай созвонимся в два часа.").Ok, "gate: accepts cleaned text");
        Check(!ValidationGate.Validate("как дела", "Конечно! Отлично, спасибо, что спросили. Надеюсь, у вас всё прекрасно!").Ok, "gate: rejects answer pattern");
        Check(!ValidationGate.Validate("привет мир", "Как языковая модель, я не могу...").Ok, "gate: rejects AI self-reference");
        var longClean = string.Join(" ", Enumerable.Repeat("слово", 40));
        Check(!ValidationGate.Validate("один два три", longClean).Ok, "gate: rejects expansion");
        var segments = TranscriptDiff.Segments("эээ давай созвонимся в час", "Давай созвонимся в два");
        Check(segments.Count == 3 && segments[0].IsCut && !segments[1].IsCut && segments[2].IsCut && segments[1].Text.Trim() == "давай созвонимся в", "diff: fillers and replaced words marked as cut");
        var prompt = PromptV1.Build("привет", ["Kotlin"], [("котлин", "Kotlin")], PromptV1.Tone.Email);
        Check(prompt.Contains("Vocabulary — prefer these exact spellings") && prompt.Contains("\"котлин\" means \"Kotlin\"") && prompt.Contains("Tone: professional email") && prompt.EndsWith("RAW: привет\nCLEAN:"), "prompt: sections in order");
        Check(PromptV1.ToneFor("Code") == PromptV1.Tone.Code && PromptV1.ToneFor("OUTLOOK") == PromptV1.Tone.Email && PromptV1.ToneFor("Slack") == PromptV1.Tone.WorkChat && PromptV1.ToneFor(null) == PromptV1.Tone.Neutral, "prompt: tone by process name");
        Text.Initialize("en");
        Check(MicLinkOptions.Languages.Count == 32 && MicLinkOptions.Languages.Distinct().Count() == 32 && !MicLinkOptions.Languages.Contains("ID_ID") && MicLinkOptions.Languages.SequenceEqual(new[] { "RU_RU", "EN_US", "UK_UA" }.Concat(MicLinkOptions.Languages.Skip(3).OrderBy(MicLinkOptions.LanguageName, StringComparer.InvariantCulture))), "languages: the cloud's 32 languages, the three most used first, then by name");
        var englishOrder = MicLinkOptions.LanguagesInUserOrder.ToArray();
        Text.Initialize("ru");
        var russianOrder = MicLinkOptions.LanguagesInUserOrder.ToArray();
        Check(englishOrder.Take(3).SequenceEqual(["RU_RU", "EN_US", "UK_UA"]) && englishOrder[3] == "BG_BG" && englishOrder[4] == "CA_ES" && englishOrder[^1] == "TR_TR" && russianOrder[3] == "BG_BG" && russianOrder[4] == "HU_HU" && russianOrder[^1] == "JA_JP" && russianOrder.ToHashSet().SetEquals(MicLinkOptions.Languages), "languages: the menu lists the three most used first, the rest by name in the interface language");
        Text.Initialize(_forcedLanguage);
        Check(Enum.GetValues<MouseAction>().All(a => a.Description() != a.ToString()), "mouse actions: every action is described in words, not by its member name");
        Check(MicLinkOptions.Languages.All(c => MicLinkOptions.LanguageName(c) != c) && MicLinkOptions.Languages.Select(MicLinkOptions.LanguageName).Distinct().Count() == 32 && MicLinkOptions.LanguageName("XX_XX") == "XX_XX", "languages: every language has its own name, an unknown code is shown as it is");
        Check(MicLinkOptions.DefaultForCulture(CultureInfo.GetCultureInfo("uk-UA")) == "UK_UA" && MicLinkOptions.DefaultForCulture(CultureInfo.GetCultureInfo("pt-BR")) == "PT_PT" && MicLinkOptions.DefaultForCulture(CultureInfo.GetCultureInfo("de-AT")) == "DE_DE" && MicLinkOptions.DefaultForCulture(CultureInfo.GetCultureInfo("ar-SA")) == "EN_US" && MicLinkOptions.DefaultForCulture(CultureInfo.GetCultureInfo("en-GB")) == "EN_US" && MicLinkOptions.DefaultForCulture(new CultureInfo("tr")) == "TR_TR", "languages: a new installation starts with the Windows language when the cloud has it, English elsewhere");

        // recovery + retry queue with a fake recognizer
        {
            var rdir = Path.Combine(Path.GetTempPath(), "aimouse-retry-" + Guid.NewGuid().ToString("N")[..8]);
            var rpaths = new AppPaths(rdir);
            AppLog.Init(Path.Combine(rdir, "app.log"));
            var history2 = new HistoryStore(rpaths);
            var interrupted = new SessionMeta { Status = SessionStatus.Recording, StartedAt = DateTimeOffset.Now.AddMinutes(-2), AudioDurationSeconds = 3 };
            history2.Upsert(interrupted);                       // newest, no text -> auto-transcribed
            var older = new SessionMeta { Status = SessionStatus.Recorded, StartedAt = DateTimeOffset.Now.AddMinutes(-9), AudioDurationSeconds = 3 };
            history2.Upsert(older);
            var finished = new SessionMeta { Status = SessionStatus.Transcribing, RawTranscript = "уже есть текст", StartedAt = DateTimeOffset.Now.AddMinutes(-30) };
            history2.Upsert(finished);
            File.WriteAllBytes(rpaths.AudioPath(interrupted.Folder!), new byte[3200]);
            File.WriteAllBytes(rpaths.AudioPath(older.Folder!), new byte[3200]);
            var fake = new FakeEngine("восстановленный текст");
            var recovered = await RecoveryScanner.ScanAsync(history2, rpaths, () => fake, () => []);
            Check(recovered == interrupted && interrupted.Status == SessionStatus.Recovered && interrupted.RawTranscript == "восстановленный текст", "recovery: newest interrupted session auto-transcribed");
            Check(older.Status == SessionStatus.QueuedForRetry && finished.Status == SessionStatus.Recovered, "recovery: older queued, finished marked recovered");
            var queue = new RetryQueue(history2, rpaths, () => fake, () => []);
            var report = await queue.DrainAsync(CancellationToken.None);
            Check(report.Ready == 1 && older.Status == SessionStatus.Recovered, "retry: queued session transcribed on drain");
            var blocked = new SessionMeta { Status = SessionStatus.QueuedForRetry, ErrorCode = "offline", StartedAt = DateTimeOffset.Now.AddMinutes(-1) };
            history2.Upsert(blocked);
            File.WriteAllBytes(rpaths.AudioPath(blocked.Folder!), new byte[3200]);
            var failing = new RetryQueue(history2, rpaths, () => new FakeEngine("", TranscribeErrorKind.Auth), () => []);
            var report2 = await failing.DrainAsync(CancellationToken.None);
            Check(report2.Stopped == RetryStop.Blocked && blocked.Status == SessionStatus.QueuedForRetry, "retry: auth error stops the drain and keeps the row queued");
            try { Directory.Delete(rdir, true); } catch { }
        }

        // dictionary
        var dictDir = Path.Combine(Path.GetTempPath(), "aimouse-dict-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dictDir);
        var dict = new DictionaryStore(Path.Combine(dictDir, "dictionary.json"));
        Check(dict.Add("Kotlin", "котлин") is not null && dict.Add("kotlin", null) is null && dict.Add("", null) is null, "dictionary: add, unique case-insensitive, empty rejected");
        dict.Add("AiMouse", null);
        dict.Add(" MicLink ", "миклинк");
        var zed = dict.Add("Zed", null);
        if (zed is not null) dict.SetStarred(zed.Id, true);
        Check(dict.Vocabulary().Count == 4 && dict.Vocabulary()[0] == "Zed", "dictionary: starred first");
        Check(dict.Spellings().Count == 2 && dict.ReplacementRules().Count == 2, "dictionary: spellings and rules");
        var csv = dict.ExportCsv();
        Check(csv.StartsWith("\"term\",\"misspelling\"") && csv.Contains("\"Kotlin\",\"котлин\""), "dictionary: csv export");
        var dict2 = new DictionaryStore(Path.Combine(dictDir, "dictionary2.json"));
        Check(dict2.ImportCsv(csv) == 4, "dictionary: csv import");
        var reloadedDict = new DictionaryStore(Path.Combine(dictDir, "dictionary.json"));
        Check(reloadedDict.Vocabulary().Contains("MicLink"), "dictionary: persisted and trimmed");
        try { Directory.Delete(dictDir, true); } catch { }

    }

    /// <summary>Asks GitHub for the latest release and compares it with the running build.</summary>
    private static async Task<int> UpdateCheckAsync()
    {
        var service = new Core.Updates.UpdateService(Core.Updates.UpdateService.Repository, Core.Updates.UpdateService.RunningVersion);
        Console.WriteLine($"running version: {service.CurrentVersion} (developer build: {Core.Updates.UpdateService.IsDeveloperBuild(service.CurrentVersion)})");
        var release = await service.CheckAsync(CancellationToken.None);
        if (release is null)
        {
            Console.WriteLine("no Windows release found");
            return 1;
        }
        var sha = release.Sha256 ?? "not published by GitHub";
        Console.WriteLine($"latest release: {release.Tag} v{release.Version} published {release.Published:u}");
        Console.WriteLine($"asset: {release.AssetName} {release.AssetSize:N0} bytes sha256={sha[..Math.Min(20, sha.Length)]}");
        Console.WriteLine($"newer than running: {service.IsNewer(release)} | notes {release.Notes.Length} chars | {release.PageUrl}");
        return 0;
    }

    /// <summary>Downloads the latest release exe into the given folder's updates/ through the app's
    /// downloader (size and SHA-256 checks), reporting progress and speed.</summary>
    private static async Task<int> UpdateDownloadAsync(string folder)
    {
        Environment.SetEnvironmentVariable("AIMOUSE_DATA_DIR", folder);      // the downloader writes under the data folder
        var service = new Core.Updates.UpdateService(Core.Updates.UpdateService.Repository, "0.0.0");
        var release = await service.CheckAsync(CancellationToken.None);
        if (release is null)
            return 1;
        var last = -1.0;
        var sw = Stopwatch.StartNew();
        var path = await service.DownloadAsync(release, new Progress<double>(p =>
        {
            if (p - last >= 0.1)
            {
                last = p;
                Console.WriteLine($"  {p:P0}  {sw.Elapsed.TotalSeconds:0.0} s");
            }
        }), CancellationToken.None);
        var info = new FileInfo(path);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(path)));
        var shaOk = release.Sha256 is null ? true : hash.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase);
        Console.WriteLine($"downloaded: {path} ({info.Length:N0} bytes in {sw.Elapsed.TotalSeconds:0.0} s)");
        Console.WriteLine($"size matches the asset: {info.Length == release.AssetSize} | sha256 {(release.Sha256 is null ? "(not published by GitHub)" : (shaOk ? "matches" : "MISMATCH"))}");
        return info.Length == release.AssetSize && shaOk ? 0 : 1;
    }

    /// <summary>Streams silence to the MicLink cloud through the real live session for N seconds and reports the
    /// latency of every send (per 10-second window), to tell a slow network from a slow app.</summary>
    private static async Task<int> LatencyAsync(int seconds, string[] args)
    {
        var url = args.Length > 2 ? args[2] : new MicLinkOptions().Url;
        Console.WriteLine("endpoint: " + url);
        var session = new MicLinkService(new MicLinkOptions(Url: url)).CreateLive(SessionLanguage.Default, [])!;
        var sw = Stopwatch.StartNew();
        var latencies = new List<(double At, double Ms)>();
        await session.BeginAsync(CancellationToken.None);
        Console.WriteLine($"connected in {sw.Elapsed.TotalMilliseconds:0} ms");
        var silence = new byte[5600];
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            var started = sw.Elapsed.TotalMilliseconds;
            await session.FeedAsync(silence, CancellationToken.None);
            latencies.Add((started / 1000.0, sw.Elapsed.TotalMilliseconds - started));
            var wait = 175 - (sw.Elapsed.TotalMilliseconds - started);
            if (wait > 0)
                await Task.Delay((int)wait);
        }
        var result = await session.FinishAsync(TimeSpan.FromSeconds(3), 0, CancellationToken.None);
        await session.DisposeAsync();
        for (var window = 0; window < seconds; window += 10)
        {
            var bucket = latencies.Where(l => l.At >= window && l.At < window + 10).Select(l => l.Ms).OrderBy(x => x).ToList();
            if (bucket.Count == 0)
                continue;
            Console.WriteLine($"{window,3}-{window + 10,3} s: sends {bucket.Count,3} | median {bucket[bucket.Count / 2],6:0} ms | p90 {bucket[(int)(bucket.Count * 0.9)],6:0} ms | max {bucket[^1],6:0} ms");
        }
        var slow = latencies.Where(l => l.Ms > 500).ToList();
        Console.WriteLine($"sends slower than 500 ms: {slow.Count} of {latencies.Count}; final: '{(result?.Text ?? "null")}'");
        return 0;
    }

    /// <summary>Does the MicLink cloud answer WebSocket pings? Connects with a 4 s keep-alive, streams silence and
    /// reports whether the connection survives: .NET aborts a ClientWebSocket whose pings stay unanswered.</summary>
    private static async Task<int> PingAsync()
    {
        using var ws = new System.Net.WebSockets.ClientWebSocket();
        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(4);
        using var connect = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            await ws.ConnectAsync(new Uri(new MicLinkOptions().Url), connect.Token);
        }
        catch (Exception e)
        {
            Console.WriteLine("FAIL connect: " + e.Message);
            return 1;
        }
        var clientId = Guid.NewGuid().ToString().ToUpperInvariant();
        var opt = new MicLinkOptions();
        var received = 0;
        var reader = Task.Run(async () =>
        {
            var buffer = new byte[8192];
            try
            {
                while (ws.State == System.Net.WebSockets.WebSocketState.Open)
                {
                    var res = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                    if (res.MessageType == System.Net.WebSockets.WebSocketMessageType.Close)
                        break;
                    received++;
                }
            }
            catch (Exception) { }
        });
        var silence = new byte[2800];
        var sw = Stopwatch.StartNew();
        var sent = 0;
        var failed = false;
        while (sw.Elapsed.TotalSeconds < 22 && !failed)
        {
            var frame = new Dictionary<string, object>
            {
                ["clientId"] = clientId, ["content"] = Convert.ToBase64String(silence), ["apiKey"] = opt.ApiKey, ["language"] = "RU_RU",
                ["start"] = sent == 0 ? 1 : 0, ["end"] = 0, ["deviceNo"] = opt.Serial, ["serialNo"] = opt.Serial, ["sn"] = opt.Serial,
                ["ptt"] = "1", ["dwa"] = "wpgs", ["rate"] = "8k",
            };
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await ws.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(frame)), System.Net.WebSockets.WebSocketMessageType.Text, true, timeout.Token);
                sent++;
            }
            catch (Exception e)
            {
                failed = true;
                Console.WriteLine($"send failed after {sw.Elapsed.TotalSeconds:0.0}s, {sent} frames: {e.GetType().Name}: {e.Message}");
            }
            await Task.Delay(175);
        }
        Console.WriteLine($"after {sw.Elapsed.TotalSeconds:0.0}s: state={ws.State}, frames sent={sent}, server messages received={received}");
        return failed ? 1 : 0;
    }

    /// <summary>Win32 bits for the insert check (a window and an EDIT control of this process).</summary>
    internal static class Native
    {
        internal delegate nint WndProc(nint hwnd, uint msg, nint wparam, nint lparam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct WNDCLASSW
        {
            public uint Style;
            public WndProc WndProc;
            public int ClsExtra, WndExtra;
            public nint Instance, Icon, Cursor, Background;
            [MarshalAs(UnmanagedType.LPWStr)] public string? MenuName;
            [MarshalAs(UnmanagedType.LPWStr)] public string ClassName;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct LASTINPUTINFO
        {
            public uint cbSize, dwTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MSG
        {
            public nint Hwnd;
            public uint Message;
            public nint WParam;
            public nint LParam;
            public uint Time;
            public int X, Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MOUSEINPUT
        {
            public int Dx, Dy;
            public uint MouseData, MouseFlags, MouseTime;
            public nint MouseExtra;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct KEYBDINPUT
        {
            public ushort Vk, Scan;
            public uint Flags, Time;
            public nint Extra;
        }

        [StructLayout(LayoutKind.Explicit)]
        internal struct INPUTUNION
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct INPUT
        {
            public uint type;
            public INPUTUNION u;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] internal static extern nint GetModuleHandleW(string? name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern ushort RegisterClassW(ref WNDCLASSW cls);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern nint CreateWindowExW(uint ex, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
        [DllImport("user32.dll")] internal static extern nint DefWindowProcW(nint hwnd, uint msg, nint wparam, nint lparam);
        [DllImport("user32.dll")] internal static extern bool ShowWindow(nint hwnd, int cmd);
        [DllImport("user32.dll")] internal static extern bool UpdateWindow(nint hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);
        [DllImport("user32.dll")] internal static extern bool TranslateMessage(ref MSG msg);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern nint DispatchMessageW(ref MSG msg);
        [DllImport("user32.dll")] internal static extern bool PostMessageW(nint hwnd, uint msg, nint wparam, nint lparam);
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint hwnd);
        [DllImport("user32.dll")] internal static extern nint SetFocus(nint hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern bool SetWindowTextW(nint hwnd, string text);
        [DllImport("user32.dll")] internal static extern nint GetDesktopWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetWindowTextW(nint hwnd, StringBuilder text, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern nint SendMessageW(nint hwnd, uint msg, nint wparam, nint lparam);
        [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
        [StructLayout(LayoutKind.Sequential)] internal struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] internal struct POINT { public int X, Y; }
        [DllImport("user32.dll")] internal static extern bool GetWindowRect(nint hwnd, out RECT rect);
        [DllImport("user32.dll")] internal static extern nint SetClipboardData(uint format, nint data);
        [DllImport("user32.dll")] internal static extern bool EmptyClipboard();
        [DllImport("gdi32.dll")] internal static extern nint CreateDIBSection(nint dc, ref BITMAPINFO info, uint usage, out nint bits, nint section, uint offset);
        [StructLayout(LayoutKind.Sequential)] internal struct RGBQUAD { public byte Blue, Green, Red, Reserved; }
        [StructLayout(LayoutKind.Sequential)] internal struct BITMAPINFO
        {
            public uint Size; public int Width, Height; public ushort Planes, BitCount; public uint Compression, ImageSize; public int Xppm, Yppm; public uint ColorsUsed, ColorsImportant;
            public RGBQUAD Colors;
        }
        [DllImport("user32.dll")] internal static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
        [StructLayout(LayoutKind.Sequential)]
        internal struct GUITHREADINFO
        {
            public uint cbSize, flags;
            public nint hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
            public int left, top, right, bottom;
        }
        [DllImport("user32.dll")] internal static extern bool GetGUIThreadInfo(uint threadId, ref GUITHREADINFO info);
        internal delegate bool EnumProc(nint hwnd, nint lparam);
        [DllImport("user32.dll")] internal static extern bool EnumWindows(EnumProc callback, nint lparam);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint hwnd);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
        [DllImport("user32.dll")] internal static extern nint GetOpenClipboardWindow();
        internal delegate nint EditProcedure(nint hwnd, uint msg, nint wparam, nint lparam);
        [DllImport("user32.dll", SetLastError = true)] internal static extern nint SetWindowLongPtrW(nint hwnd, int index, nint newLong);
        [DllImport("user32.dll")] internal static extern nint CallWindowProcW(nint previous, nint hwnd, uint msg, nint wparam, nint lparam);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool OpenClipboard(nint owner);
        [DllImport("user32.dll")] internal static extern bool CloseClipboard();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetClassNameW(nint hwnd, StringBuilder name, int max);
        [DllImport("user32.dll", SetLastError = true)] internal static extern uint SendInput(uint count, INPUT[] inputs, int size);
    }

    private sealed class FakeEngine(string text, TranscribeErrorKind? error = null) : ITranscriptionService
    {
        public string Provider => "fake";
        public bool SupportsBatchFallback => true;
        public ILiveTranscriber? CreateLive(SessionLanguage language, IReadOnlyList<string> vocabulary) => null;
        public Task<TranscriptionResult> TranscribeAsync(ReadOnlyMemory<byte> wavBytes, double durationSeconds, SessionLanguage language, IReadOnlyList<string> vocabulary, CancellationToken ct) =>
            error is { } kind ? throw new TranscribeException(kind, "fake failure") : Task.FromResult(new TranscriptionResult(text, "fake/1"));
    }

    /// <summary>Quick IMA ADPCM encoder (high nibble first, state starts at 0) for the round-trip check.</summary>
    private static byte[] EncodeFrame(short[] samples)
    {
        var table = new[] {
            7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307,
            337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442,
            11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767 };
        var indexChange = new[] { -1, -1, -1, -1, 2, 4, 6, 8 };
        var index = 0;
        var predictor = 0;
        var output = new byte[samples.Length / 2];
        int Nibble(short s)
        {
            var step = table[index];
            var delta = s - predictor;
            var code = 0;
            if (delta < 0) { code = 8; delta = -delta; }
            var diff = step >> 3;
            if (delta > step) { code |= 4; delta -= step; diff += step; }
            if (delta > (step >> 1)) { code |= 2; delta -= step >> 1; diff += step >> 1; }
            if (delta > (step >> 2)) { code |= 1; diff += step >> 2; }
            predictor = Math.Clamp((code & 8) != 0 ? predictor - diff : predictor + diff, -32768, 32767);
            index = Math.Clamp(index + indexChange[code & 7], 0, 88);
            return code;
        }
        for (var i = 0; i < samples.Length; i += 2)
            output[i / 2] = (byte)((Nibble(samples[i]) << 4) | Nibble(samples[i + 1]));
        return output;
    }

    // ---------------------------------------------------------------- WAV replay

    private static async Task<int> ReplayWavAsync(string path, bool coordinator)
    {
        if (!File.Exists(path))
        {
            Console.WriteLine("WAV not found: " + path);
            return 2;
        }
        var wav = WavReader.Read(path);
        var pcm = wav.Pcm16k;
        Console.WriteLine($"wav {Path.GetFileName(path)}: {wav.Rate} Hz, {wav.DurationSeconds:0.0}s -> {pcm.Length / 2} samples @16k");
        string text;
        if (coordinator)
        {
            text = await RunCoordinatorAsync(pcm) ?? "";
        }
        else
        {
            var service = new MicLinkService(new MicLinkOptions());
            var sw = Stopwatch.StartNew();
            var result = await service.TranscribeAsync(pcm, wav.DurationSeconds, SessionLanguage.Default, [], CancellationToken.None);
            sw.Stop();
            Console.WriteLine($"replayed in {sw.Elapsed.TotalSeconds:0.0}s, model {result.ModelId}");
            text = result.Text;
        }
        Console.WriteLine("TEXT: " + text);
        var ok = text.Contains("высплюсь") && text.Contains("встал рано");
        Console.WriteLine(ok ? "RESULT: full paragraph recognized (start and end present)" : "RESULT: text incomplete");
        return ok ? 0 : 1;
    }

    /// <summary>
    /// A server in place of the MicLink cloud, on this computer. It takes the connection after <paramref name="acceptDelay"/>
    /// (a slow node), reads the frames of the session and answers as the cloud does: a running guess at once, the final
    /// answer after the frame that ends the stream. <paramref name="neverAnswers"/>: the connection is asked for and
    /// never granted (a node that hangs). Returns the first byte of every frame with sound — the frames carry sound that
    /// is different in every chunk, so the order can be seen — and whether the first of them was marked as the start.
    /// </summary>
    private static async Task<(int[] Frames, bool StartOnFirst)> LocalCloudAsync(int port, TimeSpan acceptDelay, bool neverAnswers)
    {
        var frames = new List<int>();
        var startOnFirst = false;
        using var listener = new System.Net.HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        listener.Start();
        var context = await listener.GetContextAsync();
        if (neverAnswers)
        {
            await Task.Delay(TimeSpan.FromSeconds(8));
            context.Response.Abort();
            return (frames.ToArray(), startOnFirst);
        }
        await Task.Delay(acceptDelay);
        using var socket = (await context.AcceptWebSocketAsync(null)).WebSocket;
        var buffer = new byte[256 * 1024];
        while (true)
        {
            var text = new StringBuilder();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                if (result.MessageType != WebSocketMessageType.Text)
                    break;
                text.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
            } while (!result.EndOfMessage);
            if (result.MessageType != WebSocketMessageType.Text)
                break;
            using var doc = JsonDocument.Parse(text.ToString());
            var frame = doc.RootElement;
            var content = frame.GetProperty("content").GetString() ?? "";
            if (content.Length > 0)
            {
                frames.Add(Convert.FromBase64String(content)[0]);
                startOnFirst |= frame.GetProperty("start").GetInt32() == 1 && frames.Count == 1;
            }
            async Task Say(string kind, string words)
            {
                var json = JsonSerializer.Serialize(new { status = 200, data = new { type = kind, text = words } });
                await socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(json)), WebSocketMessageType.Text, true, CancellationToken.None);
            }
            if (content.Length > 0 && frames.Count == 1)
                await Say("MID", "привет");
            if (frame.GetProperty("end").GetInt32() == 1)
            {
                await Say("LAST", "привет мир");
                break;
            }
        }
        try { await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { }
        // And the end of the client is waited for before the socket is done away with. A socket closed at once took its
        // last frames with it now and then: the connection was broken off before the program had read the last words,
        // and the check died with «connection closed» (twice on 2026-12-19). The client closes its side once it has the text.
        try
        {
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            while (socket.State is WebSocketState.Open or WebSocketState.CloseSent)
                if ((await socket.ReceiveAsync(new ArraySegment<byte>(buffer), patience.Token)).MessageType == WebSocketMessageType.Close)
                    break;
        }
        catch { }
        return (frames.ToArray(), startOnFirst);
    }

    /// <summary>
    /// The start of a dictation with MicLink (0.1.23): the sound is taken the moment it comes, connected or not — the
    /// dictation loop never waits for the cloud (it used to: a node that did not answer froze the dictation). Everything
    /// fed before the connection reaches the cloud afterwards, in order; a connection that never comes is an error, not
    /// silence. Only a server of this computer is talked to.
    /// </summary>
    private static async Task MicLinkStartAsync()
    {
        const int chunk = 5600;                     // what the session sends as one frame (1400 samples at 8 kHz)
        int FreePort()
        {
            var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            probe.Start();
            var port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }
        var ct = CancellationToken.None;

        // A. The sound comes first, the connection after it.
        var portA = FreePort();
        var cloudA = LocalCloudAsync(portA, TimeSpan.Zero, neverAnswers: false);
        var liveA = new MicLinkService(new MicLinkOptions($"ws://localhost:{portA}/ws")).CreateLive(SessionLanguage.Default, [])!;
        var pcmA = new byte[chunk * 3];             // 1,05 s; every chunk is sound of its own
        for (var i = 0; i < pcmA.Length; i++)
            pcmA[i] = (byte)(i / chunk + 1);
        var pieces = (pcmA.Length + 319) / 320;
        var atOnce = true;
        var clock = Stopwatch.StartNew();
        for (var offset = 0; offset < pcmA.Length; offset += 320)
            atOnce &= liveA.FeedAsync(pcmA.AsMemory(offset, Math.Min(320, pcmA.Length - offset)), ct).IsCompletedSuccessfully;
        var feeding = clock.Elapsed.TotalMilliseconds;
        Check(atOnce && feeding < 400, $"miclink start: {pieces} pieces of sound before the connection are taken at once, in {feeding:0} ms — the dictation loop does not wait for the cloud");
        await liveA.BeginAsync(ct);
        var textA = await liveA.FinishAsync(TimeoutPolicy.LiveFinal, pcmA.Length / 2, ct);
        await liveA.DisposeAsync();
        var (framesA, startA) = await cloudA;
        Check(framesA.SequenceEqual(new[] { 1, 2, 3 }) && startA, $"miclink start: all three chunks reach the cloud in order, the first one marked as the start ({string.Join(",", framesA)})");
        Check(textA?.Text == "привет мир", $"miclink start: the answer of the cloud comes back as the text («{textA?.Text}»)");

        // B. A slow node: the sound keeps coming for a second while the connection is on its way.
        var portB = FreePort();
        var cloudB = LocalCloudAsync(portB, TimeSpan.FromMilliseconds(1800), neverAnswers: false);
        var liveB = new MicLinkService(new MicLinkOptions($"ws://localhost:{portB}/ws")).CreateLive(SessionLanguage.Default, [])!;
        var beginB = liveB.BeginAsync(ct);
        var pcmB = new byte[32000];                 // a second of sound
        var fedB = Stopwatch.StartNew();
        await FeedRealTimeAsync(liveB, pcmB, ct);
        var second = fedB.Elapsed.TotalSeconds;
        Check(second >= 0.95 && second < 1.6, $"miclink start: while the cloud is still connecting a second of sound is fed in a second — nothing waits ({second:0.00} s)");
        Check(!beginB.IsCompleted, "miclink start: the node is still silent after that second (the case is the one of the check)");
        await beginB;
        var textB = await liveB.FinishAsync(TimeoutPolicy.LiveFinal, pcmB.Length / 2, ct);
        await liveB.DisposeAsync();
        var (framesB, _) = await cloudB;
        Check(framesB.Length == 32000 / chunk && textB?.Text == "привет мир", $"miclink start: the sound of the waiting second is not lost — {framesB.Length} of {32000 / chunk} chunks, then the text");

        // C. A node that never answers: the end of the dictation is an error (the recording goes to the retry queue), never silence.
        var portC = FreePort();
        var cloudC = LocalCloudAsync(portC, TimeSpan.Zero, neverAnswers: true);
        var liveC = new MicLinkService(new MicLinkOptions($"ws://localhost:{portC}/ws")).CreateLive(SessionLanguage.Default, [])!;
        var beginC = liveC.BeginAsync(ct);
        for (var offset = 0; offset < pcmB.Length; offset += 320)
            await liveC.FeedAsync(pcmB.AsMemory(offset, 320), ct);
        var clockC = Stopwatch.StartNew();
        TranscribeException? failure = null;
        try { await liveC.FinishAsync(TimeSpan.FromSeconds(2), pcmB.Length / 2, ct); }
        catch (TranscribeException e) { failure = e; }
        var waited = clockC.Elapsed.TotalSeconds;
        await liveC.DisposeAsync();                  // also ends the connection that is on its way
        try { await beginC; } catch { }
        Check(failure is { Kind: TranscribeErrorKind.Network } && waited >= 0.9 && waited < 2.6,
            $"miclink start: no connection by the end of the wait — an error of the network in about half the deadline, not an empty «silent» answer ({failure?.Kind.ToString() ?? "no error"}, {waited:0.00} s)");

        // D. The same with a tap of sound: too little for a whole chunk, so nothing is waiting to be sent — still never silence.
        var portD = FreePort();
        var cloudD = LocalCloudAsync(portD, TimeSpan.Zero, neverAnswers: true);
        var liveD = new MicLinkService(new MicLinkOptions($"ws://localhost:{portD}/ws")).CreateLive(SessionLanguage.Default, [])!;
        var beginD = liveD.BeginAsync(ct);
        await liveD.FeedAsync(new byte[3200], ct);    // 100 ms
        TranscriptionResult? textD = null;
        failure = null;
        try { textD = await liveD.FinishAsync(TimeSpan.FromSeconds(2), 1600, ct); }
        catch (TranscribeException e) { failure = e; }
        await liveD.DisposeAsync();
        try { await beginD; } catch { }
        Check(failure is { Kind: TranscribeErrorKind.Network } && textD is null,
            $"miclink start: a tap of sound and no connection — an error as well, never an empty answer that looks like silence ({failure?.Kind.ToString() ?? "no error"}, «{textD?.Text}»)");
    }

    private static int FreeTcpPort()
    {
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        var port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    // ---------------------------------------------------------------- the local engine: sound, buffer, store

    /// <summary>A RIFF/WAVE file as the program writes them (16-bit PCM), with a chunk of its own before the sound when asked.</summary>
    private static byte[] MakeWav(short[] samples, int rate, int channels = 1, int bits = 16, bool extraChunk = false)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var blockAlign = (short)(channels * bits / 8);
        var dataLength = samples.Length * 2;
        writer.Write("RIFF"u8);
        writer.Write(36 + dataLength + (extraChunk ? 12 : 0));
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)channels);
        writer.Write(rate);
        writer.Write(rate * blockAlign);
        writer.Write(blockAlign);
        writer.Write((short)bits);
        if (extraChunk)
        {
            writer.Write("LIST"u8);
            writer.Write(3);
            writer.Write(new byte[] { 1, 2, 3, 0 });          // three bytes and the pad byte
        }
        writer.Write("data"u8);
        writer.Write(dataLength);
        foreach (var sample in samples)
            writer.Write(sample);
        return stream.ToArray();
    }

    /// <summary>Sound for the recognizer: WAV files, floats, the pause in front, where a long recording is cut, the text.</summary>
    /// <summary>The one word of the local engine for every combination of its facts — the page and the pill choose their words
    /// by it — and the reason of a dictation that waits for the model (0.1.25).</summary>
    private static void LocalEngineWordsUnit()
    {
        void C(bool ok, string what) => Check(ok, "local engine: " + what);
        // (the files on the disk, the engine chosen, the model in memory) → the word, with nothing of the files downloaded yet
        (LocalModelState State, bool Chosen, bool Memory, LocalEngineWord Word)[] table =
        [
            (LocalModelState.Missing, false, false, LocalEngineWord.Off),
            (LocalModelState.Missing, true, false, LocalEngineWord.NotInstalled),
            (LocalModelState.Downloading, false, false, LocalEngineWord.Off),
            (LocalModelState.Downloading, true, false, LocalEngineWord.Installing),
            (LocalModelState.Ready, false, false, LocalEngineWord.InstalledNotChosen),
            (LocalModelState.Ready, true, false, LocalEngineWord.OnCold),
            (LocalModelState.Ready, true, true, LocalEngineWord.On),
            (LocalModelState.Failed, false, false, LocalEngineWord.Off),
            (LocalModelState.Failed, true, false, LocalEngineWord.Failed),
        ];
        foreach (var (state, chosen, memory, word) in table)
            C(LocalEngineWords.Of(chosen, state, 0, memory) == word, $"{state}, the engine {(chosen ? "chosen" : "not chosen")}, the model {(memory ? "in" : "not in")} memory → {word}");
        // A part of the files is on the disk and nothing is being downloaded: the installation was interrupted.
        C(LocalEngineWords.Of(true, LocalModelState.Missing, 0.43, false) == LocalEngineWord.Interrupted, "a part of the files and the engine chosen → Interrupted");
        C(LocalEngineWords.Of(false, LocalModelState.Missing, 0.43, false) == LocalEngineWord.Off, "a part of the files and the engine not chosen → Off");
        // While it is not installed the memory changes nothing; while it is installed a part of the files changes nothing.
        foreach (var state in new[] { LocalModelState.Downloading, LocalModelState.Failed })
            C(LocalEngineWords.Of(true, state, 0.43, true) == LocalEngineWords.Of(true, state, 0, false), $"{state}: neither the memory nor a part of the files changes the word");
        C(LocalEngineWords.Of(true, LocalModelState.Ready, 0.43, true) == LocalEngineWord.On, "the model ready and in memory → On, whatever is on the disk");
        // Every word is reached by some facts: none is dead.
        var produced = table.Select(row => row.Word).ToHashSet();
        produced.Add(LocalEngineWord.Interrupted);
        C(produced.SetEquals(Enum.GetValues<LocalEngineWord>()), $"every word of the local engine is reached by some facts ({produced.Count} of {Enum.GetValues<LocalEngineWord>().Length})");
        // A dictation that cannot be recognized now: History keeps the details, the pill gets words of their own when the details
        // are too long for its one line.
        var missing = LocalService.NotReady(LocalModelState.Missing, 0, null);
        var downloading = LocalService.NotReady(LocalModelState.Downloading, 0.4312, null);
        var failed = LocalService.NotReady(LocalModelState.Failed, 0, "HTTP 503");
        C(missing.Kind == TranscribeErrorKind.Offline && downloading.Kind == TranscribeErrorKind.Offline && failed.Kind == TranscribeErrorKind.Offline,
            "each of them sends the recording to the retry queue (the kind «offline»)");
        C(missing.Message != downloading.Message && missing.Message != failed.Message && downloading.Message != failed.Message, "the reason is different for a model that is missing, being installed and failed");
        C(downloading.Message.Contains("43") && !downloading.Message.Contains("HTTP"), $"the details of an installation in progress tell how far it is («{downloading.Message}»)");
        C(failed.Message.Contains("HTTP 503"), $"the details of a failed installation keep the error («{failed.Message}»)");
        C(failed.Notice is { } brief && !brief.Contains("HTTP") && brief.Length < failed.Message.Length, "the notice of a failed installation stays short: the error is in the details, not on the pill");
        C(missing.Notice is null && downloading.Notice is null && LocalService.TooSlow().Notice is { } slow && slow.Length < LocalService.TooSlow().Message.Length,
            "the notice is the message itself when it already fits the pill, and words of its own when it does not");
    }

    /// <summary>When the pill says that the model is being loaded: in one case out of sixteen — the microphone heard the user,
    /// no word has come, the state is a recording, the model is not in memory.</summary>
    private static void ModelWaitUnit()
    {
        var said = 0;
        var onlyWhenEverything = true;
        for (var bits = 0; bits < 16; bits++)
        {
            var sound = (bits & 1) != 0;
            var words = (bits & 2) != 0 ? 12 : 0;
            var recording = (bits & 4) != 0;
            var notInMemory = (bits & 8) != 0;
            if (!ModelWait.Said(sound, words, recording, notInMemory, 3.0))
                continue;
            said++;
            onlyWhenEverything &= sound && words == 0 && recording && notInMemory;
        }
        Check(said == 1 && onlyWhenEverything, $"model wait: the pill says the model is being loaded in one case out of sixteen — sound, no words yet, a recording, the model not in memory ({said})");
        // A model that is not in memory long after the sound began is not coming (the load takes five to ten seconds): the seconds come back.
        var longest = ModelWait.Longest.TotalSeconds;
        Check(longest is >= 15 and <= 30 && ModelWait.Said(true, 0, true, true, longest - 0.1) && !ModelWait.Said(true, 0, true, true, longest + 0.1),
            $"model wait: the words of loading stay at most {longest:0} seconds — then the seconds come back");
    }

    /// <summary>The clock of the coordinator ran out before the processor answered: the recording goes to the retry queue with
    /// whole words, not with the cancellation itself (0.1.25 — with the local model the pill would have shown the words of the
    /// timeout). The model is in place as small files with their mark; the clock is already out when the work begins.</summary>
    private static async Task LocalTooSlowAsync()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aimouse-local-slow-" + Guid.NewGuid().ToString("N")[..8]);
        var paths = new AppPaths(dir);
        var bytes = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
        var parts = LocalModel.Parts.Select(part => part with { Size = bytes.Length, Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant() }).ToArray();
        var model = new LocalModel(paths, parts);
        Directory.CreateDirectory(model.Folder);
        foreach (var part in parts)
            await File.WriteAllBytesAsync(model.PathOf(part.File), bytes);
        await File.WriteAllTextAsync(Path.Combine(model.Folder, "verified.json"),
            System.Text.Json.JsonSerializer.Serialize(new { model = LocalModel.Name, sha256 = parts.ToDictionary(part => part.File, part => part.Sha256) }));
        model.Refresh();
        Check(model.IsReady, "local too slow: the small model counts as in place");
        using var clock = new CancellationTokenSource();
        clock.Cancel();
        TranscribeException? failure = null;
        Exception? thrown = null;
        try
        {
            await new LocalService(model).TranscribeAsync(MakeWav(new short[3200], LocalAudio.Rate), 0.2, SessionLanguage.Default, [], clock.Token);
        }
        catch (TranscribeException e)
        {
            failure = e;
        }
        catch (Exception e)
        {
            thrown = e;                                     // the cancellation itself came out: the pill would have got nothing to say
        }
        Check(failure is { Kind: TranscribeErrorKind.Offline, Notice: not null } && failure.Message == LocalService.TooSlow().Message,
            $"local too slow: the clock that ran out sends the recording to the retry queue with whole words ({failure?.Kind.ToString() ?? thrown?.GetType().Name ?? "no exception"}, «{failure?.Notice}»)");
        try { Directory.Delete(dir, true); } catch { }
    }

    /// <summary>An engine that cannot work: every recording goes to the retry queue, with details of their own and words for the pill.</summary>
    private sealed class OfflineService(string notice) : ITranscriptionService
    {
        public string Provider => "offline";
        public bool SupportsBatchFallback => true;
        public ILiveTranscriber? CreateLive(SessionLanguage language, IReadOnlyList<string> vocabulary) => null;
        public Task<TranscriptionResult> TranscribeAsync(ReadOnlyMemory<byte> wavBytes, double durationSeconds, SessionLanguage language,
            IReadOnlyList<string> vocabulary, CancellationToken ct) => throw new TranscribeException(TranscribeErrorKind.Offline, "the details of the record", notice: notice);
    }

    /// <summary>A dictation whose engine cannot work goes to the retry queue: its details go to History, and the words for the
    /// pill are kept apart (0.1.25 — with the local model they say what is the matter and where it is installed). A tone stands
    /// for the speech.</summary>
    private static async Task QueuedReasonAsync()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aimouse-queued-" + Guid.NewGuid().ToString("N")[..8]);
        var paths = new AppPaths(dir);
        AppLog.Init(Path.Combine(dir, "app.log"));
        var settings = new SettingsStore(paths.SettingsFile);
        settings.Update(s => s.AudioSource = AudioSource.SystemMic);
        const string notice = "the words for the pill";
        var tone = new short[16000 * 3 / 2];
        for (var i = 0; i < tone.Length; i++)
            tone[i] = (short)(8000 * Math.Sin(2 * Math.PI * 220 * i / 16000.0));
        var services = new CoordinatorServices(settings, new MouseHub(), () => new OfflineService(notice),
            new NullInsertion(), new NullForegroundTracker(), paths, new HistoryStore(paths),
            SystemMicrophoneFactory: () => new WavCapture(MemoryMarshal.AsBytes(tone.AsSpan()).ToArray()));
        await using var coordinator = new DictationCoordinator(services);
        Check(coordinator.QueuedReason is null, "queued reason: nothing is said before a dictation");
        coordinator.Handle(HotkeyIntent.Begin, SessionLanguage.Default);
        await Task.Delay(2500);
        coordinator.Handle(HotkeyIntent.Finalize);
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (coordinator.State.IsActive && DateTime.UtcNow < deadline)
            await Task.Delay(50);
        var rows = new HistoryStore(paths).Query();
        Check(coordinator.QueuedReason == notice && rows.Count == 1 && rows[0].Status == SessionStatus.QueuedForRetry && rows[0].ErrorMessage == "the details of the record",
            $"queued reason: the recording is queued, its details go to History and the words for the pill are kept apart ({coordinator.QueuedReason}; {rows.Count} row(s){(rows.Count > 0 ? $", {rows[0].Status}" : "")})");
        try { Directory.Delete(dir, true); } catch { }
    }

    private static void LocalAudioUnit()
    {
        var expected = new float[] { 0, 0.5f, -0.5f, 32767 / 32768f };
        var shorts = new short[] { 0, 16384, -16384, 32767 };
        Check(LocalAudio.ToFloat(shorts).SequenceEqual(expected), "local sound: 16-bit samples as floats between -1 and 1");

        Check(LocalAudio.FromWav(MakeWav(shorts, 16000)).SequenceEqual(expected), "local sound: a WAV file of the program (16 kHz, mono, 16 bit) as floats");
        Check(LocalAudio.FromWav(MakeWav(shorts, 16000, extraChunk: true)).SequenceEqual(expected), "local sound: a WAV file with another chunk before the sound is read right (the odd length with its pad byte)");
        var stereo = new short[] { 100, -7, 200, -8, 300, -9, 400, -10 };
        Check(LocalAudio.FromWav(MakeWav(stereo, 16000, channels: 2)).SequenceEqual(new float[] { 100 / 32768f, 200 / 32768f, 300 / 32768f, 400 / 32768f }),
            "local sound: a stereo WAV gives the first channel");
        var slow = LocalAudio.FromWav(MakeWav(new short[] { 0, 16384, 16384, 0 }, 8000));
        Check(slow.Length == 8 && slow[0] == 0 && slow[2] == 16384 / 32768f && slow[3] == 16384 / 32768f && slow[7] == 0,
            $"local sound: a WAV of 8 kHz is brought to 16 kHz ({slow.Length} samples)");
        var refused = 0;
        foreach (var bad in new[] { new byte[] { 1, 2, 3 }, MakeWav(shorts, 16000, bits: 8), MakeWav(shorts, 16000, channels: 0), "RIFF____WAVEdata____"u8.ToArray() })
        {
            try { LocalAudio.FromWav(bad); }
            catch (InvalidDataException) { refused++; }
        }
        Check(refused == 4, $"local sound: what is not a 16-bit PCM WAV is refused, not guessed at ({refused} of 4)");

        var led = LocalAudio.Lead(new float[] { 0.5f, -0.25f });
        Check(led.Length == LocalAudio.LeadSamples + 2 && LocalAudio.LeadSamples >= 1600 && led.Take(LocalAudio.LeadSamples).All(value => value == 0)
              && led[^2] == 0.5f && led[^1] == -0.25f,
            $"local sound: the pause in front of the sound is silence, at least 100 ms ({LocalAudio.LeadSamples / (double)LocalAudio.Rate * 1000:0} ms), and the sound follows it whole");
        Check(LocalAudio.Lead([]).Length == LocalAudio.LeadSamples && LocalAudio.CutPoints(LocalAudio.Lead(new float[LocalAudio.Rate])).Count == 0,
            "local sound: the pause in front of a short recording does not make it long");

        // Where a long recording is cut. The sound: bursts of a tone with pauses of half a second, and (when asked) quiet
        // gaps of three seconds where a cut may fall.
        static float[] Speech(double seconds, params double[] gaps)
        {
            var samples = new float[(int)(seconds * LocalAudio.Rate)];
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (double)LocalAudio.Rate;
                var inAGap = gaps.Any(gap => t >= gap && t < gap + 3);
                var paused = !inAGap && t % 2.0 >= 1.5;
                samples[i] = inAGap || paused ? 0 : (float)Math.Sin(2 * Math.PI * 220 * t) * 0.5f;
            }
            return samples;
        }
        static string Seconds(IReadOnlyList<int> points) => string.Join(", ", points.Select(point => (point / (double)LocalAudio.Rate).ToString("0.00", CultureInfo.InvariantCulture)));
        var rate = (double)LocalAudio.Rate;
        var limit = LocalAudio.MaxPieceSeconds * LocalAudio.Rate;
        Check(LocalAudio.CutPoints(Speech(100)).Count == 0 && LocalAudio.Pieces(Speech(5))[0].Length == 5 * LocalAudio.Rate,
            "local cut: a recording of up to 100 s is one piece");
        var one = LocalAudio.CutPoints(Speech(150, 75));
        var at = one.Count == 1 ? one[0] / rate : -1;
        Check(one.Count == 1 && Math.Abs(at - 75.5) <= 0.02, $"local cut: 150 s — one cut, at the start of the full quiet inside the gap around the even split ({at:0.00} s)");
        var two = LocalAudio.CutPoints(Speech(250, 83, 167));
        Check(two.Count == 2 && Math.Abs(two[0] / rate - 83.5) <= 0.02 && Math.Abs(two[1] / rate - 167.5) <= 0.02,
            $"local cut: 250 s — two cuts, each in its quiet gap ({Seconds(two)} s)");
        var pieces = LocalAudio.Pieces(Speech(250, 83, 167));
        Check(pieces.Count == 3 && pieces.Sum(piece => piece.Length) == 250 * LocalAudio.Rate && pieces.All(piece => piece.Length <= limit)
              && pieces[0].Concat(pieces[1]).Concat(pieces[2]).SequenceEqual(Speech(250, 83, 167)),
            "local cut: the pieces together are the whole recording, none longer than 100 s");
        // No long gap: the cuts stand where the even splits are (in the short pauses near them), and still no piece is
        // longer than 100 s — the last one too, which the first form of the rule forgot.
        var narrowSound = Speech(199.9);
        var narrow = LocalAudio.CutPoints(narrowSound);
        var narrowPieces = LocalAudio.Pieces(narrowSound);
        Check(narrow.Count == 1 && narrow[0] >= narrowSound.Length - limit && narrow[0] <= limit && narrow[0] % 320 == 0 && narrowPieces.Count == 2
              && narrowPieces.All(piece => piece.Length <= limit) && narrowPieces.Sum(piece => piece.Length) == narrowSound.Length,
            $"local cut: 199.9 s with no quiet place — the one cut near the 100th second, and the last piece is not longer than 100 s ({Seconds(narrow)} s; pieces {string.Join(" + ", narrowPieces.Select(piece => (piece.Length / rate).ToString("0.00", CultureInfo.InvariantCulture)))} s)");
        var wideSound = Speech(299.9);
        var wide = LocalAudio.CutPoints(wideSound);
        var widePieces = LocalAudio.Pieces(wideSound);
        Check(wide.Count == 2 && wide[0] >= wideSound.Length - 2 * limit && wide[0] <= limit && wide[1] >= wideSound.Length - limit && wide[1] - wide[0] <= limit && widePieces.Count == 3
              && widePieces.All(piece => piece.Length <= limit) && widePieces.Sum(piece => piece.Length) == wideSound.Length,
            $"local cut: 299.9 s with no quiet place — two cuts near the 100th and the 200th second, no piece longer than 100 s ({Seconds(wide)} s; pieces {string.Join(" + ", widePieces.Select(piece => (piece.Length / rate).ToString("0.00", CultureInfo.InvariantCulture)))} s)");
        // Three pieces less one sample: every cut must stand at its latest possible moment, and still no piece is longer than 100 s.
        var tightSound = Speech(300)[..^1];
        var tight = LocalAudio.CutPoints(tightSound);
        var tightPieces = LocalAudio.Pieces(tightSound);
        Check(tight.Count == 2 && tight[0] == limit && tight[1] == 2 * limit && tightPieces.Count == 3 && tightPieces.All(piece => piece.Length <= limit)
              && tightPieces.Sum(piece => piece.Length) == tightSound.Length,
            $"local cut: three pieces less one sample — the cuts at the 100th and the 200th second, no piece longer than 100 s ({Seconds(tight)} s; pieces {string.Join(" + ", tightPieces.Select(piece => (piece.Length / rate).ToString("0.00", CultureInfo.InvariantCulture)))} s)");
        var flat = new float[20 * LocalAudio.Rate];
        var quiet = LocalAudio.Quietest(flat, 5 * LocalAudio.Rate, 15 * LocalAudio.Rate);
        Check(quiet % 320 == 0 && quiet >= 5 * LocalAudio.Rate && quiet < 15 * LocalAudio.Rate, $"local cut: the quietest moment is a whole frame inside the stretch asked ({quiet})");
        for (var i = 0; i < flat.Length; i++)
            flat[i] = i is >= 9 * LocalAudio.Rate and < 11 * LocalAudio.Rate ? 0 : 0.9f;
        var zeros = new float[20 * LocalAudio.Rate];
        quiet = LocalAudio.Quietest(zeros, 5 * LocalAudio.Rate + 1, 15 * LocalAudio.Rate);
        Check(quiet >= 5 * LocalAudio.Rate + 1 && quiet % 320 == 0, $"local cut: a stretch that begins between frames — the answer is the first whole frame after its start ({quiet})");
        quiet = LocalAudio.Quietest(flat, 0, flat.Length);
        Check(quiet >= 9 * LocalAudio.Rate + 25 * 320 - 320 && quiet < 11 * LocalAudio.Rate, $"local cut: the moment with the least sound around it is in the middle of the quiet ({quiet / rate:0.00} s)");

        Check(LocalAudio.Clean("  Привет, <unk> мир.  ") == "Привет, мир.", "local text: the marks of the model are out, single spaces, no ends");
        Check(LocalAudio.Clean("Один\n\tдва  <unk>\nТри  ") == "Один два Три", "local text: lines and tabs are spaces");
        Check(LocalAudio.Clean("меньше <unk>больше") == "меньше больше" && LocalAudio.Clean("<unk>") == "" && LocalAudio.Clean("") == "", "local text: a mark between words separates them; marks alone are nothing");
        Check(LocalAudio.Clean("2 < 3 и 5 > 4") == "2 < 3 и 5 > 4", "local text: an ordinary «less than» sign is not a mark of the model");
    }

    /// <summary>The sound of one dictation as the loop of the dictation gives it and the worker of the guesses takes it.</summary>
    private static void LocalPcmBufferUnit()
    {
        static byte[] Pcm(int from, int count) => Enumerable.Range(from, count).SelectMany(value => BitConverter.GetBytes((short)value)).ToArray();
        static float At(int value) => unchecked((short)value) / 32768f;          // a sample above 32767 goes round, as short does
        var lead = LocalAudio.LeadSamples;
        var buffer = new LocalPcmBuffer();
        Check(buffer.Samples == 0 && buffer.TakeGuess() is null && buffer.TakeAll().Length == 0, "local buffer: nothing in — no guess, no sound");
        buffer.Add(Pcm(0, 15900));
        Check(buffer.Samples == 15900 && buffer.AcceptedBytes == 31800 && buffer.TakeGuess() is null, "local buffer: less than a second of sound — no guess yet");
        buffer.Add(Pcm(15900, 1660));
        var first = buffer.TakeGuess();
        Check(first is not null && first.Length == lead + 17560 && first.Take(lead).All(value => value == 0) && first[lead] == 0 && first[lead + 15900] == 15900 / 32768f && first[^1] == 17559 / 32768f && first[lead + 3200] == 3200 / 32768f,
            $"local buffer: a second of sound — the first guess holds the pause and all of it, in order ({first?.Length} samples)");
        buffer.Add(Pcm(17560, 16000));                                  // a second more while the guess is being made
        Check(buffer.TakeGuess() is null, "local buffer: while a guess is being made there is no other, whatever came");
        buffer.GuessDone();
        var waiting = buffer.TakeGuess();
        Check(waiting is not null && waiting.Length == lead + 33560 && waiting[lead + 33559] == At(33559),
            $"local buffer: the second that came meanwhile is not lost — the next guess follows at once and holds it ({waiting?.Length} samples)");
        buffer.GuessDone();
        Check(buffer.TakeGuess() is null, "local buffer: no new sound — no new guess");
        buffer.Add(Pcm(33560, 8000));                                   // half a second: not enough for the next one
        Check(buffer.TakeGuess() is null, "local buffer: half a second of new sound is not enough for a new guess");
        buffer.Add(Pcm(41560, 8220));                                   // a second and a little more since the last guess began
        var second = buffer.TakeGuess();
        Check(second is not null && second.Length == lead + 49780 && second[^1] == At(49779) && second[lead + 33559] == At(33559) && second[lead + 33560] == At(33560),
            "local buffer: a second of new sound — the guess holds the whole dictation");
        buffer.GuessDone();
        Check(buffer.TakeAll().Length == lead + 49780, "local buffer: all the sound is taken whole, with the pause in front");

        var exact = new LocalPcmBuffer();
        exact.Add(Pcm(0, 16000));
        Check(exact.TakeGuess() is { Length: var held } && held == lead + 16000, "local buffer: exactly a second of sound is enough for the first guess");

        var long_ = new LocalPcmBuffer();
        long_.Add(Pcm(0, 110 * 16000));                                  // 3.5 MB
        var tail = long_.TakeGuess();
        var window = LocalPcmBuffer.GuessSeconds;
        Check(window is >= 10 and <= 40 && tail is not null && tail.Length == lead + window * 16000 && tail[lead] == At((110 - window) * 16000) && tail[^1] == At(110 * 16000 - 1),
            $"local buffer: a long dictation — the guess is made of its last {window} s ({tail?.Length / 16000.0:0.0} s)");
        var forty = new LocalPcmBuffer();
        forty.Add(Pcm(0, 40 * 16000));
        var lastPart = forty.TakeGuess();
        Check(lastPart is not null && lastPart.Length == lead + window * 16000 && lastPart[lead + window * 16000 - 1] == At(40 * 16000 - 1), "local buffer: 40 s — the guess is the last part of it, ending with the last sample");
        Check(long_.TakeAll().Length == lead + 110 * 16000, "local buffer: the end still takes all 110 s");
        var odd = new LocalPcmBuffer();
        odd.Add(new byte[] { 1, 0, 2 });
        Check(odd.Samples == 1 && odd.TakeAll().Length == lead + 1 && odd.TakeAll()[lead] == 1 / 32768f, "local buffer: a byte without its pair is not a sample");
    }

    /// <summary>A server in place of the Hugging Face hub, on this computer: it gives the files of a model from memory, honors
    /// a Range, and can be told to cut a file short, to give other bytes, to go slowly or to refuse a file — as the net does.</summary>
    private sealed class ModelServer : IDisposable
    {
        private readonly System.Net.HttpListener _listener = new();
        private readonly Dictionary<string, byte[]> _files;
        public readonly List<string> Asked = new();                   // «name» or «name from N»
        public readonly List<string> Errors = new();                    // what went wrong on the server's side
        public readonly Dictionary<string, int> CutShort = new();     // how many more times to send only CutBytes, as a whole short answer
        public readonly Dictionary<string, int> BreakOff = new();     // how many more times to send only CutBytes and break the link
        public readonly Dictionary<string, int> Refuse = new();       // how many more times to answer 404
        public readonly Dictionary<string, int> Slow = new();         // milliseconds before every piece of 64 KB
        public readonly Dictionary<string, byte[]> OtherBytes = new();   // what to give instead of the file, once
        public int CutBytes = 1_500_000;

        /// <summary>A file the server did not have until now.</summary>
        public void Give(string name, byte[] bytes)
        {
            lock (Asked) _files[name] = bytes;
        }

        public ModelServer(Dictionary<string, byte[]> files, int port)
        {
            _files = new Dictionary<string, byte[]>(files);           // its own: a file given later must not reach the caller's list
            _listener.Prefixes.Add($"http://localhost:{port}/");
            _listener.Start();
            _ = LoopAsync();
        }

        private async Task LoopAsync()
        {
            while (_listener.IsListening)
            {
                System.Net.HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); }
                catch (Exception) { return; }                          // stopped
                _ = Task.Run(() => ServeAsync(context));
            }
        }

        private async Task ServeAsync(System.Net.HttpListenerContext context)
        {
            var response = context.Response;
            try
            {
                if (context.Request.Url!.AbsolutePath == "/control")
                {
                    // A check asks that the files be given at full speed from now on (0.1.25: the installation was stopped on purpose).
                    lock (Asked) Slow.Clear();
                    response.StatusCode = 200;
                    response.Close();
                    return;
                }
                var name = context.Request.Url!.Segments[^1];
                var range = context.Request.Headers["Range"];
                byte[] bytes;
                int slow;
                lock (Asked)
                {
                    Asked.Add(name + (range is null ? "" : $" from {range.Replace("bytes=", "").TrimEnd('-')}"));
                    if (Refuse.GetValueOrDefault(name) > 0)
                    {
                        Refuse[name]--;
                        response.StatusCode = 404;
                        response.Close();
                        return;
                    }
                    bytes = OtherBytes.TryGetValue(name, out var other) ? other : _files[name];
                    OtherBytes.Remove(name);
                    slow = Slow.GetValueOrDefault(name);
                }
                var from = 0;
                if (range is { } asked && asked.StartsWith("bytes=", StringComparison.Ordinal))
                    from = int.Parse(asked[6..].TrimEnd('-'), CultureInfo.InvariantCulture);
                if (from >= bytes.Length)
                {
                    response.StatusCode = 416;
                    response.Close();
                    return;
                }
                var piece = bytes.AsSpan(from).ToArray();
                int cut;
                bool broken;
                lock (Asked)
                {
                    cut = 0;
                    broken = false;
                    if (CutShort.GetValueOrDefault(name) > 0)
                    {
                        CutShort[name]--;
                        cut = Math.Min(CutBytes, piece.Length);
                    }
                    else if (BreakOff.GetValueOrDefault(name) > 0)
                    {
                        BreakOff[name]--;
                        cut = Math.Min(CutBytes, piece.Length);
                        broken = true;
                    }
                }
                response.StatusCode = from > 0 ? 206 : 200;
                response.ContentLength64 = cut > 0 && !broken ? cut : piece.Length;
                if (from > 0)
                    response.Headers["Content-Range"] = $"bytes {from}-{bytes.Length - 1}/{bytes.Length}";
                response.Headers["Accept-Ranges"] = "bytes";
                var sent = 0;
                while (sent < (cut > 0 ? cut : piece.Length))
                {
                    if (slow > 0)
                        await Task.Delay(slow);
                    var take = Math.Min(1 << 16, (cut > 0 ? cut : piece.Length) - sent);
                    await response.OutputStream.WriteAsync(piece.AsMemory(sent, take));
                    sent += take;
                }
                response.Close();
            }
            catch (Exception e)
            {
                lock (Asked) Errors.Add(e.GetType().Name + ": " + e.Message);
                try { response.Abort(); } catch { }
            }
        }

        public void Dispose()
        {
            _listener.Stop();
            _listener.Close();
        }
    }

    /// <summary>
    /// The store of the local model with a server of this computer in place of the hub: whole files, a link that breaks
    /// (the next attempt goes on from what is on disk), other bytes than the file (they begin from nothing), a source that
    /// refuses, a download stopped and taken up again, a second caller, files put in place by hand, a file spoiled afterwards.
    /// </summary>
    private static async Task LocalModelStoreAsync()
    {
        var random = new Random(20261209);
        byte[] Bytes(int size)
        {
            var bytes = new byte[size];
            random.NextBytes(bytes);
            return bytes;
        }
        string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var files = new Dictionary<string, byte[]> { ["encoder.onnx"] = Bytes(300_000), ["decoder.onnx"] = Bytes(2_000_000), ["tokens.txt"] = Bytes(50_000) };
        LocalModelFile[] Parts(Dictionary<string, byte[]> of) => of.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => new LocalModelFile(pair.Key, pair.Value.Length, Hash(pair.Value), "the/repo", "rev1")).ToArray();
        var port = FreeTcpPort();
        using var server = new ModelServer(files, port);
        var live = $"http://localhost:{port}/";
        var dead = $"http://localhost:{FreeTcpPort()}/";              // nothing listens there
        var root = Path.Combine(Path.GetTempPath(), "aimouse-local-model-" + Guid.NewGuid().ToString("N")[..8]);
        var journal = Path.Combine(root, "journal.log");
        Directory.CreateDirectory(root);
        AppLog.Init(journal);
        var ct = CancellationToken.None;
        // The waits between the attempts are made short: a check has no minutes.
        LocalModel Make(Dictionary<string, byte[]> of, params string[] hosts) => new(new AppPaths(Path.Combine(root, "model-" + Guid.NewGuid().ToString("N")[..6])), Parts(of), hosts,
            retryPause: TimeSpan.FromMilliseconds(30));

        // Whole files; the first source refuses, the second gives them. (The files are taken in the order of their names:
        // decoder, encoder, tokens.)
        var model = Make(files, dead, live);
        var states = new List<LocalModelState>();
        model.Changed += () => { var state = model.State; lock (states) states.Add(state); };
        model.Refresh();
        Check(model.State == LocalModelState.Missing && model.Progress == 0 && !model.IsReady && !model.IsDownloading, "local store: nothing on disk — missing, no progress");
        await model.DownloadAsync(ct);
        Check(model.IsReady && model.Error is null, $"local store: three files from the second source (the first refused) — ready ({model.State}{(model.Error is null ? "" : ": " + model.Error)})");
        Check(server.Asked.Count(name => !name.Contains(" from ")) == 3, $"local store: every file was asked for once and whole ({string.Join("; ", server.Asked)})");
        Check(model.Files.All(part => File.ReadAllBytes(model.PathOf(part.File)).SequenceEqual(files[part.File])), "local store: what is on disk is what the server gave, byte for byte");
        Check(File.Exists(Path.Combine(model.Folder, "verified.json")), "local store: the mark of the checked files is written");
        Check(model.Progress == 1 && states.Contains(LocalModelState.Downloading) && states.IndexOf(LocalModelState.Downloading) < states.IndexOf(LocalModelState.Ready),
            "local store: the listeners heard «downloading» and then «ready»");
        model.Refresh();
        Check(model.IsReady, "local store: a look at the disk again — still ready, without one request");
        await model.DownloadAsync(ct);
        Check(server.Asked.Count == 3, "local store: asked to download what is in place, it asks the net for nothing");

        // A short answer (a proxy that ends the answer early): the next attempt goes on from what is on disk.
        server.Asked.Clear();
        server.CutShort["decoder.onnx"] = 1;
        var cut = Make(files, live);
        await cut.DownloadAsync(ct);
        Check(cut.IsReady && File.ReadAllBytes(cut.PathOf("decoder.onnx")).SequenceEqual(files["decoder.onnx"]), $"local store: a file the link cut short is completed — ready ({cut.State}{(cut.Error is null ? "" : ": " + cut.Error)})");
        Check(server.Asked.Contains("decoder.onnx from 1500000"), $"local store: after the short answer the next request asks for the rest from the 1500000th byte ({string.Join("; ", server.Asked.Where(name => name.StartsWith("decoder")))})");
        Check(server.Asked.Count(name => name.StartsWith("decoder.onnx")) == 2 && File.ReadAllBytes(cut.PathOf("decoder.onnx")).SequenceEqual(files["decoder.onnx"]),
            "local store: the rest was asked for once — what came was written after what was on disk, and the file is whole (not begun again)");

        // A link that breaks off (the connection is reset): the file is completed all the same — from what did come, or
        // from nothing when hardly anything did; what is on disk in the end is the file, byte for byte.
        server.Asked.Clear();
        server.BreakOff["decoder.onnx"] = 1;
        var broken = Make(files, live);
        await broken.DownloadAsync(ct);
        var asked = server.Asked.Where(name => name.StartsWith("decoder.onnx")).ToList();
        Check(broken.IsReady && File.ReadAllBytes(broken.PathOf("decoder.onnx")).SequenceEqual(files["decoder.onnx"]),
            $"local store: a link that breaks off in the middle — the file is completed all the same ({broken.State}{(broken.Error is null ? "" : ": " + broken.Error)})");
        Check(asked.Count == 2 && asked[0] == "decoder.onnx" && File.ReadAllText(journal).Contains("attempt 1 of 6"),
            $"local store: one more attempt was enough — from what did come, or from nothing ({string.Join("; ", asked)})");

        // Other bytes than the file, of the right length: the checksum says no, and the file begins from nothing.
        server.Asked.Clear();
        var spoiled = (byte[])files["tokens.txt"].Clone();
        spoiled[^1] ^= 0xFF;
        server.OtherBytes["tokens.txt"] = spoiled;
        var wrong = Make(files, live);
        await wrong.DownloadAsync(ct);
        var tokens = server.Asked.Where(name => name.StartsWith("tokens.txt")).ToList();
        Check(wrong.IsReady && File.ReadAllBytes(wrong.PathOf("tokens.txt")).SequenceEqual(files["tokens.txt"]), "local store: other bytes of the right length are not taken — the file is asked for again and comes right");
        Check(tokens.Count == 2 && tokens[0] == "tokens.txt" && tokens[1] == "tokens.txt", $"local store: after the wrong bytes the file begins from nothing, not from what was on disk ({string.Join("; ", tokens)})");
        Check(File.ReadAllText(journal).Contains(Text.T("Контрольная сумма скачанного файла не совпала")), "local store: the journal says the checksum did not match");

        // A source that always refuses: six attempts at the file, then «failed» with the reason; the file before it is in place.
        server.Asked.Clear();
        server.Refuse["encoder.onnx"] = 100;
        var refused = Make(files, live);
        await refused.DownloadAsync(ct);
        var tries = server.Asked.Count(name => name.StartsWith("encoder.onnx"));
        Check(refused.State == LocalModelState.Failed && refused.Error is not null && !refused.IsReady && !File.Exists(Path.Combine(refused.Folder, "verified.json")),
            $"local store: a source that always refuses — failed, and the reason is kept («{refused.Error}»)");
        Check(tries == 6 && server.Asked.Contains("decoder.onnx") && !server.Asked.Any(name => name.StartsWith("tokens.txt")),
            $"local store: six attempts at the file and no more; the file before it is in place, the one after it is not asked for ({tries})");
        Check(refused.Progress > 0 && refused.Progress < 1, $"local store: what did come is still counted on disk ({refused.Progress:P0})");
        server.Refuse.Clear();
        await refused.DownloadAsync(ct);
        Check(refused.IsReady, "local store: asked again later, it goes on and is ready");

        // Stopped by the user in the middle: what is on disk stays, and the next one goes on from there.
        server.Asked.Clear();
        var big = new Dictionary<string, byte[]> { ["big.onnx"] = Bytes(24_000_000) };
        server.Give("big.onnx", big["big.onnx"]);
        server.Slow["big.onnx"] = 4;                                   // about 1,5 s for the whole file
        var stopped = Make(big, live);
        var stopping = stopped.DownloadAsync(ct);
        await Task.Delay(500);
        stopped.Stop();
        await stopping;
        var part = new FileInfo(stopped.PathOf("big.onnx") + ".part");
        Check(stopped.State == LocalModelState.Missing && stopped.Progress > 0 && stopped.Progress < 1 && part.Exists && part.Length > 0 && part.Length < big["big.onnx"].Length,
            $"local store: stopped in the middle — missing, and {stopped.Progress:P0} of the file is on disk ({part.Length:N0} B; asked: {string.Join("; ", server.Asked)}; journal: {string.Join(" | ", File.ReadLines(journal).Where(line => line.Contains("big.onnx")).Take(3))}; server: {string.Join(" | ", server.Errors.Take(3))})");
        server.Slow.Clear();
        await stopped.DownloadAsync(ct);
        var resumed = server.Asked.FirstOrDefault(name => name.StartsWith("big.onnx from "));
        Check(stopped.IsReady && resumed == $"big.onnx from {part.Length}", $"local store: the next download asks for the rest from the {part.Length:N0}th byte («{resumed}»)");

        // Two callers at once: one download.
        server.Asked.Clear();
        var twice = Make(files, live);
        await Task.WhenAll(twice.DownloadAsync(ct), twice.DownloadAsync(ct));
        Check(twice.IsReady && server.Asked.Count == 3, $"local store: two callers at once — one download ({server.Asked.Count} requests: {string.Join("; ", server.Asked)}; {string.Join(" | ", File.ReadLines(journal).Where(line => line.Contains("local model:")).TakeLast(3))})");

        // Files put in place by hand (no mark): they are only checked, nothing is asked of the net.
        server.Asked.Clear();
        var placed = Make(files, dead);
        Directory.CreateDirectory(placed.Folder);
        foreach (var pair in files)
            File.WriteAllBytes(placed.PathOf(pair.Key), pair.Value);
        File.WriteAllBytes(placed.PathOf("tokens.txt") + ".part", new byte[10]);      // left by a download before the files came
        placed.Refresh();
        Check(placed.State == LocalModelState.Missing && placed.Progress == 1, "local store: files put in place without the mark — all on disk, but not ready until they are checked");
        await placed.DownloadAsync(ct);
        Check(placed.IsReady && server.Asked.Count == 0 && !File.Exists(placed.PathOf("tokens.txt") + ".part"),
            "local store: whole files of the right checksum are only checked — the net is not asked, and what a download began is removed");

        // A file spoiled afterwards is not a model any more.
        await using (var shortened = new FileStream(placed.PathOf("decoder.onnx"), FileMode.Open, FileAccess.Write, FileShare.None))
            shortened.SetLength(1000);
        placed.Refresh();
        Check(placed.State == LocalModelState.Missing && !placed.IsReady, "local store: a file that lost its end — not ready, whatever the mark says");
        Check(placed.Delete() && !Directory.Exists(placed.Folder) && placed.State == LocalModelState.Missing && placed.Progress == 0, "local store: the files can be removed — nothing on disk");

        try { Directory.Delete(root, true); } catch { }
    }

    /// <summary>
    /// The local engine with the real model on recordings, the way the program uses it. The four files of the model are
    /// copied into a data folder of their own (the one of the user is never touched) and checked by their hashes; then every
    /// recording goes through the service — <c>batch</c>: a finished recording; <c>live</c>: the sound is fed at the speed it
    /// comes from the mouse, the guesses of the pill are written with their time, then the end. No mouse, no insertion.
    /// </summary>
    private static async Task<int> LocalAsync(string data, string int8, string full, string mode, string[] wavs)
    {
        if (mode is not ("batch" or "live") || wavs.Length == 0)
        {
            Console.WriteLine("usage: local <data dir> <int8 dir> <fp32 dir> <batch|live> <wav>...");
            return 2;
        }
        var paths = new AppPaths(data);
        var model = new AiMouseDictation.Core.Engines.Local.LocalModel(paths);
        Directory.CreateDirectory(model.Folder);
        foreach (var part in AiMouseDictation.Core.Engines.Local.LocalModel.Parts)
        {
            var from = Path.Combine(part.File.EndsWith(".int8.onnx") || part.File == "tokens.txt" ? int8 : full, part.File);
            var to = model.PathOf(part.File);
            // A source that is not there leaves the file to the real download (and to what a stopped one left on disk).
            if (File.Exists(from) && (!File.Exists(to) || new FileInfo(to).Length != part.Size))
                File.Copy(from, to, overwrite: true);
        }
        model.Refresh();
        Console.WriteLine($"model: {model.State}, {model.Progress:P0} on disk in {model.Folder}");
        var journal = Path.Combine(data, "app.log");
        AppLog.Init(journal);
        var clock = Stopwatch.StartNew();
        await model.DownloadAsync(CancellationToken.None);      // whole files of the right hash only need the check; the rest is downloaded for real
        Console.WriteLine($"model: {model.State} after {clock.Elapsed.TotalSeconds:0.0} s (the check of the hashes, and the download of what is missing)");
        foreach (var line in File.ReadLines(journal))
            Console.WriteLine("journal: " + line);
        var service = new AiMouseDictation.Core.Engines.Local.LocalService(model);
        foreach (var wav in wavs)
        {
            var bytes = File.ReadAllBytes(wav);
            var seconds = WavReader.Read(wav).DurationSeconds;
            Console.WriteLine($"=== {Path.GetFileName(Path.GetDirectoryName(wav))}/{Path.GetFileName(wav)}  {seconds:0.0} s of sound");
            if (mode == "batch")
            {
                var watch = Stopwatch.StartNew();
                var result = await service.TranscribeAsync(bytes, seconds, SessionLanguage.Default, [], CancellationToken.None);
                Console.WriteLine($"batch: recognized in {watch.Elapsed.TotalSeconds:0.00} s — {result.ModelId}");
                Console.WriteLine("TEXT: " + result.Text);
                continue;
            }
            var live = service.CreateLive(SessionLanguage.Default, [])!;
            var guesses = new List<(double At, int Change, string Text)>();
            live.Partial += text => { lock (guesses) guesses.Add((clock.Elapsed.TotalSeconds, 0, text)); };
            var start = clock.Elapsed.TotalSeconds;
            await live.BeginAsync(CancellationToken.None);
            await FeedRealTimeAsync(live, WavReader.Read(wav).Pcm16k, CancellationToken.None);
            var fed = clock.Elapsed.TotalSeconds - start;
            var finish = Stopwatch.StartNew();
            var final = await live.FinishAsync(TimeoutPolicy.LiveFinal, bytes.Length / 2, CancellationToken.None);
            var waited = finish.Elapsed.TotalSeconds;
            await live.DisposeAsync();
            (double At, int Change, string Text)[] shown;
            lock (guesses) shown = guesses.ToArray();
            Console.WriteLine($"live: the sound was fed in {fed:0.0} s, {shown.Length} guess(es) on the pill; the end waited {waited:0.00} s");
            string? last = null;
            foreach (var (at, _, text) in shown)
            {
                if (text == last)
                    continue;
                last = text;
                Console.WriteLine($"{at - start,6:0.00}s  {(text.Length > 110 ? text[..110] + "…" : text)}");
            }
            Console.WriteLine("INSERTED: " + final?.Text);
            Console.WriteLine($"words: last guess {Words(last)}, inserted {Words(final?.Text)}");
        }
        foreach (var line in File.ReadLines(journal).Where(line => line.Contains("local")))
            Console.WriteLine("journal: " + line);
        return 0;

        static int Words(string? text) => (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
    }

    /// <summary>
    /// Feeds a recording to a live session at the speed the sound arrives from the mouse. A plain Task.Delay(20) per 20 ms
    /// piece does not do that on this system: the timer ticks every 15.6 ms, so a delay of 20 ms takes 31 — a replay ran at
    /// 0.64× of real time (39 s of sound were sent in 60 s), which is a slow network for the cloud, not the user's case.
    /// </summary>
    private static async Task FeedRealTimeAsync(ILiveTranscriber live, ReadOnlyMemory<byte> pcm, CancellationToken ct)
    {
        const int chunk = 16000 * 2 / 50;
        var clock = Stopwatch.StartNew();
        for (var offset = 0; offset < pcm.Length; offset += chunk)
        {
            var take = Math.Min(chunk, pcm.Length - offset);
            await live.FeedAsync(pcm.Slice(offset, take), ct);
            var wait = TimeSpan.FromMilliseconds((offset + take) / (double)chunk * 20) - clock.Elapsed;
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, ct);
        }
    }

    /// <summary>
    /// Replays a recording to the cloud the way the program streams a dictation and writes out what the pill would have
    /// shown over time — the running guess of the recognizer, at every change with its time — against the text that would be
    /// inserted, and the words that differ between the two. Nothing else of the program runs: no mouse, no insertion, no
    /// clipboard. For the question «the words on the pill were others than the inserted ones». With <paramref name="tailSilence"/>
    /// the button is held that many seconds longer than the sound. The program's journal lines of the end of the stream
    /// are written to a file of their own and shown.
    /// </summary>
    private static async Task<int> ReplayPartsAsync(string path, double tailSilence = 0, bool late = false)
    {
        if (!File.Exists(path))
        {
            Console.WriteLine("WAV not found: " + path);
            return 2;
        }
        var wav = WavReader.Read(path);
        var pcm = wav.Pcm16k;
        if (tailSilence > 0)
            pcm = [.. pcm, .. new byte[(int)(tailSilence * 16000) * 2]];
        Console.WriteLine($"wav {Path.GetFileName(path)}: {wav.Rate} Hz, {pcm.Length / 32000.0:0.0}s fed (tail silence {tailSilence:0.0}s)");
        var service = new MicLinkService(new MicLinkOptions());
        var live = service.CreateLive(SessionLanguage.Default, [])!;
        var clock = Stopwatch.StartNew();
        var shown = new List<(double At, string Text)>();
        live.Partial += text => { lock (shown) shown.Add((clock.Elapsed.TotalSeconds, text)); };
        if (late)
        {
            // The whole recording is handed over before there is a connection — a dictation whose first node of the cloud
            // does not answer: the sound must be kept, and nothing may wait on the way.
            for (var offset = 0; offset < pcm.Length; offset += 640)
                await live.FeedAsync(pcm.AsMemory(offset, Math.Min(640, pcm.Length - offset)), CancellationToken.None);
            var fed = clock.Elapsed.TotalSeconds;
            await live.BeginAsync(CancellationToken.None);
            Console.WriteLine($"late: {pcm.Length / 32000.0:0.0} s of sound fed in {fed:0.00} s, the connection came {clock.Elapsed.TotalSeconds:0.00} s after the start");
        }
        else
        {
            await live.BeginAsync(CancellationToken.None);
            await FeedRealTimeAsync(live, pcm, CancellationToken.None);
        }
        var finished = clock.Elapsed.TotalSeconds;
        var journal = Path.Combine(Path.GetTempPath(), "aimouse-wav-parts-" + Guid.NewGuid().ToString("N") + ".log");
        AppLog.Init(journal);
        var finishClock = Stopwatch.StartNew();
        var result = await live.FinishAsync(TimeoutPolicy.LiveFinal, pcm.Length / 2, CancellationToken.None);   // the deadline the program gives
        var finishSeconds = finishClock.Elapsed.TotalSeconds;
        await live.DisposeAsync();
        Console.WriteLine($"--- the program's wait for the cloud's answer: {finishSeconds:0.00} s of the {TimeoutPolicy.LiveFinal.TotalSeconds:0} s allowed");
        foreach (var line in File.ReadLines(journal).Where(line => line.Contains("MicLink:")))
            Console.WriteLine("journal: " + line);
        try { File.Delete(journal); } catch { }
        var finalText = result?.Text ?? "";
        (double At, string Text)[] changes;
        lock (shown) changes = shown.ToArray();
        Console.WriteLine($"--- what the pill showed ({changes.Length} changes in {finished:0.0} s):");
        foreach (var (at, text) in changes)
            Console.WriteLine($"{at,5:0.00}s  {text}");
        Console.WriteLine("--- what would be inserted (the final answer of the recognizer, " + (clock.Elapsed.TotalSeconds - finished).ToString("0.0") + " s after the sound ended):");
        Console.WriteLine("INSERTED: " + finalText);
        var lastShown = changes.Length == 0 ? "" : changes[^1].Text;
        var shownOnly = TranscriptDiff.Segments(lastShown, finalText).Where(segment => segment.IsCut).Select(segment => segment.Text.Trim()).Where(text => text.Length > 0).ToList();
        var newOnly = TranscriptDiff.Segments(finalText, lastShown).Where(segment => segment.IsCut).Select(segment => segment.Text.Trim()).Where(text => text.Length > 0).ToList();
        Console.WriteLine("--- words of the last guess that are not in the inserted text: " + (shownOnly.Count == 0 ? "none" : ""));
        foreach (var text in shownOnly)
            Console.WriteLine("   shown, not inserted: " + text);
        Console.WriteLine("--- words of the inserted text that the last guess did not have: " + (newOnly.Count == 0 ? "none" : ""));
        foreach (var text in newOnly)
            Console.WriteLine("   inserted, not shown: " + text);
        Console.WriteLine($"words: shown {lastShown.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length}, inserted {finalText.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length}");
        return 0;
    }

    /// <summary>
    /// The same replay with the cloud's raw messages on screen: what kind of message came when (the running guess, a finished
    /// part, the final answer), when the cloud closed the connection, and how long the program would have waited for the final
    /// answer and what it would have inserted. Only the cloud is touched — no mouse, no insertion, no clipboard; the key
    /// travels to the cloud in every frame as the program sends it and is never printed.
    /// </summary>
    private static async Task<int> CloudTraceAsync(string path, int runs, double tailSilence)
    {
        if (!File.Exists(path))
        {
            Console.WriteLine("WAV not found: " + path);
            return 2;
        }
        var wav = WavReader.Read(path);
        var pcm = wav.Pcm16k;
        if (tailSilence > 0)
            pcm = [.. pcm, .. new byte[(int)(tailSilence * 16000) * 2]];       // as if the button were held longer than the speech
        var options = new MicLinkOptions();
        for (var run = 1; run <= runs; run++)
        {
            Console.WriteLine($"=== run {run} of {runs}: {Path.GetFileName(Path.GetDirectoryName(path))}, {pcm.Length / 32000.0:0.0}s fed (tail silence {tailSilence:0.0}s), language {options.DefaultLanguage}, node {options.Urls[0]}");
            var code = await CloudTraceOnceAsync(options, pcm);
            if (code != 0)
                return code;
            if (run < runs)
                await Task.Delay(3000);
        }
        return 0;
    }

    private static async Task<int> CloudTraceOnceAsync(MicLinkOptions options, byte[] pcm)
    {
        const int feedBytes = 16000 * 2 / 50;          // 20 ms per feed, as the sound arrives from the mouse
        const int chunkBytes = 2800 * 2;               // one frame to the cloud: 1400 samples at 8 kHz
        var tailSeconds = TimeoutPolicy.LiveFinal.TotalSeconds + 10;   // how long to watch the cloud after the end of the stream
        using var ws = new ClientWebSocket();
        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
        using var connect = new CancellationTokenSource(TimeoutPolicy.Connect);
        try
        {
            await ws.ConnectAsync(new Uri(options.Urls[0]), connect.Token);
        }
        catch (Exception e)
        {
            Console.WriteLine("connect failed: " + e.Message);
            return 3;
        }
        var clientId = Guid.NewGuid().ToString().ToUpperInvariant();
        var clock = Stopwatch.StartNew();
        var pending = new List<byte>();
        var outbox = System.Threading.Channels.Channel.CreateUnbounded<byte[]>();
        long queued = 0, accepted = 0;
        var fin = new List<string>();
        var mid = "";
        var last = "";
        var answerAt = double.PositiveInfinity;        // when the program's reader would be done: the final answer, or the close
        var partAt = double.PositiveInfinity;          // when the last finished part came
        using var stop = new CancellationTokenSource();

        async Task SendAsync(string content, bool start, bool end)
        {
            var frame = new MicLinkFrame(clientId, content, options.ApiKey, options.DefaultLanguage, start ? 1 : 0, end ? 1 : 0,
                options.Serial, options.Serial, options.Serial, "1", "wpgs", "8k");
            await ws.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(frame)), WebSocketMessageType.Text, true, stop.Token);
        }

        var reader = Task.Run(async () =>
        {
            var buffer = new byte[16 * 1024];
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    var sb = new StringBuilder();
                    WebSocketReceiveResult res;
                    do
                    {
                        res = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), stop.Token);
                        if (res.MessageType == WebSocketMessageType.Close)
                        {
                            var at = clock.Elapsed.TotalSeconds;
                            if (double.IsPositiveInfinity(answerAt))
                                answerAt = at;
                            Console.WriteLine($"{at,6:0.00}s  THE CLOUD CLOSED THE CONNECTION ({res.CloseStatus})");
                            return;
                        }
                        sb.Append(Encoding.UTF8.GetString(buffer, 0, res.Count));
                    } while (!res.EndOfMessage);
                    if (res.MessageType != WebSocketMessageType.Text)
                        continue;
                    var time = clock.Elapsed.TotalSeconds;
                    string text = "", type = "(a message without text)", status;
                    using (var doc = JsonDocument.Parse(sb.ToString()))
                    {
                        var root = doc.RootElement;
                        status = Status(root);
                        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
                        {
                            text = data.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
                            type = data.TryGetProperty("type", out var ty) && ty.ValueKind == JsonValueKind.String ? ty.GetString() ?? "?" : "?";
                        }
                    }
                    switch (type)
                    {
                        case "MID":
                            if (text != mid)
                            {
                                mid = text;
                                Console.WriteLine($"{time,6:0.00}s  draft    {TranscriptAssembly.Assemble([.. fin, mid])}{status}");
                            }
                            break;
                        case "FIN" when text.Length > 0:
                            fin.Add(text);
                            partAt = time;
                            Console.WriteLine($"{time,6:0.00}s  PART     {text}{status}");
                            break;
                        case "LAST":
                            last = text;
                            answerAt = time;
                            Console.WriteLine($"{time,6:0.00}s  FINAL    {text}{status}");
                            break;
                        default:
                            Console.WriteLine($"{time,6:0.00}s  {type} ({text.Length} chars){status}{(text.Length is > 0 and <= 200 ? ": " + text : "")}");
                            break;
                    }
                }
            }
            catch (Exception e) when (e is OperationCanceledException or WebSocketException or ObjectDisposedException)
            {
                var at = clock.Elapsed.TotalSeconds;
                if (double.IsPositiveInfinity(answerAt))
                    answerAt = at;
                Console.WriteLine($"{at,6:0.00}s  the connection ended ({e.GetType().Name})");
            }
        });

        var sender = Task.Run(async () =>
        {
            try
            {
                await foreach (var chunk in outbox.Reader.ReadAllAsync(stop.Token))
                {
                    await SendAsync(Convert.ToBase64String(AudioMath.ToBytes(AudioMath.Decimate2(AudioMath.ToSamples(chunk)))), Interlocked.Read(ref accepted) == 0, false);
                    Interlocked.Add(ref accepted, chunk.Length);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or WebSocketException or ObjectDisposedException)
            {
                Console.WriteLine($"{clock.Elapsed.TotalSeconds,6:0.00}s  a send failed ({e.GetType().Name})");
            }
        });

        for (var offset = 0; offset < pcm.Length; offset += feedBytes)
        {
            var take = Math.Min(feedBytes, pcm.Length - offset);
            pending.AddRange(pcm.AsMemory(offset, take).Span);
            while (pending.Count >= chunkBytes)
            {
                var chunk = new byte[chunkBytes];
                pending.CopyTo(0, chunk, 0, chunkBytes);
                pending.RemoveRange(0, chunkBytes);
                Interlocked.Add(ref queued, chunkBytes);
                outbox.Writer.TryWrite(chunk);
            }
            // real time, whatever the timer's granularity: the next piece is due when its 20 ms of sound have passed
            var wait = TimeSpan.FromMilliseconds((offset + take) / (double)feedBytes * 20) - clock.Elapsed;
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, stop.Token);
        }
        var soundOverAt = clock.Elapsed.TotalSeconds;
        // The program's finish: let the sends catch up (at most half of the 6 s), tell the cloud the sound is over, wait for the answer.
        while (Interlocked.Read(ref queued) > Interlocked.Read(ref accepted) && clock.Elapsed.TotalSeconds - soundOverAt < 2.5)
            await Task.Delay(50, stop.Token);
        var unsent = (Interlocked.Read(ref queued) - Interlocked.Read(ref accepted)) / 32000.0;
        if (unsent > 0)
            Console.WriteLine($"{unsent:0.0} s of sound still unsent after 2.5 s: the program gives the live result up here");
        await SendAsync("", false, true);
        var endAt = clock.Elapsed.TotalSeconds;
        Console.WriteLine($"--- the sound is over at {soundOverAt:0.00} s; the cloud is told so at {endAt:0.00} s ({endAt - soundOverAt:0.00} s later){(double.IsPositiveInfinity(partAt) ? ", no finished part yet" : $", {endAt - partAt:0.00} s after the last finished part")}");
        var limit = endAt + tailSeconds;
        while (!reader.IsCompleted && clock.Elapsed.TotalSeconds < limit)
        {
            await Task.Delay(50, stop.Token);
            // after the final message: three more seconds to see whether the cloud closes the connection, then enough
            if (!double.IsPositiveInfinity(answerAt) && clock.Elapsed.TotalSeconds > answerAt + 3)
                break;
        }
        if (!reader.IsCompleted)
        {
            Console.WriteLine($"{clock.Elapsed.TotalSeconds,6:0.00}s  the cloud keeps the connection open and says nothing more");
            stop.Cancel();
            try { ws.Abort(); } catch { }
        }
        try { await sender; } catch { }
        try { await reader; } catch { }
        var answered = answerAt - soundOverAt <= TimeoutPolicy.LiveFinal.TotalSeconds;
        var inserted = TranscriptAssembly.Assemble(answered ? [.. fin, last] : [.. fin, ""]);
        Console.WriteLine("--- the last running guess on the pill: " + TranscriptAssembly.Assemble([.. fin, mid]));
        Console.WriteLine("--- what the program inserts:     " + inserted);
        Console.WriteLine(answered
            ? $"--- the program waited {Math.Max(0, answerAt - soundOverAt):0.00} s of the {TimeoutPolicy.LiveFinal.TotalSeconds:0} s allowed; the text is built of {fin.Count} finished part(s) + the final message"
            : $"--- NO final message within the {TimeoutPolicy.LiveFinal.TotalSeconds:0} s: the program waited the whole time and inserts {fin.Count} finished part(s) only — the words of the last running guess are dropped");
        return 0;

        static string Status(JsonElement root)
        {
            if (!root.TryGetProperty("status", out var status) || status.ValueKind != JsonValueKind.Number || status.GetInt32() == 200)
                return "";
            var message = root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
            return $" [status {status.GetInt32()}{(message is null ? "" : ": " + message)}]";
        }
    }

    private sealed class WavCapture(byte[] pcm) : IAudioCapture
    {
        private CancellationTokenSource? _cts;
        private Task? _push;
        private float _peak;
        public event Action<ReadOnlyMemory<byte>>? Pcm;
        public event Action<float>? Level;
        public event Action<string>? DeviceChanged;
        public event Action<string>? EngineDied;

        public Task StartAsync(CancellationToken ct)
        {
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _push = Task.Run(async () =>
            {
                const int chunk = 1600;        // 50 ms
                var clock = Stopwatch.StartNew();
                for (var offset = 0; offset < pcm.Length && !token.IsCancellationRequested; offset += chunk)
                {
                    var due = TimeSpan.FromMilliseconds((offset + chunk) / 32.0);
                    if (clock.Elapsed < due)
                    {
                        try { await Task.Delay(due - clock.Elapsed, token); } catch (OperationCanceledException) { }
                    }
                    var take = Math.Min(chunk, pcm.Length - offset);
                    var piece = pcm.AsMemory(offset, take);
                    var level = AudioMath.Level(AudioMath.ToSamples(piece.Span));
                    _peak = Math.Max(_peak, level);
                    Pcm?.Invoke(piece);
                    Level?.Invoke(level);
                }
                // the key is still held: silence until finalize
                while (!token.IsCancellationRequested)
                {
                    Level?.Invoke(0f);
                    try { await Task.Delay(50, token); } catch (OperationCanceledException) { }
                }
            }, token);
            return Task.CompletedTask;
        }

        public async Task<CaptureResult> StopAsync(CancellationToken ct)
        {
            _cts?.Cancel();
            try { if (_push is not null) await _push; } catch { }
            return new CaptureResult(pcm.Length / 2, _peak, PeakTrustworthy: true);
        }

        public ValueTask DisposeAsync()
        {
            _cts?.Cancel();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Drives the real coordinator with a fake microphone fed by the WAV; insertion is captured, the clipboard is untouched.</summary>
    private static async Task<string?> RunCoordinatorAsync(byte[] pcm)
    {
        var dir = Path.Combine(Path.GetTempPath(), "aimouse-coord-" + Guid.NewGuid().ToString("N")[..8]);
        var paths = new AppPaths(dir);
        AppLog.Init(Path.Combine(dir, "app.log"));
        var settings = new SettingsStore(paths.SettingsFile);
        settings.Update(s => s.AudioSource = AudioSource.SystemMic);
        string? inserted = null;
        var states = new List<string>();
        var services = new CoordinatorServices(
            settings, new MouseHub(), () => new MicLinkService(new MicLinkOptions()),
            new NullInsertion(t => inserted = t), new NullForegroundTracker(), paths, new HistoryStore(paths),
            SystemMicrophoneFactory: () => new WavCapture(pcm));
        await using var coordinator = new DictationCoordinator(services);
        coordinator.StateChanged += (_, next) => { lock (states) states.Add(next.Kind + (next.Locked ? "(locked)" : "") + (next.Outcome is { } o ? $"[{o}]" : "") + (next.Failure is { } f ? $"[{f}]" : "")); };
        var notices = new List<string>();
        coordinator.NoticeRaised += n => { lock (notices) notices.Add(n.Text); };
        coordinator.Handle(HotkeyIntent.Begin, SessionLanguage.Default);
        await Task.Delay(pcm.Length / 2 * 1000 / 16000 + 1500);
        coordinator.Handle(HotkeyIntent.Finalize);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (coordinator.State.IsActive && DateTime.UtcNow < deadline)
            await Task.Delay(100);
        lock (states) Console.WriteLine("states: " + string.Join(" -> ", states));
        try { Console.WriteLine("---- log" + Environment.NewLine + File.ReadAllText(Path.Combine(dir, "app.log"))); } catch { }
        lock (notices) Console.WriteLine("notices: " + (notices.Count == 0 ? "-" : string.Join(" | ", notices)));
        var rows = new HistoryStore(paths).Query();
        Console.WriteLine($"history rows: {rows.Count}{(rows.Count > 0 ? $", status {rows[0].Status}, words {rows[0].Words}, {rows[0].AudioDurationSeconds:0.0}s" : "")}");
        // The finished record must carry the transcript and the outcome: History is built from it.
        Check(rows.Count == 1 && rows[0].Status == SessionStatus.Inserted && rows[0].RawTranscript == inserted && rows[0].AudioDurationSeconds > 40,
            "history: finished session is saved with its transcript and outcome (regression: it stayed «recorded» and History was empty)");
        var audio = Directory.Exists(paths.Recordings) ? Directory.GetFiles(paths.Recordings, "*.wav", SearchOption.AllDirectories) : [];
        Console.WriteLine($"recorded audio files: {audio.Length}{(audio.Length > 0 ? $", {new FileInfo(audio[0]).Length / 32000.0:0.0}s" : "")}");
        try { Directory.Delete(dir, true); } catch { }
        return inserted;
    }

    // ---------------------------------------------------------------- real mouse

    private static int Dongle()
    {
        var info = MouseHub.FindMouse();
        if (info is null)
        {
            Console.WriteLine("FAIL mouse not found");
            return 1;
        }
        Console.WriteLine($"mouse: VID {info.VendorId:X4} PID {info.ProductId:X4} UP 0x{info.UsagePage:X4} in {info.InputReportLength} out {info.OutputReportLength} FW {info.Version}");
        Console.WriteLine(info.Path);
        return 0;
    }

    private const uint GENERIC_READ = 0x80000000, FILE_FLAG_OVERLAPPED = 0x40000000, OPEN_EXISTING = 3;
    private const nint INVALID_HANDLE = -1;

    [StructLayout(LayoutKind.Sequential)]
    private struct OVERLAPPED
    {
        public nint Internal, InternalHigh;
        public uint Offset, OffsetHigh;
        public nint hEvent;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern nint CreateFileW(string name, uint access, uint share, nint security, uint creation, uint flags, nint templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint CreateEventW(nint security, bool manualReset, bool initialState, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ResetEvent(nint handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(nint handle);



    /// <summary>The kernel keeps writing into a read's buffer after ReadFile returns, so the buffer must not move
    /// until the request is over. On a pipe, which takes the same kernel path as the mouse's HID reads and needs
    /// no mouse: a read is left pending, the GC is forced to move memory, the freed space is refilled, then the
    /// other end answers. The answer must come back inside the read buffer. With <paramref name="demo"/> the
    /// first round reads the way the mouse used to be read (a plain managed buffer) to show where the answer goes.</summary>
    /// <summary>The two interface languages stay whole: every Russian text the sources pass to Text.T() (and every
    /// Description attribute) has its English with the same numbered holes, no Russian text is left outside them,
    /// and the English table has no stale entries. Reads the sources of the repository this build was made from.</summary>
    private static bool StringsCheck()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "AiMouseDictation.slnx")))
            root = Path.GetDirectoryName(root);
        if (root is null)
        {
            Console.WriteLine("     sources not found next to this build: the texts were not checked");
            return true;
        }
        var keys = new Dictionary<string, string>();                 // Russian text -> where it is used
        var problems = new List<string>();
        var cyrillic = new Regex(@"[\u0400-\u04FF]");
        var keyPattern = new Regex(@"(?<![\w.])(?:T|Text\.T)\(\s*@?""((?:[^""\\]|\\.)*)""");
        var description = new Regex(@"\[System\.ComponentModel\.Description\(""((?:[^""\\]|\\.)*)""\)\]");
        var wrapped = new Regex(@"(?<![\w.])(?:T|Text\.T)\(\s*@?""(?:[^""\\]|\\.)*""\s*[,)]");
        var counted = new Regex(@"(?<!\w)Count\((?:[^()""]|\([^()""]*\)|""(?:[^""\\]|\\.)*"")*\)");
        var literal = new Regex(@"""((?:[^""\\]|\\.)*)""");
        var hole = new Regex(@"\{(\d+)(?::[^}]*)?\}");
        var english = AiMouseDictation.Core.Localization.EnglishTexts.Map;
        var sources = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToList();
        foreach (var path in sources)
        {
            var name = Path.GetFileName(path);
            if (name == "EnglishTexts.cs")
                continue;
            var lines = File.ReadAllLines(path);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//"))
                    continue;
                var where = $"{Path.GetRelativePath(root, path)}:{i + 1}";
                foreach (Match m in keyPattern.Matches(line))
                    keys[Unescape(m.Groups[1].Value)] = where;
                if (name == "Text.cs")
                    continue;
                foreach (Match m in description.Matches(line))
                    keys[Unescape(m.Groups[1].Value)] = where;
                if (line.TrimStart().StartsWith("["))
                    continue;
                var rest = counted.Replace(wrapped.Replace(line, ""), "");
                foreach (Match m in literal.Matches(rest))
                {
                    if (cyrillic.IsMatch(m.Groups[1].Value))
                        problems.Add($"{where}: Russian text outside Text: {m.Groups[1].Value[..Math.Min(60, m.Groups[1].Value.Length)]}");
                }
            }
        }
        foreach (var (text, where) in keys.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (!cyrillic.IsMatch(text))
                continue;
            if (!english.TryGetValue(text, out var translation))
            {
                problems.Add($"{where}: no English for \"{text}\"");
                continue;
            }
            var expected = hole.Matches(text).Select(m => m.Groups[1].Value).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var actual = hole.Matches(translation).Select(m => m.Groups[1].Value).OrderBy(x => x, StringComparer.Ordinal).ToList();
            if (!expected.SequenceEqual(actual))
                problems.Add($"{where}: the holes differ: \"{text}\" -> \"{translation}\"");
            if (translation.Trim().Length == 0)
                problems.Add($"{where}: empty English for \"{text}\"");
        }
        foreach (var stale in english.Keys.Where(k => !keys.ContainsKey(k)))
            problems.Add($"EnglishTexts.cs: no source uses \"{stale}\" any more");
        foreach (var problem in problems)
            Console.WriteLine("     " + problem);
        Console.WriteLine($"     {keys.Count} texts, {english.Count} English entries, {problems.Count} problems");
        return problems.Count == 0;

        static string Unescape(string literal) => literal.Replace(@"\\", @"\").Replace(@"\""", @"""");
    }

    /// <summary>Which `language` codes the MicLink cloud answers for model 61: replays a WAV once per code in real
    /// time and prints what came back. Usage: Checks miclink-langs speech.wav EN_US,DE_DE,...</summary>
    private static async Task<int> MicLinkLanguagesAsync(string path, string[] codes)
    {
        if (!File.Exists(path))
        {
            Console.WriteLine("WAV not found: " + path);
            return 1;
        }
        var wav = WavReader.Read(path);
        foreach (var code in codes)
        {
            var clock = Stopwatch.StartNew();
            try
            {
                var service = new MicLinkService(new MicLinkOptions(DefaultLanguage: code));
                var result = await service.TranscribeAsync(wav.Pcm16k, wav.Pcm16k.Length / 32000.0, SessionLanguage.Default, [], CancellationToken.None);
                Console.WriteLine($"{code,-8} {clock.Elapsed.TotalSeconds,5:0.0}s  \"{result.Text}\"");
            }
            catch (Exception e)
            {
                Console.WriteLine($"{code,-8} {clock.Elapsed.TotalSeconds,5:0.0}s  {e.GetType().Name}: {e.Message}");
            }
        }
        return 0;
    }

    /// <summary>Owns the mutex on this thread, asks from another thread (as a second process would), then lets go.</summary>
    private static bool SingleInstanceCheck()
    {
        var name = @"Local\AiMouseDictation.Checks." + Guid.NewGuid().ToString("N");
        if (!SingleInstance.TryAcquire(name))
            return false;
        bool second;
        var t = new Thread(() => second = SingleInstance.TryAcquire(name));
        second = true;
        t.Start();
        t.Join(3000);
        var refused = second == false;
        SingleInstance.Release();
        var taken = false;
        var t2 = new Thread(() =>
        {
            taken = SingleInstance.TryAcquire(name);
            if (taken)
                SingleInstance.Release();           // the mutex belongs to the thread that took it
        });
        t2.Start();
        t2.Join(3000);
        Console.WriteLine($"     second copy while running: {(refused ? "refused" : "ACCEPTED")}; after the first exits: {(taken ? "starts" : "refused")}");
        return refused && taken;
    }

    private static bool IoPin(bool demo)
    {
        var name = "aimouse-io-pin-" + Guid.NewGuid().ToString("N");
        using var server = new NamedPipeServerStream(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var connection = server.WaitForConnectionAsync();      // the pipe instance itself is created here
        var handle = CreateFileW(@"\\.\pipe\" + name, GENERIC_READ, 3, 0, 3, FILE_FLAG_OVERLAPPED, 0);
        if (handle == INVALID_HANDLE)
        {
            Console.WriteLine($"FAIL pipe open: {Marshal.GetLastWin32Error()}");
            return false;
        }
        try
        {
            connection.GetAwaiter().GetResult();
            var payload = new byte[64];
            payload[0] = 0xA6; payload[1] = 0x03; payload[2] = 0x4D; payload[3] = 0x62; payload[4] = 0x4C;   // an "open microphone" echo
            for (var i = 5; i < payload.Length; i++) payload[i] = 0x5C;
            if (demo) DemoUnpinnedRead(handle, server, payload);
            using var io = new OverlappedIo(handle, 64, 0);
            var read = Task.Run(() => io.Read(8000));
            Thread.Sleep(150);
            if (read.IsCompleted)
            {
                Console.WriteLine("FAIL nothing was sent yet but the read completed");
                return false;
            }
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            var ballast = new List<byte[]>(2_000);
            for (var i = 0; i < 2_000; i++) { var c = new byte[80_000]; Array.Fill(c, (byte)0xAA); ballast.Add(c); }
            server.Write(payload);
            server.Flush();
            byte[]? report = read.Wait(5000) ? read.Result : null;
            var inside = report is not null && report.AsSpan().SequenceEqual(payload);
            if (!inside)
                Console.WriteLine($"pinned read returned {(report is null ? "nothing" : $"{report.Length} bytes: {Convert.ToHexString(report.AsSpan(0, Math.Min(8, report.Length)))}")}");
            GC.KeepAlive(ballast);
            return inside;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static byte[]? _demoGot;

    /// <summary>ReadFile into a managed array that is pinned only for the call — the shape of HidFile.Read before
    /// the fix. Prints where the answer ended up.</summary>
    private static unsafe void DemoUnpinnedRead(nint handle, NamedPipeServerStream server, byte[] payload)
    {
        _demoGot = null;
        var pending = new ManualResetEventSlim();
        long before = 0, after = 0;
        var thread = new Thread(() =>
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            var buf = new byte[64];                          // as small and as young as the mouse's buffer was
            var ov = new OVERLAPPED { hEvent = CreateEventW(0, true, false, null) };
            fixed (byte* p = buf) before = (long)p;
            ResetEvent(ov.hEvent);
            if (!ReadFileOldStyle(handle, buf, 64, out _, ref ov) && Marshal.GetLastWin32Error() != 997)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "ReadFile");
            pending.Set();
            WaitForSingleObjectDemo(ov.hEvent, 8000);
            GetOverlappedResultOldStyle(handle, ref ov, out var done, false);
            fixed (byte* p = buf) after = (long)p;
            _demoGot = buf.AsSpan(0, (int)done).ToArray();
            CloseHandle(ov.hEvent);
        }) { IsBackground = true };
        thread.Start();
        pending.Wait(5000);
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        // The freed young generation is refilled with tagged blocks; one of them may now sit where the buffer was.
        // No collection may run meanwhile, or the blocks would be moved away again.
        var noGc = GC.TryStartNoGCRegion(24_000_000);
        var blocks = new List<byte[]>(200);
        byte[]? occupant = null;
        var offset = -1;
        for (var i = 0; i < 200 && occupant is null; i++)
        {
            var c = new byte[80_000];
            Array.Fill(c, (byte)0xAA);
            fixed (byte* p = c)
            {
                if ((long)p <= before && before + 64 <= (long)p + c.Length)
                {
                    occupant = c;
                    offset = (int)(before - (long)p);
                }
            }
            blocks.Add(c);
        }
        server.Write(payload);
        server.Flush();
        thread.Join(5000);
        var moved = after != 0 && before != 0 && after != before;
        var gotIt = _demoGot is not null && _demoGot.AsSpan(0, 5).SequenceEqual(payload.AsSpan(0, 5));
        var elsewhere = occupant is not null && occupant.AsSpan(offset, 5).SequenceEqual(payload.AsSpan(0, 5));
        if (noGc) GC.EndNoGCRegion();
        var got = _demoGot is null ? "nothing" : $"{_demoGot.Length} bytes {Convert.ToHexString(_demoGot.AsSpan(0, Math.Min(8, _demoGot.Length)))}";
        Console.WriteLine(moved && !gotIt
            ? $"old-style read (before the fix): the buffer moved {before:X} -> {after:X} when the GC ran; the kernel then wrote the answer to the OLD address" +
              (elsewhere ? $" (found inside another object at offset {offset})" : " (into whatever lives there now)") +
              $"; the reader itself received {got}"
            : $"old-style read (before the fix): moved={moved}, reader received {got}, stray copy={(elsewhere ? "found" : "not located")}");
        GC.KeepAlive(blocks);
    }

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "ReadFile")]
    private static extern bool ReadFileOldStyle(nint handle, byte[] buffer, uint toRead, out uint read, ref OVERLAPPED overlapped);

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "GetOverlappedResult")]
    private static extern bool GetOverlappedResultOldStyle(nint handle, ref OVERLAPPED overlapped, out uint transferred, bool wait);

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "WaitForSingleObject")]
    private static extern uint WaitForSingleObjectDemo(nint handle, uint milliseconds);

    /// <summary>A read is left pending, the GC is forced to move memory, the freed space is filled with tagged
    /// arrays and the mouse is asked for an echo (LED on). The echo must come back inside the read buffer; if it
    /// turns up inside a tagged array instead, the driver wrote through a stale address (heap corruption).</summary>
    private static async Task<int> HidPinAsync()
    {
        var info = MouseHub.FindMouse();
        if (info is null)
        {
            Console.WriteLine("FAIL mouse not found");
            return 1;
        }
        using var file = new HidFile(info);
        while (file.Read(120) is not null) { }                 // nothing queued
        // An idle mouse sleeps and answers nothing: the "open microphone" command wakes it (and is echoed).
        var awake = false;
        for (var attempt = 0; attempt < 4 && !awake; attempt++)
        {
            var written = file.Write(MouseProtocol.BuildCommand(0x62, info.OutputReportLength));
            var first = file.Read(1500);
            Console.WriteLine($"wake {attempt + 1}: write={written}, report={(first is null ? "none" : Convert.ToHexString(first.AsSpan(0, Math.Min(8, first.Length))) + $" ({first.Length} B)")}");
            awake = first is not null && Contains(first, [0xA6, 0x03, 0x4D]);
        }
        try { _ = file.Write(MouseProtocol.BuildCommand(0x63, info.OutputReportLength)); } catch { }
        if (!awake)
        {
            Console.WriteLine("FAIL mouse asleep: no answer to the wake command (touch the mouse)");
            return 2;
        }
        Thread.Sleep(300);
        while (file.Read(120) is not null) { }
        var read = Task.Run(() => file.Read(6000));
        await Task.Delay(150);
        if (read.IsCompleted)
        {
            Console.WriteLine("FAIL a report arrived before the probe started");
            return 1;
        }
        GC.Collect(2, GCCollectionMode.Forced, true, true);    // moves the pending read's buffer
        GC.WaitForPendingFinalizers();
        var canaries = new List<byte[]>(80_000);
        for (var i = 0; i < 80_000; i++)
        {
            var c = new byte[64];
            Array.Fill(c, (byte)0xAA);
            canaries.Add(c);
        }
        var arrivedEarly = read.IsCompleted;
        byte[] report;
        if (!arrivedEarly)
        {
            var written = file.Write(MouseProtocol.BuildCommand(0x62, info.OutputReportLength));   // open mic, echoed back
            var completed = await Task.WhenAny(read, Task.Delay(4000)) == read;
            if (!completed)
            {
                Console.WriteLine($"FAIL the echo never arrived (write={written})");
                return 1;
            }
            report = await read;
        }
        else report = await read;
        try { _ = file.Write(MouseProtocol.BuildCommand(0x63, info.OutputReportLength)); } catch { }   // mic off
        try { _ = file.Write(MouseProtocol.BuildCommand(0x65, info.OutputReportLength)); } catch { }   // LED off
        static bool EchoAt(byte[] c, int o) => o + 5 <= c.Length && c[o] == 0xA6 && c[o + 1] == 0x03 && c[o + 2] == 0x4D && (c[o + 3] == 0x64 || c[o + 3] == 0x65);
        var hits = 0;
        for (var i = 0; i < canaries.Count && hits < 5; i++)
            for (var o = 0; o < canaries[i].Length; o++)
                if (EchoAt(canaries[i], o))
                {
                    hits++;
                    Console.WriteLine($"  report bytes inside tagged array {i} at offset {o}");
                    break;
                }
        Console.WriteLine($"read returned {report.Length} bytes: {Convert.ToHexString(report.AsSpan(0, Math.Min(12, report.Length)))}{(arrivedEarly ? " (an earlier report completed the read)" : "")}");
        var inside = Contains(report, [0xA6, 0x03, 0x4D]) || Contains(report, [0xA6, 0x08, 0x4D]);
        if (hits > 0) Console.WriteLine("FAIL stale write: a report landed outside the read buffer");
        else if (!inside) Console.WriteLine("FAIL stale write: the read came back without the report the driver delivered");
        else Console.WriteLine("ok   the report arrived inside the read buffer after the GC moved memory");
        return hits > 0 || !inside ? 1 : 0;
    }

    private static bool Contains(byte[] haystack, byte[] needle)
    {
        for (var i = 0; i + needle.Length <= haystack.Length; i++)
        {
            var ok = true;
            for (var j = 0; j < needle.Length && ok; j++) ok = haystack[i + j] == needle[j];
            if (ok) return true;
        }
        return false;
    }

    /// <summary>Types text into a window of this process (never into anyone else's window) and reads it back.
    /// Checks SendInput typing plus the "target still in front" rule. The clipboard is not touched.</summary>
    private static async Task<int> InsertAsync(string text)
    {
        nint edit = 0, window = 0;
        var ready = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            var instance = Native.GetModuleHandleW(null);
            Native.WNDCLASSW cls = new()
            {
                Style = 0,
                WndProc = (hwnd, msg, wparam, lparam) => Native.DefWindowProcW(hwnd, msg, wparam, lparam),
                Instance = instance,
                ClassName = "AiMouseInsertCheck",
            };
            Native.RegisterClassW(ref cls);
            window = Native.CreateWindowExW(0, "AiMouseInsertCheck", "AiMouse insert check", 0x10CF0000,
                200, 200, 520, 160, 0, 0, instance, 0);
            edit = Native.CreateWindowExW(0x200, "EDIT", "", 0x40210044 | 0x80, 10, 10, 480, 100, window, 0, instance, 0);
            Native.ShowWindow(window, 5);
            Native.UpdateWindow(window);
            Native.SetFocus(edit);                   // the EDIT must own the keyboard focus, like a text field the user clicked in
            ready.SetResult();
            Native.MSG msg;
            while (Native.GetMessageW(out msg, 0, 0, 0) > 0)
            {
                Native.TranslateMessage(ref msg);
                Native.DispatchMessageW(ref msg);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await ready.Task;
        await Task.Delay(300);
        // The foreground-lock rule: tapping Alt lets this process set the foreground window (same trick as the Python tool).
        Native.INPUT alt = new() { type = 1 };
        alt.u.ki.Vk = 0x12;
        Native.INPUT altUp = alt;
        altUp.u.ki.Flags = 2;
        Native.SendInput(2, [alt, altUp], Marshal.SizeOf<Native.INPUT>());
        if (!Native.SetForegroundWindow(window))
        {
            Console.WriteLine("FAIL could not bring the test window to the front (foreground lock)");
            Native.PostMessageW(window, 0x10, 0, 0);
            return 1;
        }
        await Task.Delay(200);
        var insertion = new InsertionCoordinator(() => InsertionMode.Type);
        var outcome = insertion.InsertText(text, window);
        await Task.Delay(400);
        var sb = new StringBuilder(1024);
        Native.GetWindowTextW(edit, sb, sb.Capacity);
        var got = sb.ToString();
        var switched = insertion.InsertText("не должно попасть", Native.GetDesktopWindow());   // another "app" (desktop): copy is not possible in type mode, nothing typed
        await Task.Delay(200);
        sb.Clear();
        Native.GetWindowTextW(edit, sb, sb.Capacity);
        Console.WriteLine($"outcome={outcome}, typed='{got}', expected='{text}', desktop outcome={switched}, edit after={sb.Length}");
        Native.PostMessageW(window, 0x10, 0, 0);
        var ok = outcome == InsertOutcome.Inserted && got == text && sb.ToString() == got;
        Console.WriteLine(ok ? "RESULT: typing landed in the test window; text for another window was not typed" : "RESULT: FAILED");
        return ok ? 0 : 1;
    }

    private static string EditText(nint edit)
    {
        var builder = new StringBuilder(4096);
        Native.GetWindowTextW(edit, builder, builder.Capacity);
        return builder.ToString();
    }

    private static string TextOf(Clipboard.Snapshot? snapshot) => snapshot is null ? "<clipboard busy>" : Clipboard.TextOf(snapshot) ?? "";

    /// <summary>Waits until the user has not touched keyboard or mouse for a few seconds (a test window may take the front then).</summary>
    private static async Task WaitUntilIdleAsync(int idleMs = 3000, int limitMs = 90000)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < limitMs)
        {
            var info = new Native.LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<Native.LASTINPUTINFO>() };
            if (Native.GetLastInputInfo(ref info) && Environment.TickCount - info.dwTime >= idleMs)
                return;
            await Task.Delay(500);
        }
    }

    /// <summary>The visible top-level window whose title starts with the given text (0 when there is none).</summary>
    private static nint FindWindowByTitle(string prefix)
    {
        var found = nint.Zero;
        Native.EnumWindows((hwnd, _) =>
        {
            if (!Native.IsWindowVisible(hwnd) || found != 0)
                return true;
            var title = new StringBuilder(256);
            _ = Native.GetWindowTextW(hwnd, title, 256);
            if (title.ToString().StartsWith(prefix, StringComparison.Ordinal))
                found = hwnd;
            return true;
        }, 0);
        return found;
    }

    /// <summary>The Chromium phase of the focus check: the same, in a page of its own in an Edge app window (Electron apps such
    /// as the chat one are Chromium too, and their fields take the focus another way than Win32 edit boxes). The page's text
    /// area never had the focus, so the field has to be found by the search; Enter must arrive at the page. The page shows its
    /// text area and the Enter it received in its title. The window is closed afterwards. Skipped when Edge is not installed.</summary>
    private static async Task ChromiumPhaseAsync(string exe)
    {
        const uint WM_CLOSE = 0x0010;
        var edge = new[] { @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", @"C:\Program Files\Microsoft\Edge\Application\msedge.exe" }.FirstOrDefault(File.Exists);
        if (edge is null)
        {
            Console.WriteLine("     chromium phase skipped: no Edge");
            return;
        }
        const string title = "AiMouse focus check";
        const string pasted = "Focus restore check 42";
        var failedBefore = _failed;
        var clipboard = Clipboard.Take();                                   // the user's clipboard, put back at the end whatever happens
        var page = Path.Combine(Path.GetTempPath(), "AiMouseDictation-focus-check.html");
        File.WriteAllText(page, "<!doctype html><html><head><meta charset='utf-8'><title>" + title + "</title></head><body style='font:16px sans-serif;padding:16px'>" +
            "<p>Test page of AiMouse Dictation: nothing here is sent anywhere.</p>" +
            "<textarea id='t' placeholder='Message' style='width:520px;height:90px'></textarea>" +
            "<script>const t = document.getElementById('t'); let enter = '';" +
            "const show = () => { document.title = '" + title + " | ' + JSON.stringify({ t: t.value, e: enter }); };" +
            "t.addEventListener('input', show);" +
            "t.addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); enter = e.code + '/' + e.keyCode; show(); } });" +
            "show();</script></body></html>");
        nint window = 0;
        string[] lines;
        try
        {
            using var launcher = Process.Start(new ProcessStartInfo(edge, "--app=\"" + new Uri(page).AbsoluteUri + "\"") { UseShellExecute = false });
            launcher?.WaitForExit(10000);
            var until = DateTime.UtcNow.AddSeconds(25);
            while (window == 0 && DateTime.UtcNow < until)
            {
                window = FindWindowByTitle(title);
                if (window == 0)
                    await Task.Delay(200);
            }
            Check(window != 0, "chromium: the test page opened in an Edge window of its own");
            if (window == 0)
                return;
            await Task.Delay(1500);                                         // the page is drawn
            lines = await ProbeAsync(exe, window, focusTheField: false, extra: "--probe-enter");
            await Task.Delay(1700);                                         // the app puts the clipboard back a second after the paste
        }
        finally
        {
            if (window != 0)
                Native.PostMessageW(window, WM_CLOSE, 0, 0);
            Clipboard.Set(clipboard);
            try { File.Delete(page); } catch { }
        }
        var shown = window != 0 ? WindowTitle(window) : "";
        Check(lines.FirstOrDefault() == "True", $"chromium: without any click into the field the app found it and focused it (got {lines.FirstOrDefault() ?? "no answer"} {lines.ElementAtOrDefault(1)})");
        Check(lines.ElementAtOrDefault(2) == "Inserted" && shown.Contains("\"t\":\"" + pasted + "\""), $"chromium: the paste went into the text area (got {lines.ElementAtOrDefault(2)}, page shows {shown.Substring(Math.Min(title.Length, shown.Length))})");
        Check(lines.ElementAtOrDefault(3) == "True" && shown.Contains("\"e\":\"Enter/13\""), $"chromium: Enter arrived at the page (got {lines.ElementAtOrDefault(3)}, page shows {shown.Substring(Math.Min(title.Length, shown.Length))})");
        Check(TextOf(Clipboard.Take()) == TextOf(clipboard), "chromium: the user's clipboard is back");
        await ChromiumCaretAsync(exe, title, pasted);
    }

    /// <summary>The space in front of dictated text, in a page of Edge: the page itself focuses its text area — once empty, once with
    /// «Старый текст» before the caret. Expected: no space at the start; a space after other words; the app's look at the text before
    /// the caret says the same. The window is closed afterwards.</summary>
    private static async Task ChromiumCaretAsync(string exe, string title, string pasted)
    {
        const uint WM_CLOSE = 0x0010;
        var edge = new[] { @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", @"C:\Program Files\Microsoft\Edge\Application\msedge.exe" }.FirstOrDefault(File.Exists);
        if (edge is null)
            return;
        var failedBefore = _failed;
        var clipboard = Clipboard.Take();
        const string old = "Старый текст";
        foreach (var withText in new[] { false, true })
        {
            var page = Path.Combine(Path.GetTempPath(), "AiMouseDictation-caret-check.html");
            File.WriteAllText(page, "<!doctype html><html><head><meta charset='utf-8'><title>" + title + "</title></head><body style='font:16px sans-serif;padding:16px'>" +
                "<p>Test page of AiMouse Dictation: nothing here is sent anywhere.</p>" +
                "<textarea id='t' style='width:520px;height:90px'></textarea>" +
                "<script>const t = document.getElementById('t'); let enter = '';" +
                (withText ? "t.value = '" + old + "';" : "") +
                "const show = () => { document.title = '" + title + " | ' + JSON.stringify({ t: t.value, e: enter }); };" +
                "t.addEventListener('input', show); t.addEventListener('focus', show);" +
                "show(); setTimeout(() => { t.focus(); t.setSelectionRange(t.value.length, t.value.length); show(); }, 300);</script></body></html>");
            nint window = 0;
            var lines = Array.Empty<string>();
            try
            {
                using var launcher = Process.Start(new ProcessStartInfo(edge, "--app=\"" + new Uri(page).AbsoluteUri + "\"") { UseShellExecute = false });
                launcher?.WaitForExit(10000);
                var until = DateTime.UtcNow.AddSeconds(25);
                while (window == 0 && DateTime.UtcNow < until)
                {
                    window = FindWindowByTitle(title);
                    if (window == 0)
                        await Task.Delay(200);
                }
                if (window == 0)
                {
                    Check(false, "chromium caret: the test page opened in an Edge window of its own");
                    return;
                }
                await Task.Delay(1500);
                var before = WindowTitle(window);
                lines = await ProbeAsync(exe, window, focusTheField: false, extra: "--probe-caret");
                await Task.Delay(1700);
                var shown = WindowTitle(window);
                var expected = withText ? old + " " + pasted : pasted;
                Check(shown.Contains("\"t\":\"" + expected + "\""), $"chromium caret {(withText ? "after other words" : "at the start")}: the text area reads the dictated text{(withText ? " with a space in front" : " without a space")} (page showed {before.Substring(Math.Min(title.Length, before.Length))}, shows {shown.Substring(Math.Min(title.Length, shown.Length))})");
                Check(lines.ElementAtOrDefault(4) == (withText ? "\"" + old[^1..] + "\"" : "\"\""), $"chromium caret {(withText ? "after other words" : "at the start")}: the app saw {(withText ? "the last character of the old text" : "nothing")} before the caret (got {lines.ElementAtOrDefault(4)})");
            }
            finally
            {
                if (window != 0)
                    Native.PostMessageW(window, WM_CLOSE, 0, 0);
                Clipboard.Set(clipboard);
                try { File.Delete(page); } catch { }
            }
        }
        _ = failedBefore;
    }

    private static string WindowTitle(nint window)
    {
        var title = new StringBuilder(512);
        _ = Native.GetWindowTextW(window, title, 512);
        return title.ToString();
    }

    /// <summary>Starts the app in its screenshot mode with the focus probe and the given test window in front. Returns the lines the
    /// probe wrote: the focus restored, what has the focus, the outcome of the paste, Enter sent.</summary>
    [DllImport("user32.dll")] private static extern short GetKeyState(int key);

    /// <summary>
    /// The whole path of a paste without a check with everything of the program real — the look at the focus, the one round of asking,
    /// the rule with the History of the copy, the keystroke — on a window of the check that is built like a page of Chromium showing UI
    /// Automation nothing: the classes Chromium gives its window and the page window in it, and nothing under them. The window is brought
    /// to the front and the clipboard is taken (the user's clipboard is put back at the end whatever happens): only while the user is away.
    /// Two rounds: a program the History of the copy holds an inserted dictation of (the text is pasted and stays on the clipboard), and a
    /// program nothing is known about (nothing is sent, the text is on the clipboard).
    /// </summary>
    private static async Task<int> BlindLiveAsync(string exe)
    {
        const uint WM_CLOSE = 0x0010, WM_KEYDOWN = 0x0100;
        if (!File.Exists(exe))
        {
            Console.WriteLine($"FAIL blind live: no app at {exe}");
            _failed++;
            return 1;
        }
        var created = new TaskCompletionSource<nint>();
        var keys = 0;                                   // the Ctrl+V the page saw (its own thread writes)
        string? received = null;                        // what the page read from the clipboard at that moment
        var thread = new Thread(() =>
        {
            var instance = Native.GetModuleHandleW(null);
            Native.WNDCLASSW window = new()
            {
                Style = 0,
                WndProc = (hwnd, msg, wparam, lparam) =>
                {
                    // The page «pastes» when Ctrl+V reaches it: it reads the clipboard itself, the way Chromium does.
                    if (msg == WM_KEYDOWN && wparam == 0x56 && (GetKeyState(0x11) & 0x8000) != 0)
                    {
                        keys++;
                        received = TextOf(Clipboard.Take());
                        return (nint)1;
                    }
                    return Native.DefWindowProcW(hwnd, msg, wparam, lparam);
                },
                Instance = instance,
                ClassName = "Chrome_WidgetWin_1",
            };
            Native.WNDCLASSW body = new() { Style = 0, WndProc = Native.DefWindowProcW, Instance = instance, ClassName = "Chrome_RenderWidgetHostHWND" };
            Native.RegisterClassW(ref window);
            Native.RegisterClassW(ref body);
            var testWindow = Native.CreateWindowExW(0, "Chrome_WidgetWin_1", "AiMouse check: a page that shows nothing", 0x10CF0000, 260, 260, 640, 420, 0, 0, instance, 0);
            _ = Native.CreateWindowExW(0, "Chrome_RenderWidgetHostHWND", "", 0x50000000, 0, 0, 600, 360, testWindow, 0, instance, 0);   // WS_CHILD | WS_VISIBLE
            Native.ShowWindow(testWindow, 5);
            created.SetResult(testWindow);
            Native.MSG msg;
            while (Native.GetMessageW(out msg, 0, 0, 0) > 0)
            {
                Native.TranslateMessage(ref msg);
                Native.DispatchMessageW(ref msg);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        var page = await created.Task;
        var failedBefore = _failed;
        var clipboard = Clipboard.Take();                                   // the user's clipboard, put back at the end whatever happens
        var clipboardText = TextOf(clipboard);
        const string text = "Focus restore check 42";                      // what the probe of the app pastes (`--probe-paste`)
        var data = Path.Combine(Path.GetTempPath(), "aimouse-blind-live-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(data);
        try
        {
            await WaitUntilIdleAsync();
            foreach (var known in new[] { true, false })
            {
                keys = 0;
                received = null;
                var what = known ? "a program History holds an inserted dictation of" : "a program nothing is known about";
                var probe = Path.Combine(data, "probe.txt");
                using var copy = StartDemo(exe, $"--shots --lang en --focus-restore-probe \"{probe}\" --probe-delay 6000 --probe-paste" + (known ? " --probe-known AiMouseDictation.Checks" : ""), data);
                using var watch = new WindowWatch(copy);        // nothing of the copy may stand on the screen while it lives
                await Task.Delay(2500);                          // the single-file app is up by now and listens to the focus
                var front = await BringToFrontAsync(page);
                var until = DateTime.UtcNow.AddSeconds(25);
                while (!File.Exists(probe) && DateTime.UtcNow < until)
                    await Task.Delay(100);
                var ended = await RunDemo(copy);
                WatchNothing(watch, "blind live");
                var lines = File.Exists(probe) ? File.ReadAllLines(probe) : [];
                Console.WriteLine($"     the copy says ({what}): " + (lines.Length > 0 ? string.Join(" | ", lines.Take(3)) : "nothing (no report)"));
                var appLog = Path.Combine(Path.GetTempPath(), "AiMouseDictation-shots", "app.log");   // the journal of the copy: how the look and the rule went
                var journal = File.Exists(appLog) ? File.ReadAllLines(appLog) : [];
                foreach (var line in journal.Where(l => l.Contains("paste without a check") || l.Contains("insert:") || l.Contains("is Chromium:") || l.Contains("not asked again")))
                    Console.WriteLine("     app: " + (line.Length > 11 ? line[11..] : line));
                bool Says(string part) => journal.Any(l => l.Contains(part));
                Check(front && ended && lines.ElementAtOrDefault(0) == "null", $"blind live ({what}): the page is in front and the look says that nothing can be focused in it (in front {front}, got {lines.ElementAtOrDefault(0) ?? "no answer"})");
                Check(Says("is Chromium:") && !Says("after the cover"), $"blind live ({what}): the page was asked as a Chromium one, in one round, with no cover");
                Check(Says("not asked again"), $"blind live ({what}): asked a second time by the paste, it was not asked again");
                Check(Says(known ? "is allowed" : "is not allowed"), $"blind live ({what}): the rule says {(known ? "allowed" : "not allowed")}");
                Check(lines.ElementAtOrDefault(2) == (known ? "InsertedBlind" : "FellBackToClipboard"), $"blind live ({what}): the outcome is {(known ? "a paste without a check" : "a copy")} (got {lines.ElementAtOrDefault(2)})");
                Check(known ? keys == 1 && received == text : keys == 0, $"blind live ({what}): {(known ? "the real Ctrl+V reached the page and it read the dictated text" : "no keystroke reached the page")} (keys {keys}, read '{received}')");
                Check(TextOf(Clipboard.Take()) == text, $"blind live ({what}): the text stays on the clipboard");
                if (File.Exists(probe))
                    File.Delete(probe);
            }
        }
        finally
        {
            Clipboard.Set(clipboard);
            Native.PostMessageW(page, WM_CLOSE, 0, 0);
        }
        Check(TextOf(Clipboard.Take()) == clipboardText, "blind live: the user's clipboard is back");
        try { Directory.Delete(data, true); } catch { }
        return _failed == failedBefore ? 0 : 1;
    }

    private static async Task<string[]> ProbeAsync(string exe, nint window, bool focusTheField, string extra = "")
    {
        const uint WM_FOCUS_EDIT = 0x8001;
        var probe = Path.Combine(Path.GetTempPath(), "AiMouseDictation-focus-probe-" + Guid.NewGuid().ToString("N")[..8] + ".txt");
        using var app = Process.Start(new ProcessStartInfo(exe, $"--shots --lang en --focus-restore-probe \"{probe}\" --probe-delay 6000 --probe-paste {extra}") { UseShellExecute = false })!;
        await Task.Delay(2500);                                          // the single-file app is up by now and listens to the focus
        if (!Native.SetForegroundWindow(window))
        {
            // The foreground-lock rule: tapping Alt lets this process set the foreground window (the test window's own thread
            // gets the Alt too, but it has no menu, so nothing is swallowed — checked below by the focus itself).
            Native.INPUT alt = new() { type = 1 };
            alt.u.ki.Vk = 0x12;
            Native.INPUT altUp = alt;
            altUp.u.ki.Flags = 2;
            Native.SendInput(2, [alt, altUp], Marshal.SizeOf<Native.INPUT>());
            _ = Native.SetForegroundWindow(window);
        }
        var front = DateTime.UtcNow.AddSeconds(5);
        while (Native.GetForegroundWindow() != window && DateTime.UtcNow < front)
            await Task.Delay(50);
        if (Native.GetForegroundWindow() != window)
            Console.WriteLine("     the test window did not come to the front");
        await Task.Delay(300);
        if (focusTheField)
        {
            Native.SendMessageW(window, WM_FOCUS_EDIT, 1, 0);           // the user types in the field: the app remembers it
            await Task.Delay(1200);
        }
        Native.SendMessageW(window, WM_FOCUS_EDIT, 0, 0);               // the field loses the focus (a chat after a message is sent)
        var until = DateTime.UtcNow.AddSeconds(20);
        while (!File.Exists(probe) && DateTime.UtcNow < until)
            await Task.Delay(100);
        await Task.Delay(400);
        var lines = File.Exists(probe) ? File.ReadAllLines(probe) : [];
        if (File.Exists(probe))
            File.Delete(probe);
        if (lines.FirstOrDefault() is "False" or "null")
        {
            // Why the app found no field: its own lines about the focus.
            var appLog = Path.Combine(Path.GetTempPath(), "AiMouseDictation-shots", "app.log");
            foreach (var line in File.Exists(appLog) ? File.ReadAllLines(appLog) : [])
                if (line.Contains("focus") && !line.Contains("--focus"))
                    Console.WriteLine("     app: " + line[11..]);
        }
        return lines;
    }

    /// <summary>The space in front of dictated text: a pure decision on what stands before the caret, and the defaults of the settings.</summary>
    /// <summary>Whether dictated text may be pasted into a page that shows UI Automation nothing: all sixteen combinations of the
    /// four facts — only one of them allows it.</summary>
    private static bool BlindPasteUnit()
    {
        var ok = true;
        void C(bool condition, string name)
        {
            if (!condition) ok = false;
            Check(condition, name);
        }
        var facts = new[] { "the page shows nothing", "a Chromium window", "dictations were inserted into this program before", "a program runs full screen in front" };
        for (var mask = 0; mask < 16; mask++)
        {
            var allowed = BlindPaste.Decide((mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0, (mask & 8) != 0);
            var expected = mask == 7;
            var given = string.Join(" and ", facts.Where((_, i) => (mask & (1 << i)) != 0));
            C(allowed == expected, $"paste without a check: {given} -> {(expected ? "allowed" : "not allowed")}");
        }
        return ok;
    }

    /// <summary>
    /// The insertion into a page that shows UI Automation nothing: the coordinator with its keystroke and its clipboard replaced
    /// by its own — nothing here reaches a window or the clipboard of the user's.
    /// </summary>
    private static bool BlindPasteInsertionUnit()
    {
        var ok = true;
        void C(bool condition, string name)
        {
            if (!condition) ok = false;
            Check(condition, name);
        }
        var wasAllowed = InsertionCoordinator.BlindPasteAllowed;
        var wasPaste = InsertionCoordinator.UncheckedPaste;
        var wasCopy = InsertionCoordinator.CopyForUser;
        var wasCheck = InsertionCoordinator.FocusCheck;
        var wasRestore = InsertionCoordinator.FocusRestore;
        var wasBefore = InsertionCoordinator.TextBeforeCaret;
        var pasted = new List<string>();
        var copied = new List<string>();
        bool? page = null;                                  // what the look at the window in front said
        var allowed = false;
        var sends = true;
        var coordinator = new InsertionCoordinator(() => InsertionMode.Paste);
        InsertionCoordinator.FocusCheck = () => false;
        InsertionCoordinator.FocusRestore = () => page;
        InsertionCoordinator.BlindPasteAllowed = () => allowed;
        InsertionCoordinator.UncheckedPaste = text => { pasted.Add(text); return sends; };
        InsertionCoordinator.CopyForUser = text => copied.Add(text);
        InsertionCoordinator.TextBeforeCaret = null;
        try
        {
            page = null; allowed = true; sends = true;
            C(coordinator.InsertIntoForeground("hello there") == InsertOutcome.InsertedBlind && pasted.SequenceEqual(["hello there"]) && copied.Count == 0,
                "paste without a check: a page that shows nothing, the program known: Ctrl+V, and nothing is only copied");
            page = null; allowed = true; sends = false; pasted.Clear();
            C(coordinator.InsertIntoForeground("how are you") == InsertOutcome.FellBackToClipboard && pasted.SequenceEqual(["how are you"]) && copied.SequenceEqual(["how are you"]),
                "paste without a check: when Ctrl+V could not be sent the text is on the clipboard as with a copy");
            page = null; allowed = false; pasted.Clear(); copied.Clear();
            C(coordinator.InsertIntoForeground("good day") == InsertOutcome.FellBackToClipboard && pasted.Count == 0 && copied.SequenceEqual(["good day"]),
                "paste without a check: a program no dictation was inserted into: only copied, and Ctrl+V is never sent");
            page = false; allowed = true;
            C(coordinator.InsertIntoForeground("see you") == InsertOutcome.FellBackToClipboard && pasted.Count == 0,
                "paste without a check: a page that shows elements, only no field: never pasted without a check");
            InsertionCoordinator.BlindPasteAllowed = null;
            page = null;
            C(coordinator.InsertIntoForeground("no rule") == InsertOutcome.FellBackToClipboard && pasted.Count == 0,
                "paste without a check: with no rule installed nothing is ever pasted without a check");
            InsertionCoordinator.BlindPasteAllowed = () => allowed;
            sends = true;
            InsertionCoordinator.TextBeforeCaret = () => "Hi";
            C(coordinator.InsertIntoForeground("how are you") == InsertOutcome.InsertedBlind && pasted.SequenceEqual([" how are you"]),
                "paste without a check: the space in front is asked for all the same (the caret stands after other words)");
            InsertionCoordinator.TextBeforeCaret = null;
            InsertionCoordinator.UncheckedPaste = _ => throw new InvalidOperationException("the keystroke was refused");
            C(coordinator.InsertIntoForeground("keep it") == InsertOutcome.FellBackToClipboard && copied.Last() == "keep it",
                "paste without a check: when sending throws, the text is on the clipboard and nothing breaks");
            InsertionCoordinator.PastedIntoField = null;
            var done = DictationStateMachine.Reduce(DictationState.Inserting, SessionEvent.InsertedBlind);
            C(done is { Kind: DictationStateKind.Done, Outcome: Outcome.InsertedBlind }, "paste without a check: the dictation ends with the outcome of its own");
            C(Enum.IsDefined(typeof(SessionStatus), (SessionStatus)11) && ((SessionStatus)11).ToString() == "InsertedBlind",
                "paste without a check: the new status of a record is the last one, so the numbers of the records that exist keep their meaning");
            C(new SessionMeta { Status = SessionStatus.InsertedBlind, CleanedTranscript = "x" }.IsVisible, "paste without a check: such a record is shown in History");
        }
        finally
        {
            InsertionCoordinator.BlindPasteAllowed = wasAllowed;
            InsertionCoordinator.UncheckedPaste = wasPaste;
            InsertionCoordinator.CopyForUser = wasCopy;
            InsertionCoordinator.FocusCheck = wasCheck;
            InsertionCoordinator.FocusRestore = wasRestore;
            InsertionCoordinator.TextBeforeCaret = wasBefore;
        }
        return ok;
    }

    /// <summary>
    /// The pill in a dictation that ends with a paste without a check (the copy answers with what became of it, through its real
    /// controller and the real window of the pill beyond every screen — `--shots --pill-blind-probe`): the words of the pill, the
    /// outcome, the record of History. Nothing appears: the check may run while the user works.
    /// </summary>
    private static async Task<int> PillBlindAsync(string exe)
    {
        if (!File.Exists(exe))
        {
            Console.WriteLine($"FAIL no app at {exe}");
            _failed++;
            return 1;
        }
        var data = Path.Combine(Path.GetTempPath(), "aimouse-pill-blind-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(data);
        var report = Path.Combine(data, "blind-pill.txt");
        using var copy = StartDemo(exe, $"--shots --pill-blind-probe \"{report}\"", data);
        using var watch = new WindowWatch(copy);        // nothing of the copy may stand on the screen while it lives
        var ended = await RunDemo(copy);
        WatchNothing(watch, "pill blind");
        var text = File.Exists(report) ? File.ReadAllText(report).Trim() : "";
        Console.WriteLine($"     the copy says: {(text.Length > 0 ? OneLine(text) : "nothing (no result file)")}");
        var values = Values(text);
        var failedBefore = _failed;
        var answered = ended && copy.ExitCode == 0 && values.ContainsKey("blind-outcome") && !text.StartsWith("FAILED");
        void C(bool ok, string what) => Check(answered && ok, "pill blind: " + what + (answered ? "" : " (the copy did not answer)"));
        C(true, "the copy lives through the dictation and ends by itself");
        C(values.GetValueOrDefault("blind-outcome") == "InsertedBlind", $"the dictation ends with the outcome of a paste without a check («{values.GetValueOrDefault("blind-outcome")}»)");
        // The checks project does not hold the program: the copy tells whether its pill showed the words of its own notice —
        // and not those of a copy.
        C(values.GetValueOrDefault("blind-notice-is-blind") == "True" && values.GetValueOrDefault("blind-kind") == "Notice",
            $"the pill says that the text was pasted without a check and stays on the clipboard («{values.GetValueOrDefault("blind-notice")}»)");
        C(values.GetValueOrDefault("blind-notice-copied") == "False", "the pill does not take it for a copy («press Ctrl+V»)");
        C(values.GetValueOrDefault("blind-words-own") == "True", $"the text is the one the engine gave («{values.GetValueOrDefault("blind-words")}»)");
        C(values.GetValueOrDefault("own-window-on-screen") == "False", $"the window of the pill of the check was beyond every screen at the moment it was shown (on the screen: {values.GetValueOrDefault("own-window-on-screen")})");
        C(values.GetValueOrDefault("blind-status") == "InsertedBlind" && values.GetValueOrDefault("blind-visible") == "True",
            $"the record of History has the status of its own and is shown ({values.GetValueOrDefault("blind-status")}, visible {values.GetValueOrDefault("blind-visible")})");
        try { Directory.Delete(data, true); } catch { }
        return _failed == failedBefore ? 0 : 1;
    }

    /// <summary>
    /// Whether a paste without a check is allowed — asked of a copy of the program through windows of its own that are never shown
    /// (`--shots --blind-paste-probe`). Nothing appears and nothing is sent: the check may run while the user works. The copy
    /// answers with what it decided for windows whose class names and programs are given by the probe.
    /// </summary>
    private static async Task<int> BlindPasteAsync(string exe)
    {
        if (!File.Exists(exe))
        {
            Console.WriteLine($"FAIL no app at {exe}");
            _failed++;
            return 1;
        }
        var data = Path.Combine(Path.GetTempPath(), "aimouse-blind-paste-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(data);
        var report = Path.Combine(data, "blind.txt");
        using var copy = StartDemo(exe, $"--shots --blind-paste-probe \"{report}\"", data);
        using var watch = new WindowWatch(copy);        // nothing of the copy may stand on the screen while it lives
        var ended = await RunDemo(copy);
        WatchNothing(watch, "blind paste");
        var text = File.Exists(report) ? File.ReadAllText(report).Trim() : "";
        Console.WriteLine($"     the copy says: {(text.Length > 0 ? OneLine(text) : "nothing (no result file)")}");
        var values = Values(text);
        var failedBefore = _failed;
        // A copy that did not answer makes every line fail: nothing of this check may pass over a copy that said nothing.
        var answered = ended && copy.ExitCode == 0 && values.ContainsKey("a0") && !text.StartsWith("FAILED");
        void C(bool ok, string what) => Check(answered && ok, "blind paste: " + what + (answered ? "" : " (the copy did not answer)"));
        bool B(string name) => values.GetValueOrDefault(name) == "True";
        var fullScreen = values.GetValueOrDefault("fullscreen") == "True";
        var why = fullScreen ? " (a program runs full screen in front now: nothing is allowed)" : "";
        C(true, "the copy answers and ends by itself");
        C(values.GetValueOrDefault("chrome-class") == "True/False", $"a window is «Chromium» by its class name alone ({values.GetValueOrDefault("chrome-class")})");
        C(B("a0") == false, "a program no dictation was inserted into yet: not allowed");
        C(B("a1") == !fullScreen, $"the same program after a dictation went into a text field of it in this run: {(fullScreen ? "not allowed" : "allowed")}{why}");
        C(B("c") == false, "the same program, a window that is not Chromium: not allowed");
        C(B("b0") == false, "another program, nothing known about it: not allowed");
        C(B("b1") == false, "a program dictations were only copied into: not allowed");
        C(B("b2") == !fullScreen, $"a program History holds an inserted dictation into, whatever the case of its name: {(fullScreen ? "not allowed" : "allowed")}{why}");
        C(B("d0") == false, "a third program, nothing known about it: not allowed");
        C(B("d1") == !fullScreen, $"a program History holds only pastes without a check into: {(fullScreen ? "not allowed" : "allowed")}{why} — it was known before the first of them");
        int Ms(string name) => int.TryParse(values.GetValueOrDefault(name, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : -1;
        var first = Ms("ask1-ms");
        var second = Ms("ask2-ms");
        C(values.GetValueOrDefault("ask1") == "null", "a page built like one of Chromium that shows nothing: the look says that nothing can be focused there");
        C(first is >= 1800 and <= 4000, $"asked for one round of about 2,4 seconds — not twice, with a cover between ({first} ms)");
        C(values.GetValueOrDefault("ask2") == "null" && second is >= 0 and < 600, $"asked again at once: a page that showed nothing a moment ago is not asked again ({second} ms)");
        C(values.GetValueOrDefault("cover-windows") == "0", $"no window of ours is laid over anything ({values.GetValueOrDefault("cover-windows")} of the class of the old cover)");
        try { Directory.Delete(data, true); } catch { }
        return _failed == failedBefore ? 0 : 1;
    }

    private static bool LeadingSpaceUnit()
    {
        var ok = true;
        void C(bool condition, string name)
        {
            if (!condition) ok = false;
            Check(condition, name);
        }
        C(LeadingSpace.Needed("как дела", "Привет"), "leading space: after other words a space goes in front");
        C(!LeadingSpace.Needed("как дела", ""), "leading space: at the start of the field nothing is added");
        C(!LeadingSpace.Needed("как дела", null), "leading space: when the caret cannot be told nothing is added");
        C(!LeadingSpace.Needed("как дела", "Привет "), "leading space: after a space nothing is added");
        C(!LeadingSpace.Needed("как дела", "Привет\r\n"), "leading space: at the start of a new line nothing is added");
        C(!LeadingSpace.Needed("как дела", "«"), "leading space: after an opening quote the text begins at once");
        C(!LeadingSpace.Needed("дела", "кто-"), "leading space: a compound word is not split");
        C(!LeadingSpace.Needed("или", "и/"), "leading space: after a slash nothing is added");
        C(!LeadingSpace.Needed(".", "Привет"), "leading space: before punctuation no space");
        C(!LeadingSpace.Needed("», — сказал", "«Привет"), "leading space: a closing quote goes at once");
        C(!LeadingSpace.Needed(" как дела", "Привет"), "leading space: text that begins with a space of its own is left alone");
        C(LeadingSpace.Needed("— как дела", "Привет"), "leading space: after a word a dash keeps its space");
        C(LeadingSpace.Needed("5", "2 + 3 ="), "leading space: a number after a formula gets its space");
        C(!LeadingSpace.Needed("", "Привет") && !LeadingSpace.Needed(null, "Привет"), "leading space: no text, no space");
        C(LeadingSpace.Apply("как дела", "Привет") == " как дела", "leading space: applied");
        C(LeadingSpace.Apply("как дела", "") == "как дела", "leading space: not applied at the start");
        var defaults = new AppSettings();
        C(defaults.InsertLeadingSpace && defaults.HideIndicatorFullScreen, "settings: the space before the text and hiding in full screen are on by default");
        return ok;
    }

    /// <summary>The full-screen rule on its own, and the real geometry test on the desktop window (it covers its monitor).</summary>
    private static bool FullScreenUnit()
    {
        var ok = true;
        void C(bool condition, string name)
        {
            if (!condition) ok = false;
            Check(condition, name);
        }
        C(FullScreen.LooksFullScreen(coversMonitor: true, hasTitleBar: false, hasFrame: false), "full screen: a frameless window over the whole monitor is full screen");
        C(!FullScreen.LooksFullScreen(true, true, true), "full screen: a maximised window keeps its title bar and is not full screen");
        C(!FullScreen.LooksFullScreen(true, false, true), "full screen: a frame over the whole monitor is a window, not full screen");
        C(!FullScreen.LooksFullScreen(false, false, false), "full screen: a small frameless window (a menu, a tooltip) is not full screen");
        if (OperatingSystem.IsWindows())
        {
            C(FullScreen.CoversMonitor(Native.GetDesktopWindow()), "full screen: the desktop window is seen to cover its monitor (real geometry)");
            C(!FullScreen.CoversMonitor(0), "full screen: no window covers no monitor");
        }
        return ok;
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public uint cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(nint monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

    /// <summary>Is a full-screen program in front? With real windows of this process: a frameless window laid over a whole monitor and brought
    /// to the front (only once the user has not touched keyboard or mouse for a few seconds) must count as full screen; a window with a
    /// title bar maximised over the same monitor must not; a small window must not.</summary>
    private static async Task<int> FullScreenAsync()
    {
        var failedBefore = _failed;
        const string cls = "AiMouseFullScreenCheck";
        var created = new TaskCompletionSource<(nint Frameless, nint Framed)>();
        var thread = new Thread(() =>
        {
            var instance = Native.GetModuleHandleW(null);
            Native.WNDCLASSW wc = new()
            {
                Style = 0,
                WndProc = (hwnd, msg, w, l) => Native.DefWindowProcW(hwnd, msg, w, l),
                Instance = instance,
                ClassName = cls,
            };
            Native.RegisterClassW(ref wc);
            var frameless = Native.CreateWindowExW(0x80, cls, "AiMouse full screen check", 0x80000000, 0, 0, 10, 10, 0, 0, instance, 0);   // WS_EX_TOOLWINDOW, WS_POPUP
            var framed = Native.CreateWindowExW(0, cls, "AiMouse maximised check", 0x10CF0000, 200, 200, 520, 160, 0, 0, instance, 0);
            created.SetResult((frameless, framed));
            Native.MSG msg;
            while (Native.GetMessageW(out msg, 0, 0, 0) > 0)
            {
                Native.TranslateMessage(ref msg);
                Native.DispatchMessageW(ref msg);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        var (full, framed) = await created.Task;
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        _ = GetMonitorInfoW(MonitorFromWindow(full, 2), ref info);
        var m = info.rcMonitor;
        Console.WriteLine($"     the monitor of the test window: {m.Left},{m.Top} {m.Right - m.Left}x{m.Bottom - m.Top}");
        _ = SetWindowPos(full, 0, m.Left, m.Top, m.Right - m.Left, m.Bottom - m.Top, 0x0004 | 0x0010);   // no z-order change, no activation
        try
        {
            Check(FullScreen.CoversMonitor(full), "full screen live: the frameless window covers its monitor");
            await WaitUntilIdleAsync();
            async Task<bool> Front(nint window)
            {
                Native.ShowWindow(window, 5);
                if (!Native.SetForegroundWindow(window))
                {
                    Native.INPUT alt = new() { type = 1 };
                    alt.u.ki.Vk = 0x12;
                    Native.INPUT altUp = alt;
                    altUp.u.ki.Flags = 2;
                    Native.SendInput(2, [alt, altUp], Marshal.SizeOf<Native.INPUT>());
                    _ = Native.SetForegroundWindow(window);
                }
                var until = DateTime.UtcNow.AddSeconds(5);
                while (Native.GetForegroundWindow() != window && DateTime.UtcNow < until)
                    await Task.Delay(50);
                await Task.Delay(500);                                           // the shell needs a moment to see the change too
                return Native.GetForegroundWindow() == window;
            }
            Check(await Front(full), "full screen live: the frameless window is in front");
            Check(FullScreen.InFront(), $"full screen live: a frameless window over the whole monitor in front counts as full screen ({FullScreen.Describe()})");
            Check(await Front(framed), "full screen live: the small window with a title bar is in front");
            Check(!FullScreen.InFront(), $"full screen live: a small window is not full screen ({FullScreen.Describe()})");
            Native.ShowWindow(framed, 3);                                       // SW_MAXIMIZE
            await Task.Delay(700);
            Check(await Front(framed), "full screen live: the maximised window is in front");
            Console.WriteLine($"     the maximised window covers its monitor: {FullScreen.CoversMonitor(framed)} (it leaves the taskbar its strip)");
            Check(!FullScreen.InFront(), $"full screen live: a maximised window with a title bar is not full screen ({FullScreen.Describe()})");
        }
        finally
        {
            Native.PostMessageW(full, 0x0010, 0, 0);
            Native.PostMessageW(framed, 0x0010, 0, 0);
        }
        return _failed == failedBefore ? 0 : 1;
    }

    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);

    /// <summary>A frameless window of this process, hidden, laid over the whole monitor it is created on.</summary>
    private static async Task<nint> FramelessMonitorWindowAsync()
    {
        const string cls = "AiMouseFullScreenPillCheck";
        var created = new TaskCompletionSource<nint>();
        var thread = new Thread(() =>
        {
            var instance = Native.GetModuleHandleW(null);
            Native.WNDCLASSW wc = new()
            {
                Style = 0,
                WndProc = (hwnd, msg, w, l) => Native.DefWindowProcW(hwnd, msg, w, l),
                Instance = instance,
                ClassName = cls,
            };
            Native.RegisterClassW(ref wc);
            var window = Native.CreateWindowExW(0x80, cls, "AiMouse full screen check", 0x80000000, 0, 0, 10, 10, 0, 0, instance, 0);
            var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
            _ = GetMonitorInfoW(MonitorFromWindow(window, 2), ref info);
            var m = info.rcMonitor;
            _ = SetWindowPos(window, 0, m.Left, m.Top, m.Right - m.Left, m.Bottom - m.Top, 0x0004 | 0x0010);
            created.SetResult(window);
            Native.MSG msg;
            while (Native.GetMessageW(out msg, 0, 0, 0) > 0)
            {
                Native.TranslateMessage(ref msg);
                Native.DispatchMessageW(ref msg);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return await created.Task;
    }

    private static async Task<bool> BringToFrontAsync(nint window)
    {
        Native.ShowWindow(window, 5);
        if (!Native.SetForegroundWindow(window))
        {
            Native.INPUT alt = new() { type = 1 };
            alt.u.ki.Vk = 0x12;
            Native.INPUT altUp = alt;
            altUp.u.ki.Flags = 2;
            Native.SendInput(2, [alt, altUp], Marshal.SizeOf<Native.INPUT>());
            _ = Native.SetForegroundWindow(window);
        }
        var until = DateTime.UtcNow.AddSeconds(5);
        while (Native.GetForegroundWindow() != window && DateTime.UtcNow < until)
            await Task.Delay(50);
        return Native.GetForegroundWindow() == window;
    }

    /// <summary>The visible top-level windows of a process.</summary>
    private static int VisibleWindows(int pid)
    {
        var count = 0;
        Native.EnumWindows((hwnd, _) =>
        {
            var thread = Native.GetWindowThreadProcessId(hwnd, out var owner);   // not "_ =": the lambda parameter of that name is a real variable
            if (owner == pid && Native.IsWindowVisible(hwnd))
                count++;
            return true;
        }, 0);
        return count;
    }

    /// <summary>A copy of the app in a demo mode: its own data folder, nothing is inserted anywhere, the mouse is shared without being used.</summary>
    private static Process StartDemo(string exe, string arguments, string data)
    {
        var start = new ProcessStartInfo(exe, arguments) { UseShellExecute = false };
        start.Environment["AIMOUSE_DATA_DIR"] = data;
        return Process.Start(start)!;
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);

    /// <summary>
    /// Watches the windows of a copy of the program by its id while it lives: every 20 ms, is a window of the copy visible and
    /// standing on the screen? Until 0.1.26 the probe copies `local-flow`, `pill-hint`, `blind-paste` and `pill-blind` started the
    /// working pill of the copy, and its resting indicator stood at the top of the screen for as long as the copy lived (4–9 s);
    /// and the window of the pill of a check stood, for a moment, where Windows puts a new one before it was moved beyond every
    /// screen. The user had complained of it twice («появляется периодически какой-то твой тестовый образец, потом выключается»,
    /// 2026-12-09 — then it was the icons of the tray). Nothing of any other program is read.
    /// </summary>
    private sealed class WindowWatch : IDisposable
    {
        private readonly Process _copy;
        private readonly List<string> _seen = [];
        private readonly ManualResetEventSlim _stop = new();
        private readonly Thread _thread;
        private int _looks;

        public WindowWatch(Process copy)
        {
            _copy = copy;
            _thread = new Thread(() =>
            {
                _ = SetThreadDpiAwarenessContext(-4);            // the screen and the windows as they are, in physical pixels (the system scales them otherwise)
                while (!_stop.Wait(20) && !_copy.HasExited)
                {
                    var left = GetSystemMetrics(76);
                    var top = GetSystemMetrics(77);
                    var right = left + GetSystemMetrics(78);
                    var bottom = top + GetSystemMetrics(79);
                    _looks++;
                    Native.EnumWindows((window, _) =>
                    {
                        Native.GetWindowThreadProcessId(window, out var owner);
                        if (owner != _copy.Id || !Native.IsWindowVisible(window) || !Native.GetWindowRect(window, out var rect))
                            return true;
                        if (rect.Left < right && rect.Right > left && rect.Top < bottom && rect.Bottom > top)
                        {
                            var line = $"{rect.Right - rect.Left}x{rect.Bottom - rect.Top} at {rect.Left},{rect.Top}";
                            if (!_seen.Contains(line))
                                _seen.Add(line);
                        }
                        return true;
                    }, 0);
                }
            }) { IsBackground = true };
            _thread.Start();
        }

        /// <summary>Ends the watch and says what stood on the screen.</summary>
        public (int Looks, IReadOnlyList<string> Windows) Stop()
        {
            _stop.Set();
            _thread.Join(2000);
            return (_looks, _seen);
        }

        public void Dispose() => Stop();
    }

    /// <summary>The look of a check at its copy after the copy has ended: nothing of it stood on the screen.</summary>
    private static void WatchNothing(WindowWatch watch, string what)
    {
        var (looks, windows) = watch.Stop();
        Check(windows.Count == 0, what + $": nothing of the copy stood on the screen while it lived ({looks} looks)" +
            (windows.Count == 0 ? "" : " — seen: " + string.Join("; ", windows)));
    }

    private static string[] Lines(string data)
    {
        var path = Path.Combine(data, "app.log");
        if (!File.Exists(path))
            return [];
        try
        {
            // The copy holds its log open while it writes: shared read, and an empty answer for the moment when even that is refused.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).ToArray();
        }
        catch (IOException)
        {
            return [];
        }
    }

    private static string[] PillLines(string data) => Lines(data).Where(l => l.Contains("pill")).ToArray();

    /// <summary>The lines after the first one that contains the marker.</summary>
    private static string[] After(string[] lines, string marker)
    {
        var at = Array.FindIndex(lines, l => l.Contains(marker));
        return at < 0 ? [] : lines[(at + 1)..];
    }

    private static async Task<bool> UntilAsync(Func<bool> condition, int milliseconds)
    {
        var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < until)
        {
            if (condition())
                return true;
            await Task.Delay(150);
        }
        return condition();
    }

    /// <summary>The spring of the pill under late frames. The maths of one step a frame (up to 0.1.18) stands here as the
    /// witness of the defect: two late frames — 50 ms, then 100 ms — threw the scale of the check mark's pop below zero, and
    /// a rectangle of a negative size ended the drawing with an error dialog (2026-12-08 22:48). The spring in fixed
    /// sub-steps stays inside its range on the frames of that evening, on frames of 100 ms and on twenty thousand patterns
    /// of frames drawn by lot; a value that is no number is put to the target instead of the drawing.</summary>
    private static bool PillSpringUnit()
    {
        var ok = true;
        void C(bool condition, string name)
        {
            if (!condition) ok = false;
            Check(condition, name);
        }

        // as it was until 0.1.18: one Euler step a frame
        static (double X, double V) OldStep(double x, double v, double dt)
        {
            v += (385 * (1 - x) - 31.4 * v) * dt;
            return (x + v * dt, v);
        }
        var (oldX, oldV) = OldStep(0.6, 0, 0.05);
        (oldX, oldV) = OldStep(oldX, oldV, 0.1);
        C(oldX < 0, "pill spring: the witness — one step a frame goes below zero on two late frames of 50 and 100 ms");

        // the pop of the mark: the spring of the stiffness 385 and the damping 31.4 from 0.6 to 1
        (double Lowest, double Highest, double End, int Frames) Pop(IEnumerable<double> frames)
        {
            double x = 0.6, v = 0, lowest = x, highest = x;
            var count = 0;
            foreach (var dt in frames)
            {
                PillSpring.Step(1, ref x, ref v, 385, 31.4, dt, settle: 0.001, settleSpeed: 0.05);
                lowest = Math.Min(lowest, x);
                highest = Math.Max(highest, x);
                count++;
            }
            return (lowest, highest, x, count);
        }
        const int ordinary = 30;
        var evening = Pop([0.05, 0.1, .. Enumerable.Repeat(1 / 30.0, ordinary)]);
        C(evening.Lowest >= 0 && evening.Highest <= 1.01, $"pill spring: the evening of 2026-12-08 — the scale stays within 0…1.01 ({evening.Lowest:0.000}…{evening.Highest:0.000})");
        C(evening.End == 1, $"pill spring: the evening of 2026-12-08 — the mark ends at its full size ({evening.End:0.000})");
        var slow = Pop(Enumerable.Repeat(0.1, 12));
        C(slow.Lowest >= 0 && slow.Highest <= 1.01 && slow.End == 1, $"pill spring: twelve frames of 100 ms — the same ({slow.Lowest:0.000}…{slow.Highest:0.000}, ends {slow.End:0.000})");
        var random = new Random(20261208);
        var lowest = 1.0;
        var highest = 0.0;
        var ended = 0;
        const int patterns = 20000;
        for (var i = 0; i < patterns; i++)
        {
            var frames = new double[ordinary + 2];
            for (var f = 0; f < frames.Length; f++)
                frames[f] = random.Next(4) == 0 ? random.NextDouble() * 0.1 : 1 / 60.0;
            var run = Pop(frames);
            lowest = Math.Min(lowest, run.Lowest);
            highest = Math.Max(highest, run.Highest);
            if (run.End == 1)
                ended++;
        }
        C(lowest >= 0 && highest <= 1.01, $"pill spring: {patterns} patterns of frames by lot — the scale stays within 0…1.01 ({lowest:0.000}…{highest:0.000})");
        C(ended == patterns, $"pill spring: {patterns} patterns of frames by lot — the mark ends at its full size every time ({ended})");

        // the shape of the pill: 48 from nothing, a frame of 100 ms and then the ordinary ones
        double w = 0, speed = 0, lowestW = 0, highestW = 0;
        var still = true;
        for (var f = 0; f < 90 && still; f++)
        {
            still = PillSpring.Step(48, ref w, ref speed, 385, 31.4, f == 0 ? 0.1 : 1 / 30.0);
            lowestW = Math.Min(lowestW, w);
            highestW = Math.Max(highestW, w);
        }
        C(!still && w == 48 && lowestW >= 0 && highestW <= 49, $"pill spring: the shape comes to 48 from nothing and stays inside 0…49 ({lowestW:0.00}…{highestW:0.00})");
        w = 3;
        speed = 7;
        still = PillSpring.Step(116, ref w, ref speed, 0, 0, 0.1);
        C(!still && w == 116 && speed == 0, "pill spring: the stiffness 0 jumps to the target without speed");
        w = double.NaN;
        speed = 0;
        still = PillSpring.Step(48, ref w, ref speed, 385, 31.4, 0.1);
        C(!still && w == 48, "pill spring: a value that is no number is put to the target, not handed to the drawing");
        return ok;
    }

    /// <summary>The lines «name=value» of what a demo copy reports (an empty dictionary when there are none). Split on one
    /// character and trimmed by hand: <c>Split('\n', '\r', … TrimEntries)</c> gave back only the first thirteen lines of a
    /// report and glued the rest to the last one on the .NET of 2026-12 (10.0.16 and 11.0.1 alike).</summary>
    private static Dictionary<string, string> Values(string text)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            var equals = line.IndexOf('=');
            if (equals > 0 && !values.ContainsKey(line[..equals]))
                values[line[..equals]] = line[(equals + 1)..];
        }
        return values;
    }

    /// <summary>A number of a report, with a dot as the decimal point; NaN when the line is not there or is no number.</summary>
    private static double Number(Dictionary<string, string> values, string name) =>
        values.TryGetValue(name, out var text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : double.NaN;

    /// <summary>Whether a line of a report says exactly <paramref name="expected"/> (True or False).</summary>
    private static bool Says(Dictionary<string, string> values, string name, bool expected) =>
        values.TryGetValue(name, out var text) && text == expected.ToString();

    /// <summary>One line of a multi-line report, for the console.</summary>
    private static string OneLine(string text) => text.Replace("\r", "").Replace("\n\n", "\n").Replace("\n", " | ");

    /// <summary>Waits for a demo copy to end by itself (at most a minute); kills it otherwise.</summary>
    private static async Task<bool> RunDemo(Process copy)
    {
        try { await copy.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(60)).Token); }
        catch (OperationCanceledException) { }
        if (copy.HasExited)
            return true;
        copy.Kill();
        return false;
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    /// <summary>The pop of the check mark in the real program under late frames: a demo copy lays its pill out and draws it
    /// frame by frame — the way the window does it — and says what it drew. Since 0.1.20 the check mark comes as Jot's does:
    /// the badge from 0.6 of its size and fully transparent, the capsule that was there fading away, and the way back to the
    /// resting dot the same; the report is one line «name=value» for each. Nothing is shown, nothing is pasted: the check can
    /// run while the user works. The copy of 0.1.19, whose report was one line, is still understood.</summary>
    private static async Task<int> PillPopAsync(string exe)
    {
        if (!File.Exists(exe))
        {
            Console.WriteLine($"FAIL no app at {exe}");
            _failed++;
            return 1;
        }
        var good = true;
        foreach (var (name, frames) in new[]
        {
            ("the evening of 2026-12-08", "50,100," + string.Join(",", Enumerable.Repeat("33", 18))),
            ("twelve frames of 100 ms", string.Join(",", Enumerable.Repeat("100", 12))),
            ("forty quick frames of 8 ms", string.Join(",", Enumerable.Repeat("8", 40))),
        })
        {
            var data = Path.Combine(Path.GetTempPath(), "aimouse-pill-pop-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(data);
            var report = Path.Combine(data, "pop.txt");
            using var copy = StartDemo(exe, $"--shots --pill-pop-probe \"{report}\" --probe-frames {frames}", data);
            using var watch = new WindowWatch(copy);        // nothing of the copy may stand on the screen while it lives
            var ended = await RunDemo(copy);
            WatchNothing(watch, "pill pop");
            var text = File.Exists(report) ? File.ReadAllText(report).Trim() : "";
            Console.WriteLine($"     the copy says ({name}): {(text.Length > 0 ? OneLine(text) : "nothing (no result file)")}");
            if (!ended)
            {
                Check(false, $"pill pop ({name}): the demo copy did not end by itself");
                good = false;
                continue;
            }
            var count = frames.Split(',').Length;
            var values = Values(text);
            if (values.ContainsKey("frames"))
            {
                // 0.1.20 on
                var scaleStart = Number(values, "scale-start");
                var opacityStart = Number(values, "opacity-start");
                var circleMin = Number(values, "circle-min");
                var circleMax = Number(values, "circle-max");
                var opacityMin = Number(values, "opacity-min");
                var opacityMax = Number(values, "opacity-max");
                var exitFrames = Number(values, "exit-frames");
                var dotMin = Number(values, "dot-min");
                var dotMax = Number(values, "dot-max");
                var dotOpacity = Number(values, "dot-opacity");
                var clockMs = Number(values, "clock-ms");
                var clockScale = Number(values, "clock-scale");
                void C(bool condition, string what)
                {
                    Check(condition, $"pill pop ({name}): {what}");
                    good &= condition;
                }
                C(Number(values, "frames") == count && copy.ExitCode == 0, "every frame is laid out and drawn, and the copy ends by itself");
                C(scaleStart is >= 0.599 and <= 0.601 && opacityStart == 0, $"the badge comes in from 0.6 of its size and fully transparent, as Jot's ({scaleStart:0.000}, {opacityStart:0.000})");
                C(circleMin >= 0 && circleMax <= 48.01, $"the badge is never drawn smaller than nothing nor larger than its circle of 48 ({circleMin:0.0}…{circleMax:0.0})");
                C(opacityMin >= 0 && opacityMax is >= 0.999 and <= 1, $"what comes in is never more transparent than nothing nor more opaque than fully there ({opacityMin:0.000}…{opacityMax:0.000})");
                C(Says(values, "pop-leaving", false), "the capsule that was there has faded away by the end of the pop");
                C(exitFrames == count + 20, $"the way back to the dot is drawn under the same frames and as long again ({exitFrames:0})");
                C(dotMin >= 0 && dotMax <= 48.01, $"the resting dot is never drawn smaller than nothing nor larger than the pill ({dotMin:0.0}…{dotMax:0.0})");
                C(dotOpacity is >= 0.999 and <= 1, $"the resting dot is fully there at the end ({dotOpacity:0.000})");
                C(Says(values, "exit-leaving", false), "the badge has faded away by the end of its going");
                C(Says(values, "draw-failure-contained", true), "a frame that cannot be drawn stays inside the pill: it is caught, and the next frame is drawn again");
                C(clockMs is >= 50 and <= 1900 && Says(values, "clock-animating", false) && clockScale == 1, $"by the clock the pop ends by itself and the badge rests at its full size ({clockMs:0} ms)");
                // 0.1.21: every other change of the state goes the same way (the copy of 0.1.20 has no such lines).
                if (Number(values, "changes") > 0)
                {
                    foreach (var (change, width) in new[] { ("listen", 200.0), ("process", 132.0), ("error", double.NaN), ("dot", 40.0), ("show", 40.0) })
                    {
                        var first = Number(values, change + "-width-first");
                        var end = Number(values, change + "-width-end");
                        var smallestChange = Number(values, change + "-smallest");
                        var largestChange = Number(values, change + "-largest");
                        C(Number(values, change + "-opacity-start") == 0 && first == end && smallestChange >= 0 && largestChange <= 600.01
                            && Number(values, change + "-opacity-end") == 1 && Says(values, change + "-leaving", false),
                            $"«{change}» comes in fully transparent and at its full size ({first:0.0} px from the first frame on), is fully there at the end, and what went is gone");
                        if (!double.IsNaN(width))
                            C(first == width, $"«{change}» has Jot's width ({first:0.0} px)");
                    }
                    C(Says(values, "hide-animating", false) && Says(values, "hide-leaving", false), "«hide»: what was shown fades away, and the pill rests");
                    C(Says(values, "show-animating", false), "«show»: the resting dot has come in and rests");
                    // 0.1.23: the seconds from the first second (Jot shows them only after ten), and until the microphone
                    // hears the pill asks to wait in their place. The copy of 0.1.22 has no such lines.
                    var listenTimer = values.GetValueOrDefault("listen-timer", "");
                    var waitTimer = values.GetValueOrDefault("wait-timer", "");
                    C(Regex.IsMatch(listenTimer, @"^\d+:\d\d$"), $"the seconds are on the pill from the first second of a recording («{listenTimer}»)");
                    C(waitTimer is "Секунду…" or "One second…", $"until the microphone hears the pill asks to wait in place of the seconds («{waitTimer}»)");
                    C(Number(values, "wait-width-end") == 200, $"the words of waiting fit the capsule of a recording ({Number(values, "wait-width-end"):0.0} px)");
                    // 0.1.25: while the model of the local engine is being loaded the pill says so in place of the seconds and
                    // the capsule widens to hold the words; and every notice fits its capsule — the words are one line.
                    if (values.ContainsKey("model-timer"))
                    {
                        var modelTimer = values["model-timer"];
                        C(modelTimer is "Загружаю модель…" or "Loading the model…", $"while the model is being loaded the pill says so in place of the seconds («{modelTimer}»)");
                        var modelWidth = Number(values, "model-width-end");
                        C(modelWidth > 200 && modelWidth <= 320 && Number(values, "model-smallest") >= 200 && Number(values, "model-opacity-start") == 1 && Number(values, "model-opacity-end") == 1,
                            $"the capsule of a recording widens for those words and stays the same recording ({modelWidth:0.0} px)");
                    }
                    if (double.TryParse(values.GetValueOrDefault("notice-limit", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var noticeLimit)
                        && double.TryParse(values.GetValueOrDefault("error-limit", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var errorLimit))
                    {
                        foreach (var (key, value) in values.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                        {
                            if (!key.StartsWith("notice-") || key is "notice-limit" or "error-limit")
                                continue;
                            var width = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : double.NaN;
                            var limit = key.StartsWith("notice-error-") ? errorLimit : noticeLimit;
                            C(width <= limit, $"the notice «{key["notice-".Length..]}» fits one line of the pill ({value} px of {limit})");
                        }
                    }
                }
            }
            else
            {
                // up to 0.1.19: one line
                var match = Regex.Match(text, @"^drawn (\d+) frames: the mark (-?\d+(?:\.\d+)?)…(-?\d+(?:\.\d+)?) px wide(?:; by the clock: (\d+) ms, still animating (True|False), scale (\d+(?:\.\d+)?))?$");
                var drawn = match.Success && int.Parse(match.Groups[1].Value) == count;
                Check(drawn && copy.ExitCode == 0, $"pill pop ({name}): every frame is laid out and drawn, and the copy ends by itself");
                good &= drawn && copy.ExitCode == 0;
                if (match.Success)
                {
                    var smallest = double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                    var biggest = double.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
                    Check(smallest >= 0, $"pill pop ({name}): the mark is never drawn narrower than nothing ({smallest:0.0})");
                    Check(biggest <= 48.01, $"pill pop ({name}): the mark is never drawn wider than the pill ({biggest:0.0})");
                    good &= smallest >= 0 && biggest <= 48.01;
                }
                if (match.Groups[4].Success)
                {
                    var ms = int.Parse(match.Groups[4].Value);
                    var scale = double.Parse(match.Groups[6].Value, CultureInfo.InvariantCulture);
                    Check(ms is >= 50 and <= 1900 && match.Groups[5].Value == "False" && scale == 1,
                        $"pill pop ({name}): by the clock the pop ends by itself and the mark rests at its full size ({ms} ms)");
                    good &= ms is >= 50 and <= 1900 && match.Groups[5].Value == "False" && scale == 1;
                }
            }
            try { Directory.Delete(data, true); } catch { }
        }
        return good ? 0 : 1;
    }

    /// <summary>The transitions of the check mark in the real window of the pill: a demo copy lives them through with every
    /// frame of the screen. Its window is placed as usual, only 30 000 px beyond every screen — nothing is to be seen, so the
    /// check can run while the user works. It is seen whether the screen really gave its frames, whether they are switched off
    /// again at the end, and where the window stood: the band of the pill keeps its place from processing to the check mark to
    /// the resting dot, and with the resting indicator at the top edge it goes back up at once. How fast the screen ticks is
    /// the system's affair — measured on one computer from 25 to 84 frames a second in a night — so only where it is fast the
    /// pop must get more frames than the timer of the window alone would give. (The first form of 0.1.20 drew no picture
    /// wrong, but kept the frames of the screen switched on for good after the first check mark, and until 0.1.19 the resting
    /// dot stood a label's height too high after a long dictation and, with the indicator at the top edge, stayed at the
    /// bottom after a short one.)</summary>
    private static async Task<int> PillWindowAsync(string exe)
    {
        if (!File.Exists(exe))
        {
            Console.WriteLine($"FAIL no app at {exe}");
            _failed++;
            return 1;
        }
        var good = true;
        var data = Path.Combine(Path.GetTempPath(), "aimouse-pill-window-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(data);
        var report = Path.Combine(data, "window.txt");
        var frontBefore = GetForegroundWindow();
        using var copy = StartDemo(exe, $"--shots --pill-window-probe \"{report}\"", data);
        using var watch = new WindowWatch(copy);        // nothing of the copy may stand on the screen while it lives
        var ended = await RunDemo(copy);
        WatchNothing(watch, "pill window");
        var text = File.Exists(report) ? File.ReadAllText(report).Trim() : "";
        Console.WriteLine($"     the copy says: {(text.Length > 0 ? OneLine(text) : "nothing (no result file)")}");
        var v = Values(text);
        var frontAfter = GetForegroundWindow();
        GetWindowThreadProcessId(frontAfter, out var frontProcess);
        void C(bool condition, string what)
        {
            Check(condition, $"pill window: {what}");
            good &= condition;
        }
        C(ended && copy.ExitCode == 0 && v.ContainsKey("bottom-pop-ms") && v.ContainsKey("top-exit-ms") && !v.ContainsKey("bottom-failed") && !v.ContainsKey("top-failed"),
            "the real window lives through the check mark, at the bottom edge and at the top one, and the copy ends by itself");
        C(frontProcess != copy.Id, "the window of the copy never came to the front");
        foreach (var (edge, name) in new[] { ("bottom", "resting indicator at the bottom, as Jot"), ("top", "resting indicator at the top") })
        {
            var popMs = Number(v, edge + "-pop-ms");
            var popFrames = Number(v, edge + "-pop-screen-frames");
            var popTimer = Number(v, edge + "-pop-timer-frames");
            var idle = Number(v, edge + "-idle-screen-frames");      // what the screen gives in 400 ms while the pill only rests
            var exitMs = Number(v, edge + "-exit-ms");
            var exitFrames = Number(v, edge + "-exit-screen-frames");
            var scale = Number(v, edge + "-area-scale");
            void E(bool condition, string what)
            {
                Check(condition, $"pill window ({name}): {what}");
                good &= condition;
            }
            E(Says(v, edge + "-pop-hooked", true), "the frames of the screen are asked for from the change itself on, not from the next tick of the timer");
            // How fast the screen ticks is not ours: the same computer gave from 25 to 84 frames a second in one night. Only
            // where it is fast (50 a second and more while the pill rests) the pop must get more frames than the timer alone
            // would give; where it is slow, it is only seen that its frames really arrive.
            E(popMs is >= 150 and <= 1500 && popFrames >= 3 && Number(v, edge + "-pop-offered") >= popFrames && (idle < 20 || popFrames > popMs / 33),
                $"the screen gives the pop its own frames — {popFrames:0} in {popMs:0} ms and {popTimer:0} from the timer; while the pill rested the screen gave {idle:0} in 400 ms"
                + (idle >= 20 ? " (more than the timer alone)" : " (a slow screen: no more is asked)"));
            E(Says(v, edge + "-smooth-at-end", false), "the frames of the screen are switched off again at the end");
            E(Number(v, edge + "-window-right") < -20000, "the window stands beyond every screen");
            if (edge == "bottom")
            {
                var popY = Number(v, "bottom-pop-y");
                var exitY = Number(v, "bottom-exit-y");
                var popHeight = Number(v, "bottom-pop-height");
                var exitHeight = Number(v, "bottom-exit-height");
                E(Says(v, "bottom-exit-hooked", true) && exitMs is >= 50 and <= 1500 && exitFrames >= 2
                    && (!v.ContainsKey("bottom-listen-ms") || Number(v, "bottom-exit-ghosts-at-once") == 1),
                    $"the badge goes away under the frames of the screen too — {exitFrames:0} in {exitMs:0} ms");
                E(popY == exitY && Number(v, "bottom-exit-y-at-once") == exitY && popHeight == exitHeight + 22 * scale,
                    $"from processing to the check mark to the resting dot the band keeps its place (top {popY:0} all along; the words stand {22 * scale:0} px lower)");
                E(Math.Abs(Number(v, "bottom-area-bottom") - (exitY + exitHeight) - 24 * scale) <= 1,
                    $"after a long dictation the resting dot is 24 DIP above the work area, as after a start ({Number(v, "bottom-area-bottom") - (exitY + exitHeight):0} px)");
            }
            else
            {
                var exitY = Number(v, "top-exit-y");
                // Since 0.1.21 the resting indicator fades in at the top edge; the badge makes way — nothing fades out where it was.
                E(v.ContainsKey("top-listen-ms")
                    ? Number(v, "top-exit-ghosts-at-once") == 0 && Number(v, "top-exit-y-at-once") == exitY
                    : Says(v, "top-exit-hooked", false) && exitMs <= 100,
                    "after the check mark the resting indicator goes to the top edge at once: nothing fades out where the badge was");
                E(Math.Abs(exitY - (Number(v, "top-area-top") + 24 * scale)) <= 1 && exitY < Number(v, "top-pop-y"),
                    $"and stands 24 DIP below the top edge, as after a start ({exitY:0} px)");
            }
            // 0.1.21: every other change of the state goes the same way (the copy of 0.1.20 has no such lines).
            if (v.ContainsKey(edge + "-listen-ms"))
            {
                // In place (at the bottom edge always; at the top one for the working states) what was shown goes on fading
                // where it was; where the window changes its edge, nothing can.
                foreach (var (change, inPlace) in new[] { ("listen", edge == "bottom"), ("process", true), ("error", true), ("dot", edge == "bottom") })
                {
                    var changeMs = Number(v, edge + "-" + change + "-ms");
                    E(Says(v, edge + "-" + change + "-hooked", true) && changeMs is >= 50 and <= 1500
                        && Number(v, edge + "-" + change + "-ghosts-at-once") == (inPlace ? 1 : 0) && Says(v, edge + "-" + change + "-leaving", false),
                        $"«{change}» comes in like the check mark — {Number(v, edge + "-" + change + "-screen-frames"):0} frames of the screen in {changeMs:0} ms; "
                        + (inPlace ? "what was shown fades out where it was" : "the window changes its edge: nothing fades out where it was"));
                }
                var bandY = Number(v, edge + "-exit-y");
                E(Number(v, edge + "-listen-y") == Number(v, edge + "-pop-y") && Number(v, edge + "-process-y") == Number(v, edge + "-listen-y")
                    && Number(v, edge + "-error-y") == Number(v, edge + "-listen-y") && Number(v, edge + "-dot-y") == bandY,
                    "recording, processing and the error stand where the pill stood, and the resting dot where it stood");
                E(Says(v, edge + "-hide-hooked", true) && Number(v, edge + "-hide-ms") is >= 50 and <= 1500 && Says(v, edge + "-hide-leaving", false)
                    && Says(v, edge + "-hide-window-visible-at-once", true) && Says(v, edge + "-hide-window-visible", false) && Says(v, edge + "-hide-smooth", false),
                    "when the pill hides, what was shown fades out first — the window stays for it — and then the window goes by itself");
                E(Says(v, edge + "-show-hooked", true) && Number(v, edge + "-show-ms") is >= 50 and <= 1500 && Says(v, edge + "-show-window-visible", true)
                    && Says(v, edge + "-show-leaving", false) && Says(v, edge + "-show-smooth", false) && Number(v, edge + "-final-y") == bandY,
                    "and when it comes back, the resting dot fades in where it stands");
            }
        }
        try { Directory.Delete(data, true); } catch { }
        return good ? 0 : 1;
    }

    /// <summary>The pill's changes of state as pictures for eyes — the check mark coming in and going away, and since 0.1.21
    /// every other change (the dot → recording, recording → processing, the words staying while processing begins, processing →
    /// an error, the error → the dot, the dot → away, away → the dot), half a second each, in both themes: eight sheets,
    /// twenty-two since 0.1.21, and twenty-four since 0.1.25 (the words of waiting become those of the model being loaded). The
    /// check sees that they are there; whether they are pretty is for the one who looks at them.
    /// Nothing is shown on the screen.</summary>
    private static async Task<int> PillFramesAsync(string exe, string dir)
    {
        if (!File.Exists(exe))
        {
            Console.WriteLine($"FAIL no app at {exe}");
            _failed++;
            return 1;
        }
        Directory.CreateDirectory(dir);
        var data = Path.Combine(Path.GetTempPath(), "aimouse-pill-frames-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(data);
        var report = Path.Combine(data, "pop.txt");
        using var copy = StartDemo(exe, $"--shots --pill-pop-probe \"{report}\" --pill-frames-dir \"{dir}\"", data);
        using var watch = new WindowWatch(copy);        // nothing of the copy may stand on the screen while it lives
        var ended = await RunDemo(copy);
        WatchNothing(watch, "pill frames");
        var text = File.Exists(report) ? File.ReadAllText(report).Trim() : "";
        Console.WriteLine($"     the copy says: {(text.Length > 0 ? OneLine(text) : "nothing (no result file)")}");
        var kinds = new[] { "pop", "exit", "pop-zoom-plain", "pop-zoom-words" }.ToList();
        if (Values(text).ContainsKey("changes"))       // 0.1.21 on: the other changes of the state
            kinds.AddRange(new[] { "DotToListening", "ListeningToProcessing", "WordsToCorrection", "ProcessingToError", "ErrorToDot", "DotToHidden", "HiddenToDot" }
                .Select(change => "change-" + change));
        if (Values(text).ContainsKey("model-timer"))   // 0.1.25 on: the words of the model being loaded
            kinds.Add("change-WaitingToModel");
        var sheets = kinds.SelectMany(kind => new[] { "light", "dark" }.Select(theme => Path.Combine(dir, $"{kind}-{theme}.png"))).ToArray();
        var ok = ended && copy.ExitCode == 0 && Values(text).ContainsKey("pictures");
        Check(ok && sheets.All(sheet => File.Exists(sheet) && new FileInfo(sheet).Length > 5000),
            $"pill frames: the {kinds.Count * 2} sheets of the changes of the pill are drawn, in both themes");
        foreach (var sheet in sheets)
            Console.WriteLine($"     {(File.Exists(sheet) ? new FileInfo(sheet).Length.ToString("N0") + " bytes" : "missing")}  {sheet}");
        try { Directory.Delete(data, true); } catch { }
        return ok && sheets.All(sheet => File.Exists(sheet)) ? 0 : 1;
    }

    /// <summary>The pill in a dictation with the local engine chosen and its model not in memory (0.1.25): in the real window,
    /// beyond every screen, and through the real controller — fed by a tone, with an engine that cannot work — it says from the
    /// first sound that the model is being loaded, stops when the model is in memory, and when the recording has gone to the
    /// retry queue it shows the words the engine gave. Nothing is shown on the screen and nothing is played.</summary>
    private static async Task<int> PillHintAsync(string exe)
    {
        if (!File.Exists(exe))
        {
            Console.WriteLine($"FAIL no app at {exe}");
            _failed++;
            return 1;
        }
        var data = Path.Combine(Path.GetTempPath(), "aimouse-pill-hint-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(data);
        var report = Path.Combine(data, "hint.txt");
        using var copy = StartDemo(exe, $"--shots --pill-hint-probe \"{report}\"", data);
        using var watch = new WindowWatch(copy);        // nothing of the copy may stand on the screen while it lives
        var ended = await RunDemo(copy);
        WatchNothing(watch, "pill hint");
        var text = File.Exists(report) ? File.ReadAllText(report).Trim() : "";
        Console.WriteLine($"     the copy says: {(text.Length > 0 ? OneLine(text) : "nothing (no result file)")}");
        var values = Values(text);
        var failedBefore = _failed;
        void C(bool ok, string what) => Check(ok, "pill hint: " + what);
        double Number(string name) => double.TryParse(values.GetValueOrDefault(name, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : double.NaN;
        var seconds = Number("loading-seconds");
        var width = Number("loading-width");
        C(ended && copy.ExitCode == 0 && values.ContainsKey("loading-shown"), "the copy lives through the dictation and ends by itself");
        C(values.GetValueOrDefault("loading-shown") == "True" && seconds is >= 0 and < 1.5, $"from the first sound the pill says that the model is being loaded ({seconds:0.0} s after it)");
        C(width is > 200 and <= 320, $"the capsule is as wide as those words ({width:0.0} px)");
        C(values.GetValueOrDefault("loading-gone") == "True", "when the model is in memory the seconds come back");
        C(values.GetValueOrDefault("notice") == "the words for the pill" && values.GetValueOrDefault("notice-kind") == "Notice",
            $"when the recording goes to the retry queue the pill shows the words the engine gave («{values.GetValueOrDefault("notice")}»)");
        C(values.GetValueOrDefault("badge") == "LOCAL", $"with the local engine the badge of the pill says LOCAL («{values.GetValueOrDefault("badge")}»)");
        // Until 0.1.24 every probe copy put its icon into the tray for its few seconds: the user saw it appear and vanish.
        C(values.GetValueOrDefault("tray-icon") == "False", $"the probe copy leaves no icon in the tray (created: {values.GetValueOrDefault("tray-icon")})");
        try { Directory.Delete(data, true); } catch { }
        return _failed == failedBefore ? 0 : 1;
    }

    /// <summary>The page «Мышь и кнопки» lives through its real controls in a copy of the program whose window is never shown
    /// (0.1.27): a keyboard button is added from the page's wait for a key — Print Screen — and given another work, a command
    /// is added, made a macro and given to that button and to a button of the mouse, and taken away from everything; one key is
    /// one button; leaving the page ends the wait. Nothing is shown on the screen; the hook of the copy is passive, so no key of
    /// the user is touched.</summary>
    private static async Task<int> ButtonsPageAsync(string exe)
    {
        if (!File.Exists(exe))
        {
            Console.WriteLine($"FAIL no app at {exe}");
            _failed++;
            return 1;
        }
        var data = Path.Combine(Path.GetTempPath(), "aimouse-buttons-page-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(data);
        var report = Path.Combine(data, "page.txt");
        using var copy = StartDemo(exe, $"--shots --buttons-probe \"{report}\"", data);
        using var watch = new WindowWatch(copy);        // nothing of the copy may stand on the screen while it lives
        var ended = await RunDemo(copy);
        WatchNothing(watch, "buttons page");
        var text = File.Exists(report) ? File.ReadAllText(report).Trim() : "";
        Console.WriteLine($"     the copy says: {(text.Length > 0 ? OneLine(text.Split('\n')[0]) : "nothing (no result file)")}");
        var failedBefore = _failed;
        Check(ended && copy.ExitCode == 0, $"buttons page: the copy ends by itself with the code of its report ({copy.ExitCode})");
        foreach (var line in text.Split('\n').Select(l => l.TrimEnd('\r')).Skip(1))
            Check(line.StartsWith("ok"), "buttons page: " + line);

        // The picture of the lower cards of the page (the `settings-buttons.png` of the README) with sample content: drawn without a
        // window, and the copy ends with the code 0 only if the picture is whole — the margin on the left of the cards and the one
        // on the right are the same (a brush without a view box once stretched such a picture from the left by 2,6 %).
        var shots = Path.Combine(data, "shots");
        using var picture = StartDemo(exe, $"--shots --lang en --render \"{shots}\" --settings mouse --render-part buttons --buttons-sample", data);
        using var pictureWatch = new WindowWatch(picture);      // nothing of this copy may stand on the screen either
        var pictureEnded = await RunDemo(picture);
        WatchNothing(pictureWatch, "buttons page picture");
        var image = Path.Combine(shots, "mouse-buttons.png");
        var drawn = File.Exists(image) && new FileInfo(image).Length > 10_000;
        Check(pictureEnded && picture.ExitCode == 0 && drawn, $"buttons page picture: the lower cards are drawn with sample content, the picture is whole and the copy ends by itself with the code 0 ({(drawn ? "drawn" : "no picture")}, exit {picture.ExitCode})");
        try { Directory.Delete(data, true); } catch { }
        return _failed == failedBefore ? 0 : 1;
    }

    /// <summary>The keys of OTHER programs come to the router of a copy through its real hook (0.1.28): a key injected the way the
    /// on-screen keyboard of Windows sends it is a button and is swallowed; a keystroke of the program's own never comes; while
    /// the page tests the buttons nothing is done. The copy shows nothing on the screen. F24 — a key no keyboard has — is the
    /// only key sent, and only while the hook of the copy is told of, not to act.</summary>
    private static async Task<int> KeyboardProbeAsync(string exe)
    {
        if (!File.Exists(exe))
        {
            Console.WriteLine($"FAIL no app at {exe}");
            _failed++;
            return 1;
        }
        var data = Path.Combine(Path.GetTempPath(), "aimouse-keyboard-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(data);
        var report = Path.Combine(data, "keyboard.txt");
        using var copy = StartDemo(exe, $"--shots --keyboard-probe \"{report}\"", data);
        using var watch = new WindowWatch(copy);        // nothing of the copy may stand on the screen while it lives
        var ended = await RunDemo(copy);
        WatchNothing(watch, "keyboard probe");
        var text = File.Exists(report) ? File.ReadAllText(report).Trim() : "";
        Console.WriteLine($"     the copy says: {(text.Length > 0 ? OneLine(text.Split('\n')[0]) : "nothing (no result file)")}");
        var failedBefore = _failed;
        Check(ended && copy.ExitCode == 0, $"keyboard probe: the copy ends by itself with the code of its report ({copy.ExitCode})");
        foreach (var line in text.Split('\n').Select(l => l.TrimEnd('\r')).Skip(1))
            Check(line.StartsWith("ok"), "keyboard probe: " + line);
        // A failed run keeps the folder of the copy: its journal is then the only account of what the copy did.
        if (_failed == failedBefore) { try { Directory.Delete(data, true); } catch { } }
        else Console.WriteLine($"     the folder of the copy is kept for its journal: {data}");
        return _failed == failedBefore ? 0 : 1;
    }

    /// <summary>The page «Dictation» lives through the installation of the local model by its buttons — in a copy of the program
    /// whose window is never shown, with the files coming from a server on this computer (0.1.25): the installation begins only by
    /// the button and says how it goes, a stop leaves what is on the disk and the installation goes on from the same place, and
    /// when the model is in place the engine is turned on by a second press — not by itself.</summary>
    private static async Task<int> LocalFlowAsync(string exe)
    {
        if (!File.Exists(exe))
        {
            Console.WriteLine($"FAIL no app at {exe}");
            _failed++;
            return 1;
        }
        var data = Path.Combine(Path.GetTempPath(), "aimouse-local-flow-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(data);
        var failedBefore = _failed;
        var report = Path.Combine(data, "flow.txt");
        var random = new Random(7);
        byte[] Bytes(int size) { var bytes = new byte[size]; random.NextBytes(bytes); return bytes; }
        var files = new Dictionary<string, byte[]>
        {
            ["encoder.int8.onnx"] = Bytes(1_500_000),
            ["decoder.onnx"] = Bytes(40_000),
            ["joiner.onnx"] = Bytes(30_000),
            ["tokens.txt"] = Bytes(939),
        };
        var port = FreeTcpPort();
        using var server = new ModelServer(files, port);
        server.Slow["encoder.int8.onnx"] = 120;                       // about three seconds for the encoder: time to stop it
        var manifest = Path.Combine(data, "model.json");
        File.WriteAllText(manifest, System.Text.Json.JsonSerializer.Serialize(new
        {
            hosts = new[] { $"http://localhost:{port}/" },
            files = LocalModel.Parts.Select(part => new
            {
                file = part.File,
                size = files[part.File].Length,
                sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(files[part.File])).ToLowerInvariant(),
                repo = part.Repo,
                revision = part.Revision,
            }),
        }));
        using var copy = StartDemo(exe, $"--shots --local-test-model \"{manifest}\" --local-flow-probe \"{report}\"", data);
        using var watch = new WindowWatch(copy);        // nothing of the copy may stand on the screen while it lives
        var ended = await RunDemo(copy);
        WatchNothing(watch, "local flow");
        var text = File.Exists(report) ? File.ReadAllText(report).Trim() : "";
        Console.WriteLine($"     the copy says: {(text.Length > 0 ? OneLine(text) : "nothing (no result file)")}");
        var values = Values(text);
        void C(bool ok, string what) => Check(ok, "local flow: " + what);
        string Of(string step, string what) => values.GetValueOrDefault(step + "-" + what, "");
        bool Shown(string step, string what) => Of(step, what) == "Visible";
        double Number(string step) => double.TryParse(Of(step, "progress"), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : double.NaN;
        var cloud = Text.T("Сейчас диктует: облако MicLink (модель 61).");
        var on = Text.T("Движок «На этом компьютере» включён");
        C(ended && copy.ExitCode == 0 && values.ContainsKey("start-engine"), "the copy lives through the steps and ends by itself");
        C(Of("start", "engine").Contains(cloud) && Of("start", "card").Contains(Text.T("Модель не установлена")) && Of("start", "provider") == "0",
            "at the start the cloud works and the model is not installed");
        C(Of("start", "install") == Text.T("Установить модель") + "|Visible" && !Shown("start", "stop") && !Shown("start", "enable"),
            "at the start the card offers «Install the model» and nothing else");
        // The engine chosen in the list while its model is not installed (the real list, turned as the «turn on» press turns it):
        // the line under the list says so and what to press — and nothing is begun by itself (until 0.1.24 the download began here).
        C(values.GetValueOrDefault("chosen-downloading") == "False" && Of("chosen", "provider") == "3" && Number("chosen") == 0
            && Of("chosen", "engine").Contains(Text.T("Движок «На этом компьютере» выбран, но модель не установлена"))
            && Of("chosen", "card").Contains(Text.T("Модель не установлена")) && Of("chosen", "install") == Text.T("Установить модель") + "|Visible",
            "the engine chosen without its model: the line says so and what to press, and nothing is begun by itself");
        // The words of the line before the number in brackets (the check needs a part of the text, whatever the language).
        static string Head(string text)
        {
            var words = Text.T(text);
            var at = words.IndexOf("({", StringComparison.Ordinal);
            return (at > 0 ? words[..at] : words).TrimEnd();
        }
        C(Number("pressed") is > 0 and < 1 && Of("pressed", "card").Contains(Text.T("Устанавливаю модель")) && Of("pressed", "install").EndsWith("|Collapsed")
            && Shown("pressed", "stop") && !Shown("pressed", "enable") && Of("pressed", "provider") == "3"
            && Of("pressed", "engine").Contains(Head("Движок «На этом компьютере» выбран, но модель ещё устанавливается ({0:P0}): пока диктовки сохраняются в историю и распознаются после установки.")),
            "after the press the installation goes on: how far it is, «Stop» instead of the button — and the line of the engine follows it");
        C(Number("stopped") is > 0 and < 1 && Of("stopped", "card").Contains(Text.T("Установка прервана")) && Of("stopped", "install") == Text.T("Продолжить установку") + "|Visible"
            && !Shown("stopped", "stop") && Of("stopped", "engine").Contains(Head("Движок «На этом компьютере» выбран, но установка модели не закончена ({0:P0}): нажмите «Продолжить установку» ниже — без модели диктовки сохраняются в историю и распознаются после установки.")),
            "after «Stop» what is on the disk stays and the card offers to go on from the same place");
        C(Of("unchosen", "provider") == "0" && Of("unchosen", "engine").Contains(cloud) && Of("unchosen", "install") == Text.T("Продолжить установку") + "|Visible",
            "the cloud chosen again: the line says so, and the card still offers to go on");
        C(Of("installed", "card").Contains(Text.T("Модель установлена")) && Of("installed", "card").Contains(Text.T("Движок пока не выбран.")) && Shown("installed", "enable")
            && Of("installed", "install").EndsWith("|Collapsed") && !Shown("installed", "stop") && Of("installed", "provider") == "0" && Of("installed", "engine").Contains(cloud),
            "when the model is in place the engine is NOT turned on by itself: the cloud still works, and the card offers to turn it on");
        C(Of("enabled", "provider") == "3" && Of("enabled", "engine").Contains(on) && !Shown("enabled", "enable") && !Of("enabled", "card").Contains(Text.T("Движок пока не выбран."))
            && values.GetValueOrDefault("state") == "Ready" && Of("enabled", "card").Contains(Text.T("Модель установлена")),
            "by the press of the card the engine is on: the line says so, and the press is gone");
        // The second installation asked for the rest of the encoder from the byte the first one was stopped at, and the mark of
        // the checked files stands in the folder of the copy.
        var shots = Path.Combine(Path.GetTempPath(), "AiMouseDictation-shots");
        var marker = Path.Combine(shots, "models", LocalModel.Name, "verified.json");
        C(server.Asked.Any(asked => asked.StartsWith("encoder.int8.onnx from ", StringComparison.Ordinal)) && File.Exists(marker),
            $"the installation went on from the byte it was stopped at, and the files are marked as checked ({string.Join(", ", server.Asked)})");
        // By the choice of the engine the model is brought into memory — once: not while it was missing, not before the press.
        var journal = File.Exists(Path.Combine(shots, "app.log")) ? File.ReadAllLines(Path.Combine(shots, "app.log")) : [];
        var loadings = journal.Count(line => line.Contains("local model: loading", StringComparison.Ordinal));
        C(loadings == 1, $"by the press that turned the engine on the model is brought into memory — once ({loadings} time(s) in the journal)");
        try { Directory.Delete(data, true); } catch { }
        return _failed == failedBefore ? 0 : 1;
    }

    /// <summary>The Credential Manager through the store of the program: a key is written, read back and deleted. The record
    /// carries a name of the check's own; the user's keys are not touched. (Until 2026-12-04 every save was refused with
    /// «invalid parameter» — a class handed to CredWriteW by ref — and nothing checked it.)</summary>
    private static int CredentialCheck()
    {
        var failedBefore = _failed;
        var target = "AiMouseDictation-probe/check-" + Guid.NewGuid().ToString("N")[..8];
        const string key = "0123456789abcdef0123456789abcdef01234567";
        try
        {
            CredentialStore.Set(target, key);
            Check(CredentialStore.Get(target) == key, "credentials: a key is written and read back unchanged");
            CredentialStore.Set(target, "второй ключ");
            Check(CredentialStore.Get(target) == "второй ключ", "credentials: another key takes the place of the first one");
            CredentialStore.Delete(target);
            Check(CredentialStore.Get(target) is null, "credentials: a deleted key is gone");
            CredentialStore.Delete(target);                    // what is not there any more: no word of complaint
        }
        catch (Exception e)
        {
            Console.WriteLine($"FAIL credentials: {e.GetType().Name}: {e.Message}");
            _failed++;
            try { CredentialStore.Delete(target); } catch { }
        }
        Check(CredentialStore.Normalize("  abc\r\n") == "abc" && CredentialStore.Normalize(" \t") is null && CredentialStore.Normalize(null) is null,
            "credentials: the spaces around a key are cut off, and spaces alone are no key");
        return _failed == failedBefore ? 0 : 1;
    }

    /// <summary>A picture on the clipboard, the way a screenshot leaves it. Until 2026-12-04 reading such a clipboard ended the
    /// process: the size of the handle of a bitmap was asked with GlobalSize, which answers that with «heap corruption» (a
    /// dictation right after two screenshots crashed; found with a dump). The picture is put by another copy of this check —
    /// the data of another program arrives differently from our own — read through the store of the program, put back, and the
    /// user's clipboard is restored at the end. The user's clipboard is replaced only when it could be read first.</summary>
    private static async Task<int> ClipboardBitmapAsync()
    {
        var failedBefore = _failed;
        var own = Clipboard.Take();                                   // whatever is there now, it must not end the process
        Console.WriteLine($"     the clipboard now: {Clipboard.Describe()}");
        if (own is null && Clipboard.Describe() != "empty")
        {
            Console.WriteLine("     the clipboard holds something that could not be read: not touched");
            return 2;
        }
        var helper = Process.Start(Environment.ProcessPath!, "clipboard-put-bitmap 20")!;
        try
        {
            await Task.Delay(800);
            Console.WriteLine($"     with the picture: {Clipboard.Describe()}");
            var snapshot = Clipboard.Take();
            Check(snapshot is not null && TextOf(snapshot) == "Picture check 42", "clipboard bitmap: the text next to a picture on the clipboard is read");
            Check(snapshot?.Items.All(item => item.Format != 2 && item.Format != 9 && item.Format != 14) ?? false, "clipboard bitmap: no drawing object is among what was read");
            Check(Clipboard.Set(snapshot), "clipboard bitmap: what was read is put back");
            Check(TextOf(Clipboard.Take()) == "Picture check 42", "clipboard bitmap: after putting it back the text is still there");
            await Task.Delay(600);
        }
        finally
        {
            if (!helper.HasExited)
                helper.Kill();
        }
        Clipboard.Set(own);
        var restored = Clipboard.Take();
        Check(own is null ? restored is null || restored.Items.Count == 0 : restored is not null && restored.Items.Count == own.Items.Count, $"clipboard bitmap: the user's clipboard is back ({restored?.Items.Count ?? 0} formats of {own?.Items.Count ?? 0})");
        return _failed == failedBefore ? 0 : 1;
    }

    /// <summary>Puts a small picture on the clipboard the way a screenshot does — a bitmap (CF_BITMAP, with CF_DIB and CF_DIBV5
    /// made from it) — together with a text, and stays alive for a while: the data belongs to this process until it ends.</summary>
    private static int PutBitmap(int seconds)
    {
        var info = new Native.BITMAPINFO
        {
            Size = (uint)Marshal.SizeOf<BITMAPINFOHEADERForSize>(),
            Width = 32, Height = 32, Planes = 1, BitCount = 32,
        };
        var bitmap = Native.CreateDIBSection(0, ref info, 0, out var bits, 0, 0);
        if (bitmap == 0 || bits == 0)
        {
            Console.WriteLine("FAIL could not make a bitmap");
            return 1;
        }
        for (var i = 0; i < 32 * 32; i++)
            Marshal.WriteInt32(bits, i * 4, unchecked((int)0xFF3366CC));
        var text = Clipboard.TextOnly("Picture check 42");
        if (!Native.OpenClipboard(0))
        {
            Console.WriteLine("FAIL could not open the clipboard");
            return 1;
        }
        try
        {
            Native.EmptyClipboard();
            _ = Native.SetClipboardData(2, bitmap);                // CF_BITMAP: a drawing object, not a block of memory
            foreach (var (format, data) in text.Items)
            {
                var block = Marshal.AllocHGlobal(data.Length);
                Marshal.Copy(data, 0, block, data.Length);
                _ = Native.SetClipboardData(format, block);        // the system owns the block from now on
            }
        }
        finally
        {
            Native.CloseClipboard();
        }
        Thread.Sleep(TimeSpan.FromSeconds(seconds));
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADERForSize
    {
        public uint Size; public int Width, Height; public ushort Planes, BitCount; public uint Compression, ImageSize; public int Xppm, Yppm; public uint ColorsUsed, ColorsImportant;
    }

    /// <summary>The resting indicator steps aside while a full-screen program is in front, and the pill of a dictation is shown all the
    /// same. A copy of the app in its demo modes (its own data folder, nothing inserted) with a frameless window over the whole monitor in
    /// front; read from the copy's own log and from its windows.</summary>
    private static async Task<int> PillFullScreenAsync(string exe, string wav)
    {
        var failedBefore = _failed;
        if (!File.Exists(exe) || !File.Exists(wav))
        {
            Console.WriteLine($"FAIL pill full screen: no app at {exe} or no recording at {wav}");
            return 1;
        }
        var full = await FramelessMonitorWindowAsync();
        var temp = Path.Combine(Path.GetTempPath(), "AiMouseDictation-pill-fullscreen-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            // A. the resting pill: shown, hidden under a full-screen window, shown again.
            var data = Path.Combine(temp, "a");
            using var demo = StartDemo(exe, "--demo-hover --hold", data);
            Check(await UntilAsync(() => PillLines(data).Any(l => l.Contains("pill shown")), 30000), "pill full screen: the demo copy showed its resting indicator");
            Check(VisibleWindows(demo.Id) >= 1, "pill full screen: the resting indicator is on screen with no full-screen program in front");
            await WaitUntilIdleAsync();
            Check(await BringToFrontAsync(full), "pill full screen: the full-screen window is in front");
            Check(await UntilAsync(() => PillLines(data).Any(l => l.Contains("steps aside")), 8000), $"pill full screen: the copy saw the full-screen program in front: {PillLines(data).LastOrDefault()}");
            await Task.Delay(600);
            Check(VisibleWindows(demo.Id) == 0, $"pill full screen: the resting indicator is gone while the full-screen program is in front ({VisibleWindows(demo.Id)} windows visible)");
            Native.PostMessageW(full, 0x0010, 0, 0);
            Check(await UntilAsync(() => PillLines(data).Any(l => l.Contains("is back")), 8000), $"pill full screen: the copy saw the full-screen program go: {PillLines(data).LastOrDefault()}");
            await Task.Delay(600);
            Check(VisibleWindows(demo.Id) >= 1, "pill full screen: the resting indicator is on screen again");
            if (!demo.HasExited)
                demo.Kill();
            await Task.Delay(500);

            // B. a dictation: the pill is shown over the full-screen program; when the program is gone the resting indicator returns after it.
            full = await FramelessMonitorWindowAsync();
            var data2 = Path.Combine(temp, "b");
            using var demo2 = StartDemo(exe, $"--demo-wav \"{wav}\" --out \"{Path.Combine(temp, "text.txt")}\"", data2);
            await Task.Delay(300);
            Check(await BringToFrontAsync(full), "pill full screen: the full-screen window is in front before the dictation starts");
            Check(await UntilAsync(() => PillLines(data2).Any(l => l.Contains("steps aside")), 30000), $"pill full screen: the copy began with a full-screen program in front: {PillLines(data2).LastOrDefault()}");
            Check(!PillLines(data2).Any(l => l.Contains("state=IdleDot")), "pill full screen: the resting indicator was not shown under the full-screen program");
            Check(await UntilAsync(() => Lines(data2).Any(l => l.Contains("-> Warming")), 30000), $"pill full screen: the dictation began: {Lines(data2).LastOrDefault()}");
            await Task.Delay(400);
            Check(VisibleWindows(demo2.Id) >= 1 && !After(Lines(data2), "-> Warming").Any(l => l.Contains("pill hide")), $"pill full screen: the pill of the dictation is on screen over the full-screen program ({VisibleWindows(demo2.Id)} window visible, nothing hidden since the dictation began)");
            Native.PostMessageW(full, 0x0010, 0, 0);
            Check(await UntilAsync(() => PillLines(data2).Any(l => l.Contains("is back")), 60000), $"pill full screen: after the dictation, with the full-screen program gone, the resting indicator is back: {PillLines(data2).LastOrDefault()}");
            foreach (var line in Lines(data2).Where(l => l.Contains("pill") || l.Contains("-> ")))
                Console.WriteLine("     " + line[11..]);
            await demo2.WaitForExitAsync();
        }
        finally
        {
            try { Native.PostMessageW(full, 0x0010, 0, 0); } catch { }
            try { Directory.Delete(temp, true); } catch { }
        }
        return _failed == failedBefore ? 0 : 1;
    }

    private static nint FocusedHandle(nint window)
    {
        var info = new Native.GUITHREADINFO { cbSize = (uint)Marshal.SizeOf<Native.GUITHREADINFO>() };
        return Native.GetGUIThreadInfo(Native.GetWindowThreadProcessId(window, out _), ref info) ? info.hwndFocus : 0;
    }

    /// <summary>The app's own focus restore and paste, with the real app and real windows of this process. The app (its screenshot
    /// mode: a throwaway data folder) remembers which input field got the focus in the window in front; the field then loses the
    /// focus, as in a chat after a message is sent; the app is asked (`--focus-restore-probe --probe-paste`) to put it back and
    /// paste. Expected: the focus is back in that field and the text is in it. In a second window the field never had the
    /// focus: the field has to be found by the search. The user's clipboard is put back in any case.</summary>
    private static async Task<int> FocusRestoreAsync(string exe)
    {
        const uint WM_FOCUS_EDIT = 0x8001, WM_CLOSE = 0x0010;
        if (!File.Exists(exe))
        {
            Console.WriteLine($"FAIL focus restore: no app at {exe}");
            return 1;
        }
        static Task<(nint Window, nint Edit)> CreateAsync(string title)
        {
            var ready = new TaskCompletionSource<(nint, nint)>();
            var thread = new Thread(() =>
            {
                var instance = Native.GetModuleHandleW(null);
                nint edit = 0;
                Native.WNDCLASSW cls = new()
                {
                    Style = 0,
                    WndProc = (hwnd, msg, wparam, lparam) =>
                    {
                        if (msg == WM_FOCUS_EDIT)
                        {
                            Native.SetFocus(wparam == 0 ? hwnd : edit);
                            return (nint)1;
                        }
                        return Native.DefWindowProcW(hwnd, msg, wparam, lparam);
                    },
                    Instance = instance,
                    ClassName = "AiMouseFocusCheck" + title,
                };
                Native.RegisterClassW(ref cls);
                var window = Native.CreateWindowExW(0, "AiMouseFocusCheck" + title, title, 0x10CF0000, 200, 200, 520, 160, 0, 0, instance, 0);
                edit = Native.CreateWindowExW(0x200, "EDIT", "", 0x50010044 | 0x80, 10, 10, 480, 100, window, 0, instance, 0);   // WS_CHILD | WS_VISIBLE | WS_TABSTOP | ES_MULTILINE
                Native.ShowWindow(window, 5);
                ready.SetResult((window, edit));
                Native.MSG msg;
                while (Native.GetMessageW(out msg, 0, 0, 0) > 0)
                {
                    Native.TranslateMessage(ref msg);
                    Native.DispatchMessageW(ref msg);
                }
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return ready.Task;
        }
        var failedBefore = _failed;
        var clipboard = Clipboard.Take();                                   // the user's clipboard, put back at the end whatever happens
        var clipboardText = TextOf(clipboard);
        const string pasted = "Focus restore check 42";
        // One window at a time: a second window of this process would take the activation away from the first.
        var typed = await CreateAsync("AiMouse focus check: typed here");
        string[] lines;
        string text;
        try
        {
            await WaitUntilIdleAsync();
            lines = await ProbeAsync(exe, typed.Window, focusTheField: true);
            await Task.Delay(1700);                                         // the app puts the clipboard back a second after the paste
            text = EditText(typed.Edit);
        }
        finally
        {
            Native.PostMessageW(typed.Window, WM_CLOSE, 0, 0);
        }
        Check(lines.FirstOrDefault() == "True", $"focus restore: the app put the focus back into the field that was typed in (got {lines.FirstOrDefault() ?? "no answer"} {lines.ElementAtOrDefault(1)})");
        Check(lines.ElementAtOrDefault(2) == "Inserted" && text == pasted, $"focus restore: the paste went into that field (got {lines.ElementAtOrDefault(2)}, '{text}')");
        Check(TextOf(Clipboard.Take()) == clipboardText, "focus restore: the user's clipboard is back");
        var untouched = await CreateAsync("AiMouse focus check: never typed");
        try
        {
            lines = await ProbeAsync(exe, untouched.Window, focusTheField: false);
            await Task.Delay(1700);                                         // the app puts the clipboard back a second after the paste
            text = EditText(untouched.Edit);
        }
        finally
        {
            Native.PostMessageW(untouched.Window, WM_CLOSE, 0, 0);
        }
        Check(lines.FirstOrDefault() == "True" && lines.ElementAtOrDefault(2) == "Inserted" && text == pasted, $"focus restore: a window whose field was never focused: the field is found and the paste goes into it (got {lines.FirstOrDefault() ?? "no answer"} {lines.ElementAtOrDefault(2)}, '{text}')");
        Check(TextOf(Clipboard.Take()) == clipboardText, "focus restore: the user's clipboard is back (second round)");
        // A third window: the field holds «Старый текст» and the caret stands at its end — the dictated text gets a space in front.
        const string old = "Старый текст";
        var filled = await CreateAsync("AiMouse focus check: text before the caret");
        try
        {
            Native.SetWindowTextW(filled.Edit, old);
            Native.SendMessageW(filled.Edit, 0x00B1, (nint)old.Length, (nint)old.Length);   // EM_SETSEL: the caret after the last character (a plain edit box does not know −1 = the end)
            lines = await ProbeAsync(exe, filled.Window, focusTheField: true, extra: "--probe-caret");
            await Task.Delay(1700);
            text = EditText(filled.Edit);
        }
        finally
        {
            Native.PostMessageW(filled.Window, WM_CLOSE, 0, 0);
        }
        Check(lines.FirstOrDefault() == "True" && text == old + " " + pasted, $"focus restore: with other text before the caret the dictated text gets a space in front (got {lines.FirstOrDefault() ?? "no answer"}, '{text}')");
        Check(lines.ElementAtOrDefault(4) == "\"" + old[^1..] + "\"" || lines.ElementAtOrDefault(4) == "\"" + old + "\"", $"focus restore: the app saw what stands before the caret (got {lines.ElementAtOrDefault(4)})");
        Check(TextOf(Clipboard.Take()) == clipboardText, "focus restore: the user's clipboard is back (third round)");
        await ChromiumPhaseAsync(exe);
        return _failed == failedBefore ? 0 : 1;
    }

    /// <summary>Paste through the real code into an edit box of this process (never anyone else's window). Without
    /// `live`: the promised text is taken exactly when the edit box pastes (WM_PASTE), nobody taking it is seen, and
    /// the user's clipboard comes back. With `live`: real Ctrl+V keystrokes into the test window in front — once with
    /// no text field focused (only copied, nothing sent) and three times with the edit box focused (pasted, the user's
    /// clipboard restored a second later). The app's look at the focus is driven by the test; the look itself was probed against
    /// real windows. The user's clipboard is put back in any case.</summary>
    [DllImport("user32.dll")] private static extern nint GetClipboardOwner();

    /// <summary>
    /// A diagnosis, for the journal of the clipboard: the program's snapshot of the clipboard is put back at once (the content is the
    /// user's own, so nothing of theirs changes), and from then on, at every change of the clipboard, what it holds and who owns it —
    /// for the given number of milliseconds. Nothing is shown; the user's clipboard is put back at the end whatever happens.
    /// </summary>
    private static int ClipboardWatch(int milliseconds)
    {
        var snapshot = Clipboard.Take();
        var text = TextOf(snapshot);
        var owner0 = GetClipboardOwner();
        Console.WriteLine($"     before: {(snapshot is null ? "not readable" : snapshot.Items.Count + " items")}, text {text.Length} chars, owner 0x{owner0:X}, sequence {Clipboard.Sequence}");
        var failedBefore = _failed;
        try
        {
            var set = Clipboard.Set(snapshot);
            Console.WriteLine($"     the snapshot is put back: {set}, sequence {Clipboard.Sequence}");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            uint last = 0;
            var changes = 0;
            while (clock.ElapsedMilliseconds < milliseconds)
            {
                var current = Clipboard.Sequence;
                if (current == last)
                {
                    Thread.Sleep(10);
                    continue;
                }
                last = current;
                changes++;
                var now = Clipboard.Take();
                var owner = GetClipboardOwner();
                Native.GetWindowThreadProcessId(owner, out var pid);
                var who = pid == 0 ? "nobody" : System.Diagnostics.Process.GetProcessById((int)pid).ProcessName;
                var items = now is null ? "not readable" : string.Join(", ", now.Items.Select(item => item.Format + ":" + item.Data.Length));
                Console.WriteLine($"     +{clock.ElapsedMilliseconds} ms, sequence {current}: text {(TextOf(now)?.Length ?? -1)} chars; owner 0x{owner:X} ({who}); {(now is null ? items : now.Items.Count + " items: " + items)}");
            }
            var end = Clipboard.Take();
            Console.WriteLine($"     after {milliseconds} ms: {changes} change(s) of the clipboard, text {(TextOf(end)?.Length ?? -1)} chars" +
                (snapshot is not null && TextOf(end) == text ? "" : " — NOT what was put back"));
            Check(snapshot is null || TextOf(end) == text, $"clipboard watch: {milliseconds} ms after the program put the snapshot back the text of the user's clipboard is still there ({text.Length} chars)");
        }
        finally
        {
            Clipboard.Set(snapshot);
        }
        return _failed == failedBefore ? 0 : 1;
    }

    private static async Task<int> PasteAsync(bool live)
    {
        const uint WM_PASTE = 0x0302, WM_CLOSE = 0x0010, WM_FOCUS_EDIT = 0x8001;
        nint editBox = 0;
        var created = new TaskCompletionSource<nint>();
        // Who holds the clipboard open and when (sampled every 3 ms): a paste into a window that finds the clipboard taken fails silently.
        var busy = new List<(DateTime From, DateTime To, string Who)>();
        var samplerStop = new ManualResetEventSlim();
        var sampler = new Thread(() =>
        {
            DateTime? from = null; var who = "";
            while (!samplerStop.Wait(3))
            {
                string holder;
                if (Native.OpenClipboard(0))
                {
                    Native.CloseClipboard();
                    holder = "";
                }
                else
                {
                    var window = Native.GetOpenClipboardWindow();
                    Native.GetWindowThreadProcessId(window, out var pid);
                    holder = $"pid {pid} {(pid == 0 ? "(no window)" : System.Diagnostics.Process.GetProcessById((int)pid).ProcessName)} 0x{window:X}";
                }
                if (holder.Length > 0 && from is null) { from = DateTime.Now; who = holder; }
                else if (holder.Length == 0 && from is not null) { busy.Add((from.Value, DateTime.Now, who)); from = null; }
            }
        }) { IsBackground = true, Priority = ThreadPriority.Highest };
        if (live) sampler.Start();
        var clock0 = DateTime.Now;
        // What the edit box receives (keys and WM_PASTE), to tell a keystroke that never arrived from a paste that failed.
        var editMessages = new List<string>();
        var roundStarts = new List<(int Round, double At)>();
        Native.EditProcedure? editProcedure = null;
        var thread = new Thread(() =>
        {
            var instance = Native.GetModuleHandleW(null);
            Native.WNDCLASSW cls = new()
            {
                Style = 0,
                WndProc = (hwnd, msg, wparam, lparam) =>
                {
                    if (msg == WM_FOCUS_EDIT)
                    {
                        Native.SetFocus(wparam == 0 ? hwnd : editBox);
                        return (nint)1;
                    }
                    return Native.DefWindowProcW(hwnd, msg, wparam, lparam);
                },
                Instance = instance,
                ClassName = "AiMousePasteCheck",
            };
            Native.RegisterClassW(ref cls);
            var window = Native.CreateWindowExW(0, "AiMousePasteCheck", "AiMouse paste check", 0x10CF0000, 200, 200, 520, 160, 0, 0, instance, 0);
            editBox = Native.CreateWindowExW(0x200, "EDIT", "", 0x40210044 | 0x80, 10, 10, 480, 100, window, 0, instance, 0);
            if (live)
            {
                nint previous = 0;
                editProcedure = (hwnd, msg, wparam, lparam) =>
                {
                    if (msg is 0x100 or 0x101 or 0x302 or 0x7 or 0x8)          // WM_KEYDOWN, WM_KEYUP, WM_PASTE, WM_SETFOCUS, WM_KILLFOCUS
                        editMessages.Add($"+{(DateTime.Now - clock0).TotalMilliseconds:F0} ms {(msg == 0x100 ? "key down" : msg == 0x101 ? "key up" : msg == 0x302 ? "WM_PASTE" : msg == 0x7 ? "set focus" : "kill focus")} 0x{wparam:X}");
                    return Native.CallWindowProcW(previous, hwnd, msg, wparam, lparam);
                };
                previous = Native.SetWindowLongPtrW(editBox, -4, Marshal.GetFunctionPointerForDelegate(editProcedure));
            }
            if (live)
            {
                Native.ShowWindow(window, 5);
                Native.UpdateWindow(window);
                Native.SetFocus(window);                       // the window itself, not the edit box: no text field is focused
            }
            created.SetResult(window);
            Native.MSG msg;
            while (Native.GetMessageW(out msg, 0, 0, 0) > 0)
            {
                Native.TranslateMessage(ref msg);
                Native.DispatchMessageW(ref msg);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        var testWindow = await created.Task;
        var failedBefore = _failed;
        var snapshot = Clipboard.Take();                     // the user's clipboard, put back at the end whatever happens
        var snapshotText = TextOf(snapshot);
        var insertion = new InsertionCoordinator(() => InsertionMode.Paste);
        var observed = false;
        AppLog.Init(Path.Combine(Path.GetTempPath(), "AiMouseDictation-paste-check.log"));
        // The app's look at the focus (UI Automation) is driven by the test here; the look itself was probed against real windows.
        var focusInAField = false;
        InsertionCoordinator.FocusCheck = () => focusInAField;
        string FocusOf(nint window)
        {
            var info = new Native.GUITHREADINFO { cbSize = (uint)Marshal.SizeOf<Native.GUITHREADINFO>() };
            var thread = Native.GetWindowThreadProcessId(window, out _);
            if (!Native.GetGUIThreadInfo(thread, ref info))
                return $"unreadable (thread {thread}, error {Marshal.GetLastWin32Error()})";
            if (info.hwndFocus == 0)
                return "nowhere";
            var name = new StringBuilder(64);
            Native.GetClassNameW(info.hwndFocus, name, 64);
            return $"0x{info.hwndFocus:X} {name}";
        }
        try
        {
            const string text = "Проверка вставки 42";
            var promise = DeferredText.Put(text);
            Check(promise is not null, "paste: text promised on the clipboard (owner window created)");
            if (promise is not null)
            {
                observed = promise.WaitUntilRead(TimeSpan.FromMilliseconds(300));     // a clipboard manager reads every new clipboard at once
                Console.WriteLine($"     a program reads new clipboards at once (the paste cannot be watched): {observed}");
                Thread.Sleep(120);                               // as the program does before Ctrl+V: a reader of new clipboards is done by now
                _ = Clipboard.WaitUntilFree(TimeSpan.FromMilliseconds(500)); // (2026-12-18 13:34: the clipboard was open for a reader at the moment of the paste — it failed silently)
                Native.SendMessageW(editBox, WM_PASTE, 0, 0);
                Check(EditText(editBox) == text, "paste: an edit box pastes the promised text (WM_PASTE)");
                Check(promise.WaitUntilRead(TimeSpan.Zero), "paste: the paste was seen (WM_RENDERFORMAT)");
                Check(TextOf(Clipboard.Take()) == text, "paste: the text stays readable after the first take");
                Clipboard.Set(snapshot);
                Check(TextOf(Clipboard.Take()) == snapshotText, "paste: the user's clipboard is restored");
                Check(DeferredText.Put(text)!.WaitUntilRead(TimeSpan.FromMilliseconds(400)) == observed, "paste: with nothing pasting, the text is not taken");
            }

            if (live)
            {
                await WaitUntilIdleAsync();
                if (!Native.SetForegroundWindow(testWindow))
                {
                    // The foreground-lock rule: tapping Alt lets this process set the foreground window (same trick as the Python tool).
                    // Only when needed: an Alt tap leaves the window's thread in menu mode, which swallows the next key press.
                    Native.INPUT alt = new() { type = 1 };
                    alt.u.ki.Vk = 0x12;
                    Native.INPUT altUp = alt;
                    altUp.u.ki.Flags = 2;
                    Native.SendInput(2, [alt, altUp], Marshal.SizeOf<Native.INPUT>());
                    if (!Native.SetForegroundWindow(testWindow))
                    {
                        Console.WriteLine("FAIL could not bring the test window to the front (foreground lock)");
                        _failed++;
                        return 1;
                    }
                    Console.WriteLine("     the Alt tap was needed: the first Ctrl+V may be swallowed by menu mode");
                }
                await Task.Delay(200);
                Native.SetWindowTextW(editBox, "");                      // the text of the WM_PASTE round above
                Console.WriteLine($"     keyboard focus with the test window in front: {FocusOf(testWindow)} (the edit box is 0x{editBox:X}), clipboard sequence {Clipboard.Sequence}");
                InsertOutcome Front() => Native.GetForegroundWindow() == testWindow ? InsertOutcome.Inserted : InsertOutcome.FrontmostChanged;
                // 1. The look says no text field has the focus and nothing puts it there (no restore hook here; in the app one finds the field — see `focus-restore`): no keystroke, the text is kept on the clipboard.
                focusInAField = false;
                var outcome = Front() == InsertOutcome.Inserted ? insertion.InsertIntoForeground(text) : InsertOutcome.FrontmostChanged;
                await Task.Delay(100);
                Check(outcome == InsertOutcome.FrontmostChanged || outcome == InsertOutcome.FellBackToClipboard, $"paste live: with no text field focused the text is only copied (got {outcome})");
                Check(outcome == InsertOutcome.FrontmostChanged || EditText(editBox) == "", "paste live: nothing landed in the edit box");
                Check(outcome == InsertOutcome.FrontmostChanged || TextOf(Clipboard.Take()) == text, "paste live: the text stays on the clipboard for a manual paste");
                // 1b. The look says no text field has the focus, and the app answers null — a Chromium page that shows nothing to UI
                // Automation. Nothing is sent then: three dictations into such a page went nowhere on 2026-12-04 and were reported
                // as inserted, and the previous clipboard was put back over them. The text is kept, whoever in the page has the focus.
                Clipboard.Set(snapshot);
                focusInAField = false;
                InsertionCoordinator.FocusRestore = () => null;
                Native.SendMessageW(testWindow, WM_FOCUS_EDIT, 1, 0);
                await Task.Delay(200);
                outcome = Front() == InsertOutcome.Inserted ? insertion.InsertIntoForeground(text) : InsertOutcome.FrontmostChanged;
                await Task.Delay(100);
                InsertionCoordinator.FocusRestore = null;
                Check(outcome == InsertOutcome.FellBackToClipboard && EditText(editBox) == "", $"paste live: a page that shows nothing to UI Automation with a field focused: no keystroke is sent, the box stays empty (got {outcome}, '{EditText(editBox)}')");
                Check(TextOf(Clipboard.Take()) == text, "paste live: the text stays on the clipboard for the user");
                // 1c. The same answer with nothing focused in the page.
                Native.SendMessageW(testWindow, WM_FOCUS_EDIT, 0, 0);
                await Task.Delay(200);
                InsertionCoordinator.FocusRestore = () => null;
                outcome = Front() == InsertOutcome.Inserted ? insertion.InsertIntoForeground(text) : InsertOutcome.FrontmostChanged;
                await Task.Delay(100);
                InsertionCoordinator.FocusRestore = null;
                Check(outcome == InsertOutcome.FellBackToClipboard && EditText(editBox) == "", $"paste live: a page that shows nothing and nothing focused: no keystroke is sent (got {outcome}, '{EditText(editBox)}')");
                Check(TextOf(Clipboard.Take()) == text, "paste live: the text stays on the clipboard for the user (second time)");
                // 1d. The page shows nothing, the look says so (null) — and the rule of the program allows a paste without a check (a
                // Chromium window of a program dictations were inserted into before; `Checks blind-paste` asks the rule itself). The text
                // is laid on the clipboard to stay and real Ctrl+V goes to the window: it lands in whatever has the focus in it.
                Clipboard.Set(snapshot);
                InsertionCoordinator.BlindPasteAllowed = () => true;
                Native.SendMessageW(testWindow, WM_FOCUS_EDIT, 1, 0);
                await Task.Delay(200);
                InsertionCoordinator.FocusRestore = () => null;
                outcome = Front() == InsertOutcome.Inserted ? insertion.InsertIntoForeground(text) : InsertOutcome.FrontmostChanged;
                await Task.Delay(100);
                InsertionCoordinator.FocusRestore = null;
                Check(outcome == InsertOutcome.InsertedBlind && EditText(editBox) == text, $"paste live: a paste without a check with the edit box focused: real Ctrl+V pastes the text (got {outcome}, '{EditText(editBox)}')");
                var kept = TextOf(Clipboard.Take());
                Check(kept == text, $"paste live: after a paste without a check the text stays on the clipboard ({(kept == snapshotText ? "the old clipboard is back" : kept.Length + " chars")})");
                // 1e. The same page, and the rule forbids: nothing is sent, the text is on the clipboard — as in 1b.
                Clipboard.Set(snapshot);
                Native.SetWindowTextW(editBox, "");
                InsertionCoordinator.BlindPasteAllowed = () => false;
                await Task.Delay(200);
                InsertionCoordinator.FocusRestore = () => null;
                outcome = Front() == InsertOutcome.Inserted ? insertion.InsertIntoForeground(text) : InsertOutcome.FrontmostChanged;
                await Task.Delay(100);
                InsertionCoordinator.FocusRestore = null;
                Check(outcome == InsertOutcome.FellBackToClipboard && EditText(editBox) == "", $"paste live: a page that shows nothing and the rule forbids a paste without a check: no keystroke is sent (got {outcome}, '{EditText(editBox)}')");
                Check(TextOf(Clipboard.Take()) == text, "paste live: the text stays on the clipboard for the user (the rule forbids)");
                await Task.Delay(1700);
                // 2. The focus is in the edit box: real Ctrl+V keystrokes, the user's clipboard back a second later — three times.
                Clipboard.Set(snapshot);                       // the copy of round 1 off the clipboard: the snapshot below is the user's again
                Native.SendMessageW(testWindow, WM_FOCUS_EDIT, 1, 0);
                focusInAField = true;
                await Task.Delay(200);
                Console.WriteLine($"     keyboard focus after the switch: {FocusOf(testWindow)}");
                for (var round = 1; round <= 3; round++)
                {
                    roundStarts.Add((round, (DateTime.Now - clock0).TotalMilliseconds));
                    outcome = Front() == InsertOutcome.Inserted ? insertion.InsertIntoForeground(text) : InsertOutcome.FrontmostChanged;
                    await Task.Delay(100);
                    Check(outcome == InsertOutcome.Inserted && EditText(editBox) == text, $"paste live {round}: Ctrl+V with the edit box focused pastes the text (got {outcome}, '{EditText(editBox)}')");
                    Native.SetWindowTextW(editBox, "");
                    await Task.Delay(1600);
                    var after = TextOf(Clipboard.Take());
                    Check(after == snapshotText, $"paste live {round}: the user's clipboard is back a second later ({(after == text ? "still the pasted text" : "something else, " + after.Length + " chars")})" +
                        (after == snapshotText ? "" : $" — the clipboard holds: {Clipboard.Describe()}"));
                }
            }
        }
        finally
        {
            InsertionCoordinator.FocusCheck = null;
            InsertionCoordinator.BlindPasteAllowed = null;
            Clipboard.Set(snapshot);
            Native.PostMessageW(testWindow, WM_CLOSE, 0, 0);
        }
        if (live)
        {
            samplerStop.Set();
            await Task.Delay(50);
            if (_failed != failedBefore)                       // what the edit box received and who held the clipboard, only when something failed
            {
                foreach (var (round, at) in roundStarts)
                    Console.WriteLine($"     round {round} started at +{at:F0} ms");
                foreach (var line in editMessages.Take(40))
                    Console.WriteLine("     edit box: " + line);
                foreach (var span in busy.Where(b => (b.To - b.From).TotalMilliseconds >= 1))
                    Console.WriteLine($"     clipboard held +{(span.From - clock0).TotalMilliseconds:F0}..{(span.To - clock0).TotalMilliseconds:F0} ms by {span.Who}");
            }
        }
        return _failed == failedBefore ? 0 : 1;
    }

    private static async Task<int> MicrophoneAsync(int seconds)
    {
        Console.WriteLine("capture devices:");
        foreach (var device in SystemMicrophoneCapture.ListDevices())
            Console.WriteLine($"  {(device.IsDefault ? "*" : " ")} {device.Name}  [{device.Id}]");
        var peak = 0f;
        long frames = 0;
        var capture = new SystemMicrophoneCapture(null);
        capture.Pcm += pcm => Interlocked.Add(ref frames, pcm.Length / 2);
        capture.Level += level => { if (level > peak) peak = level; };
        try
        {
            await capture.StartAsync(CancellationToken.None);
        }
        catch (CaptureException e)
        {
            Console.WriteLine("FAIL start: " + e.Message);
            return 1;
        }
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        var result = await capture.StopAsync(CancellationToken.None);
        Console.WriteLine($"microphone: {result.FramesWritten} frames ({result.FramesWritten / 16000.0:0.00}s) in {seconds}s, peak level {peak:0.000}, streamed frames {frames}");
        return result.FramesWritten > 16000 * (seconds - 1) ? 0 : 1;
    }

    private static async Task<int> HandsFreeAsync(int seconds)
    {
        var dir = Path.Combine(Path.GetTempPath(), "aimouse-hf-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        AppLog.Init(Path.Combine(dir, "app.log"));
        using var hub = new MouseHub();
        var wait = DateTime.UtcNow.AddSeconds(10);
        while (!hub.IsConnected && DateTime.UtcNow < wait)
            await Task.Delay(200);
        if (!hub.IsConnected)
        {
            Console.WriteLine("FAIL mouse not connected");
            return 1;
        }
        var peak = 0f;
        long rawAudio = 0, rawOther = 0;
        var firstAudio = new StrongBox<double>(-1);
        var started = Stopwatch.StartNew();
        hub.RawReport += rep =>
        {
            if (MouseProtocol.IsAudio(rep.Span))
            {
                Interlocked.Increment(ref rawAudio);
                if (firstAudio.Value < 0) firstAudio.Value = started.Elapsed.TotalSeconds;
            }
            else
                Interlocked.Increment(ref rawOther);
        };
        var capture = new MouseAudioCapture(hub, ledSync: true, openMic: true);
        capture.Level += level => { if (level > peak) Interlocked.Exchange(ref peak, level); };
        await capture.StartAsync(CancellationToken.None);
        var captureStarted = started.Elapsed.TotalSeconds;
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        var result = await capture.StopAsync(CancellationToken.None);
        await capture.DisposeAsync();
        Console.WriteLine($"hands-free: {result.FramesWritten} frames ({result.FramesWritten / 16000.0:0.00}s, {result.FramesWritten / 114} reports) in {seconds}s, peak level {peak:0.00}");
        Console.WriteLine($"raw reports: {Interlocked.Read(ref rawAudio)} audio, {Interlocked.Read(ref rawOther)} other; first audio at {firstAudio.Value:0.00}s, capture started at {captureStarted:0.00}s, capture stopped at {started.Elapsed.TotalSeconds:0.00}s");
        Console.WriteLine(File.ReadAllText(Path.Combine(dir, "app.log")));
        try { Directory.Delete(dir, true); } catch { }
        return result.FramesWritten > 16000 * (seconds - 1) ? 0 : 1;
    }
}
