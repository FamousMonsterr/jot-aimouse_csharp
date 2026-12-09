using System.Buffers.Binary;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AiMouseDictation.Core.Audio;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Engines.MicLink;

public sealed record MicLinkOptions(
    string? Url = null,
    string ApiKey = "6f45d1d22d5440f39960686465252062",
    string Serial = "MICLINK37AB3151202106101100001",
    string DefaultLanguage = "RU_RU")
{
    public const string ModelName = "model-61";

    /// <summary>The cloud's two nodes, best route first. Hong Kong took a real-time stream without a single slow
    /// send from this user's network (connect 0.2 s); Shenzhen starts throttling after ~10 s (connect 0.7 s, RTT 340 ms).</summary>
    public static readonly string[] Endpoints =
    [
        "ws://att.miclink.net/ws?region=out",      // Hong Kong
        "ws://live.miclink.net/ws?region=in",      // Shenzhen
    ];

    /// <summary>The endpoints to try, in order: the override if the caller pinned one, else the known nodes.</summary>
    public IReadOnlyList<string> Urls => Url is null ? Endpoints : [Url];
    /// <summary>The languages the cloud takes for model 61, checked code by code against the cloud (2026-12-02). With these the
    /// connection stays up and a spoken sentence comes back as text (30 of them tried with a sentence; Serbian and Thai are taken
    /// by the cloud but had no sample to try). With every other code (PT_BR, ZH_CN, EN_GB, AR_SA, HI_IN, NB_NO…) the cloud closes the
    /// connection at once, and Indonesian is taken but returns nothing. The three most used first, then the rest by name.</summary>
    public static readonly IReadOnlyList<string> Languages =
    [
        "RU_RU", "EN_US", "UK_UA",
        "BG_BG", "CA_ES", "ZH_TW", "HR_HR", "CS_CZ", "DA_DK", "NL_NL", "FIL_PH", "FI_FI", "FR_FR", "DE_DE", "EL_GR", "HE_IL", "HU_HU", "IT_IT",
        "JA_JP", "KO_KR", "LT_LT", "MS_MY", "PL_PL", "PT_PT", "RO_RO", "SR_RS", "SK_SK", "ES_ES", "SV_SE", "TA_IN", "TH_TH", "TR_TR",
    ];

    /// <summary>The same languages in the order of the menu: the three most used, then the rest by their name in the interface language.</summary>
    public static IReadOnlyList<string> LanguagesInUserOrder =>
        [.. Languages.Take(3), .. Languages.Skip(3).OrderBy(LanguageName, StringComparer.Create(Culture, ignoreCase: true))];

    /// <summary>The language as the user reads it, in the interface language. A code outside the list is shown as it is.</summary>
    public static string LanguageName(string code) => code switch
    {
        "RU_RU" => T("Русский"), "EN_US" => T("Английский"), "UK_UA" => T("Украинский"), "BG_BG" => T("Болгарский"), "CA_ES" => T("Каталанский"),
        "CS_CZ" => T("Чешский"), "DA_DK" => T("Датский"), "DE_DE" => T("Немецкий"), "EL_GR" => T("Греческий"), "ES_ES" => T("Испанский"),
        "FI_FI" => T("Финский"), "FIL_PH" => T("Филиппинский"), "FR_FR" => T("Французский"), "HE_IL" => T("Иврит"), "HR_HR" => T("Хорватский"),
        "HU_HU" => T("Венгерский"), "IT_IT" => T("Итальянский"), "JA_JP" => T("Японский"), "KO_KR" => T("Корейский"),
        "LT_LT" => T("Литовский"), "MS_MY" => T("Малайский"), "NL_NL" => T("Нидерландский"), "PL_PL" => T("Польский"), "PT_PT" => T("Португальский"),
        "RO_RO" => T("Румынский"), "SK_SK" => T("Словацкий"), "SR_RS" => T("Сербский"), "SV_SE" => T("Шведский"), "TA_IN" => T("Тамильский"),
        "TH_TH" => T("Тайский"), "TR_TR" => T("Турецкий"), "ZH_TW" => T("Китайский"),
        _ => code,
    };

    /// <summary>The language for a new installation: what the cloud has for the Windows interface language (the exact region
    /// first, then any region of that language), else English.</summary>
    public static string DefaultForCulture(CultureInfo culture)
    {
        var exact = culture.Name.Replace('-', '_').ToUpperInvariant();
        if (Languages.Contains(exact))
            return exact;
        var two = culture.TwoLetterISOLanguageName.ToUpperInvariant();
        return Languages.FirstOrDefault(code => code.StartsWith(two + "_", StringComparison.Ordinal)) ?? "EN_US";
    }
}

/// <summary>The MicLink vendor cloud, used as model 61 (the only profile that allows Russian).
/// Protocol recovered from MicLink.exe 2.5.4: every message is JSON text with base64 PCM16 @ 8 kHz.</summary>
public sealed class MicLinkService(MicLinkOptions options) : ITranscriptionService
{
    public string Provider => "miclink";
    public bool SupportsBatchFallback => false;

    private string MapLanguage(string code) => code switch { "ru" => "RU_RU", "en" => "EN_US", _ => options.DefaultLanguage };

    public ILiveTranscriber? CreateLive(SessionLanguage language, IReadOnlyList<string> vocabulary) =>
        new MicLinkLiveSession(options, language.Resolve(MapLanguage, options.DefaultLanguage));

    /// <summary>The cloud is streaming-only: a finished recording is replayed in real time.</summary>
    public async Task<TranscriptionResult> TranscribeAsync(ReadOnlyMemory<byte> wavBytes, double durationSeconds, SessionLanguage language,
        IReadOnlyList<string> vocabulary, CancellationToken ct)
    {
        var session = CreateLive(language, vocabulary)!;
        try
        {
            await session.BeginAsync(ct);
            const int chunk = 16000 * 2 / 50;      // 20 ms of sound per send
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (var offset = 0; offset < wavBytes.Length; offset += chunk)
            {
                var take = Math.Min(chunk, wavBytes.Length - offset);
                await session.FeedAsync(wavBytes.Slice(offset, take), ct);
                // Real time by the clock. A delay of 20 ms after every send gave 0,64 of real time on this PC (a timer
                // wakes every 15,6 ms): the cloud heard a recording of the retry queue stretched one and a half times.
                var rest = TimeSpan.FromSeconds((offset + take) / 32000.0) - clock.Elapsed;
                if (rest > TimeSpan.Zero)
                    await Task.Delay(rest, ct);
            }
            var result = await session.FinishAsync(TimeSpan.FromSeconds(Math.Max(TimeoutPolicy.LiveFinal.TotalSeconds, durationSeconds / 4)), wavBytes.Length / 2, ct);
            return result ?? throw new TranscribeException(TranscribeErrorKind.Network, T("облако не вернуло ответ"));
        }
        finally
        {
            await session.DisposeAsync();
        }
    }
}

internal sealed record MicLinkFrame(
    [property: JsonPropertyName("clientId")] string ClientId,
    [property: JsonPropertyName("content")] string Content,
    [property: JsonPropertyName("apiKey")] string ApiKey,
    [property: JsonPropertyName("language")] string Language,
    [property: JsonPropertyName("start")] int Start,
    [property: JsonPropertyName("end")] int End,
    [property: JsonPropertyName("deviceNo")] string DeviceNo,
    [property: JsonPropertyName("serialNo")] string SerialNo,
    [property: JsonPropertyName("sn")] string Sn,
    [property: JsonPropertyName("ptt")] string Ptt,
    [property: JsonPropertyName("dwa")] string Dwa,
    [property: JsonPropertyName("rate")] string Rate);

internal sealed class MicLinkLiveSession(MicLinkOptions options, string language) : ILiveTranscriber
{
    private readonly System.Threading.Channels.Channel<byte[]> _outbox = System.Threading.Channels.Channel.CreateUnbounded<byte[]>();
    private Task? _sender;
    private long _queuedBytes;
    private long _drainedMark;          // bytes handed to the sender when Finish started
    public string Endpoint { get; private set; } = "";

    private const int ChunkSamples16k = 2800;                 // 1400 samples at 8 kHz, as the vendor app sends
    private ClientWebSocket _ws = new();
    private readonly string _clientId = Guid.NewGuid().ToString().ToUpperInvariant();
    private readonly CancellationTokenSource _cts = new();
    private readonly List<string> _fin = [];
    private readonly List<byte> _pending = [];
    private Task? _reader;
    private volatile string _mid = "";
    private volatile string _last = "";
    private volatile bool _midAfterFin;        // a running guess came after the last finished part: words wait for the final message
    private volatile string? _error;
    private volatile bool _done;
    private int _framesSent;
    private long _acceptedBytes;
    private bool _aborted;
    private readonly TaskCompletionSource _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>Seconds of sound that were waiting when the connection came (the first node was slow to answer).</summary>
    private double _lateSeconds;

    public long AcceptedBytes => Interlocked.Read(ref _acceptedBytes);

    public event Action<string>? Partial;

    private string Compose(string tail)
    {
        string[] parts;
        lock (_fin)
        {
            parts = new string[_fin.Count + 1];
            _fin.CopyTo(parts, 0);
        }
        parts[^1] = tail;
        return TranscriptAssembly.Assemble(parts);
    }

    public string LiveText => Compose(_mid);

    public string FinalText => Compose(_last);

    public async Task BeginAsync(CancellationToken ct)
    {
        Exception? last = null;
        ClientWebSocket? connectedSocket = null;
        foreach (var url in options.Urls)
        {
            var socket = new ClientWebSocket();
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);   // the cloud answers pings (checked): a dead link is aborted after ~15 s
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeoutPolicy.Connect);
                await socket.ConnectAsync(new Uri(url), timeout.Token);
                connectedSocket = socket;
                Endpoint = url;
                break;
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                last = e;
                socket.Dispose();
                AppLog.Warn($"MicLink endpoint {url} failed ({e.Message}); trying the next one");
            }
        }
        if (connectedSocket is null)
        {
            _connected.TrySetException(last ?? new TranscribeException(TranscribeErrorKind.Network, T("нет связи с облаком")));
            throw last ?? new TranscribeException(TranscribeErrorKind.Network, T("нет связи с облаком"));
        }
        _ws = connectedSocket;
        try
        {
            _reader = Task.Run(() => ReadLoopAsync(_cts.Token));
            _sender = Task.Run(() => SendLoopAsync(_cts.Token));
            _connected.TrySetResult();
            // The sound that waited for this connection goes out at once, and the cloud digests it at about six times real
            // time (measured 2026-12-09: 17 s sent at once — the final answer 4,4 s later; 36 s — 6 s; 38 s — the cloud gave
            // up after 6 s without the final answer). So a connection that comes seconds late costs a lag of the text, and
            // only a long recording of which the whole was waiting would lose its tail: the journal says how much waited.
            _lateSeconds = (Interlocked.Read(ref _queuedBytes) + _pending.Count) / 32000.0;
            AppLog.Info($"MicLink connected via {Endpoint}{(_lateSeconds >= 0.25 ? $" — {_lateSeconds:0.0} s of sound waited for it" : "")}");
        }
        catch (Exception e)
        {
            _connected.TrySetException(e);
            throw;
        }
    }

    /// <summary>Audio leaves on this task, never on the dictation loop: a slow network only delays the text.</summary>
    private async Task SendLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var chunk in _outbox.Reader.ReadAllAsync(ct))
                await SendChunkAsync(chunk, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            _error ??= T("не удалось отправить звук ({0})", e.Message);
            _done = true;
        }
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        try
        {
            while (!ct.IsCancellationRequested && !_done)
            {
                var sb = new StringBuilder();
                WebSocketReceiveResult res;
                do
                {
                    res = await _ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                    if (res.MessageType == WebSocketMessageType.Close)
                        throw new TranscribeException(TranscribeErrorKind.Network, T("соединение закрыто сервером"));
                    sb.Append(Encoding.UTF8.GetString(buffer, 0, res.Count));
                } while (!res.EndOfMessage);
                if (res.MessageType == WebSocketMessageType.Text)
                    Handle(sb.ToString());
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            _error ??= T("соединение закрыто ({0})", e.Message);
            _done = true;
        }
    }

    private void Handle(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                return;
            var text = data.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
            var type = data.TryGetProperty("type", out var ty) && ty.ValueKind == JsonValueKind.String ? ty.GetString() : null;
            if (root.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.Number && status.GetInt32() != 200)
            {
                var message = root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : T("ошибка");
                _error = T("сервер: {0}", message);
            }
            switch (type)
            {
                case "MID":
                    if (text != _mid)
                    {
                        _mid = text;
                        _midAfterFin = true;
                        TryRaisePartial();
                    }
                    break;
                case "FIN" when text.Length > 0:
                    lock (_fin)
                        _fin.Add(text);
                    _midAfterFin = false;
                    break;
                case "LAST":
                    _last = text;
                    _done = true;
                    break;
            }
        }
        catch (JsonException) { }
    }

    /// <summary>Partial text is display only: a failing UI handler must never kill the reader.</summary>
    private void TryRaisePartial()
    {
        try
        {
            Partial?.Invoke(LiveText);
        }
        catch (Exception e)
        {
            AppLog.Warn($"partial handler: {e.Message}");
        }
    }

    private async Task SendFrameAsync(string content, bool start, bool end, CancellationToken ct)
    {
        var frame = new MicLinkFrame(_clientId, content, options.ApiKey, language, start ? 1 : 0, end ? 1 : 0,
            options.Serial, options.Serial, options.Serial, "1", "wpgs", "8k");
        try
        {
            // A bounded send: a black-holed connection must not block the dictation loop forever.
            await _ws.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(frame)), WebSocketMessageType.Text, true, ct)
                .WaitAsync(TimeSpan.FromSeconds(8), ct);
        }
        catch (TimeoutException)
        {
            _error = T("облако не принимает звук (отправка не завершилась за 8 с)");
            _done = true;
            try { _ws.Abort(); } catch { }
            throw new TranscribeException(TranscribeErrorKind.Network, _error);
        }
        if (content.Length > 0)
            _framesSent++;
    }

    public ValueTask FeedAsync(ReadOnlyMemory<byte> pcm16Le, CancellationToken ct)
    {
        // The sound is taken at once, connected or not — and the dictation loop is never kept waiting here. It used to
        // wait for the connection: a first node that did not answer (2026-12-09 19:33 — 5,8 s) froze the whole dictation,
        // the release was seen seconds late, and a longer silence ended with «session loop stalled» and the record in
        // the retry queue. The sender task begins after the connection and hands the cloud what was collected, in order.
        _pending.AddRange(pcm16Le.Span);
        const int chunkBytes = ChunkSamples16k * 2;
        while (_pending.Count >= chunkBytes)
        {
            var chunk = new byte[chunkBytes];
            _pending.CopyTo(0, chunk, 0, chunkBytes);
            _pending.RemoveRange(0, chunkBytes);
            Interlocked.Add(ref _queuedBytes, chunkBytes);
            _outbox.Writer.TryWrite(chunk);          // returns at once; the sender task does the waiting
        }
        if (_error is not null)
            throw new TranscribeException(TranscribeErrorKind.Network, _error);
        return ValueTask.CompletedTask;
    }

    private async Task SendChunkAsync(byte[] chunk, CancellationToken ct)
    {
        var pcm8 = AudioMath.ToBytes(AudioMath.Decimate2(AudioMath.ToSamples(chunk)));
        var start = _framesSent == 0;
        try
        {
            await SendFrameAsync(Convert.ToBase64String(pcm8), start, false, ct);
            Interlocked.Add(ref _acceptedBytes, chunk.Length);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            _error ??= T("не удалось отправить звук ({0})", e.Message);
            _done = true;
        }
        catch (TranscribeException)
        {
            throw;
        }
    }

    /// <summary>Bytes still waiting to be handed to the cloud.</summary>
    public long BacklogBytes => Math.Max(0, Interlocked.Read(ref _queuedBytes) - Interlocked.Read(ref _acceptedBytes));

    public async Task<TranscriptionResult?> FinishAsync(TimeSpan deadline, long framesWritten, CancellationToken ct)
    {
        // The connection may still be on its way (a slow first node) and the sound collected so far is waiting for it:
        // give it part of the deadline. Nothing by then is a broken stream like any other — the recording goes to the
        // retry queue; without this wait the dictation would have looked silent and its words would have been thrown away.
        if (!_connected.Task.IsCompletedSuccessfully && _error is null)
        {
            var connect = TimeSpan.FromTicks(Math.Min(deadline.Ticks / 2, TimeSpan.FromSeconds(3).Ticks));
            try
            {
                await _connected.Task.WaitAsync(connect, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _error ??= T("облако не приняло связь за {0:0} с", connect.TotalSeconds);
                AppLog.Warn($"MicLink: no connection {connect.TotalSeconds:0.0} s after the sound began; the recording goes to the retry queue");
            }
        }
        // Let the sender catch up, but not forever: the live result is only usable when the cloud got everything.
        var drain = TimeSpan.FromTicks(Math.Min(deadline.Ticks / 2, TimeSpan.FromSeconds(2.5).Ticks));
        var drainStart = DateTime.UtcNow;
        while (BacklogBytes > 0 && _error is null && DateTime.UtcNow - drainStart < drain)
            await Task.Delay(50, ct);
        if (BacklogBytes > 0)
        {
            AppLog.Warn($"MicLink: {BacklogBytes / 32000.0:0.0} s of audio still unsent after {drain.TotalSeconds:0.0} s; the live result is unusable");
            _error ??= T("облако принимает звук слишком медленно");
            _done = true;
        }
        if (!_done && _error is null && _ws.State == WebSocketState.Open)
        {
            try
            {
                await SendFrameAsync("", false, true, ct);
            }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException)
            {
                _error ??= T("не удалось завершить ({0})", e.Message);
            }
        }
        var waited = TimeSpan.Zero;
        var readerDone = false;
        // (A broken stream has nothing more to say: its recording goes to the retry queue.)
        if (_reader is not null && _error is null)
            waited = await MicLinkFinish.WaitAsync(_reader, () => Settled, deadline, MicLinkFinish.SettledGrace, ct);
        if (_reader is not null)
            readerDone = _reader.IsCompleted;            // read before the cancellation below ends the reader too
        _done = true;
        await _cts.CancelAsync();
        try { await _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); }
        catch { }

        string[] parts;
        lock (_fin)
            parts = [.. _fin];
        var (text, fromGuess) = MicLinkFinish.Compose(parts, _last, _mid, _midAfterFin, cloudQuiet: _error is null);
        var final = _last.Length > 0 ? "with text" : readerDone ? "empty" : "none";
        var shown = Compose(_mid);
        AppLog.Info($"MicLink: {parts.Length} finished part(s), final message {final}, waited {waited.TotalSeconds:0.00} s; the pill showed {Words(shown)} word(s), {Words(text)} go in");
        if (fromGuess)
            AppLog.Warn("MicLink: no final message from the cloud — the words after the last finished part go in as the pill showed them");
        if (text.Length == 0)
        {
            if (_error is not null)
                throw new TranscribeException(_error.Contains("apiKey") ? TranscribeErrorKind.Auth : TranscribeErrorKind.Network, _error);
            return new TranscriptionResult("", ModelId);
        }
        return new TranscriptionResult(text, ModelId);
    }

    /// <summary>The cloud has already sent the last words as a finished part, and nothing came after it.</summary>
    private bool Settled
    {
        get
        {
            lock (_fin)
                return MicLinkFinish.Settled(_fin.Count, _midAfterFin);
        }
    }

    private static int Words(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    private string ModelId => $"miclink/{MicLinkOptions.ModelName}/{language}";

    public void Abort()
    {
        if (_aborted)
            return;
        _aborted = true;
        _done = true;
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

