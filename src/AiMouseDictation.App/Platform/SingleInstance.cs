using AiMouseDictation.App.Pill;
using AiMouseDictation.Core.Localization;
using static AiMouseDictation.Core.Localization.Text;
using System.Threading;
using System.Windows;

namespace AiMouseDictation.App.Platform;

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

/// <summary>Shows every state of the README strip in turn, slow enough to look at each.
/// Run with: AiMouseDictation.exe --gallery [light|dark].</summary>
public sealed class Gallery(AppContext ctx)
{
    public async Task RunAsync()
    {
        var model = ctx.Pill.Model;
        ctx.Pill.Window?.ShowPill();
        model.Language = Text.IsEnglish ? "EN" : "RU";
        foreach (var shot in Screenshots.States())
        {
            model.Partial = shot.Partial;
            model.Level = shot.Level;
            model.Elapsed = shot.Elapsed;
            model.Hover = shot.Hover;
            model.Slow = shot.Slow;
            model.State = shot.State;
            ctx.Pill.Window?.Retarget();
            ctx.Pill.Window?.SetClickThrough(false);
            await Task.Delay(shot.Ms * 16 / 10);      // slow enough to look at each state
        }
        Application.Current.Shutdown();
    }
}
