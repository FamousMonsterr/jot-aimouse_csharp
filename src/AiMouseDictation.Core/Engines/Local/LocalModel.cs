using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using AiMouseDictation.Core.Storage;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Engines.Local;

public enum LocalModelState { Missing, Downloading, Ready, Failed }

/// <summary>One file of the model: its name in the folder of the model, its size and SHA-256 (lower case hex), and where it
/// comes from — a repository of the Hugging Face hub with the revision it is pinned to.</summary>
public sealed record LocalModelFile(string File, long Size, string Sha256, string Repo, string Revision)
{
    /// <summary>The account of the hub the repository belongs to.</summary>
    public string Owner { get; init; } = "csukuangfj";
    /// <summary>The path in the repository when it is not the name of the file on the disk.</summary>
    public string? Source { get; init; }
    /// <summary>The hub gives the file packed (gzip): <see cref="Size"/> and <see cref="Sha256"/> are those of the packed file,
    /// these are of the file the program reads. Null when it is used as it comes.</summary>
    public LocalModelContent? Unpacked { get; init; }

    public long DiskSize => Unpacked?.Size ?? Size;
    public string DiskSha256 => Unpacked?.Sha256 ?? Sha256;
}

public sealed record LocalModelContent(long Size, string Sha256);

/// <summary>A model the program can install: its name is also the folder of its files.</summary>
public sealed record LocalModelInfo(string Name, string Maker, string Licence, string Page, LocalModelFile[] Files)
{
    public static readonly LocalModelInfo Parakeet = new(LocalModel.Name, LocalModel.Maker, LocalModel.Licence, LocalModel.Page, LocalModel.Parts);

    /// <summary>TinyASR (Telegram): the pack of Russian, English and Ukrainian, the detector of speech it needs, and the
    /// model that tells the language.</summary>
    public static readonly LocalModelInfo TinyAsr = new("tinyasr-en-ru-uk", "Telegram", "Apache-2.0", "https://huggingface.co/TelegramMessenger/TinyASR",
    [
        Tiny("silero_vad.onnx", 1_936_861, "4f4fd094f7d05a852d037c5c190c91fd2c0b87047f4f788da63ad7322e7fbc13", 2_204_103, "f6f4407b41e05e277e7f5cfd9b9ae957b1dfe763c6076a934734c0b448e09b31"),
        Tiny("tinylid.bin", 3_877_996, "40237963d6012b31ac8a62a3efe887f0a1a1a07ed6dd99bf0b3e48b739029876", 4_443_098, "fd4535843d26625a3267b5ca269e145007c62188da718672930bb409653e64bc"),
        Tiny("en-ru-uk.tzf", 33_400_935, "5215d4e6c90b9c119f1267862d83833ba5b6ea9c28c5df4ebefe4265e26f2f53", 38_257_705, "78ab8bfdf294829dcc804ec9403283bb9ce4e69483ea59812c49ea5934b7ee69"),
    ]);

    private static LocalModelFile Tiny(string file, long size, string sha256, long unpackedSize, string unpackedSha256) =>
        new(file, size, sha256, "TinyASR", "688bb321efd4609a4ff1378647faba0a6ce4e48e")
        {
            Owner = "TelegramMessenger", Source = $"models/{file}.gz", Unpacked = new LocalModelContent(unpackedSize, unpackedSha256),
        };
}

/// <summary>
/// The files of a model on this computer: their download, their check and what is on the disk. The model is the one of
/// <see cref="LocalModelInfo"/>; without one it is Parakeet TDT 0.6B v3 (NVIDIA, CC-BY-4.0) as the files sherpa-onnx reads: the recognition runs on this computer — no
/// cloud, no key — in 25 European languages with punctuation, the language found by the model itself. The encoder is the
/// int8 copy, the decoder and the joiner are the full ones: the int8 decoder and joiner lose the punctuation of long
/// utterances (measured on 2026-12-09 — a recording of 39 s lost it entirely). The files are the copies made for
/// sherpa-onnx (csukuangfj on Hugging Face), pinned to their revisions; a file counts only when its size and its SHA-256
/// are right. The download goes on from where it stopped, and two copies of the program never download at once.
/// </summary>
/// <param name="parts">The files of the model; the real ones unless a check puts small ones in their place.</param>
/// <param name="hosts">Where the files are asked for; the real ones unless a check names a server of its own.</param>
/// <param name="retryPause">The wait after the first failed attempt (it grows with every next one); three seconds, or less
/// in a check that has no time to wait.</param>
/// <param name="info">Which model it is; Parakeet when nothing is said.</param>
public sealed class LocalModel(AppPaths paths, LocalModelFile[]? parts = null, string[]? hosts = null, TimeSpan? retryPause = null, LocalModelInfo? info = null)
{
    public LocalModelInfo Info { get; } = info ?? LocalModelInfo.Parakeet;
    private readonly LocalModelFile[] _parts = parts ?? info?.Files ?? Parts;
    private readonly string[] _hosts = hosts ?? Hosts;
    private readonly TimeSpan _retryPause = retryPause ?? TimeSpan.FromSeconds(3);

    public const string Name = "parakeet-tdt-0.6b-v3";
    public const string Maker = "NVIDIA";
    public const string Licence = "CC-BY-4.0";
    public const string Page = "https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3";
    private const string Int8Repo = "sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8", Int8Revision = "ed5d745623472f97cfc2e6c2916ee248798fc5a8";
    private const string FullRepo = "sherpa-onnx-nemo-parakeet-tdt-0.6b-v3", FullRevision = "5fcc0122fe87e8365e339e467af90c67b746218f";
    /// <summary>Where the files are asked for, in order: the hub itself, then its mirror (for networks that do not reach the first).</summary>
    public static readonly string[] Hosts = ["https://huggingface.co/", "https://hf-mirror.com/"];
    private const int Attempts = 6;
    /// <summary>Nothing received for this long: the attempt is over and begins again from what is on disk.</summary>
    private static readonly TimeSpan Stall = TimeSpan.FromSeconds(60);

    public static readonly LocalModelFile[] Parts =
    [
        new("encoder.int8.onnx", 652_282_294, "1afbe69c1ffdabee94755f42e4daf1d93549131a3da11356bda84fcef0f2c479", Int8Repo, Int8Revision),
        new("decoder.onnx", 47_233_744, "caed31af1bb08edcc09a01a1c3cbb4d4eb5bfdb9c4e5f307012f84bbf5dbfdbc", FullRepo, FullRevision),
        new("joiner.onnx", 25_286_331, "0f294e5ba9021a3d80e492de94abe4c116f0afce78452c7debb5dd07690d0340", FullRepo, FullRevision),
        new("tokens.txt", 93_939, "d58544679ea4bc6ac563d1f545eb7d474bd6cfa467f0a6e2c1dc1c7d37e3c35d", Int8Repo, Int8Revision),
    ];

    public long TotalBytes => _parts.Sum(part => part.Size);
    /// <summary>The files the model is made of.</summary>
    public IReadOnlyList<LocalModelFile> Files => _parts;
    public static string UrlOf(LocalModelFile part, string host) => $"{host}{part.Owner}/{part.Repo}/resolve/{part.Revision}/{part.Source ?? part.File}";

    /// <summary>A file of the model as the program reads it.</summary>
    public string PathOf(string file) => System.IO.Path.Combine(Folder, file);

    private readonly object _gate = new();
    private Task? _download;
    private CancellationTokenSource? _cancel;
    private LocalModelState _state = LocalModelState.Missing;
    private string? _error;
    private long _done;                       // bytes on disk: whole files and parts of the download

    public string Folder => Path.Combine(paths.Root, "models", Info.Name);
    /// <summary>What the lines of the journal about these files begin with.</summary>
    private string Tag => Info == LocalModelInfo.Parakeet ? "local model" : "local model " + Info.Name;
    private string Marker => Path.Combine(Folder, "verified.json");

    public LocalModelState State
    {
        get { lock (_gate) return _state; }
    }

    /// <summary>Part of all the bytes that is on disk, 0..1.</summary>
    public double Progress
    {
        get { lock (_gate) return TotalBytes == 0 ? 0 : Math.Clamp(_done / (double)TotalBytes, 0, 1); }
    }

    public string? Error
    {
        get { lock (_gate) return _error; }
    }

    public bool IsReady => State == LocalModelState.Ready;
    public bool IsDownloading => State == LocalModelState.Downloading;

    /// <summary>The state or the progress changed (on a worker thread; about five times a second while downloading).</summary>
    public event Action? Changed;

    /// <summary>Looks at the disk again (at the start of the program, after the files were removed by hand).</summary>
    public void Refresh()
    {
        lock (_gate)
        {
            if (_state == LocalModelState.Downloading)
                return;
            _done = OnDisk();
            _state = Verified() ? LocalModelState.Ready : LocalModelState.Missing;
        }
        Raise();
    }

    /// <summary>Brings the model in place (or checks it): one download at a time; a second caller waits for the same one.
    /// The download goes on when this caller stops waiting; it is stopped by <see cref="Stop"/>.</summary>
    public Task DownloadAsync(CancellationToken ct)
    {
        Task download;
        lock (_gate)
        {
            if (_download is not null)
            {
                download = _download;
            }
            else
            {
                _cancel = new CancellationTokenSource();
                _error = null;
                _state = LocalModelState.Downloading;
                _download = download = DownloadCoreAsync(_cancel.Token);
            }
        }
        Raise();
        return download.WaitAsync(ct);
    }

    /// <summary>Begins the download (or goes on with the one that is waiting) and leaves it to itself: the state and the
    /// progress are told by <see cref="Changed"/>; a start that fails at once is said in the journal.</summary>
    public void DownloadInBackground() => _ = DownloadAsync(CancellationToken.None).ContinueWith(
        task => AppLog.Warn($"{Tag}: the download did not start — " + task.Exception?.GetBaseException().Message),
        TaskContinuationOptions.OnlyOnFaulted);

    /// <summary>Stops the download; what is on disk stays and the next one goes on from there.</summary>
    public void Stop()
    {
        lock (_gate) _cancel?.Cancel();
    }

    /// <summary>Removes the files of the model from the disk (after a download in progress has stopped).</summary>
    public bool Delete()
    {
        Task? download;
        lock (_gate)
        {
            _cancel?.Cancel();
            download = _download;
        }
        try { download?.Wait(TimeSpan.FromSeconds(10)); } catch { }
        lock (_gate)
        {
            try
            {
                if (Directory.Exists(Folder))
                    Directory.Delete(Folder, recursive: true);
            }
            catch (Exception e)
            {
                AppLog.Warn($"{Tag}: the files could not be removed — " + e.Message);
                return false;
            }
            _done = 0;
            _error = null;
            _state = LocalModelState.Missing;
        }
        Raise();
        return true;
    }

    private long OnDisk() => _parts.Sum(part =>
    {
        var whole = SizeOf(Path.Combine(Folder, part.File));
        // The progress is that of the download: an unpacked file counts as the packed one it came from.
        return (part.Unpacked is null ? whole : whole == part.DiskSize ? part.Size : 0) + SizeOf(Path.Combine(Folder, part.File) + ".part");
    });

    private static long SizeOf(string path)
    {
        try { return new FileInfo(path).Length; }
        catch { return 0; }
    }

    /// <summary>Every file is there with its size, and the mark says their hashes were right when they came.</summary>
    private bool Verified()
    {
        if (!File.Exists(Marker))
            return false;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Marker));
            if (doc.RootElement.GetProperty("model").GetString() != Info.Name)
                return false;
            var hashes = doc.RootElement.GetProperty("sha256");
            return _parts.All(part => hashes.TryGetProperty(part.File, out var hash) && hash.GetString() == part.DiskSha256
                                     && SizeOf(Path.Combine(Folder, part.File)) == part.DiskSize);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or IOException)
        {
            return false;
        }
    }

    private async Task DownloadCoreAsync(CancellationToken ct)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            Directory.CreateDirectory(Folder);
            using var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("AiMouseDictation", Updates.UpdateService.RunningVersion));
            foreach (var part in _parts)
            {
                ct.ThrowIfCancellationRequested();
                await DownloadPartAsync(client, part, ct);
                AppLog.Info($"{Tag}: {part.File} is in place ({part.Size:N0} B)");
                lock (_gate) _done = OnDisk();
                Raise();
            }
            var mark = new { model = Info.Name, sha256 = _parts.ToDictionary(part => part.File, part => part.DiskSha256) };
            await File.WriteAllTextAsync(Marker, JsonSerializer.Serialize(mark), ct);
            lock (_gate) _state = LocalModelState.Ready;
            AppLog.Info($"{Tag}: ready — {TotalBytes / 1048576.0:0} MB in {Folder}, {clock.Elapsed.TotalSeconds:0} s");
        }
        catch (OperationCanceledException)
        {
            lock (_gate)
            {
                _done = OnDisk();
                _state = LocalModelState.Missing;
            }
            AppLog.Info($"{Tag}: the download was stopped; the next one goes on from the same place");
        }
        catch (Exception e)
        {
            lock (_gate)
            {
                _done = OnDisk();
                _state = LocalModelState.Failed;
                _error = e.Message;
            }
            AppLog.Warn($"{Tag}: the download failed — {Describe(e)}");
        }
        finally
        {
            lock (_gate)
            {
                _download = null;
                _cancel?.Dispose();
                _cancel = null;
            }
            Raise();
        }
    }

    private async Task DownloadPartAsync(HttpClient client, LocalModelFile part, CancellationToken ct)
    {
        var path = Path.Combine(Folder, part.File);
        var partial = path + ".part";
        // A whole file without the mark: left by a download that was stopped before it could write it — it is checked here.
        if (SizeOf(path) == part.DiskSize && await HashOfAsync(path, ct) == part.DiskSha256)
        {
            try { File.Delete(partial); } catch { }        // what a download of it began before the file was put in place
            return;
        }
        try { File.Delete(path); } catch { }            // anything else under that name is in the way
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await FetchAsync(client, part, partial, ct);
                var size = SizeOf(partial);
                if (size != part.Size)
                    throw new InvalidDataException(T("получено {0:N0} из {1:N0} байт", size, part.Size));
                if (await HashOfAsync(partial, ct) != part.Sha256)
                    throw new WrongFile(T("Контрольная сумма скачанного файла не совпала"));
                if (part.Unpacked is not null)
                    await UnpackAsync(part, partial, path, ct);
                else
                    File.Move(partial, path, overwrite: true);
                return;
            }
            catch (OperationCanceledException) { throw; }
            catch (InvalidDataException e) when (attempt < Attempts)
            {
                // Too few bytes: the link broke and the next attempt goes on from what is on disk — unless the piece is
                // hardly anything (a page of the server instead of the file begins just as quickly from nothing).
                if (SizeOf(partial) is > 0 and < 1_048_576)
                    try { File.Delete(partial); } catch { }
                AppLog.Warn($"{Tag}: {part.File} — {e.Message}; attempt {attempt} of {Attempts}");
                await Task.Delay(_retryPause * Math.Min(10, attempt), ct);
            }
            catch (WrongFile e) when (attempt < Attempts)
            {
                // The bytes on disk are not the file: it begins from nothing.
                try { File.Delete(partial); } catch { }
                AppLog.Warn($"{Tag}: {part.File} — {e.Message}; attempt {attempt} of {Attempts}");
                await Task.Delay(_retryPause * Math.Min(10, attempt), ct);
            }
            catch (Exception e) when (attempt < Attempts)
            {
                // The link broke: the next attempt goes on from what is on disk.
                AppLog.Warn($"{Tag}: {part.File} — {Describe(e)}; attempt {attempt} of {Attempts}");
                await Task.Delay(_retryPause * Math.Min(10, attempt), ct);
            }
        }
    }

    /// <summary>Unpacks the file that came, checks what came out of it and only then puts it in its place.</summary>
    private static async Task UnpackAsync(LocalModelFile part, string packed, string path, CancellationToken ct)
    {
        var fresh = path + ".new";
        try
        {
            await using (var source = new GZipStream(new FileStream(packed, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true), CompressionMode.Decompress))
            await using (var target = new FileStream(fresh, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                var buffer = new byte[1 << 16];
                long written = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, ct)) > 0)
                {
                    if ((written += read) > part.DiskSize)
                        throw new WrongFile(T("файл оказался больше ожидаемого"));
                    await target.WriteAsync(buffer.AsMemory(0, read), ct);
                }
            }
            if (SizeOf(fresh) != part.DiskSize || await HashOfAsync(fresh, ct) != part.DiskSha256)
                throw new WrongFile(T("Контрольная сумма скачанного файла не совпала"));
            File.Move(fresh, path, overwrite: true);
            File.Delete(packed);
        }
        finally
        {
            try { File.Delete(fresh); } catch { }
        }
    }

    /// <summary>The message of an error and of the error inside it (the net says its reasons one inside another).</summary>
    private static string Describe(Exception e) => e.InnerException is { } inner ? e.Message + " — " + Describe(inner) : e.Message;

    /// <summary>The bytes that came are not the file (another size, another checksum, an error of the server): the file begins from nothing.</summary>
    private sealed class WrongFile(string message) : Exception(message);

    private static async Task<string> HashOfAsync(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, ct)).ToLowerInvariant();
    }

    /// <summary>Asks every host in turn until one gives the file.</summary>
    private async Task FetchAsync(HttpClient client, LocalModelFile part, string partial, CancellationToken ct)
    {
        Exception? last = null;
        foreach (var host in _hosts)
        {
            try
            {
                await FetchFromAsync(client, UrlOf(part, host), part, partial, ct);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception e)
            {
                last = e;
                AppLog.Warn($"{Tag}: {host} did not give {part.File} — {Describe(e)}");
            }
        }
        throw last ?? new HttpRequestException("no source for " + part.File);
    }

    /// <summary>Writes what the server gives to the partial file, after what is already there.</summary>
    private async Task FetchFromAsync(HttpClient client, string url, LocalModelFile part, string partial, CancellationToken ct)
    {
        await using var file = new FileStream(partial, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
        var have = file.Length;
        if (have > part.Size)
        {
            file.SetLength(0);
            have = 0;
        }
        if (have == part.Size)
            return;                                   // whole already; only the check of the hash is left
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (have > 0)
            request.Headers.Range = new RangeHeaderValue(have, null);
        // Nothing may hang for ever: a link that gives nothing for a minute is a broken one.
        using var link = CancellationTokenSource.CreateLinkedTokenSource(ct);
        link.CancelAfter(Stall);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, link.Token);
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            file.SetLength(0);
            throw new WrongFile($"HTTP {(int)response.StatusCode}");
        }
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"HTTP {(int)response.StatusCode}");
        if (have > 0 && response.StatusCode != HttpStatusCode.PartialContent)
        {
            file.SetLength(0);                        // the server sends the whole file and not the rest
            have = 0;
        }
        await using var source = await response.Content.ReadAsStreamAsync(link.Token);
        file.Seek(have, SeekOrigin.Begin);              // what comes is written after what is already there
        var buffer = new byte[1 << 16];
        long got = have;
        var reported = DateTimeOffset.MinValue;
        int read;
        while ((read = await source.ReadAsync(buffer, link.Token)) > 0)
        {
            link.CancelAfter(Stall);                  // the minute begins anew with every piece
            await file.WriteAsync(buffer.AsMemory(0, read), link.Token);
            got += read;
            if (got > part.Size)
                throw new WrongFile(T("файл оказался больше ожидаемого"));
            if (DateTimeOffset.Now - reported >= TimeSpan.FromMilliseconds(200))
            {
                reported = DateTimeOffset.Now;
                lock (_gate) _done = OnDisk();
                Raise();
            }
        }
        lock (_gate) _done = OnDisk();
        Raise();
    }

    private void Raise()
    {
        try { Changed?.Invoke(); }
        catch (Exception e) { AppLog.Warn($"{Tag}: a listener of the model — " + e.Message); }
    }
}
