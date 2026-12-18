using AiMouseDictation.Core.Storage;
using System.Text.Json;

namespace AiMouseDictation.Core.History;

public enum SessionStatus
{
    Recording, Recorded, Transcribing, Inserted, CopiedToClipboard, AwaitingChip, QueuedForRetry, Recovered, Silent, Cancelled, Failed,
    /// <summary>Pasted into a page that showed UI Automation nothing, without a check; the text stands on the clipboard too.
    /// The last of the list, so that the numbers of the records that exist keep their meaning.</summary>
    InsertedBlind,
}

/// <summary>Everything remembered about one dictation (ported from Jot's SessionMeta).</summary>
public sealed class SessionMeta
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.Now;
    public SessionStatus Status { get; set; } = SessionStatus.Recording;
    /// <summary>Process name of the app the text was dictated into (e.g. "Code").</summary>
    public string? TargetAppId { get; set; }
    public string? TargetAppName { get; set; }
    public double? AudioDurationSeconds { get; set; }
    public List<double> GapMarkers { get; set; } = [];
    public string? RawTranscript { get; set; }
    public string? CleanedTranscript { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public string? ModelId { get; set; }
    public double? PipelineSeconds { get; set; }
    public double? NoiseFloorDbfs { get; set; }
    public double? SpeechPeakDbfs { get; set; }
    public string? Language { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Folder { get; set; }

    /// <summary>Shown in History: rows need a transcript, a failure/queue status, or a long cancellation. Silent rows never show.</summary>
    public bool IsVisible => Status != SessionStatus.Silent && Status != SessionStatus.Recording && Status != SessionStatus.Transcribing &&
        (!string.IsNullOrWhiteSpace(CleanedTranscript) || !string.IsNullOrWhiteSpace(RawTranscript) ||
         Status is SessionStatus.Failed or SessionStatus.QueuedForRetry or SessionStatus.Recovered or SessionStatus.Cancelled or SessionStatus.AwaitingChip);

    public string DisplayText => CleanedTranscript ?? RawTranscript ?? "";

    public int Words => DisplayText.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
}

public sealed record HistoryStats(int TotalWords, int Dictations, double AvgWordsPerMinute);

/// <summary>Sessions live as folders with meta.json (the source of truth); the index is rebuilt on start.</summary>
public sealed class HistoryStore
{
    private readonly object _gate = new();
    private readonly AppPaths _paths;
    private readonly Dictionary<Guid, SessionMeta> _byId = [];
    private bool _loaded;

    public HistoryStore(AppPaths paths)
    {
        _paths = paths;
    }

    public event Action? Changed;

    public void Load()
    {
        lock (_gate)
        {
            _byId.Clear();
            if (Directory.Exists(_paths.Recordings))
            {
                foreach (var folder in Directory.EnumerateDirectories(_paths.Recordings))
                {
                    var metaPath = Path.Combine(folder, "meta.json");
                    var meta = JsonFile.Load<SessionMeta>(metaPath);
                    if (meta is null)
                        continue;
                    meta.Folder = folder;
                    _byId[meta.Id] = meta;
                }
            }
            _loaded = true;
        }
        RaiseChanged();
    }

    private void EnsureLoaded()
    {
        if (!_loaded)
            Load();
    }

    private void RaiseChanged()
    {
        foreach (var handler in Changed?.GetInvocationList() ?? [])
        {
            try
            {
                ((Action)handler)();
            }
            catch (Exception e)
            {
                AppLog.Warn($"history listener: {e.Message}");
            }
        }
    }

    public void Upsert(SessionMeta meta)
    {
        EnsureLoaded();
        if (meta.Folder is null)
        {
            meta.Folder = _paths.CreateSessionFolder(meta.Id, meta.StartedAt);
        }
        lock (_gate)
            _byId[meta.Id] = meta;
        if (meta.Folder is not null)
            JsonFile.Save(Path.Combine(meta.Folder, "meta.json"), meta);
        RaiseChanged();
    }

    public void Discard(Guid id)
    {
        EnsureLoaded();
        lock (_gate)
        {
            if (!_byId.Remove(id, out var meta))
                return;
            TryDeleteFolder(meta.Folder);
        }
        RaiseChanged();
    }

    public void DeleteAll()
    {
        EnsureLoaded();
        lock (_gate)
        {
            foreach (var meta in _byId.Values)
                TryDeleteFolder(meta.Folder);
            _byId.Clear();
        }
        RaiseChanged();
    }

    private static void TryDeleteFolder(string? folder)
    {
        if (string.IsNullOrEmpty(folder))
            return;
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception e)
        {
            AppLog.Warn($"delete {folder}: {e.Message}");
        }
    }

    public List<SessionMeta> All()
    {
        EnsureLoaded();
        lock (_gate)
            return _byId.Values.OrderByDescending(m => m.StartedAt).ToList();
    }

    public List<SessionMeta> Query(string? search = null)
    {
        var all = All().Where(m => m.IsVisible).ToList();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = search.Trim();
            all = all.Where(m =>
                (m.RawTranscript?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (m.CleanedTranscript?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (m.TargetAppName?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (m.TargetAppId?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
        }
        return all.Take(500).ToList();
    }

    public SessionMeta? Find(Guid id)
    {
        EnsureLoaded();
        lock (_gate)
            return _byId.GetValueOrDefault(id);
    }

    public HistoryStats Stats()
    {
        var all = All();
        var words = all.Sum(m => m.Words);
        var dictations = all.Count(m => !string.IsNullOrWhiteSpace(m.CleanedTranscript));
        var withDuration = all.Where(m => m.AudioDurationSeconds is > 0).ToList();
        double wpm = 0;
        if (withDuration.Sum(m => m.AudioDurationSeconds!.Value) > 10)
        {
            var minutes = withDuration.Sum(m => m.AudioDurationSeconds!.Value) / 60;
            wpm = minutes > 0 ? all.Sum(m => m.Words) / minutes : 0;
        }
        return new HistoryStats(words, dictations, wpm);
    }

    /// <summary>Deletes audio files older than the retention setting when a transcript exists.</summary>
    public int PurgeAudio(int retentionDays)
    {
        if (retentionDays == 0)
            return 0;
        EnsureLoaded();
        var cutoff = retentionDays < 0
            ? DateTimeOffset.Now.AddSeconds(60)
            : DateTimeOffset.Now.AddDays(-retentionDays);
        var removed = 0;
        foreach (var meta in All())
        {
            if (meta.StartedAt >= cutoff || meta.Folder is null)
                continue;
            var hasText = !string.IsNullOrWhiteSpace(meta.RawTranscript) || meta.Status == SessionStatus.Silent;
            if (!hasText)
                continue;
            var audio = _paths.AudioPath(meta.Folder);
            try
            {
                if (File.Exists(audio))
                {
                    File.Delete(audio);
                    removed++;
                }
            }
            catch (Exception e)
            {
                AppLog.Warn($"purge {audio}: {e.Message}");
            }
        }
        return removed;
    }
}
