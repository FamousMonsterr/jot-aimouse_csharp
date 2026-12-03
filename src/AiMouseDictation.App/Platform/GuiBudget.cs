using System.Runtime.InteropServices;
using AiMouseDictation.Core;

namespace AiMouseDictation.App.Platform;

/// <summary>
/// What Windows allows a program in graphics objects — 10 000 GDI and 10 000 USER objects per process — and what is
/// left of it. A program that runs out draws nothing any more and opens no window; the reasons are silent. The
/// counts are written to the log now and then, and long before the end the garbage collector is asked to run, so
/// that what is only waiting for it is given back (and what is really held shows in the log).
/// </summary>
public static class GuiBudget
{
    private const uint GrGdiObjects = 0, GrUserObjects = 1;
    private const int WarnAt = 6000;
    private static int _lastGdi, _lastUser;

    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(nint process, uint flags);

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    public static (int Gdi, int User) Used() => ((int)GetGuiResources(GetCurrentProcess(), GrGdiObjects), (int)GetGuiResources(GetCurrentProcess(), GrUserObjects));

    /// <summary>For the log and the About page: the counts, and a warning when they are running high.</summary>
    public static string Describe()
    {
        var (gdi, user) = Used();
        var text = $"GDI {gdi}, USER {user} of 10000";
        if (gdi > WarnAt || user > WarnAt)
        {
            AppLog.Warn($"graphics objects running high: {text} (a minute ago: GDI {_lastGdi}, USER {_lastUser}) — the garbage collector is asked to run");
            _ = Task.Run(() =>
            {
                try
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    var (after, afterUser) = Used();
                    AppLog.Warn($"graphics objects after the collection: GDI {after}, USER {afterUser}");
                }
                catch (Exception e)
                {
                    AppLog.Warn($"graphics objects: the collection failed: {e.GetType().Name}");
                }
            });
        }
        _lastGdi = gdi;
        _lastUser = user;
        return text;
    }
}
