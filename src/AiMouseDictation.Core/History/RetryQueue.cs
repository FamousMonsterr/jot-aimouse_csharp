using System.Net.NetworkInformation;
using AiMouseDictation.Core.Engines;
using AiMouseDictation.Core.Platform;
using AiMouseDictation.Core.Storage;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.History;

public sealed record RetryReport(int Ready, RetryStop? Stopped);

/// <summary>Why a drain stopped early (Jot's RetryQueue outcomes).</summary>
public enum RetryStop { StillOffline, Blocked }

/// <summary>Re-transcribes recordings that failed because of the network (Jot's RetryQueue):
/// at launch, when the network comes back, and on request from History. One record at a time, oldest first.</summary>
public sealed class RetryQueue(HistoryStore history, AppPaths paths, Func<ITranscriptionService> engine, Func<IReadOnlyList<string>> vocabulary)
{
    private static readonly string[] RetryableCodes = ["network", "timeout", "rate_limit", "ratelimitedtransient", "offline"];

    public bool Draining { get; private set; }
    public bool Enabled { get; set; } = true;
    public event Action<RetryReport>? DrainFinished;
    public event Action<Guid, bool>? OneRetried;

    public void Start()
    {
        _ = DrainAsync(CancellationToken.None);
        NetworkChange.NetworkAvailabilityChanged += (_, args) =>
        {
            if (args.IsAvailable)
                _ = DrainAsync(CancellationToken.None);
        };
    }

    private List<SessionMeta> Eligible() =>
        history.All().Where(m => m.Status == SessionStatus.QueuedForRetry ||
                                  (m.Status == SessionStatus.Failed && m.ErrorCode is { } code && RetryableCodes.Contains(code.ToLowerInvariant())))
            .OrderBy(m => m.StartedAt).ToList();

    public async Task<RetryReport> DrainAsync(CancellationToken ct)
    {
        if (!Enabled || Draining)
            return new RetryReport(0, null);
        Draining = true;
        var ready = 0;
        RetryStop? stopped = null;
        try
        {
            foreach (var meta in Eligible())
            {
                var (transcribed, stop) = await RetryAsync(meta, ct);
                if (transcribed)
                    ready++;
                if (stop is not null)
                {
                    stopped = stop;
                    break;
                }
            }
        }
        finally
        {
            Draining = false;
        }
        var report = new RetryReport(ready, stopped);
        DrainFinished?.Invoke(report);
        return report;
    }

    public async Task<(bool Transcribed, RetryStop? Stopped)> RetryAsync(SessionMeta meta, CancellationToken ct)
    {
        if (meta.Folder is null || !Directory.Exists(meta.Folder))
            return (false, null);
        if (!string.IsNullOrWhiteSpace(meta.DisplayText))
        {
            if (meta.Status != SessionStatus.Recovered && meta.Status is not (SessionStatus.Inserted or SessionStatus.InsertedBlind or SessionStatus.CopiedToClipboard or SessionStatus.AwaitingChip))
            {
                meta.Status = SessionStatus.Recovered;
                history.Upsert(meta);
            }
            return (false, null);
        }
        var audio = paths.AudioPath(meta.Folder);
        if (!File.Exists(audio))
        {
            meta.Status = SessionStatus.Failed;
            meta.ErrorCode = "audio_purged";
            meta.ErrorMessage = T("Звук удалён по сроку хранения");
            history.Upsert(meta);
            return (false, null);
        }
        var duration = meta.AudioDurationSeconds ?? DurationFromFile(audio);
        try
        {
            var wav = await File.ReadAllBytesAsync(audio, ct);
            var result = await engine().TranscribeAsync(wav, duration, new SessionLanguage(meta.Language), vocabulary(), ct);
            if (string.IsNullOrWhiteSpace(result.Text))
                throw new TranscribeException(TranscribeErrorKind.EmptyTranscript, T("пустой ответ"));
            meta.RawTranscript = result.Text;
            meta.CleanedTranscript = null;
            meta.ModelId = result.ModelId;
            meta.Status = SessionStatus.Recovered;
            meta.ErrorCode = null;
            meta.ErrorMessage = null;
            history.Upsert(meta);
            OneRetried?.Invoke(meta.Id, true);
            return (true, null);
        }
        catch (TranscribeException ex)
        {
            RetryStop? stop = ex.Kind switch
            {
                TranscribeErrorKind.Offline or TranscribeErrorKind.Timeout or TranscribeErrorKind.RateLimitedTransient => RetryStop.StillOffline,
                TranscribeErrorKind.Auth or TranscribeErrorKind.RateLimitedDaily => RetryStop.Blocked,
                _ => null,
            };
            if (stop is null)
            {
                meta.Status = SessionStatus.Failed;
                meta.ErrorCode = ex.Kind switch
                {
                    TranscribeErrorKind.ModelUnavailable => "model",
                    TranscribeErrorKind.BadRequest => "bad_request",
                    _ => "retry_" + ex.Kind.ToString().ToLowerInvariant(),
                };
                meta.ErrorMessage = ex.Message;
                history.Upsert(meta);
            }
            OneRetried?.Invoke(meta.Id, false);
            return (false, stop);
        }
        catch (Exception e)
        {
            AppLog.Warn($"retry {meta.Id}: {e.Message}");
            return (false, null);
        }
    }

    /// <summary>WAV duration: from the header, or bytes / 32,000 for 16 kHz mono.</summary>
    private static double DurationFromFile(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var header = new byte[44];
            if (fs.Read(header, 0, 44) == 44)
            {
                var rate = BitConverter.ToInt32(header, 24);
                if (rate > 0)
                    return (fs.Length - 44) / (double)(rate * 2);
            }
        }
        catch
        {
            // fall through to the size estimate
        }
        var length = new FileInfo(path).Length;
        return length > 4096 ? length / 32000.0 : 60;
    }
}

/// <summary>At launch, settles sessions that were interrupted by a crash or a kill (Jot's RecoveryScanner):
/// finished transcripts become «recovered», the newest recording without text is transcribed once,
/// older ones go to the retry queue. Nothing is ever inserted automatically.</summary>
public static class RecoveryScanner
{
    public static async Task<SessionMeta?> ScanAsync(HistoryStore history, AppPaths paths, Func<ITranscriptionService> engine, Func<IReadOnlyList<string>> vocabulary)
    {
        var interrupted = history.All()
            .Where(m => m.Status is SessionStatus.Recording or SessionStatus.Recorded or SessionStatus.Transcribing)
            .ToList();
        if (interrupted.Count == 0)
            return null;
        SessionMeta? recovered = null;
        for (var i = 0; i < interrupted.Count; i++)
        {
            var meta = interrupted[i];
            var newest = i == 0;
            var hasAudio = meta.Folder is not null && File.Exists(paths.AudioPath(meta.Folder));
            if (!string.IsNullOrWhiteSpace(meta.DisplayText))
            {
                meta.Status = SessionStatus.Recovered;
                history.Upsert(meta);
                if (newest)
                    recovered = meta;
                continue;
            }
            if (!hasAudio)
            {
                meta.Status = SessionStatus.Failed;
                meta.ErrorCode = "no_audio_file";
                history.Upsert(meta);
                continue;
            }
            if (!newest)
            {
                meta.Status = SessionStatus.QueuedForRetry;
                meta.ErrorCode ??= "recovered";
                history.Upsert(meta);
                continue;
            }
            var queue = new RetryQueue(history, paths, engine, vocabulary);
            var (transcribed, _) = await queue.RetryAsync(meta, CancellationToken.None);
            if (transcribed)
                recovered = meta;
            else if (meta.Status is SessionStatus.Recorded or SessionStatus.Transcribing or SessionStatus.Recording)
            {
                meta.Status = SessionStatus.QueuedForRetry;
                meta.ErrorCode ??= "recovered";
                history.Upsert(meta);
            }
        }
        return recovered;
    }
}
