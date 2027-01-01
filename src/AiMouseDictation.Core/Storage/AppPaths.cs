using System.Text.Json;

namespace AiMouseDictation.Core.Storage;

/// <summary>Where the app keeps its files.</summary>
public sealed class AppPaths
{
    public AppPaths(string? root = null)
    {
        Root = root ?? Environment.GetEnvironmentVariable("AIMOUSE_DATA_DIR")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AiMouseDictation");
    }

    public string Root { get; }

    /// <summary>No version of the program has worked here yet: the folder is not there or has nothing in it. Every version since
    /// the first writes its journal here before it reads the settings, so this is asked before anything is written. A folder
    /// that cannot be looked into counts as used.</summary>
    public bool IsUnused
    {
        get
        {
            try { return !Directory.Exists(Root) || !Directory.EnumerateFileSystemEntries(Root).Any(); }
            catch (Exception) { return false; }
        }
    }

    public string Recordings => Path.Combine(Root, "recordings");
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string LogFile => Path.Combine(Root, "app.log");
    public string SoundsDir { get; set; } = "";
    public string DictionaryFile => Path.Combine(Root, "dictionary.json");

    public string CreateSessionFolder(Guid id, DateTimeOffset startedAt)
    {
        var name = $"{startedAt:yyyyMMdd-HHmmss}-{id.ToString("N")[..8]}";
        var path = Path.Combine(Recordings, name);
        Directory.CreateDirectory(path);
        return path;
    }

    public string AudioPath(string sessionFolder) => Path.Combine(sessionFolder, "audio.wav");
}

public static class JsonFile
{
    public static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public static T? Load<T>(string path) where T : class
    {
        if (!File.Exists(path))
            return null;
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options);
        }
        catch (Exception e)
        {
            AppLog.Warn($"config unreadable ({Path.GetFileName(path)}): {e.Message}");
            return null;
        }
    }

    /// <summary>Writes via a temp file so a crash never leaves a half-written config.</summary>
    public static void Save<T>(string path, T value)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (dir is not null)
            Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
        if (File.Exists(path))
            File.Delete(path);
        File.Move(tmp, path);
    }
}
