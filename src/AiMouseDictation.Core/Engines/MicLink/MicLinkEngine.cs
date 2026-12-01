using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AiMouseDictation.Core.Audio;

namespace AiMouseDictation.Core.Engines.MicLink;

public sealed record MicLinkOptions(
    string Url = "ws://live.miclink.net/ws?region=in",
    string ApiKey = "6f45d1d22d5440f39960686465252062",
    string Serial = "MICLINK37AB3151202106101100001",
    string DefaultLanguage = "RU_RU")
{
    public const string ModelName = "model-61";
    /// <summary>Languages verified to work with this model's key.</summary>
    public static readonly IReadOnlyList<string> Languages = ["RU_RU", "EN_US"];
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
            const int chunk = 16000 * 2 / 50;      // 20 ms per send while replaying
            for (var offset = 0; offset < wavBytes.Length; offset += chunk)
            {
                var take = Math.Min(chunk, wavBytes.Length - offset);
                await session.FeedAsync(wavBytes.Slice(offset, take), ct);
                await Task.Delay(20, ct);
            }
            var result = await session.FinishAsync(TimeSpan.FromSeconds(Math.Max(TimeoutPolicy.LiveFinal.TotalSeconds, durationSeconds / 4)), wavBytes.Length / 2, ct);
            return result ?? throw new TranscribeException(TranscribeErrorKind.Network, "облако не вернуло ответ");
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
    private const int ChunkSamples16k = 2800;                 // 1400 samples at 8 kHz, as the vendor app sends
    private readonly ClientWebSocket _ws = new();
    private readonly string _clientId = Guid.NewGuid().ToString().ToUpperInvariant();
    private readonly CancellationTokenSource _cts = new();
    private readonly List<string> _fin = [];
    private readonly List<byte> _pending = [];
    private Task? _reader;
    private volatile string _mid = "";
    private volatile string _last = "";
    private volatile string? _error;
    private volatile bool _done;
    private int _framesSent;
    private long _acceptedBytes;
    private bool _aborted;
    private readonly TaskCompletionSource _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);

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
        _ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);   // the cloud answers pings (checked): a dead link is aborted after ~15 s
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeoutPolicy.Connect);
            await _ws.ConnectAsync(new Uri(options.Url), timeout.Token);
            _reader = Task.Run(() => ReadLoopAsync(_cts.Token));
            _connected.TrySetResult();
        }
        catch (Exception e)
        {
            _connected.TrySetException(e);
            throw;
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
                        throw new TranscribeException(TranscribeErrorKind.Network, "соединение закрыто сервером");
                    sb.Append(Encoding.UTF8.GetString(buffer, 0, res.Count));
                } while (!res.EndOfMessage);
                if (res.MessageType == WebSocketMessageType.Text)
                    Handle(sb.ToString());
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            _error ??= $"соединение закрыто ({e.Message})";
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
                var message = root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : "ошибка";
                _error = $"сервер: {message}";
            }
            switch (type)
            {
                case "MID":
                    if (text != _mid)
                    {
                        _mid = text;
                        TryRaisePartial();
                    }
                    break;
                case "FIN" when text.Length > 0:
                    lock (_fin)
                        _fin.Add(text);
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
            _error = "облако не принимает звук (отправка не завершилась за 8 с)";
            _done = true;
            try { _ws.Abort(); } catch { }
            throw new TranscribeException(TranscribeErrorKind.Network, _error);
        }
        if (content.Length > 0)
            _framesSent++;
    }

    public async ValueTask FeedAsync(ReadOnlyMemory<byte> pcm16Le, CancellationToken ct)
    {
        // Audio arrives before the handshake finishes: wait for the socket instead of dropping it.
        if (!_connected.Task.IsCompletedSuccessfully)
            await _connected.Task.WaitAsync(ct);
        _pending.AddRange(pcm16Le.Span);
        const int chunkBytes = ChunkSamples16k * 2;
        while (_pending.Count >= chunkBytes)
        {
            var chunk = new byte[chunkBytes];
            _pending.CopyTo(0, chunk, 0, chunkBytes);
            _pending.RemoveRange(0, chunkBytes);
            await SendChunkAsync(chunk, ct);
        }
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
            _error ??= $"не удалось отправить звук ({e.Message})";
            _done = true;
        }
        catch (TranscribeException)
        {
            throw;
        }
    }

    public async Task<TranscriptionResult?> FinishAsync(TimeSpan deadline, long framesWritten, CancellationToken ct)
    {
        if (!_done && _error is null && _ws.State == WebSocketState.Open)
        {
            try
            {
                await SendFrameAsync("", false, true, ct);
            }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException)
            {
                _error ??= $"не удалось завершить ({e.Message})";
            }
        }
        if (_reader is not null)
        {
            try { await _reader.WaitAsync(deadline, ct); }
            catch (TimeoutException) { }
        }
        _done = true;
        await _cts.CancelAsync();
        try { await _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); }
        catch { }

        var text = FinalText;
        if (text.Length == 0)
        {
            if (_error is not null)
                throw new TranscribeException(_error.Contains("apiKey") ? TranscribeErrorKind.Auth : TranscribeErrorKind.Network, _error);
            return new TranscriptionResult("", ModelId);
        }
        return new TranscriptionResult(text, ModelId);
    }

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

