using AiMouseDictation.App.Pill;
using System.Threading;
using System.Windows;

namespace AiMouseDictation.App.Platform;

/// <summary>One instance per user session. Starting the program a second time does not add a second tray
/// icon: it asks the running copy to open its window.</summary>
public static class SingleInstance
{
    private const string MutexName = @"Local\AiMouseDictation.Tray.App";
    private const string ShowName = @"Local\AiMouseDictation.Tray.Show";
    private static Mutex? _mutex;
    private static EventWaitHandle? _show;
    private static RegisteredWaitHandle? _registration;

    /// <summary>A custom name lets demo/test instances run next to the user's real one.</summary>
    public static bool TryAcquire(string? name = null)
    {
        _mutex = new Mutex(initiallyOwned: true, name ?? MutexName, out var created);
        if (created)
            return true;
        try
        {
            return !_mutex.WaitOne(TimeSpan.FromMilliseconds(200));
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    /// <summary>Another copy was started while this one is running. False when that copy is too old to listen.</summary>
    public static bool ActivateRunning()
    {
        if (!EventWaitHandle.TryOpenExisting(ShowName, out var signal))
            return false;
        using (signal)
            signal.Set();
        return true;
    }

    /// <summary>Answers <see cref="ActivateRunning"/> for as long as this copy runs.</summary>
    public static void ListenForActivation(Action show)
    {
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
        void OnSignal(object? state, bool timedOut)
        {
            if (!timedOut)
                show();
            _registration = ThreadPool.RegisterWaitForSingleObject(_show, OnSignal, null, -1, executeOnlyOnce: true);
        }
        _registration = ThreadPool.RegisterWaitForSingleObject(_show, OnSignal, null, -1, executeOnlyOnce: true);
    }

    public static void Release()
    {
        try
        {
            _registration?.Unregister(null);
            _show?.Dispose();
            _mutex?.ReleaseMutex();
        }
        catch { }
        _registration = null;
        _show = null;
        _mutex?.Dispose();
        _mutex = null;
    }
}

/// <summary>A microphone that plays a WAV file in real time (for demos and checks).</summary>
public sealed class WavPcmCapture(byte[] pcm16k) : AiMouseDictation.Core.Audio.IAudioCapture
{
    private CancellationTokenSource? _cts;
    private Task? _push;
    private float _peak;
    private long _frames;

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
            const int chunk = 1600;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (var offset = 0; offset < pcm16k.Length && !token.IsCancellationRequested; offset += chunk)
            {
                var due = TimeSpan.FromMilliseconds((offset + chunk) / 32.0);
                if (clock.Elapsed < due)
                {
                    try { await Task.Delay(due - clock.Elapsed, token); } catch (OperationCanceledException) { }
                }
                var take = Math.Min(chunk, pcm16k.Length - offset);
                var piece = pcm16k.AsMemory(offset, take);
                var level = AiMouseDictation.Core.Audio.AudioMath.Level(AiMouseDictation.Core.Audio.AudioMath.ToSamples(piece.Span));
                _peak = Math.Max(_peak, level);
                Interlocked.Add(ref _frames, take / 2);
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

    public async Task<AiMouseDictation.Core.Audio.CaptureResult> StopAsync(CancellationToken ct)
    {
        _cts?.Cancel();
        try { if (_push is not null) await _push; } catch { }
        return new AiMouseDictation.Core.Audio.CaptureResult(Interlocked.Read(ref _frames), _peak, PeakTrustworthy: true);
    }

    public ValueTask DisposeAsync()
    {
        _cts?.Cancel();
        return ValueTask.CompletedTask;
    }
}

/// <summary>Shows every pill state in turn for screenshots. Run with: AiMouseDictation.exe --gallery [light|dark].</summary>
public sealed class Gallery(AppContext ctx)
{
    public async Task RunAsync()
    {
        var model = ctx.Pill.Model;
        ctx.Pill.Window?.ShowPill();
        model.Language = "RU";
        async Task Show(PillState state, string partial, float level, double elapsed, int ms)
        {
            model.Partial = partial;
            model.Level = level;
            model.Elapsed = elapsed;
            model.State = state;
            ctx.Pill.Window?.Retarget();
            ctx.Pill.Window?.SetClickThrough(false);
            await Task.Delay(ms * 16 / 10);      // slow enough to photograph each state
        }
        await Show(new PillState(PillKind.IdleDot), "", 0, 0, 1500);
        model.Hover = true;
        await Show(new PillState(PillKind.IdleDot), "", 0, 0, 1500);
        model.Hover = false;
        await Show(new PillState(PillKind.Listening), "", 0.55f, 4, 1500);
        await Show(new PillState(PillKind.Listening), "", 0.2f, 12, 1500);
        await Show(new PillState(PillKind.Listening), "давай созвонимся в час… нет, лучше в два часа, и напомни ему про отчёт по проекту", 0.7f, 27, 2000);
        await Show(new PillState(PillKind.Listening, Locked: true), "", 0.4f, 95, 1500);
        await Show(new PillState(PillKind.Processing), "давай созвонимся в два часа и напомни ему про отчёт по проекту", 0, 28, 1500);
        await Show(new PillState(PillKind.Processing), "", 0, 28, 500);
        model.Slow = true;
        await Show(new PillState(PillKind.Processing), "", 0, 28, 1500);
        model.Slow = false;
        await Show(new PillState(PillKind.Success, Words: 87), "", 0, 0, 2000);
        await Show(new PillState(PillKind.Notice, Text: "Скопировано — нажмите Ctrl+V"), "", 0, 0, 1500);
        await Show(new PillState(PillKind.Notice, Text: "Речь не расслышана"), "", 0, 0, 1500);
        await Show(new PillState(PillKind.Error, Text: PillTexts.Error(AiMouseDictation.Core.Sessions.FailureKind.Network)), "", 0, 0, 2000);
        await Show(new PillState(PillKind.IdleDot), "", 0, 0, 1000);
        Application.Current.Shutdown();
    }
}
