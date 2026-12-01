using System.IO;
using System.Windows.Media;

namespace AiMouseDictation.App.Sound;

public enum Earcon { Start, Lock, Stop, Cancel, Success, Error }

/// <summary>Plays the interface sounds (CC0 files from Kenney). One player per earcon, so different
/// earcons overlap freely and replaying one restarts it — as Jot's EarconPlayer.</summary>
public sealed class EarconPlayer(string soundsDir, Func<bool> enabled)
{
    private readonly Dictionary<Earcon, MediaPlayer> _players = [];
    private bool _loaded;

    public static readonly string[] Names = ["start", "lock", "stop", "cancel", "success", "error"];

    public bool Available => _players.Count > 0;

    private void EnsureLoaded()
    {
        if (_loaded)
            return;
        _loaded = true;
        foreach (var name in Names)
        {
            var path = Path.Combine(soundsDir, name + ".wav");
            if (!File.Exists(path))
                continue;
            try
            {
                var player = new MediaPlayer { Volume = 0.9 };
                player.Open(new Uri(path));
                _players[System.Enum.Parse<Earcon>(name, ignoreCase: true)] = player;
            }
            catch (Exception e)
            {
                AiMouseDictation.Core.AppLog.Warn($"earcon {name}: {e.Message}");
            }
        }
        AiMouseDictation.Core.AppLog.Info($"earcons loaded: {_players.Count}/{Names.Length} from {soundsDir}");
    }

    public void Play(Earcon earcon)
    {
        if (!enabled())
            return;
        EnsureLoaded();
        if (!_players.TryGetValue(earcon, out var player))
            return;
        try
        {
            player.Stop();
            player.Position = TimeSpan.Zero;
            player.Play();
        }
        catch (Exception e)
        {
            AiMouseDictation.Core.AppLog.Warn($"earcon {earcon}: {e.Message}");
        }
    }
}
