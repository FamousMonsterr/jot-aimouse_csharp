namespace AiMouseDictation.Core.Platform;

/// <summary>One instance per user session. Starting the program a second time does not add a second tray
/// icon: the second copy asks the running one to open its window and exits.</summary>
public static class SingleInstance
{
    public const string MutexName = @"Local\AiMouseDictation.Tray.App";
    public const string ShowName = @"Local\AiMouseDictation.Tray.Show";
    /// <summary>Signalled by <c>AiMouseDictation.exe --quit</c> (installers, scripts): the running copy exits
    /// its normal way, taking its tray icon along.</summary>
    public const string QuitName = @"Local\AiMouseDictation.Tray.Quit";
    private static Mutex? _mutex;
    private static EventWaitHandle? _show, _quit;
    private static RegisteredWaitHandle? _showRegistration, _quitRegistration;

    /// <summary>True when this call made the copy the only one. Must run on the thread that lives as long as
    /// the copy (a mutex belongs to its thread). A custom name lets demo/test instances run next to the real one.</summary>
    public static bool TryAcquire(string? name = null)
    {
        _mutex = new Mutex(initiallyOwned: true, name ?? MutexName, out var created);
        if (created)
            return true;
        // The mutex exists: either a running copy owns it (the wait times out) or a dead copy abandoned it (taken over).
        try
        {
            return _mutex.WaitOne(TimeSpan.FromMilliseconds(200));
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    /// <summary>Another copy was started while this one is running. False when that copy is too old to listen.</summary>
    public static bool ActivateRunning() => Signal(ShowName);

    /// <summary>Asks the running copy to exit. False when there is none, or it is older than 0.1.9.</summary>
    public static bool QuitRunning() => Signal(QuitName);

    private static bool Signal(string name)
    {
        if (!EventWaitHandle.TryOpenExisting(name, out var signal))
            return false;
        using (signal)
            signal.Set();
        return true;
    }

    /// <summary>Answers <see cref="ActivateRunning"/> and <see cref="QuitRunning"/> for as long as this copy runs.
    /// The actions are called on a thread-pool thread.</summary>
    public static void ListenForActivation(Action show, Action quit)
    {
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
        _quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitName);
        void OnShow(object? state, bool timedOut)
        {
            if (!timedOut)
                show();
            _showRegistration = ThreadPool.RegisterWaitForSingleObject(_show, OnShow, null, -1, executeOnlyOnce: true);
        }
        void OnQuit(object? state, bool timedOut)
        {
            if (!timedOut)
                quit();
            _quitRegistration = ThreadPool.RegisterWaitForSingleObject(_quit, OnQuit, null, -1, executeOnlyOnce: true);
        }
        _showRegistration = ThreadPool.RegisterWaitForSingleObject(_show, OnShow, null, -1, executeOnlyOnce: true);
        _quitRegistration = ThreadPool.RegisterWaitForSingleObject(_quit, OnQuit, null, -1, executeOnlyOnce: true);
    }

    public static void Release()
    {
        try
        {
            _showRegistration?.Unregister(null);
            _quitRegistration?.Unregister(null);
            _show?.Dispose();
            _quit?.Dispose();
            _mutex?.ReleaseMutex();
        }
        catch { }
        _showRegistration = null;
        _quitRegistration = null;
        _show = null;
        _quit = null;
        _mutex?.Dispose();
        _mutex = null;
    }
}
