using System.Net.NetworkInformation;
using AiMouseDictation.Core.Storage;

namespace AiMouseDictation.Core.Engines.Local;

/// <summary>
/// The way to TinyASR, the default engine since 0.1.30. Its model is downloaded without being asked for, and until the files are
/// whole, checked and loaded once, the engine of before goes on working: the setting of the engine changes only then. A download
/// that failed is tried again every <see cref="RetryEvery"/> and when the network comes back; what is on the disk stays.
/// </summary>
public sealed class TinyAsrSwitch : IDisposable
{
    public static readonly TimeSpan RetryEvery = TimeSpan.FromMinutes(10);

    private readonly SettingsStore _settings;
    private readonly LocalService _service;
    private readonly TimeSpan _retryEvery;
    private Timer? _timer;
    private int _switching;
    private volatile bool _stopped;            // the user pressed «Остановить»: nothing by itself until the next start
    private volatile bool _chosenByHand;
    private volatile string? _loadError;

    public TinyAsrSwitch(SettingsStore settings, LocalService service, TimeSpan? retryEvery = null)
    {
        _settings = settings;
        _service = service;
        _retryEvery = retryEvery ?? RetryEvery;
    }

    private LocalModel Model => _service.Model;

    /// <summary>TinyASR is to be the engine as soon as its model works; another engine dictates until then.</summary>
    public bool Pending => _settings.Read(s => s.SwitchToTinyAsr);

    /// <summary>Why the files that are whole could not be used; null when nothing went wrong.</summary>
    public string? LoadError => _loadError;

    /// <summary>The engine has just changed to TinyASR (on a worker thread).</summary>
    public event Action? Switched;

    /// <summary>At the start of the program, after the look at the disk.</summary>
    public void Start()
    {
        Model.Changed += OnModelChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
        _timer = new Timer(_ => Continue(), null, _retryEvery, _retryEvery);
        Continue();
    }

    /// <summary>The engine the user chose by hand. TinyASR without its model begins the download and comes on by itself; any
    /// other engine works at once and takes the waiting switch back.</summary>
    public void Choose(TranscriptionProvider engine)
    {
        if (engine != TranscriptionProvider.TinyAsr)
        {
            _settings.Update(s => { s.Provider = engine; s.SwitchToTinyAsr = false; }, name: nameof(AppSettings.Provider));
            if (Model.IsDownloading)
                Model.Stop();
            return;
        }
        _stopped = false;
        _loadError = null;
        _chosenByHand = true;
        if (_settings.Read(s => s.Provider) != TranscriptionProvider.TinyAsr)
            _settings.Update(s => s.SwitchToTinyAsr = true, name: nameof(AppSettings.SwitchToTinyAsr));
        Continue();
    }

    /// <summary>The button «Остановить»: the download ends and the engine of now stays.</summary>
    public void Stop()
    {
        _stopped = true;
        Model.Stop();
        if (Pending)
            _settings.Update(s => s.SwitchToTinyAsr = false, name: nameof(AppSettings.SwitchToTinyAsr));
    }

    private void OnModelChanged()
    {
        if (Model.IsReady && Pending)
            _ = SwitchAsync();
    }

    private void OnNetworkChanged(object? sender, NetworkAvailabilityEventArgs args)
    {
        if (args.IsAvailable)
            Continue();
    }

    private void Continue()
    {
        if (_stopped || !(Pending || _settings.Read(s => s.Provider) == TranscriptionProvider.TinyAsr))
            return;
        if (!Model.IsReady)
        {
            if (!Model.IsDownloading)
                Model.DownloadInBackground();
        }
        else if (Pending)
        {
            _ = SwitchAsync();
        }
    }

    private async Task SwitchAsync()
    {
        if (_loadError is not null || Interlocked.Exchange(ref _switching, 1) != 0)
            return;
        try
        {
            // The language was changed to one TinyASR does not have while the files came: the engine of before knows it.
            if (!_chosenByHand && TinyAsrLanguages.Of(_settings.Read(s => s.MicLinkLanguage)) is null)
            {
                _settings.Update(s => s.SwitchToTinyAsr = false, name: nameof(AppSettings.SwitchToTinyAsr));
                AppLog.Info("engine: TinyASR does not know the dictation language — the engine stays as it is");
                return;
            }
            await _service.Recognizer.WarmAsync(CancellationToken.None);
            var changed = false;
            _settings.Update(s =>
            {
                if (!s.SwitchToTinyAsr)
                    return;                              // taken back while the model was being loaded
                AppLog.Info($"engine: {s.Provider} -> TinyASR, its model is in place and works");
                s.Provider = TranscriptionProvider.TinyAsr;
                s.SwitchToTinyAsr = false;
                changed = true;
            }, name: nameof(AppSettings.Provider));
            if (changed)
                Switched?.Invoke();
        }
        catch (Exception e)
        {
            _loadError = e.Message;
            AppLog.Warn("engine: TinyASR could not be used, the engine stays as it is — " + e.Message);
            _settings.Update(_ => { }, save: false, name: nameof(AppSettings.SwitchToTinyAsr));
        }
        finally
        {
            Volatile.Write(ref _switching, 0);
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        Model.Changed -= OnModelChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
    }
}
