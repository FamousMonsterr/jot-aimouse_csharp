using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using AiMouseDictation.Core.Platform;
using AiMouseDictation.Core.Storage;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Engines.Deepgram;

/// <summary>Deepgram Nova-3: batch upload and live WebSocket streaming, ported from Jot's DeepgramClient.</summary>
public sealed class DeepgramService(SettingsStore settings, AppKeyStore keys) : ITranscriptionService
{
    public string Provider => "deepgram";
    public bool SupportsBatchFallback => true;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private string Endpoint => ValidUrl(settings.Read(s => s.DeepgramEndpoint)) ?? "https://api.deepgram.com";

    private static string? ValidUrl(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https") ? value.TrimEnd('/') : null;
    }

    private string Language(SessionLanguage language) => language.Override ?? settings.Read(s => s.DeepgramLanguage) ?? "";

    private string Query(SessionLanguage language, IReadOnlyList<string> vocabulary, bool live)
    {
        var s = settings.Value;
        var query = new List<string>
        {
            $"model={Uri.EscapeDataString(s.DeepgramModel)}",
            $"smart_format={(s.DeepgramSmartFormat ? "true" : "false")}",
            "punctuate=true",
            $"filler_words={(s.DeepgramRemoveFillers ? "false" : "true")}",      // inverted on purpose, as Jot does
        };
        if (!live && s.DeepgramParagraphs)
            query.Add("paragraphs=true");
        if (s.DeepgramDictationCommands)
            query.Add("dictation=true");
        if (live)
        {
            query.Add("interim_results=true");
            query.Add("encoding=linear16");
            query.Add("sample_rate=16000");
            query.Add("channels=1");
        }
        var lang = Language(language);
        if (lang.Length > 0)
            query.Add($"language={Uri.EscapeDataString(lang)}");
        if (s.DeepgramModel.StartsWith("nova-3", StringComparison.OrdinalIgnoreCase))
            foreach (var term in vocabulary.Take(40))
                query.Add($"keyterm={Uri.EscapeDataString(term)}");
        return string.Join("&", query);
    }

    private HttpClient Client()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        var key = keys.Deepgram;
        if (key.Length > 0)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Token", key);
        return client;
    }

    // ---------------------------------------------------------------- batch

    public async Task<TranscriptionResult> TranscribeAsync(ReadOnlyMemory<byte> wavBytes, double durationSeconds, SessionLanguage language,
        IReadOnlyList<string> vocabulary, CancellationToken ct)
    {
        var attempts = 0;
        while (true)
        {
            attempts++;
            try
            {
                var text = await BatchOnceAsync(wavBytes, durationSeconds, language, vocabulary, keyterms: true, ct);
                if (text.Trim().Length > 0 || wavBytes.Length / 2 < 0.6 * 16000)
                    return new TranscriptionResult(text.Trim(), $"deepgram/{settings.Read(s => s.DeepgramModel)}/{Language(language)}");
                if (attempts >= 2)
                    throw new TranscribeException(TranscribeErrorKind.EmptyTranscript, T("пустой ответ"));
                await Task.Delay(300, ct);        // audio was there but nothing came back: one re-send
            }
            catch (TranscribeException ex) when (attempts < 3 && ex.Kind is TranscribeErrorKind.Network or TranscribeErrorKind.Timeout)
            {
                await Task.Delay(500, ct);        // one silent retry on network trouble
            }
            catch (TranscribeException ex) when (ex.Kind == TranscribeErrorKind.BadRequest && vocabulary.Count > 0)
            {
                vocabulary = [];                  // keyterms rejected: retry once without them
            }
        }
    }

    private async Task<string> BatchOnceAsync(ReadOnlyMemory<byte> wavBytes, double durationSeconds, SessionLanguage language,
        IReadOnlyList<string> vocabulary, bool keyterms, CancellationToken ct)
    {
        var deadline = TimeoutPolicy.OverallDeadline(durationSeconds);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromTicks(Math.Max(deadline.Ticks, TimeSpan.FromSeconds(10).Ticks)));
        using var client = Client();
        using var content = new ByteArrayContent(wavBytes.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        try
        {
            using var response = await client.PostAsync($"{Endpoint}/v1/listen?{Query(language, keyterms ? vocabulary : [], live: false)}", content, timeout.Token);
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw Map((int)response.StatusCode, body);
            using var doc = JsonDocument.Parse(body);
            var transcript = doc.RootElement.TryGetProperty("results", out var results) &&
                             results.TryGetProperty("channels", out var channels) && channels.GetArrayLength() > 0 &&
                             channels[0].TryGetProperty("alternatives", out var alternatives) && alternatives.GetArrayLength() > 0 &&
                             alternatives[0].TryGetProperty("transcript", out var t) && t.ValueKind == JsonValueKind.String
                ? t.GetString() ?? "" : "";
            return transcript;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TranscribeException(TranscribeErrorKind.Timeout, T("время ожидания истекло"));
        }
        catch (HttpRequestException e)
        {
            throw MapException(e);
        }
    }

    private static TranscribeException MapException(Exception e) => e switch
    {
        HttpRequestException { StatusCode: { } status } => Map((int)status, ""),
        HttpRequestException { InnerException: SocketException } => new TranscribeException(TranscribeErrorKind.Offline, T("нет сети")),
        WebSocketException => new TranscribeException(TranscribeErrorKind.Network, e.Message),
        HttpRequestException => new TranscribeException(TranscribeErrorKind.Network, e.Message),
        _ => new TranscribeException(TranscribeErrorKind.Network, e.Message),
    };

    private static TranscribeException Map(int status, string body) => status switch
    {
        400 => new TranscribeException(TranscribeErrorKind.BadRequest, Detail(body, T("запрос отклонён"))),
        401 => new TranscribeException(TranscribeErrorKind.Auth, T("ключ не подходит")),
        402 => new TranscribeException(TranscribeErrorKind.RateLimitedDaily, T("дневной лимит")),
        403 or 404 => new TranscribeException(TranscribeErrorKind.ModelUnavailable, T("модель недоступна")),
        429 => new TranscribeException(TranscribeErrorKind.RateLimitedTransient, T("слишком много запросов")),
        _ => new TranscribeException(TranscribeErrorKind.Network, $"HTTP {status}"),
    };

    private static string Detail(string body, string fallback)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            foreach (var name in new[] { "err_msg", "message", "err_code" })
                if (doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
                    return v.GetString() ?? fallback;
        }
        catch { }
        return fallback;
    }

    // ---------------------------------------------------------------- live

    public ILiveTranscriber? CreateLive(SessionLanguage language, IReadOnlyList<string> vocabulary)
    {
        if (!settings.Read(s => s.DeepgramLiveStreaming) || keys.Deepgram.Length == 0)
            return null;
        if (settings.Read(s => s.LiveConsecutiveFailures) >= 3)
            return null;
        var endpoint = Endpoint;
        var scheme = endpoint.StartsWith("http://") ? "ws" : "wss";
        var url = $"{scheme}://{new Uri(endpoint).Authority}/v1/listen?{Query(language, vocabulary, live: true)}";
        return new DeepgramLiveSession(url, keys.Deepgram, language, vocabulary, settings);
    }

    /// <summary>Validates the key: GET /v1/projects.</summary>
    public async Task<bool> ValidateKeyAsync(CancellationToken ct)
    {
        if (keys.Deepgram.Length == 0)
            return false;
        using var client = Client();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var response = await client.GetAsync($"{Endpoint}/v1/projects", timeout.Token);
            return (int)response.StatusCode == 200;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>Live WebSocket streaming to Deepgram: PCM frames in, Results messages out.</summary>
internal sealed class DeepgramLiveSession(string url, string key, SessionLanguage language, IReadOnlyList<string> vocabulary, SettingsStore settings) : ILiveTranscriber
{
    private const long MaxBufferedBytes = 320_000;      // ~10 s of 16 kHz mono
    private readonly ClientWebSocket _ws = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly List<string> _finals = [];
    private volatile string _interim = "";
    private volatile bool _finalSeen;
    private Task? _reader;
    private long _accepted;
    private string? _error;
    private bool _aborted;

    public long AcceptedBytes => Interlocked.Read(ref _accepted);
    public event Action<string>? Partial;

    public string LiveText => TranscriptAssembly.Assemble(_finals.Append(_interim));

    public async Task BeginAsync(CancellationToken ct)
    {
        _ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(10);
        _ws.Options.SetRequestHeader("Authorization", "Token " + key);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeoutPolicy.Connect);
        await _ws.ConnectAsync(new Uri(url), timeout.Token);
        _reader = Task.Run(() => ReadLoopAsync(_cts.Token));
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
                if (root.TryGetProperty("type", out var type) && type.GetString() == "Results")
                {
                    var text = root.TryGetProperty("channel", out var channel) &&
                               channel.TryGetProperty("alternatives", out var alts) && alts.GetArrayLength() > 0 &&
                               alts[0].TryGetProperty("transcript", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
                    var isFinal = root.TryGetProperty("is_final", out var f) && f.ValueKind == JsonValueKind.True;
                    if (isFinal && text.Length > 0)
                        lock (_finals) _finals.Add(text);
                    else if (!isFinal)
                        _interim = text;
                    if (root.TryGetProperty("from_finalize", out var ff) && ff.ValueKind == JsonValueKind.True)
                        _finalSeen = true;
                    try { Partial?.Invoke(LiveText); } catch { }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            _error = e.Message;
        }
    }

    public async ValueTask FeedAsync(ReadOnlyMemory<byte> pcm16Le, CancellationToken ct)
    {
        if (_ws.State != WebSocketState.Open)
            throw new TranscribeException(TranscribeErrorKind.Network, _error ?? T("соединение закрыто"));
        await _ws.SendAsync(pcm16Le, WebSocketMessageType.Binary, true, ct).AsTask().WaitAsync(TimeSpan.FromSeconds(8), ct);
        Interlocked.Add(ref _accepted, pcm16Le.Length);
    }

    public async Task<TranscriptionResult?> FinishAsync(TimeSpan deadline, long framesWritten, CancellationToken ct)
    {
        try
        {
            if (_ws.State == WebSocketState.Open)
            {
                await _ws.SendAsync(Encoding.UTF8.GetBytes("{\"type\":\"Finalize\"}"), WebSocketMessageType.Text, true, ct);
                await _ws.SendAsync(Encoding.UTF8.GetBytes("{\"type\":\"CloseStream\"}"), WebSocketMessageType.Text, true, ct);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException) { _error ??= e.Message; }
        if (_reader is not null)
        {
            try { await _reader.WaitAsync(deadline, ct); }
            catch (TimeoutException) { }
        }
        await _cts.CancelAsync();
        try { await _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { }
        var text = TranscriptAssembly.Assemble(_finals.Append(_interim));
        var usable = _error is null && _finalSeen && text.Trim().Length > 0 && AcceptedBytes >= framesWritten * 2 - 2 * 3200;
        if (!usable)
        {
            settings.Update(s => s.LiveConsecutiveFailures = s.LiveConsecutiveFailures + 1, save: true, nameof(AppSettings.LiveConsecutiveFailures));
            return null;                       // fall back to the batch upload
        }
        settings.Update(s => s.LiveConsecutiveFailures = 0, save: true, nameof(AppSettings.LiveConsecutiveFailures));
        return new TranscriptionResult(text.Trim(), $"deepgram/{settings.Read(s => s.DeepgramModel)}-live/{language.Override ?? settings.Read(s => s.DeepgramLanguage)}");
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

/// <summary>API keys from Windows Credential Manager (empty string when absent).</summary>
public sealed class AppKeyStore
{
    public string Deepgram { get; set; } = CredentialStore.Get(CredentialStore.DeepgramTarget) ?? "";
    public string Gemini { get; set; } = CredentialStore.Get(CredentialStore.GeminiTarget) ?? "";

    public void Refresh()
    {
        Deepgram = CredentialStore.Get(CredentialStore.DeepgramTarget) ?? "";
        Gemini = CredentialStore.Get(CredentialStore.GeminiTarget) ?? "";
    }
}
