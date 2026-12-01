namespace AiMouseDictation.Core.Platform;

/// <summary>One instance per user session. Starting the program a second time does not add a second tray
/// icon: the second copy asks the running one to open its window and exits.</summary>
public static class SingleInstance
{
    public const string MutexName = @"Local\AiMouseDictation.Tray.App";
    public const string ShowName = @"Local\AiMouseDictation.Tray.Show";
    private static Mutex? _mutex;
    private static EventWaitHandle? _show;
    private static RegisteredWaitHandle? _registration;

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
    public static bool ActivateRunning()
    {
        if (!EventWaitHandle.TryOpenExisting(ShowName, out var signal))
            return false;
        using (signal)
            signal.Set();
        return true;
    }

    /// <summary>Answers <see cref="ActivateRunning"/> for as long as this copy runs.</summary>
    public static void ListenForActivation(Action show)
    {
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
        void OnSignal(object? state, bool timedOut)
        {
            if (!timedOut)
                show();
            _registration = ThreadPool.RegisterWaitForSingleObject(_show, OnSignal, null, -1, executeOnlyOnce: true);
        }
        _registration = ThreadPool.RegisterWaitForSingleObject(_show, OnSignal, null, -1, executeOnlyOnce: true);
    }

    public static void Release()
    {
        try
        {
            _registration?.Unregister(null);
            _show?.Dispose();
            _mutex?.ReleaseMutex();
        }
        catch { }
        _registration = null;
        _show = null;
        _mutex?.Dispose();
        _mutex = null;
    }
}
