using AiMouseDictation.Core.Engines.Deepgram;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AiMouseDictation.Core.Formatting;
using AiMouseDictation.Core.Platform;
using AiMouseDictation.Core.Storage;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Engines.Gemini;

/// <summary>Google Gemini: transcription (Interactions API, or the legacy generateContent),
/// the cleanup pass ("match tone to the app"), and live transcription — ported from Jot's GeminiClient.</summary>
public sealed class GeminiService(SettingsStore settings, AppKeyStore keys) : ITranscriptionService
{
    public const string DefaultTranscribeModel = "gemini-3.5-transcribe";
    public const string DefaultCleanupModel = "gemini-3.5-flash-lite";
    public const string DefaultLiveModel = "gemini-3.5-transcribe-live";
    public const string LiveSocketUrl = "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent";

    public string Provider => "gemini";
    public bool SupportsBatchFallback => true;

    /// <summary>Raised when the cleanup pass turned itself off after repeated misfires.</summary>
    public event Action? AutoDegraded;

    private string Endpoint => string.IsNullOrWhiteSpace(settings.Read(s => s.GeminiEndpoint)) ? "https://generativelanguage.googleapis.com" : settings.Read(s => s.GeminiEndpoint).TrimEnd('/');
    private string TranscribeModel => string.IsNullOrWhiteSpace(settings.Read(s => s.GeminiTranscribeModel)) ? DefaultTranscribeModel : settings.Read(s => s.GeminiTranscribeModel);
    private string CleanupModel => string.IsNullOrWhiteSpace(settings.Read(s => s.GeminiCleanupModel)) ? DefaultCleanupModel : settings.Read(s => s.GeminiCleanupModel);
    private string Key => keys.Gemini;

    private HttpClient Client()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.Add("x-goog-api-key", Key);
        return client;
    }

    private static StringContent JsonContent(object payload) => new(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

    // ---------------------------------------------------------------- transcription

    public async Task<TranscriptionResult> TranscribeAsync(ReadOnlyMemory<byte> wavBytes, double durationSeconds, SessionLanguage language,
        IReadOnlyList<string> vocabulary, CancellationToken ct)
    {
        var attempts = 0;
        var vocab = vocabulary;
        while (true)
        {
            attempts++;
            try
            {
                var text = await TranscribeOnceAsync(wavBytes, durationSeconds, vocab, ct);
                if (text.Trim().Length > 0 || wavBytes.Length / 2 < 0.6 * 16000)
                    return new TranscriptionResult(text.Trim(), $"{TranscribeModel}/{(settings.Read(s => s.SmartTranscription) ? "smart" : "verbatim")}");
                if (attempts >= 2)
                    throw new TranscribeException(TranscribeErrorKind.EmptyTranscript, T("пустой ответ"));
                await Task.Delay(300, ct);
            }
            catch (TranscribeException ex) when (attempts < 3 && ex.Kind is TranscribeErrorKind.Network or TranscribeErrorKind.Timeout)
            {
                await Task.Delay(500, ct);
            }
            catch (TranscribeException ex) when (ex.Kind == TranscribeErrorKind.BadRequest && vocab.Count > 0)
            {
                vocab = [];                     // vocabulary rejected: retry once without it
            }
            catch (TranscribeException ex) when (attempts < 3 && ex.Kind is TranscribeErrorKind.RateLimitedTransient or TranscribeErrorKind.RateLimitedDaily && ex.RetryAfter is { } d && d <= TimeSpan.FromSeconds(8))
            {
                await Task.Delay(ex.RetryAfter.Value, ct);
            }
        }
    }

    private async Task<string> TranscribeOnceAsync(ReadOnlyMemory<byte> wavBytes, double durationSeconds, IReadOnlyList<string> vocabulary, CancellationToken ct)
    {
        var audio = Convert.ToBase64String(wavBytes.Span);
        var smart = settings.Read(s => s.SmartTranscription);
        Task<JsonDocument> call;
        if (settings.Read(s => s.LegacyTranscribeEndpoint))
        {
            var generation = new { temperature = 0, audioTranscriptionConfig = new { wordTimestamp = true, diarization = false, customVocabulary = vocabulary } };
            var payload = new { contents = new[] { new { role = "user", parts = new[] { new { inline_data = new { mime_type = "audio/wav", data = audio } } } } }, generationConfig = generation };
            call = PostAsync($"{Endpoint}/v1beta/models/{TranscribeModel}:generateContent", payload, durationSeconds, ct);
        }
        else
        {
            const string interactions = "interactions";
            object? generation = null;
            if (!smart && vocabulary.Count == 0)
                generation = null;
            else
                generation = new { transcription_config = new { mode = smart ? "smart" : "verbatim", custom_vocabulary = vocabulary } };
            var payload = new { model = TranscribeModel, input = new[] { new { type = "audio", mime_type = "audio/wav", data = audio } }, generation_config = generation };
            call = PostAsync($"{Endpoint}/v1beta/{interactions}", payload, durationSeconds, ct);
        }
        using var doc = await call;
        return settings.Read(s => s.LegacyTranscribeEndpoint) ? ParseGenerateContent(doc.RootElement) : ParseInteractions(doc.RootElement);
    }

    private async Task<JsonDocument> PostAsync(string url, object payload, double durationSeconds, CancellationToken ct)
    {
        var deadline = TimeoutPolicy.OverallDeadline(durationSeconds);
        using var client = Client();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromTicks(Math.Max(deadline.Ticks, TimeSpan.FromSeconds(10).Ticks)));
        try
        {
            using var response = await client.PostAsync(url, JsonContent(payload), timeout.Token);
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw MapStatus((int)response.StatusCode, body, response.Headers);
            return JsonDocument.Parse(body);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TranscribeException(TranscribeErrorKind.Timeout, T("время ожидания истекло"));
        }
        catch (HttpRequestException e) when (e.InnerException is SocketException or WebException)
        {
            throw new TranscribeException(TranscribeErrorKind.Offline, T("нет сети"));
        }
        catch (HttpRequestException e)
        {
            throw new TranscribeException(TranscribeErrorKind.Network, e.Message);
        }
    }

    private static string ParseGenerateContent(JsonElement root)
    {
        if (root.TryGetProperty("promptFeedback", out var feedback) && feedback.TryGetProperty("blockReason", out _))
            throw new TranscribeException(TranscribeErrorKind.SafetyBlocked, T("заблокировано фильтром"));
        if (!root.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() == 0)
            throw new TranscribeException(TranscribeErrorKind.Network, T("нет ответа модели"));
        var first = candidates[0];
        if (first.TryGetProperty("finishReason", out var finish) && finish.GetString() == "SAFETY")
            throw new TranscribeException(TranscribeErrorKind.SafetyBlocked, T("заблокировано фильтром"));
        var sb = new StringBuilder();
        if (first.TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var parts))
            foreach (var part in parts.EnumerateArray())
                if (part.TryGetProperty("text", out var text))
                    sb.Append(text.GetString());
        return sb.ToString();
    }

    private static string ParseInteractions(JsonElement root)
    {
        if (root.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String)
        {
            var s = status.GetString();
            if (s != "completed")
            {
                var message = root.TryGetProperty("error", out var err) ? err.ToString() : s;
                var safety = s is "failed" or "error" && (message.Contains("safety", StringComparison.OrdinalIgnoreCase) || message.Contains("blocked", StringComparison.OrdinalIgnoreCase));
                throw safety
                    ? new TranscribeException(TranscribeErrorKind.SafetyBlocked, T("заблокировано фильтром"))
                    : new TranscribeException(TranscribeErrorKind.Network, message.Length > 160 ? message[..160] : message);
            }
        }
        var sb = new StringBuilder();
        if (root.TryGetProperty("steps", out var steps) && steps.ValueKind == JsonValueKind.Array)
        {
            foreach (var step in steps.EnumerateArray())
            {
                if (!step.TryGetProperty("type", out var type) || type.GetString() != "model_output")
                    continue;
                if (!step.TryGetProperty("content", out var contents) || contents.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (var item in contents.EnumerateArray())
                    if (item.TryGetProperty("type", out var itemType) && itemType.GetString() == "text" && item.TryGetProperty("text", out var text))
                        sb.Append(text.GetString());
            }
        }
        return sb.ToString();
    }

    private static TranscribeException MapStatus(int status, string body, HttpResponseHeaders headers)
    {
        TimeSpan? retryAfter = null;
        if (headers.TryGetValues("Retry-After", out var values) && double.TryParse(values.FirstOrDefault(), out var seconds))
            retryAfter = TimeSpan.FromSeconds(seconds);
        var match = Regex.Match(body, "\"retryDelay\"\\s*:\\s*\"([0-9.]+)s\"");
        if (retryAfter is null && match.Success && double.TryParse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var delay))
            retryAfter = TimeSpan.FromSeconds(delay);
        return status switch
        {
            400 => new TranscribeException(TranscribeErrorKind.BadRequest, Detail(body)),
            401 => new TranscribeException(TranscribeErrorKind.Auth, T("ключ не подходит")),
            403 or 404 => new TranscribeException(TranscribeErrorKind.ModelUnavailable, T("модель недоступна")),
            429 => body.Contains("PerDay", StringComparison.Ordinal)
                ? new TranscribeException(TranscribeErrorKind.RateLimitedDaily, T("дневная квота"), retryAfter)
                : new TranscribeException(TranscribeErrorKind.RateLimitedTransient, T("слишком много запросов"), retryAfter),
            _ when status >= 500 => new TranscribeException(TranscribeErrorKind.Network, $"HTTP {status}"),
            _ => new TranscribeException(TranscribeErrorKind.Network, $"HTTP {status}"),
        };
    }

    private static string Detail(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var error) && error.TryGetProperty("message", out var message))
                return message.GetString() ?? T("запрос отклонён");
        }
        catch { }
        return T("запрос отклонён");
    }

    // ---------------------------------------------------------------- cleanup pass

    /// <summary>Second pass that rewrites the raw transcript into polished text. Returns the cleaned text
    /// when it passed the validation gate, otherwise the reason it was rejected.</summary>
    public async Task<(string? Cleaned, string? Rejection)> CleanupAsync(string raw, string? targetProcess, IReadOnlyList<string> vocabulary,
        IReadOnlyList<(string Misspelling, string Term)> spellings, CancellationToken ct)
    {
        var prompt = PromptV1.Build(raw, vocabulary, spellings, PromptV1.ToneFor(targetProcess));
        var thinking = CleanupModel.StartsWith("gemini-2", StringComparison.OrdinalIgnoreCase)
            ? new Dictionary<string, object> { ["thinkingBudget"] = 0 }
            : new Dictionary<string, object> { ["thinkingLevel"] = "low" };
        var payload = new
        {
            contents = new[] { new { role = "user", parts = new[] { new { text = prompt } } } },
            generationConfig = new { temperature = 0, thinkingConfig = thinking },
        };
        using var client = Client();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(1.5));            // hard 1.5 s, as Jot
        try
        {
            using var response = await client.PostAsync($"{Endpoint}/v1beta/models/{CleanupModel}:generateContent", JsonContent(payload), timeout.Token);
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
                return (null, MapStatus((int)response.StatusCode, body, response.Headers).Message);
            using var doc = JsonDocument.Parse(body);
            var text = ParseGenerateContent(doc.RootElement);
            var cleaned = ValidationGate.StripArtifacts(text);
            var (ok, reason) = ValidationGate.Validate(raw, cleaned);
            return ok ? (cleaned, null) : (null, reason);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (null, "timeout");
        }
        catch (Exception e) when (e is HttpRequestException or TranscribeException or JsonException)
        {
            return (null, e.Message);
        }
    }

    // ---------------------------------------------------------------- live

    public ILiveTranscriber? CreateLive(SessionLanguage language, IReadOnlyList<string> vocabulary)
    {
        if (!settings.Read(s => s.LiveTranscription) || settings.Read(s => s.LegacyTranscribeEndpoint) || Key.Length == 0)
            return null;
        if (settings.Read(s => s.LiveConsecutiveFailures) >= 3)
            return null;
        return new GeminiLiveSession(LiveSocketUrl, Key, DefaultLiveModel, settings.Read(s => s.SmartTranscription), vocabulary, settings);
    }

    /// <summary>Validates the key: GET /v1beta/models?pageSize=1.</summary>
    public async Task<bool> ValidateKeyAsync(CancellationToken ct)
    {
        if (Key.Length == 0)
            return false;
        using var client = Client();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var response = await client.GetAsync($"{Endpoint}/v1beta/models?pageSize=1", timeout.Token);
            return (int)response.StatusCode == 200;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>Live transcription over Gemini's BidiGenerateContent socket (Jot's LiveProtocol).</summary>
internal sealed class GeminiLiveSession(string url, string key, string model, bool smart, IReadOnlyList<string> vocabulary, SettingsStore settings) : ILiveTranscriber
{
    private const long MaxBufferedBytes = 256_000;      // 8 s, as Jot's PCMRing
    private readonly ClientWebSocket _ws = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly List<string> _finals = [];
    private readonly TaskCompletionSource _setup = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile string _interim = "";
    private Task? _reader;
    private long _accepted;
    private string? _error;
    private bool _aborted;

    public long AcceptedBytes => Interlocked.Read(ref _accepted);
    public event Action<string>? Partial;

    public string LiveText => TranscriptAssembly.Assemble(_finals.Append(_interim));

    public async Task BeginAsync(CancellationToken ct)
    {
        _ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        _ws.Options.SetRequestHeader("x-goog-api-key", key);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeoutPolicy.Connect);
        await _ws.ConnectAsync(new Uri(url), timeout.Token);
        _reader = Task.Run(() => ReadLoopAsync(_cts.Token));
        var transcription = new Dictionary<string, object> { ["mode"] = smart ? "SMART" : "VERBATIM" };
        if (vocabulary.Count > 0)
            transcription["customVocabulary"] = vocabulary;
        var setup = new
        {
            setup = new
            {
                model = "models/" + model,
                generationConfig = new { responseModalities = new[] { "TEXT" } },
                inputAudioTranscription = transcription,
                realtimeInputConfig = new { automaticActivityDetection = new { disabled = true } },
            },
        };
        await SendJsonAsync(setup, ct);
        try { await _setup.Task.WaitAsync(TimeoutPolicy.Connect, ct); }
        catch (TimeoutException) { throw new TranscribeException(TranscribeErrorKind.Timeout, T("Gemini live не ответил на настройку")); }
        await SendJsonAsync(new { realtimeInput = new { activityStart = new { } } }, ct);
    }

    private async Task SendJsonAsync(object payload, CancellationToken ct)
    {
        await _ws.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload)), WebSocketMessageType.Text, true, ct)
            .WaitAsync(TimeSpan.FromSeconds(8), ct);
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var sb = new StringBuilder();
                WebSocketReceiveResult res;
                do
                {
                    res = await _ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                    if (res.MessageType == WebSocketMessageType.Close)
                        return;
                    sb.Append(Encoding.UTF8.GetString(buffer, 0, res.Count));
                } while (!res.EndOfMessage);
                if (res.MessageType != WebSocketMessageType.Text)
                    continue;
                using var doc = JsonDocument.Parse(sb.ToString());
                var root = doc.RootElement;
                if (root.TryGetProperty("setupComplete", out _) || root.TryGetProperty("setup_complete", out _))
                {
                    _setup.TrySetResult();
                    continue;
                }
                if (root.TryGetProperty("error", out var error))
                {
                    _error = error.TryGetProperty("message", out var message) ? message.GetString() : T("ошибка Gemini live");
                    _setup.TrySetException(new TranscribeException(TranscribeErrorKind.Network, _error));
                    return;
                }
                if (root.TryGetProperty("serverContent", out var content))
                {
                    if (content.TryGetProperty("goAway", out _))
                        continue;
                    var interim = content.TryGetProperty("interimInputTranscription", out var i) && i.TryGetProperty("text", out var it) ? it.GetString() : null;
                    var final = content.TryGetProperty("inputTranscription", out var f) && f.TryGetProperty("text", out var ft) ? ft.GetString() : null;
                    if (final is { Length: > 0 })
                        lock (_finals) _finals.Add(final);
                    else if (interim is not null)
                        _interim = interim;
                    try { Partial?.Invoke(LiveText); } catch { }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            _error = e.Message;
            _setup.TrySetException(e);
        }
    }

    public async ValueTask FeedAsync(ReadOnlyMemory<byte> pcm16Le, CancellationToken ct)
    {
        if (_ws.State != WebSocketState.Open)
            throw new TranscribeException(TranscribeErrorKind.Network, _error ?? T("соединение закрыто"));
        await SendJsonAsync(new { realtimeInput = new { audio = new { data = Convert.ToBase64String(pcm16Le.Span), mimeType = "audio/pcm;rate=16000" } } }, ct);
        Interlocked.Add(ref _accepted, pcm16Le.Length);
    }

    public async Task<TranscriptionResult?> FinishAsync(TimeSpan deadline, long framesWritten, CancellationToken ct)
    {
        try { await SendJsonAsync(new { realtimeInput = new { activityEnd = new { } } }, ct); }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException) { _error ??= e.Message; }
        if (_reader is not null)
        {
            try { await _reader.WaitAsync(TimeSpan.FromTicks(Math.Min(deadline.Ticks, TimeSpan.FromSeconds(2).Ticks)), ct); }
            catch (TimeoutException) { }
        }
        await _cts.CancelAsync();
        try { await _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { }
        var text = TranscriptAssembly.Assemble(_finals.Append(_interim));
        var usable = _error is null && text.Trim().Length > 0 && AcceptedBytes >= framesWritten * 2 - 2 * 3200 && AcceptedBytes <= MaxBufferedBytes;
        if (!usable)
        {
            settings.Update(s => s.LiveConsecutiveFailures = s.LiveConsecutiveFailures + 1, save: true, nameof(AppSettings.LiveConsecutiveFailures));
            return null;
        }
        settings.Update(s => s.LiveConsecutiveFailures = 0, save: true, nameof(AppSettings.LiveConsecutiveFailures));
        return new TranscriptionResult(text.Trim(), GeminiService.DefaultLiveModel);
    }

    public void Abort()
    {
        if (_aborted)
            return;
        _aborted = true;
        _cts.Cancel();
        try { _ws.Abort(); } catch { }
    }

    public async ValueTask DisposeAsync()
    {
        Abort();
        _ws.Dispose();
        _cts.Dispose();
    }
}
