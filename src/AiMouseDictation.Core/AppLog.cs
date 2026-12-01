namespace AiMouseDictation.Core;

/// <summary>A minimal diagnostic log (file under the app's data folder).</summary>
public static class AppLog
{
    private static readonly object Gate = new();
    private static string? _path;
    private static readonly List<string> Pending = [];

    public static void Init(string path)
    {
        lock (Gate)
        {
            _path = path;
            var dir = Path.GetDirectoryName(path);
            if (dir is not null)
                Directory.CreateDirectory(dir);
            try
            {
                File.AppendAllText(path, $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss} start ===={Environment.NewLine}");
                if (Pending.Count > 0)
                {
                    File.AppendAllText(path, string.Join(Environment.NewLine, Pending) + Environment.NewLine);
                    Pending.Clear();
                }
            }
            catch { }
        }
    }

    public static void Info(string message) => Write("INFO ", message);
    public static void Warn(string message) => Write("WARN ", message);

    public static void Error(string message, Exception? e = null) =>
        Write("ERROR", e is null ? message : $"{message}: {e}");

    private static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {level} {message}";
        lock (Gate)
        {
            if (_path is null)
            {
                Pending.Add(line);
                if (Pending.Count > 200)
                    Pending.RemoveAt(0);
                return;
            }
            try
            {
                File.AppendAllText(_path, line + Environment.NewLine);
            }
            catch { }
        }
    }
}
