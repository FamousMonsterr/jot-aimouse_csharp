"""Robustness: keep-alive, send timeouts and a stall watchdog so a dead cloud connection can never freeze dictation."""
import io

ROOT = r"C:\Users\famou\jot-aimouse-windows"


def read(path):
    return io.open(path, encoding="utf-8").read()


def write(path, text):
    io.open(path, "w", encoding="utf-8", newline="\n").write(text)


def replace_once(path, old, new):
    s = read(path)
    if old not in s:
        raise SystemExit(f"NOT FOUND in {path}: {old[:90]!r}")
    write(path, s.replace(old, new, 1))


engines = ROOT + r"\src\AiMouseDictation.Core\Engines"

# MicLink live session
mic = engines + r"\MicLink\MicLinkEngine.cs"
replace_once(mic, "        _ws.Options.KeepAliveInterval = Timeout.InfiniteTimeSpan;   // the server may not answer pings\n",
             "        _ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);   // the cloud answers pings (checked): a dead link is aborted after ~15 s\n")
replace_once(mic, """    private async Task SendFrameAsync(string content, bool start, bool end, CancellationToken ct)
    {
        var frame = new MicLinkFrame(_clientId, content, options.ApiKey, language, start ? 1 : 0, end ? 1 : 0,
            options.Serial, options.Serial, options.Serial, "1", "wpgs", "8k");
        await _ws.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(frame)), WebSocketMessageType.Text, true, ct);
        if (content.Length > 0)
            _framesSent++;
    }""", """    private async Task SendFrameAsync(string content, bool start, bool end, CancellationToken ct)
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
    }""")
replace_once(mic, """        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            _error ??= $"не удалось отправить звук ({e.Message})";
            _done = true;
        }""", """        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            _error ??= $"не удалось отправить звук ({e.Message})";
            _done = true;
        }
        catch (TranscribeException)
        {
            throw;
        }""")

# Deepgram live session
dg = engines + r"\Deepgram\DeepgramService.cs"
replace_once(dg, """        await _ws.SendAsync(pcm16Le, WebSocketMessageType.Binary, true, ct);
        Interlocked.Add(ref _accepted, pcm16Le.Length);""", """        await _ws.SendAsync(pcm16Le, WebSocketMessageType.Binary, true, ct).WaitAsync(TimeSpan.FromSeconds(8), ct);
        Interlocked.Add(ref _accepted, pcm16Le.Length);""")

# Gemini live session
gm = engines + r"\Gemini\GeminiService.cs"
replace_once(gm, """        await _ws.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload)), WebSocketMessageType.Text, true, ct);
    }""", """        await _ws.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload)), WebSocketMessageType.Text, true, ct)
            .WaitAsync(TimeSpan.FromSeconds(8), ct);
    }""")

# Coordinator: stall watchdog
coord = ROOT + r"\src\AiMouseDictation.Core\Sessions\DictationCoordinator.cs"
replace_once(coord, """    private readonly Task _loop;
""", """    private Task _loop;
    private long _lastActivityTicks = DateTime.UtcNow.Ticks;
    private readonly System.Threading.Timer _watchdog;
    private static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(12);
""")
replace_once(coord, """        _services = services;
        _loop = Task.Run(LoopAsync);
    }""", """        _services = services;
        _loop = Task.Run(LoopAsync);
        // If the loop makes no progress for a while during a session (a network call is hanging), abort the live
        // connection: that releases the blocked send and the session finishes with what was captured.
        _watchdog = new System.Threading.Timer(_ =>
        {
            var session = _session;
            if (session is null || session.Live is null || _loop.IsCompleted)
                return;
            var idle = TimeSpan.FromTicks(DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastActivityTicks));
            if (idle <= StallLimit)
                return;
            AppLog.Warn($"session loop stalled for {idle.TotalSeconds:0} s; aborting the live connection");
            session.LiveActive = false;
            session.Live.Abort();
        }, null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }""")
replace_once(coord, """            await foreach (var work in _queue.Reader.ReadAllAsync(_cts.Token))
            {
                try
                {""", """            await foreach (var work in _queue.Reader.ReadAllAsync(_cts.Token))
            {
                Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);
                try
                {""")
replace_once(coord, """        await StopAsync();
        _cts.Cancel();
        _queue.Writer.TryComplete();""", """        await StopAsync();
        _watchdog.Dispose();
        _cts.Cancel();
        _queue.Writer.TryComplete();""")
print("robustness patched")
