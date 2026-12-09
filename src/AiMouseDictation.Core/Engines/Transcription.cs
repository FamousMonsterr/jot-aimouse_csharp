using System.Text.Json.Serialization;

namespace AiMouseDictation.Core.Engines;

public sealed record TranscriptionResult(string Text, string ModelId);

public enum TranscribeErrorKind
{
    Offline, Network, Timeout, Auth, ModelUnavailable, BadRequest, RateLimitedDaily, RateLimitedTransient,
    QuotaExhausted, EmptyTranscript, SafetyBlocked, Validation, Unknown,
}

public sealed class TranscribeException(TranscribeErrorKind kind, string message, TimeSpan? retryAfter = null, string? notice = null) : Exception(message)
{
    public TranscribeErrorKind Kind { get; } = kind;
    /// <summary>Server hint from Retry-After / retryDelay, when present.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;
    /// <summary>The words the pill shows when the recording goes to the retry queue: whole, and short enough for one line of
    /// the pill. Null when the message itself is to be shown (0.1.25).</summary>
    public string? Notice { get; } = notice;
}

/// <summary>Per-session language: "ru" or "en" override from a mouse button, or the setting's default.</summary>
public sealed record SessionLanguage(string? Override)
{
    public static readonly SessionLanguage Default = new SessionLanguage((string?)null);

    public string Resolve(Func<string, string> map, string settingDefault) =>
        Override switch { "ru" => map("ru"), "en" => map("en"), _ => settingDefault };
}

/// <summary>A streaming recognizer: audio goes in while the user speaks, partial text comes out.</summary>
public interface ILiveTranscriber : IAsyncDisposable
{
    /// <summary>Connects and handshakes. Throws on failure.</summary>
    Task BeginAsync(CancellationToken ct);

    /// <summary>Feeds 16 kHz mono Int16 LE audio. Awaited by the session loop.</summary>
    ValueTask FeedAsync(ReadOnlyMemory<byte> pcm16Le, CancellationToken ct);

    /// <summary>Current best guess (display only).</summary>
    event Action<string>? Partial;

    long AcceptedBytes { get; }

    /// <summary>Returns the final text, null when the live result is unusable (fall back to batch).</summary>
    Task<TranscriptionResult?> FinishAsync(TimeSpan deadline, long framesWritten, CancellationToken ct);

    void Abort();
}

public interface ITranscriptionService
{
    string Provider { get; }

    /// <summary>False when a batch upload would only replay the recording in real time (MicLink).</summary>
    bool SupportsBatchFallback { get; }

    /// <summary>Null when live streaming is off or has been switched off after repeated failures.</summary>
    ILiveTranscriber? CreateLive(SessionLanguage language, IReadOnlyList<string> vocabulary);

    /// <summary>Transcribes a finished 16 kHz mono WAV file.</summary>
    Task<TranscriptionResult> TranscribeAsync(ReadOnlyMemory<byte> wavBytes, double durationSeconds, SessionLanguage language,
        IReadOnlyList<string> vocabulary, CancellationToken ct);
}

public static class TimeoutPolicy
{
    public static readonly TimeSpan Connect = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan LiveFinal = TimeSpan.FromSeconds(6);
    public static readonly TimeSpan SlowStateUI = TimeSpan.FromSeconds(3);
    public static TimeSpan OverallDeadline(double audioDurationSeconds) => TimeSpan.FromSeconds(30 + audioDurationSeconds / 4);
}
