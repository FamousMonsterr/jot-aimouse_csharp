using System.Text;
using System.Text.Json;
using AiMouseDictation.Core.Storage;

namespace AiMouseDictation.Core.Dictionary;

public sealed record DictionaryEntry(Guid Id, string Term, string? Misspelling, bool Starred, DateTimeOffset CreatedAt);

/// <summary>The user's dictionary (Jot's DictionaryStore): terms that must be spelled right,
/// optionally with the way a recognizer mishears them.</summary>
public sealed class DictionaryStore
{
    private readonly string _path;
    private readonly object _gate = new();
    private List<DictionaryEntry> _entries = [];
    private bool _loaded;

    public DictionaryStore(string path)
    {
        _path = path;
    }

    public event Action? Changed;

    private void EnsureLoaded()
    {
        if (_loaded)
            return;
        _loaded = true;
        _entries = JsonFile.Load<List<DictionaryEntry>>(_path) ?? [];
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
                AppLog.Warn($"dictionary listener: {e.Message}");
            }
        }
    }

    public IReadOnlyList<DictionaryEntry> All
    {
        get
        {
            EnsureLoaded();
            lock (_gate)
                return _entries.OrderByDescending(e => e.Starred).ThenByDescending(e => e.CreatedAt).ToList();
        }
    }

    public DictionaryEntry? Add(string term, string? misspelling)
    {
        term = term.Trim();
        misspelling = string.IsNullOrWhiteSpace(misspelling) ? null : misspelling.Trim();
        if (term.Length is 0 or > 60)
            return null;
        EnsureLoaded();
        DictionaryEntry entry;
        lock (_gate)
        {
            if (_entries.Any(e => string.Equals(e.Term, term, StringComparison.OrdinalIgnoreCase)))
                return null;
            entry = new DictionaryEntry(Guid.NewGuid(), term, misspelling, false, DateTimeOffset.Now);
            _entries.Add(entry);
            Save();
        }
        RaiseChanged();
        return entry;
    }

    public void Remove(Guid id)
    {
        EnsureLoaded();
        lock (_gate)
        {
            if (_entries.RemoveAll(e => e.Id == id) > 0)
                Save();
        }
        RaiseChanged();
    }

    public void SetStarred(Guid id, bool starred)
    {
        EnsureLoaded();
        lock (_gate)
        {
            var index = _entries.FindIndex(e => e.Id == id);
            if (index < 0)
                return;
            var e = _entries[index];
            _entries[index] = e with { Starred = starred };
            Save();
        }
        RaiseChanged();
    }

    private void Save() => JsonFile.Save(_path, _entries);

    /// <summary>Correct terms only: starred first, then newest, capped at 100.</summary>
    public IReadOnlyList<string> Vocabulary()
    {
        EnsureLoaded();
        lock (_gate)
            return _entries.Where(e => !string.IsNullOrWhiteSpace(e.Term))
                .OrderByDescending(e => e.Starred).ThenByDescending(e => e.CreatedAt)
                .Select(e => e.Term)
                .Take(100)
                .ToList();
    }

    /// <summary>As <see cref="Vocabulary"/>, with newlines removed, terms cut to 60 characters and the total bounded.</summary>
    public IReadOnlyList<string> SanitizedVocabulary(int maxBytes = 2048)
    {
        var terms = Vocabulary().Select(t => t.Replace('\n', ' ').Replace('\r', ' ')[..Math.Min(60, t.Length)].Trim()).ToList();
        var total = terms.Sum(t => Encoding.UTF8.GetByteCount(t) + 1);
        while (total > maxBytes && terms.Count > 0)
        {
            total -= Encoding.UTF8.GetByteCount(terms[^1]) + 1;
            terms.RemoveAt(terms.Count - 1);
        }
        return terms;
    }

    /// <summary>Up to 10 (misspelling → term) pairs for the cleanup prompt, starred first.</summary>
    public IReadOnlyList<(string Misspelling, string Term)> Spellings()
    {
        EnsureLoaded();
        lock (_gate)
            return _entries.Where(e => !string.IsNullOrWhiteSpace(e.Misspelling))
                .OrderByDescending(e => e.Starred).ThenByDescending(e => e.CreatedAt)
                .Select(e => (e.Misspelling!, e.Term))
                .Take(10)
                .ToList();
    }

    /// <summary>Every entry with a misspelling, as a rule that rewrites the misspelling after transcription.</summary>
    public IReadOnlyList<(string Wrong, string Right)> ReplacementRules()
    {
        EnsureLoaded();
        lock (_gate)
            return _entries.Where(e => !string.IsNullOrWhiteSpace(e.Misspelling))
                .Select(e => (e.Misspelling!, e.Term))
                .ToList();
    }

    public string ExportCsv()
    {
        var sb = new StringBuilder("\"term\",\"misspelling\"\n");
        foreach (var e in All)
            sb.Append('"').Append(e.Term.Replace("\"", "\"\"")).Append("\",\"").Append((e.Misspelling ?? "").Replace("\"", "\"\"")).Append("\"\n");
        return sb.ToString();
    }

    /// <summary>CSV with a term,misspelling header. Adds at most 1000 rows per call; returns how many were added.</summary>
    public int ImportCsv(string csv)
    {
        var rows = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var added = 0;
        for (var i = 0; i < rows.Length && added < 1000; i++)
        {
            var cells = ParseRow(rows[i]);
            if (cells.Count == 0)
                continue;
            if (i == 0 && cells[0].Trim().ToLowerInvariant() is "term" or "word" or "phrase")
                continue;
            var term = cells[0];
            var misspelling = cells.Count > 1 ? cells[1] : null;
            if (Add(term, misspelling) is not null)
                added++;
        }
        return added;
    }

    private static List<string> ParseRow(string row)
    {
        var cells = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < row.Length; i++)
        {
            var ch = row[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < row.Length && row[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else if (ch == '"')
                    quoted = false;
                else
                    current.Append(ch);
            }
            else if (ch == '"')
                quoted = true;
            else if (ch == ',')
            {
                cells.Add(current.ToString());
                current.Clear();
            }
            else if (ch != '\r')
                current.Append(ch);
        }
        cells.Add(current.ToString());
        return cells;
    }
}
