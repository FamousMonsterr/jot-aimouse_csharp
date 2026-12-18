using System.IO;
using System.Runtime.InteropServices;
using AiMouseDictation.App.Sound;
using AiMouseDictation.Core.Audio;
using AiMouseDictation.Core.Engines;
using AiMouseDictation.Core.Engines.Local;
using AiMouseDictation.Core.History;
using AiMouseDictation.Core.Input;
using AiMouseDictation.Core.Sessions;
using AiMouseDictation.Core.Storage;

namespace AiMouseDictation.App.Pill;

/// <summary>For a check: a microphone that gives a tone at the speed the sound comes from the mouse — nothing is heard from
/// the room and nothing is taken from anyone.</summary>
internal sealed class ToneCapture(byte[] pcm) : IAudioCapture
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
            const int chunk = 1600;                       // 50 ms
            var clock = System.Diagnostics.Stopwatch.StartNew();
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

/// <summary>For a check: an engine that cannot work — every recording goes to the retry queue, with details of its own and
/// words for the pill.</summary>
internal sealed class OfflineEngine(string notice) : ITranscriptionService
{
    public string Provider => "local";
    public bool SupportsBatchFallback => true;
    public ILiveTranscriber? CreateLive(SessionLanguage language, IReadOnlyList<string> vocabulary) => null;
    public Task<TranscriptionResult> TranscribeAsync(ReadOnlyMemory<byte> wavBytes, double durationSeconds, SessionLanguage language,
        IReadOnlyList<string> vocabulary, CancellationToken ct) => throw new TranscribeException(TranscribeErrorKind.Offline, "the details of the record", notice: notice);
}

/// <summary>For a check: an engine that gives the same text for every recording.</summary>
internal sealed class TextEngine(string text) : ITranscriptionService
{
    public string Provider => "local";
    public bool SupportsBatchFallback => true;
    public ILiveTranscriber? CreateLive(SessionLanguage language, IReadOnlyList<string> vocabulary) => null;
    public Task<TranscriptionResult> TranscribeAsync(ReadOnlyMemory<byte> wavBytes, double durationSeconds, SessionLanguage language,
        IReadOnlyList<string> vocabulary, CancellationToken ct) => Task.FromResult(new TranscriptionResult(text, "probe/text"));
}

/// <summary>For a check: an insertion that answers as the real one does after a paste into a page that showed nothing — nothing
/// is pasted here.</summary>
internal sealed class BlindInsertion : IInsertionCoordinator
{
    public InsertOutcome InsertText(string text, nint targetWindow) => InsertOutcome.InsertedBlind;
    public InsertOutcome InsertIntoForeground(string text) => InsertOutcome.InsertedBlind;
    public bool PressEnter() => true;
    public bool PressCopy() => true;
    public void CopyToClipboard(string text) { }
}

/// <summary>What the pill does in a dictation, for a check — through its real controller and its real window.</summary>
public static class PillProbes
{
    /// <summary>The words the engine of the check gives for the pill.</summary>
    public const string Notice = "the words for the pill";

    /// <summary>
    /// A dictation with the local engine chosen and its model «not in memory», fed by a tone, with an engine that cannot work
    /// and the window of the pill beyond every screen: the pill says from the first sound that the model is being loaded, stops
    /// saying it when the model «is in memory», and when the recording has gone to the retry queue it shows the words the
    /// engine gave. Nothing is played and nothing is inserted. Returns what the pill showed, as lines «what=value».
    /// </summary>
    public static async Task<string> ControllerHint(AppContext ctx)
    {
        var paths = ctx.Paths;
        var settings = new SettingsStore(Path.Combine(paths.Root, "probe-hint-settings.json"));
        settings.Update(s =>
        {
            s.AudioSource = AudioSource.SystemMic;
            s.Provider = TranscriptionProvider.Local;
        }, save: false);
        var tone = new short[AudioMath.CaptureSampleRate * 4];
        for (var i = 0; i < tone.Length; i++)
            tone[i] = (short)(8000 * Math.Sin(2 * Math.PI * 220 * i / (double)AudioMath.CaptureSampleRate));
        var services = new CoordinatorServices(settings, ctx.Mouse, () => new OfflineEngine(Notice), new NullInsertion(), new NullForegroundTracker(), paths,
            new HistoryStore(paths), SystemMicrophoneFactory: () => new ToneCapture(MemoryMarshal.AsBytes(tone.AsSpan()).ToArray()));
        await using var coordinator = new DictationCoordinator(services);
        var controller = new PillController(coordinator, settings, new EarconPlayer(paths.SoundsDir, () => false));
        var window = new PillWindow(controller.Model) { OffScreen = true };
        controller.Attach(window);
        controller.Start();
        var model = controller.Model;
        var inMemory = false;
        controller.ModelLoading = () => !inMemory;
        var lines = new List<string>();
        try
        {
            coordinator.Handle(HotkeyIntent.Begin, SessionLanguage.Default);
            for (var i = 0; i < 60 && !model.ModelLoading; i++)
                await Task.Delay(50);
            lines.Add($"loading-shown={model.ModelLoading}");
            lines.Add(FormattableString.Invariant($"loading-seconds={model.Elapsed:0.0}"));
            lines.Add(FormattableString.Invariant($"loading-width={window.PillWidth:0.0}"));
            lines.Add($"badge={model.Language}");
            lines.Add($"tray-icon={ctx.Tray.Icon?.IsTaskbarIconCreated ?? false}");
            inMemory = true;
            for (var i = 0; i < 60 && model.ModelLoading; i++)
                await Task.Delay(50);
            lines.Add($"loading-gone={!model.ModelLoading}");
        }
        finally
        {
            coordinator.Handle(HotkeyIntent.Finalize);
            for (var i = 0; i < 200 && coordinator.State.IsActive; i++)
                await Task.Delay(50);
            await Task.Delay(400);
        }
        lines.Add($"notice={model.State.Text}");
        lines.Add($"notice-kind={model.State.Kind}");
        window.Close();
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>The text the engine of the check gives for a dictation that ends with a paste without a check.</summary>
    public const string BlindText = "the text of the check";

    /// <summary>
    /// A dictation whose engine gives a text and whose insertion answers «pasted without a check», fed by a tone, with the window
    /// of the pill beyond every screen: the pill says what became of it, and the record of History has the status of its own.
    /// Nothing is played and nothing is inserted. Returns what became of it, as lines «what=value».
    /// </summary>
    public static async Task<string> ControllerBlind(AppContext ctx)
    {
        var paths = ctx.Paths;
        var settings = new SettingsStore(Path.Combine(paths.Root, "probe-hint-settings.json"));
        settings.Update(s =>
        {
            s.AudioSource = AudioSource.SystemMic;
            s.Provider = TranscriptionProvider.Local;
        }, save: false);
        var tone = new short[AudioMath.CaptureSampleRate * 4];
        for (var i = 0; i < tone.Length; i++)
            tone[i] = (short)(8000 * Math.Sin(2 * Math.PI * 220 * i / (double)AudioMath.CaptureSampleRate));
        var history = new HistoryStore(paths);
        var services = new CoordinatorServices(settings, ctx.Mouse, () => new TextEngine(BlindText), new BlindInsertion(), new NullForegroundTracker(), paths, history,
            SystemMicrophoneFactory: () => new ToneCapture(MemoryMarshal.AsBytes(tone.AsSpan()).ToArray()));
        await using var coordinator = new DictationCoordinator(services);
        var controller = new PillController(coordinator, settings, new EarconPlayer(paths.SoundsDir, () => false));
        var window = new PillWindow(controller.Model) { OffScreen = true };
        controller.Attach(window);
        controller.Start();
        var model = controller.Model;
        var lines = new List<string>();
        try
        {
            coordinator.Handle(HotkeyIntent.Begin, SessionLanguage.Default);
            for (var i = 0; i < 80 && model.State.Kind != PillKind.Listening; i++)
                await Task.Delay(50);
            await Task.Delay(2600);                                 // as long a record as the tone of the check allows
            coordinator.Handle(HotkeyIntent.Finalize);
            for (var i = 0; i < 200 && coordinator.State.IsActive; i++)
                await Task.Delay(50);
            await Task.Delay(300);                                  // the state of the pill arrives through the dispatcher
            lines.Add($"blind-outcome={coordinator.State.Outcome}");
            lines.Add($"blind-notice={model.State.Text}");
            lines.Add($"blind-notice-is-blind={model.State.Text == PillTexts.InsertedBlind}");
            lines.Add($"blind-notice-copied={model.State.Text == PillTexts.CopiedToClipboard}");
            lines.Add($"blind-kind={model.State.Kind}");
            lines.Add($"blind-words={coordinator.LastResult}");
            lines.Add($"blind-words-own={coordinator.LastResult == BlindText}");
            var newest = history.All().FirstOrDefault();
            lines.Add($"blind-status={newest?.Status}");
            lines.Add($"blind-visible={newest?.IsVisible}");
            lines.Add($"own-window-on-screen={PillWindow.OffScreenWindowShownOnScreen}");
        }
        finally
        {
            coordinator.Handle(HotkeyIntent.Finalize);
            for (var i = 0; i < 200 && coordinator.State.IsActive; i++)
                await Task.Delay(50);
        }
        window.Close();
        return string.Join(Environment.NewLine, lines);
    }
}
